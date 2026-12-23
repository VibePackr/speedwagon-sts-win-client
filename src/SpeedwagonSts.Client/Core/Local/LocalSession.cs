using SpeedwagonSts.Client.Resources;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace SpeedwagonSts.Client.Core.Local;

/// <summary>
/// Runs the speedwagon-sts pipeline on this PC: VAD chunking → whisper STT → streaming Hy-MT3
/// translation → Supertonic TTS per completed clause. Emits the same JSON events as the server
/// (chunk, status, transcript, translation_delta, translation, audio_meta + audio, chunk_done, done).
/// </summary>
public sealed class LocalSession : IStsSession
{
    readonly LocalEngineHost _host;
    readonly Func<PipelineSettings> _settings;
    readonly VadSegmenter _vad = new();
    readonly object _vadLock = new();
    readonly Channel<WorkItem> _queue = Channel.CreateUnbounded<WorkItem>(new UnboundedChannelOptions { SingleReader = true });
    // Synthesis runs on its own worker so recognition of the next chunk doesn't wait for this chunk's TTS.
    readonly Channel<TtsItem> _ttsQueue = Channel.CreateUnbounded<TtsItem>(new UnboundedChannelOptions { SingleReader = true });
    readonly CancellationTokenSource _cts = new();
    readonly object _doneLock = new();
    TaskCompletionSource<int>? _doneTcs;
    Task? _worker, _ttsWorker;
    int _chunkIndex, _queueDepth, _chunksSinceDone;

    abstract record WorkItem;
    sealed record ChunkItem(int Index, SpeechChunk Chunk, long EnqueuedTicks, string? LangOverride) : WorkItem;
    sealed record DoneMarker : WorkItem;

    abstract record TtsItem;
    sealed record ClauseJob(ChunkContext Ctx, string Text) : TtsItem;
    sealed record ChunkEnd(ChunkContext Ctx, bool Completed) : TtsItem;
    sealed record DoneJob : TtsItem;

    /// <summary>Per-chunk state shared by the recognition/translation worker and the TTS worker.</summary>
    sealed class ChunkContext
    {
        public required int Index;
        public required long EnqueuedTicks;
        public long QueueWait;
        public int AudioMs;
        public string Src = "", Tgt = "", Voice = "";
        public int SttMs;
        public long MtMs, Ttfa = -1, TtsTotal;
        public int Clauses;
        public bool Announced;
        public float MaxSpeed;
        public string Uid => Index.ToString("x8");
    }

    public LocalSession(LocalEngineHost host, Func<PipelineSettings> settings)
    {
        _host = host;
        _settings = settings;
        SessionId = "local-" + Guid.NewGuid().ToString("N")[..8];
    }

    public ConnectionState State { get; private set; } = ConnectionState.Stopped;
    public string? SessionId { get; }
    public event Action<ConnectionState>? StateChanged;
    public event Action<JsonObject>? MessageReceived;
    public event Action<JsonObject?, byte[]>? AudioReceived;
    public event Action<string>? Log;
    public Func<int>? PlaybackBacklogMs { get; set; }
    public DiagnosticsRecorder? Diagnostics { get; set; }

    public void Start()
    {
        _host.Log += RaiseLog;
        _worker = Task.Run(RunAsync);
        _ttsWorker = Task.Run(TtsLoopAsync);
    }

    async Task RunAsync()
    {
        SetState(ConnectionState.Connecting);
        try
        {
            RaiseLog(Strings.LocalEnginePreparing);
            await _host.EnsureStartedAsync(_settings().MaxChunkMs, _cts.Token);
        }
        catch (OperationCanceledException) { SetState(ConnectionState.Stopped); return; }
        catch (Exception ex)
        {
            RaiseLog(Strings.LocalEngineStartFailedPrefix + ex.Message);
            Emit(new JsonObject { ["type"] = "error", ["message"] = ex.Message });
            SetState(ConnectionState.Stopped);
            return;
        }

        ApplyVadSettings();
        Emit(new JsonObject { ["type"] = "ready", ["session_id"] = SessionId, ["config"] = ConfigEcho() });
        Emit(new JsonObject { ["type"] = "config_ack", ["config"] = ConfigEcho() });
        RaiseLog(string.Format(Strings.LogLocalSessionReady, _host.Description));
        SetState(ConnectionState.Ready);

        try
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                switch (item)
                {
                    case ChunkItem c:
                        var ctx = new ChunkContext { Index = c.Index, EnqueuedTicks = c.EnqueuedTicks, AudioMs = c.Chunk.DurationMs };
                        bool completed = false;
                        try { completed = await RecognizeAndTranslateAsync(c, ctx, _cts.Token); }
                        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { return; }
                        catch (Exception ex)
                        {
                            RaiseLog(string.Format(Strings.LogChunkError, c.Index, ex.Message));
                            Emit(new JsonObject { ["type"] = "error", ["chunk_index"] = c.Index, ["utterance_id"] = ctx.Uid, ["message"] = ex.Message });
                            // A crashed engine is restarted for the next chunk.
                            try { await _host.EnsureStartedAsync(_settings().MaxChunkMs, _cts.Token); } catch { }
                        }
                        finally { _ttsQueue.Writer.TryWrite(new ChunkEnd(ctx, completed)); }
                        break;
                    case DoneMarker:
                        _ttsQueue.Writer.TryWrite(new DoneJob());
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        finally { _ttsQueue.Writer.TryComplete(); }
    }

    /// <summary>STT, then streaming MT; completed clauses go to the TTS worker as they appear.</summary>
    async Task<bool> RecognizeAndTranslateAsync(ChunkItem item, ChunkContext ctx, CancellationToken ct)
    {
        var cfg = _settings();
        ctx.QueueWait = Ms(item.EnqueuedTicks);
        JsonObject Ev(string type) => new() { ["type"] = type, ["utterance_id"] = ctx.Uid, ["chunk_index"] = item.Index };

        // --- STT ---
        var status = Ev("status"); status["stage"] = "transcribing"; Emit(status);
        string requested = item.LangOverride ?? cfg.SourceLang;
        var (samples, gain) = Normalize(item.Chunk.Samples);
        var sttLang = requested is "ko" or "en" ? requested : "auto";
        var hint = HintFor(sttLang, item.Chunk);
        var stt = await _host.TranscribeAsync(samples, sttLang, ct, hint);
        bool hinted = hint != null;
        if (hinted && (LooksBroken(stt.RawText, item.Chunk.DurationMs) || DriftedToEnglish(stt.RawText, hint!)))
        {
            // A prompt occasionally sends whisper into a loop or another language: take the plain reading instead.
            stt = await _host.TranscribeAsync(samples, sttLang, ct);
            hinted = false;
        }
        string text = CleanTranscript(stt, item.Chunk);
#if MACOS
        // A fixed Korean mic must not surface or re-synthesize English speaker leakage.
        if (requested == "ko" && stt.Language == "en" && cfg.InputKind == InputKind.CaptureDevice)
        {
            var ignored = Ev("transcript");
            ignored["text"] = "";
            ignored["language"] = "en";
            ignored["filtered_text"] = stt.RawText;
            ignored["reason"] = "target_language";
            Emit(ignored);
            return false;
        }
#endif
        var fixes = new List<KoreanTermFixer.Fix>();
        if (stt.Language == "ko" && text.Length > 0)
            text = KoreanTermFixer.Apply(text, KoreanTermFixer.Terms(_host.Settings.SttHintKo), fixes);
        var tr = Ev("transcript"); tr["language"] = stt.Language; tr["text"] = text; tr["latency_ms"] = stt.LatencyMs;
        tr["requested_language"] = requested; tr["input_gain"] = Math.Round(gain, 2); tr["hint"] = hinted; tr["model"] = stt.Model; tr["device"] = stt.Device;
        if (stt.RawText != text)
        {
            // What whisper said before the filters. Broadcast sign-offs are noise, not speech: log them only.
            bool noise = text.Length == 0 && AlwaysHallucinations.Contains(new string(stt.RawText.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant());
            tr[noise ? "filtered_text" : "raw_text"] = stt.RawText;
        }
        if (fixes.Count > 0) tr["term_fixes"] = new JsonArray(fixes.Select(f => (JsonNode)$"{f.From} → {f.To}").ToArray());
        Emit(tr);
        if (text.Length == 0) return false; // spec: empty transcript → no translation / audio for this chunk
        if (requested is "ko" or "en" && stt.Language != requested)
        {
            // The speaker switched to the listener's language (Korean in an English → Korean direction): it needs no
            // interpreting. Show it, don't translate or speak it.
            var same = Ev("same_language"); same["language"] = stt.Language; Emit(same);
            return false;
        }
        bool speak = cfg.TtsPlayback != TtsPlayback.Off; // subtitles-only: don't spend CPU on synthesis

        ctx.SttMs = stt.LatencyMs;
        ctx.Src = stt.Language;
        ctx.Tgt = ctx.Src == "ko" ? "en" : "ko";
        ctx.Voice = ctx.Tgt == "ko" ? cfg.LocalKoVoice : cfg.LocalEnVoice;

        // --- MT (streaming) ---
        status = Ev("status"); status["stage"] = "translating"; Emit(status);
        var mtSw = Stopwatch.StartNew();
        var pending = new StringBuilder();
        string translation = await _host.TranslateAsync(text, ctx.Tgt, delta =>
        {
            var d = Ev("translation_delta"); d["source_lang"] = ctx.Src; d["target_lang"] = ctx.Tgt; d["delta"] = delta; Emit(d);
            pending.Append(delta);
            foreach (var clause in TakeCompletedClauses(pending)) if (speak) _ttsQueue.Writer.TryWrite(new ClauseJob(ctx, clause));
        }, ct);
        var rest = pending.ToString().Trim();
        if (rest.Length > 0 && speak) _ttsQueue.Writer.TryWrite(new ClauseJob(ctx, rest));
        ctx.MtMs = mtSw.ElapsedMilliseconds;
        var tl = Ev("translation"); tl["source_lang"] = ctx.Src; tl["target_lang"] = ctx.Tgt; tl["text"] = translation; tl["latency_ms"] = ctx.MtMs; Emit(tl);
        return true;
    }

    /// <summary>
    /// Speaking rate for the next clause: the language's normal rate while playback keeps up.
    /// The backlog always holds the rest of the clause playing now (a sentence is spoken clause by
    /// clause), so up to <see cref="CalmBacklogMs"/> counts as keeping up; beyond it the rate rises
    /// 0.25× per second, capped at TtsMaxSpeed (default 2.0×). Above 1.3× the extra rate comes from
    /// time-stretch (see ModelSpeedLimit). Supertonic changes the predicted duration, so pitch stays natural.
    /// </summary>
    float SpeedFor(int backlogMs, string lang)
    {
        float baseSpeed = _host.Settings.BaseSpeed(lang);
        float max = Math.Clamp(_host.Settings.TtsMaxSpeed, baseSpeed, 2.0f);
        float boost = Math.Max(0, backlogMs - CalmBacklogMs) / 1000f * 0.25f;
        return Math.Clamp(baseSpeed + boost, baseSpeed, max);
    }

    const int CalmBacklogMs = 2500;

    async Task TtsLoopAsync()
    {
        try
        {
            await foreach (var job in _ttsQueue.Reader.ReadAllAsync(_cts.Token))
            {
                switch (job)
                {
                    case ClauseJob c when _settings().TtsPlayback == TtsPlayback.Off:
                        break; // switched to subtitles-only while this clause was waiting
                    case ClauseJob c:
                        try { SynthesizeClause(c); }
                        catch (Exception ex) when (!_cts.IsCancellationRequested)
                        {
                            RaiseLog(string.Format(Strings.LogChunkTtsError, c.Ctx.Index, ex.Message));
                        }
                        break;
                    case ChunkEnd e:
                        if (e.Completed) EmitChunkDone(e.Ctx);
                        Interlocked.Decrement(ref _queueDepth);
                        break;
                    case DoneJob:
                        int n = Interlocked.Exchange(ref _chunksSinceDone, 0);
                        Emit(new JsonObject { ["type"] = "done", ["chunks"] = n });
                        lock (_doneLock) { _doneTcs?.TrySetResult(n); _doneTcs = null; }
                        break;
                }
                if (job is not ClauseJob && Volatile.Read(ref _queueDepth) == 0)
                    Emit(new JsonObject { ["type"] = "status", ["stage"] = "idle" });
            }
        }
        catch (OperationCanceledException) { }
    }

    void SynthesizeClause(ClauseJob job)
    {
        var ctx = job.Ctx;
        if (!ctx.Announced)
        {
            Emit(new JsonObject { ["type"] = "status", ["utterance_id"] = ctx.Uid, ["chunk_index"] = ctx.Index, ["stage"] = "synthesizing" });
            ctx.Announced = true;
        }
        int backlog = 0;
        try { backlog = PlaybackBacklogMs?.Invoke() ?? 0; } catch { }
        float speed = SpeedFor(backlog, ctx.Tgt);
        ctx.MaxSpeed = Math.Max(ctx.MaxSpeed, speed);

        var sw = Stopwatch.StartNew();
        var (wav, durationMs) = _host.Synthesize(job.Text, ctx.Tgt, ctx.Voice, speed);
        long ms = sw.ElapsedMilliseconds;
        ctx.TtsTotal += ms;
        if (ctx.Ttfa < 0) ctx.Ttfa = Ms(ctx.EnqueuedTicks);
        var meta = new JsonObject
        {
            ["type"] = "audio_meta", ["utterance_id"] = ctx.Uid, ["chunk_index"] = ctx.Index,
            ["language"] = ctx.Tgt, ["voice"] = ctx.Voice, ["text"] = job.Text, ["clause_index"] = ctx.Clauses++,
            ["format"] = "wav", ["mime_type"] = "audio/wav", ["bytes"] = wav.Length, ["duration_ms"] = durationMs,
            ["speed"] = Math.Round(speed, 2), ["backlog_ms"] = backlog,
            ["latency_ms"] = ms, ["ttfa_ms"] = ctx.Ttfa, ["queue_wait_ms"] = ctx.QueueWait,
        };
        Emit(meta);
        Safe(() => AudioReceived?.Invoke(meta, wav));
    }

    void EmitChunkDone(ChunkContext ctx)
    {
        Interlocked.Increment(ref _chunksSinceDone);
        Emit(new JsonObject
        {
            ["type"] = "chunk_done", ["utterance_id"] = ctx.Uid, ["chunk_index"] = ctx.Index,
            ["source_lang"] = ctx.Src, ["target_lang"] = ctx.Tgt, ["voice"] = ctx.Voice, ["clauses"] = ctx.Clauses,
            ["audio_ms"] = ctx.AudioMs, ["max_speed"] = Math.Round(ctx.MaxSpeed, 2),
            ["latency_ms"] = new JsonObject
            {
                ["queue_wait"] = ctx.QueueWait, ["stt"] = ctx.SttMs, ["mt"] = ctx.MtMs, ["tts"] = ctx.TtsTotal,
                ["ttfa"] = Math.Max(ctx.Ttfa, 0), ["total"] = Ms(ctx.EnqueuedTicks),
            },
        });
    }

    /// <summary>
    /// Cut finished sentences (and long comma clauses) off the front of the streaming translation so
    /// TTS can start before the whole translation is done. A terminator only counts once the next
    /// character (whitespace) has arrived, so "3.5" or "p.m." are not split mid-token.
    /// </summary>
    static IEnumerable<string> TakeCompletedClauses(StringBuilder buf)
    {
        while (true)
        {
            var s = buf.ToString();
            int cut = -1;
            for (int i = 0; i < s.Length - 1; i++)
            {
                char c = s[i];
                bool sentenceEnd = c is '.' or '?' or '!' or '。' or '？' or '！';
                bool longComma = c is ',' or '，' && i >= 20;
                if ((sentenceEnd || longComma) && char.IsWhiteSpace(s[i + 1]) && i >= 3) { cut = i + 1; break; }
            }
            if (cut < 0) yield break;
            var clause = s[..cut].Trim();
            buf.Remove(0, cut);
            if (clause.Length > 0) yield return clause;
        }
    }

    /// <summary>YouTube / broadcast sign-offs whisper invents on non-speech: never real meeting talk, always dropped.</summary>
    /// <summary>
    /// Korean term hint for this chunk, or null. Only for chunks with enough voice (≥ 0.6 s pitched): on short or
    /// noisy chunks the prompt makes whisper answer in English ("예" → "Yeah") or invent text.
    /// </summary>
    string? HintFor(string language, SpeechChunk chunk)
    {
        var hint = _host.Settings.SttHintKo?.Trim();
        if (string.IsNullOrEmpty(hint) || language != "ko" || chunk.PitchedMs < 600 || !_host.AcceptsPrompt(language)) return null;
        return hint.EndsWith('.') ? hint : hint + ".";
    }

    /// <summary>
    /// The hint's Latin-script terms sometimes tip a Korean chunk into English ("어느 이슈가" → "어느 issue gai so so.").
    /// True when most letters are Latin, not counting acronyms (IBM, UI) and the hint's own terms.
    /// </summary>
    internal static bool DriftedToEnglish(string text, string hint)
    {
        var allowed = new HashSet<string>(System.Text.RegularExpressions.Regex.Matches(hint, @"[A-Za-z]+").Select(m => m.Value), StringComparer.OrdinalIgnoreCase);
        int letters = 0, latin = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\p{L}+"))
        {
            var w = m.Value;
            letters += w.Length;
            bool acronym = w.Length <= 5 && w.All(c => c is >= 'A' and <= 'Z');
            if (w.All(c => c < 128) && !acronym && !allowed.Contains(w)) latin += w.Length;
        }
        return letters > 0 && latin * 10 > letters * 3;
    }

    /// <summary>Loop or foreign-script garbage: one character repeated 6+ times, letters outside Hangul/Latin, or far too much text.</summary>
    internal static bool LooksBroken(string text, int durationMs)
    {
        if (text.Length == 0) return false;
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(\p{L})\1{5,}")) return true;
        int letters = 0, foreign = 0;
        foreach (var c in text)
        {
            if (!char.IsLetter(c)) continue;
            letters++;
            bool hangul = c >= '\uAC00' && c <= '\uD7A3' || c >= '\u3131' && c <= '\u318E';
            if (!hangul && !(c < 128)) foreign++;
        }
        if (letters > 0 && foreign * 10 > letters) return true;
        return text.Length > 12 + durationMs / 1000.0 * 15; // ~15 chars/s is already very fast Korean
    }

    static readonly System.Text.RegularExpressions.Regex SoundTags = new(@"\[[^\]]*\]|\([^\)]*\)|\*[^\*]*\*|[♪♫]+");

    static readonly HashSet<string> Fillers = new(StringComparer.OrdinalIgnoreCase)
    {
        "아", "어", "음", "으", "오", "우", "흠", "하", "헉", "흐", "에", "엥", "읍", "크", "ㅋ", "ㅎ",
        "um", "uh", "ah", "oh", "hm", "hmm", "mm", "mhm", "er", "eh", "ha", "huh", "phew", "shoo",
    };

    /// <summary>Only interjections, hesitation sounds or laughter ("아...", "어 어", "하하하", "Uh, um").</summary>
    internal static bool IsFillerOnly(string text)
    {
        var words = System.Text.RegularExpressions.Regex.Split(text, @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return text.Length > 0;
        foreach (var w in words)
        {
            // A drawn-out or repeated filler: "아아", "하하하하", "음음", "ㅋㅋㅋ", "hmmm".
            var first = w.Substring(0, 1);
            bool repeated = w.All(c => c == w[0]) && Fillers.Contains(first);
            // "하하하", "아하", "헤헤": a repeated pair of filler syllables. Both must be fillers ("오지", "오케" are words).
            bool laughter = w.Length >= 2 && w.Length % 2 == 0 && Enumerable.Range(0, w.Length / 2).All(i => w.Substring(i * 2, 2) == w.Substring(0, 2))
                            && Fillers.Contains(w.Substring(0, 1)) && Fillers.Contains(w.Substring(1, 1));
            if (!Fillers.Contains(w) && !repeated && !laughter && !(w.StartsWith("hm", StringComparison.OrdinalIgnoreCase) && w.Trim('h', 'm', 'H', 'M').Length == 0)) return false;
        }
        return true;
    }

    static readonly System.Text.RegularExpressions.Regex EnglishFiller = new(
        @"(?<![\p{L}'])(?:uh|um|uhm|erm|hmm|mm)(?![\p{L}'])[,.]?\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Hesitation sounds inside English speech ("Uh, bench, of course, uh." → "bench, of course."). Cohere writes them
    /// verbatim; they carry nothing to translate and make the translation stumble.
    /// </summary>
    internal static string StripEnglishFillers(string text)
    {
        var t = EnglishFiller.Replace(text, "");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+([,.?!])", "$1");
        t = System.Text.RegularExpressions.Regex.Replace(t, @",\s*([.?!])|,\s*$", m => m.Groups[1].Success ? m.Groups[1].Value : "");
        t = t.Trim().TrimStart(',', ' ').Trim();
        if (t.Length > 0 && char.IsLower(t[0]) && char.IsUpper(text.TrimStart()[0])) t = char.ToUpperInvariant(t[0]) + t[1..];
        // Keep the sentence end the filler took with it ("of course, uh." → "of course.").
        var end = text.TrimEnd()[^1];
        if (t.Length > 0 && end is '.' or '?' or '!' && !".?!".Contains(t[^1])) t += end;
        return t;
    }

    static readonly string[] AlwaysHallucinations =
    {
        "시청해주셔서감사합니다", "구독과좋아요부탁드립니다", "구독좋아요", "다음영상에서만나요", "mbc뉴스", "mbc뉴스이덕영입니다",
        "thanksforwatching", "thankyouforwatching", "pleasesubscribe", "subtitlesbytheamaraorgcommunity",
    };

    static readonly string[] Hallucinations =
    {
        "감사합니다", "시청해주셔서감사합니다", "구독과좋아요부탁드립니다", "구독좋아요", "다음영상에서만나요", "mbc뉴스",
        "thankyou", "thanksforwatching", "thankyouforwatching", "pleasesubscribe", "you", "bye", "subtitlesbytheamaraorgcommunity",
    };

    /// <summary>
    /// Bring quiet speech up to a normal level before recognition (peak ≈ -6 dBFS, at most ×20).
    /// Whisper recognizes a quiet microphone noticeably worse even when the speech is clean.
    /// </summary>
    internal static (short[] Samples, float Gain) Normalize(short[] input)
    {
        int peak = 1;
        foreach (var x in input) peak = Math.Max(peak, Math.Abs((int)x));
        float gain = Math.Clamp(16384f / peak, 1f, 20f);
        if (gain < 1.2f) return (input, 1f);
        var output = new short[input.Length];
        for (int i = 0; i < input.Length; i++) output[i] = (short)Math.Clamp(input[i] * gain, -32768, 32767);
        return (output, gain);
    }

    /// <summary>
    /// Drop whisper's classic silence hallucinations ("감사합니다.", "Thank you.") — only on chunks with
    /// little actual voice, so a real short "감사합니다" from a quiet microphone still gets through.
    /// </summary>
    static string CleanTranscript(SttResult stt, SpeechChunk chunk)
    {
        // Sound-event captions whisper writes instead of speech: [BLANK_AUDIO], (gurgling), *기침*, ♪ — whole or inline.
        var text = SoundTags.Replace(stt.Text.Replace("\uFFFD", ""), " ");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s{2,}", " ").Trim().TrimStart('-', ' ').Trim();
        if (IsFillerOnly(text)) return ""; // "아", "어...", "음", "하하하": nothing to interpret
        if (stt.Language == "en") text = StripEnglishFillers(text);
        if (stt.NoSpeechProb > 0.8) return "";
        var norm = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        if (norm.Length == 0) return "";
        if (AlwaysHallucinations.Contains(norm)) return "";
        if (Hallucinations.Contains(norm) && chunk.VoicedMs < 400) return "";
        return text;
    }

    public bool TrySendAudio(byte[] pcm16k)
    {
        if (State != ConnectionState.Ready) return false;
        List<SpeechChunk> chunks;
        lock (_vadLock) chunks = _vad.Push(pcm16k);
        foreach (var c in chunks) Enqueue(c, null);
        return true;
    }

    void Enqueue(SpeechChunk c, string? langOverride)
    {
        int index = Interlocked.Increment(ref _chunkIndex);
        int depth = Interlocked.Increment(ref _queueDepth);
        Emit(new JsonObject
        {
            ["type"] = "chunk", ["chunk_index"] = index, ["reason"] = c.Reason, ["audio_ms"] = c.DurationMs, ["queue_depth"] = depth,
            ["voiced_ms"] = c.VoicedMs, ["peak_rms"] = Math.Round(c.PeakRms, 4),
            ["vad_threshold"] = Math.Round(c.Threshold, 4), ["noise_rms"] = Math.Round(c.NoiseRms, 5), ["pitched_ms"] = c.PitchedMs,
            ["audio_file"] = Diagnostics?.SaveChunk(index, c.Samples),
        });
        _queue.Writer.TryWrite(new ChunkItem(index, c, Stopwatch.GetTimestamp(), langOverride));
    }

    public bool SendJson(JsonObject msg)
    {
        if (State != ConnectionState.Ready) return false;
        switch (msg.Str("type"))
        {
            case "end":
            case "commit":
                List<SpeechChunk> chunks;
                lock (_vadLock) chunks = _vad.Flush();
                foreach (var c in chunks) Enqueue(c, msg.Str("source_lang"));
                _queue.Writer.TryWrite(new DoneMarker());
                return true;
            case "clear":
                lock (_vadLock) _vad.Reset();
                return true;
            case "config":
                return SendConfig();
            case "ping":
                Emit(new JsonObject { ["type"] = "pong", ["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 });
                return true;
        }
        return false;
    }

    public bool SendConfig()
    {
        ApplyVadSettings();
        Emit(new JsonObject { ["type"] = "config_ack", ["config"] = ConfigEcho() });
        return true;
    }

    void ApplyVadSettings()
    {
        var s = _settings();
        lock (_vadLock)
        {
            _vad.Threshold = Math.Clamp(s.VadThreshold, 0.0, 1.0);
            _vad.SilenceMs = Math.Clamp(s.VadSilenceMs, 150, 3000);
            _vad.MaxChunkMs = Math.Clamp(s.MaxChunkMs, 1500, 15000);
        }
    }

    JsonObject ConfigEcho()
    {
        var c = _settings().ToConfigMessage();
        c.Remove("type");
        c["en_voice"] = _settings().LocalEnVoice;
        c["ko_voice"] = _settings().LocalKoVoice;
        c["engine"] = "local";
        return c;
    }

    public async Task<bool> FlushAsync(TimeSpan timeout)
    {
        TaskCompletionSource<int> tcs;
        lock (_doneLock)
        {
            _doneTcs ??= new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            tcs = _doneTcs;
        }
        if (!SendJson(new JsonObject { ["type"] = "end" })) return false;
        return await Task.WhenAny(tcs.Task, Task.Delay(timeout)) == tcs.Task;
    }

    static long Ms(long startTicks) => (long)Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

    void Emit(JsonObject msg) => Safe(() => MessageReceived?.Invoke(msg));

    void SetState(ConnectionState s)
    {
        if (State == s) return;
        State = s;
        Safe(() => StateChanged?.Invoke(s));
    }

    void RaiseLog(string t) => Safe(() => Log?.Invoke(t));

    void Safe(Action a)
    {
        try { a(); } catch (Exception ex) { try { Log?.Invoke(Strings.LogEventErrorPrefix + ex.Message); } catch { } }
    }

    public async ValueTask DisposeAsync()
    {
        _host.Log -= RaiseLog;
        _queue.Writer.TryComplete();
        _cts.Cancel();
        if (_worker != null) { try { await _worker; } catch { } }
        if (_ttsWorker != null) { try { await _ttsWorker; } catch { } }
        _cts.Dispose();
        SetState(ConnectionState.Stopped);
    }
}
