using SpeedwagonSts.Client.Resources;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
#if MACOS
using System.Text.RegularExpressions;
#endif

namespace SpeedwagonSts.Client.Core.Local;

public sealed record SttResult(string Text, string Language, int LatencyMs, double NoSpeechProb, string Model = "", string Device = "", string RawText = "");

/// <summary>
/// Owns the on-device engines, shared by every interpretation direction:
/// whisper-server (STT) and llama-server (MT) as child processes on loopback ports,
/// and Supertonic TTS in-process. Child processes are tied to a Job object, so they die with this app.
/// </summary>
public sealed class LocalEngineHost : IAsyncDisposable
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(60) };

    readonly SemaphoreSlim _startLock = new(1, 1);
#if !MACOS
    readonly JobObject _job = new();
#endif
    /// <summary>One whisper-server per model in use (e.g. turbo for Korean, small for English).</summary>
    readonly Dictionary<string, WhisperProc> _whispers = new();
    Process? _llama;
    int _llamaPort;

    bool _vulkanFailed;
#if MACOS
    bool _mtMetalFailed;
    bool _mtMetal;

    void StartMacTranslator(LocalEngineSettings settings)
    {
        Kill(ref _llama);
        _llamaPort = FreePort();
        _mtMetal = settings.SttGpu && !_mtMetalFailed;
        RaiseLog($"{Strings.LogMtStart} · {(_mtMetal ? "Metal" : "CPU")}");
        // 2048 tokens per slot. Speech uses slots 0–1 and additional subtitles 2–3.
        _llama = StartProcess(LocalEngineCatalog.LlamaServerExe,
            $"-m \"{LocalEngineCatalog.MtModelPath}\" -t {settings.Threads} -c 8192 -np 4 -ngl {(_mtMetal ? 50 : 0)} --jinja --no-webui " +
            $"--host 127.0.0.1 --port {_llamaPort}", "llama");
    }
#endif

    WhisperProc StartWhisper(SttModelInfo stt, int ctx, int threads, bool gpu)
    {
        int port = FreePort();
        var model = LocalEngineCatalog.SttModelPath(stt.Id);
#if MACOS
        if (!stt.IsLlama)
        {
            // A first guest reply must not restart the recognizer while the
            // host is speaking. Cohere ignores -ac. Size Whisper for a 12 s turn.
            ctx = stt.IsCohere ? int.MaxValue : Math.Max(ctx, 12000 / 20 + 64);
            string backend = stt.IsCohere ? "cohere_v2" : $"whisper -ac {ctx} -bo 1 -bs 1";
            RaiseLog($"CrispASR · {stt.File} · {(gpu ? "Metal" : "CPU")}");
            var crisp = StartProcess(LocalEngineCatalog.CrispAsrExe,
                $"--server --backend {backend} -m \"{model}\" -t {threads} {(gpu ? "" : "--no-gpu")} --host 127.0.0.1 --port {port}", "crispasr");
            return new WhisperProc { Process = crisp, Port = port, Ctx = ctx, Gpu = gpu, Model = stt };
        }
#else
        if (stt.IsCohere)
        {
            // Cohere Transcribe 2 handles up to 35 s per pass, so there is no audio context to size.
            RaiseLog(string.Format(Strings.LogSttStartCrisp, stt.File, (gpu ? "GPU Vulkan" : "CPU")));
            var crisp = StartProcess(gpu ? LocalEngineCatalog.CrispAsrVulkanExe : LocalEngineCatalog.CrispAsrExe,
                $"--server --backend cohere_v2 -m \"{model}\" -t {threads} --host 127.0.0.1 --port {port}",
                gpu ? "crispasr-vulkan" : "crispasr");
            return new WhisperProc { Process = crisp, Port = port, Ctx = int.MaxValue, Gpu = gpu, Model = stt };
        }
#endif
        if (stt.IsLlama)
        {
            // Cohere Nano: llama-server's audio transcription endpoint, model + audio encoder (mmproj), CPU.
            RaiseLog(string.Format(Strings.LogSttStartLlama, stt.File));
            var llama = StartProcess(LocalEngineCatalog.LlamaServerExe,
                $"-m \"{model}\" --mmproj \"{LocalEngineCatalog.SttMmprojPath(stt.Id)}\" -t {threads} -ngl 0 --no-webui " +
                $"--host 127.0.0.1 --port {port}", "stt-llama");
            return new WhisperProc { Process = llama, Port = port, Ctx = int.MaxValue, Gpu = false, Model = stt };
        }
#if MACOS
        throw new NotSupportedException(stt.Engine);
#else
        RaiseLog(string.Format(Strings.LogSttStartWhisper, stt.File, ctx, (gpu ? "GPU Vulkan" : "CPU")));
        var proc = StartProcess(gpu ? LocalEngineCatalog.WhisperVulkanExe : LocalEngineCatalog.WhisperServerExe,
            $"-m \"{model}\" -t {threads} -ac {ctx} -nt -bo 1 -bs 1 -nf " +
            $"--host 127.0.0.1 --port {port}", gpu ? "whisper-vulkan" : "whisper");
        return new WhisperProc { Process = proc, Port = port, Ctx = ctx, Gpu = gpu, Model = stt };
#endif
    }

    /// <summary>False for models that ignore an initial prompt (Cohere): no point sending the Korean hint.</summary>
    public bool AcceptsPrompt(string language) => LocalEngineCatalog.Stt(LocalEngineCatalog.Profile(Settings.SttModel).ModelFor(language)).AcceptsPrompt;

    /// <summary>True when the Korean model (Cohere / turbo) actually runs on the GPU.</summary>
    public bool SttOnGpu => _whispers.Values.Any(w => w.Gpu && !w.Process.HasExited);

    sealed class WhisperProc
    {
        public required Process Process;
        public required int Port, Ctx;
        public required SttModelInfo Model;
        public bool Gpu;
#if MACOS
        public string ReadyUrl => $"http://127.0.0.1:{Port}/health";
#else
        public string ReadyUrl => $"http://127.0.0.1:{Port}/" + (Model.Engine == "whisper" ? "" : "health");
#endif
        public string InferencePath => Model.IsLlama ? "v1/audio/transcriptions" : "inference";
        public readonly SemaphoreSlim Lock = new(1, 1); // one request at a time; FIFO across sessions
    }
    string? _signature;
    SupertonicTts? _tts;

    public LocalEngineSettings Settings { get; set; } = new();
    public event Action<string>? Log;
    public bool IsRunning => _tts != null && _whispers.Count > 0 && _whispers.Values.All(w => !w.Process.HasExited) && _llama is { HasExited: false };
    public string Description
    {
        get
        {
            var p = LocalEngineCatalog.Profile(Settings.SttModel);
            // Device per model as actually running (after a GPU→CPU fallback it says so).
            string Dev(string model)
            {
                bool wantsGpu = LocalEngineCatalog.WantsGpu(LocalEngineCatalog.Stt(model), Settings);
                if (_whispers.TryGetValue(model, out var w) && !w.Process.HasExited) return w.Gpu ? "GPU" : _vulkanFailed && wantsGpu ? Strings.DeviceCpuGpuFailed : "CPU";
                return wantsGpu ? "GPU" : "CPU";
            }
            string Name(string model) => model switch { "cohere-2b" => "Cohere 2B", "cohere-nano" => "Cohere Nano", _ => model };
            string stt = p.KoModel == p.EnModel
                ? string.Format(Strings.SttBothLanguages, Name(p.KoModel), Dev(p.KoModel))
                : string.Format(Strings.SttPerLanguage, Name(p.KoModel), Dev(p.KoModel), Name(p.EnModel), Dev(p.EnModel));
            int threads = Settings.Threads;
            var label = string.Format(Strings.EngineDescription, stt, threads, LocalEngineCatalog.Tts(Settings.TtsModel).Id);
#if MACOS
            if (_mtMetal) return Regex.Replace(label, @"Hy-MT3 1\.8B \([^)]+\)", "Hy-MT3 1.8B (Metal)");
#endif
            return label;
        }
    }

    /// <summary>Start (or restart after a settings change / crash) all engines. Safe to call often.</summary>
    /// <param name="maxChunkMs">Longest chunk the caller will send; sizes whisper's audio context.</param>
    public async Task EnsureStartedAsync(int maxChunkMs, CancellationToken ct = default)
    {
        var s = Settings.Clone();
        var profile = LocalEngineCatalog.Profile(s.SttModel);
        await _startLock.WaitAsync(ct);
        try
        {
            if (!LocalEngineCatalog.IsInstalled(s))
                throw new InvalidOperationException(Strings.LocalEngineNotInstalled);

            bool restartAll = _signature != s.Signature;
            var wanted = profile.Models.ToHashSet();
            foreach (var id in _whispers.Keys.ToList())
                if (restartAll || !wanted.Contains(id)) KillWhisper(id);
            foreach (var id in wanted)
            {
                var stt = LocalEngineCatalog.Stt(id);
                // Encoder context: 50 frames/s of audio + margin; never below the model's anti-hallucination minimum.
                int ctx = Math.Clamp(Math.Max(stt.MinAudioCtx, maxChunkMs / 20 + 64), 1, 1500);
                if (_whispers.TryGetValue(id, out var cur) && !cur.Process.HasExited && cur.Ctx >= ctx) continue;
                KillWhisper(id);
                // small / Nano stay on the CPU: they gain nothing from this iGPU, and it keeps the GPU free for the Korean model.
                bool gpu = LocalEngineCatalog.WantsGpu(stt, s) && !_vulkanFailed;
                _whispers[id] = StartWhisper(stt, ctx, s.Threads, gpu);
            }
            if (restartAll || _llama is not { HasExited: false })
            {
#if MACOS
                StartMacTranslator(s);
#else
                Kill(ref _llama);
                _llamaPort = FreePort();
                RaiseLog(Strings.LogMtStart);
                // 2 slots: both directions can translate at once.
                _llama = StartProcess(LocalEngineCatalog.LlamaServerExe,
                    $"-m \"{LocalEngineCatalog.MtModelPath}\" -t {s.Threads} -c 4096 -np 2 -ngl 0 --jinja --no-webui " +
                    $"--host 127.0.0.1 --port {_llamaPort}", "llama");
#endif
            }
            if (restartAll || _tts == null)
            {
                _tts?.Dispose();
                RaiseLog(string.Format(Strings.LogTtsLoad, s.TtsModel));
                _tts = await Task.Run(() => new SupertonicTts(LocalEngineCatalog.TtsModelDir(s.TtsModel), Math.Max(2, s.Threads - 2)), ct);
            }
            _signature = s.Signature;

            foreach (var (id, w) in _whispers.ToList())
            {
                try { await WaitReadyAsync(w.ReadyUrl, w.Process, "STT", ct); }
                catch (Exception ex) when (w.Gpu && ex is not OperationCanceledException)
                {
                    // Driver / Vulkan trouble: fall back to the CPU build for the rest of this run.
                    _vulkanFailed = true;
                    RaiseLog(Strings.LogGpuSttFallback + ex.Message);
                    KillWhisper(id);
                    var cpu = StartWhisper(LocalEngineCatalog.Stt(id), w.Ctx, s.Threads, gpu: false);
                    _whispers[id] = cpu;
                    await WaitReadyAsync(cpu.ReadyUrl, cpu.Process, "STT", ct);
                }
            }
#if MACOS
            try { await WaitReadyAsync($"http://127.0.0.1:{_llamaPort}/health", _llama!, Strings.EngineNameMt, ct); }
            catch (Exception ex) when (_mtMetal && !ct.IsCancellationRequested && ex is InvalidOperationException or TimeoutException)
            {
                _mtMetalFailed = true;
                StartMacTranslator(s);
                await WaitReadyAsync($"http://127.0.0.1:{_llamaPort}/health", _llama!, Strings.EngineNameMt, ct);
            }
#else
            await WaitReadyAsync($"http://127.0.0.1:{_llamaPort}/health", _llama!, Strings.EngineNameMt, ct);
#endif
        }
        finally { _startLock.Release(); }
    }

    async Task WaitReadyAsync(string url, Process p, string name, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(120))
        {
            if (p.HasExited) throw new InvalidOperationException(string.Format(Strings.EngineExited, name, p.ExitCode, Tail(p)));
            try
            {
                using var r = await Http.GetAsync(url, ct);
                if (r.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { }
            await Task.Delay(200, ct);
        }
        throw new TimeoutException(string.Format(Strings.EngineNotReady, name));
    }

    /// <summary>Transcribe 16 kHz mono PCM16. language: "ko" | "en" | "auto".</summary>
    public async Task<SttResult> TranscribeAsync(short[] samples, string language, CancellationToken ct, string? prompt = null)
    {
        var wav = PcmToWav(samples);
        var modelId = LocalEngineCatalog.Profile(Settings.SttModel).ModelFor(language);
        if (!_whispers.TryGetValue(modelId, out var w)) w = _whispers.Values.FirstOrDefault()
            ?? throw new InvalidOperationException(Strings.SttNotStarted);
        await w.Lock.WaitAsync(ct);
        try
        {
            var sw = Stopwatch.StartNew();
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(wav);
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(file, "file", "chunk.wav");
            form.Add(new StringContent(language), "language");
            // Plain json: verbose_json computes token timestamps and costs ~0.4 s per chunk on this class of CPU.
            form.Add(new StringContent("json"), "response_format");
            form.Add(new StringContent("0"), "temperature");
            if (!string.IsNullOrWhiteSpace(prompt) && w.Model.AcceptsPrompt) form.Add(new StringContent(prompt), "prompt");
            if (w.Model.IsLlama) form.Add(new StringContent(w.Model.Id), "model");
            HttpResponseMessage res;
            try { res = await Http.PostAsync($"http://127.0.0.1:{w.Port}/{w.InferencePath}", form, ct); }
            catch (HttpRequestException) when (w.Gpu && w.Process.HasExited)
            {
                // The GPU engine died mid-run (driver reset, out of video memory): restart on the CPU next time.
                _vulkanFailed = true;
                RaiseLog(Strings.LogGpuSttStopped);
                throw;
            }
            using var _ = res;
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException(string.Format(Strings.SttFailedHttp, (int)res.StatusCode, body));
            var o = JsonNode.Parse(body) as JsonObject ?? throw new InvalidDataException(Strings.SttBadResponse);
            var raw = (o.Str("text") ?? "").Trim();
            var text = CollapseRepeats(raw);
            // EN↔KO only: in auto mode the script tells us the language (Hangul → ko, anything else → en).
            // Cohere models write Korean speech in Hangul even when asked for English: then it is Korean.
            var code = TranscriptLanguage(text, language);
            return new SttResult(text, code, (int)sw.ElapsedMilliseconds, 0, modelId, w.Gpu ? "gpu" : "cpu", raw);
        }
        finally { w.Lock.Release(); }
    }

#if MACOS
    // Reuse nearby bilingual examples only when a content word occurs again.
    readonly Queue<(string English, string Korean)> _examples = new();
    public void BeginConversation() { lock (_examples) _examples.Clear(); }

    // A longer example can make the translator complete a fragment with a previous
    // sentence or value. Keep multi-sentence and numeric examples out of the prompt.
    internal static bool IsReferenceText(string text) =>
        text.Length is > 0 and <= 180 && !text.Any(char.IsDigit) &&
        !Regex.IsMatch(text, @"[\r\n]|[.!?。？！]\s*\p{L}");

    string References(string text, bool toKorean)
    {
        if (!toKorean || Regex.Count(text, @"\b[a-zA-Z]+(?:['’][a-zA-Z]+)?\b") < 3) return "";
        var words = Regex.Matches(text.ToLowerInvariant(), @"\b[a-z]{4,}\b")
            .Select(m => m.Value).Except(["this", "that", "what", "have", "will", "from", "with", "your",
                "they", "then", "about", "when", "would", "there", "their", "should", "could", "were", "need"]).ToArray();
        if (words.Length == 0) return "";
        lock (_examples)
        {
            var hints = _examples.Reverse().Where(pair => words.Any(word =>
                Regex.IsMatch(pair.English, @"\b" + word + @"\b", RegexOptions.IgnoreCase)))
                .Take(2).Select(pair => $"{pair.English} translates to {pair.Korean}").ToArray();
            return hints.Length == 0 ? "" : "Reference the following translations:\n" + string.Join("\n", hints) + "\n\n";
        }
    }
#endif

    /// <summary>Stream a translation; onDelta receives text pieces as they are generated.</summary>
    public Task<string> TranslateAsync(string text, string targetLang, Action<string> onDelta, CancellationToken ct) =>
        TranslateTextAsync(text, targetLang == "ko" ? "Korean" : "English", targetLang == "ko" ? 0 : 1, onDelta, ct);

#if MACOS
    internal Task<string> TranslateCaptionAsync(string text, CaptionLanguage language, int lane, CancellationToken ct)
    {
        if (lane is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(lane));
        return TranslateTextAsync(text, language.Name, 2 + lane, _ => { }, ct);
    }
#endif

    async Task<string> TranslateTextAsync(string text, string target, int slot, Action<string> onDelta, CancellationToken ct)
    {
        // Official Hy-MT3 default-translation prompt (no system prompt).
        var prompt = $"Translate the following text into {target}. Note that you should only output the translated result without any additional explanation:\n\n{text}";
#if MACOS
        if (slot < 2) prompt = References(text, slot == 0) + prompt;
#endif
        var req = new JsonObject
        {
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = prompt }),
            ["stream"] = true,
            ["temperature"] = 0.0,
            ["top_k"] = 20,
            ["repeat_penalty"] = 1.05,
            ["max_tokens"] = Math.Clamp(text.Length * 4, 64, 400),
            ["cache_prompt"] = true,
            // One slot per direction: the fixed instruction prefix stays in that slot's KV cache.
            ["id_slot"] = slot,
        };
        using var msg = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_llamaPort}/v1/chat/completions")
        {
            Content = new StringContent(req.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var res = await Http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(string.Format(Strings.MtFailedHttp, (int)res.StatusCode, await res.Content.ReadAsStringAsync(ct)));
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
        var sb = new StringBuilder();
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) != null)
        {
            if (!line.StartsWith("data: ") || line == "data: [DONE]") continue;
            var delta = JsonNode.Parse(line.AsSpan(6).ToString())?["choices"]?[0]?["delta"]?["content"]?.ToString();
            if (string.IsNullOrEmpty(delta)) continue;
            sb.Append(delta);
            onDelta(delta);
        }
        var result = sb.ToString().Trim();
#if MACOS
        if (slot < 2 && IsReferenceText(text) && IsReferenceText(result))
        {
            lock (_examples)
            {
                _examples.Enqueue(slot == 0 ? (text, result) : (result, text));
                if (_examples.Count > 8) _examples.Dequeue();
            }
        }
#endif
        return result;
    }

    /// <param name="speed">Total speaking rate; the part above <see cref="LocalEngineSettings.ModelSpeedLimit"/> is done by time-stretch.</param>
    public (byte[] Wav, int DurationMs) Synthesize(string text, string lang, string voice, float? speed = null)
    {
        var tts = _tts ?? throw new InvalidOperationException(Strings.TtsNotLoaded);
        float total = speed ?? Settings.BaseSpeed(lang);
        float model = Math.Min(total, LocalEngineSettings.ModelSpeedLimit);
        var samples = tts.Synthesize(text, lang, voice, Settings.TtsSteps, model);
        if (total > model + 0.01f) samples = TimeStretch.Speedup(samples, tts.SampleRate, total / model);
        return (SupertonicTts.ToWav(samples, tts.SampleRate), samples.Length * 1000 / tts.SampleRate);
    }

    /// <summary>
    /// Whisper's decoding loop failure: the same sentence repeated ("…합니다. …합니다. …합니다.").
    /// Keep the first occurrence and drop the repeats (and anything after a run of 3+).
    /// </summary>
    internal static string CollapseRepeats(string text) => CollapseWordRepeats(CollapseSentenceRepeats(text));

    /// <summary>"좋아요 좋아요", "네 네 네", "thank you thank you": the same word group back to back (short chunks).</summary>
    static string CollapseWordRepeats(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return text;
        static string Norm(string x) => new string(x.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var norm = words.Select(Norm).ToArray();
        for (int period = 1; period <= words.Length / 2; period++)
        {
            bool repeats = true;
            for (int i = period; i < words.Length && repeats; i++) repeats = norm[i] == norm[i % period];
            if (repeats && norm.Take(period).Any(w => w.Length > 0)) return string.Join(" ", words.Take(period));
        }
        return text;
    }

    static string CollapseSentenceRepeats(string text)
    {
        var parts = System.Text.RegularExpressions.Regex.Split(text, @"(?<=[.!?。？！])\s+");
        if (parts.Length < 2) return text;
        static string Norm(string x) => new string(x.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var kept = new List<string>();
        int run = 0;
        foreach (var p in parts)
        {
            if (kept.Count > 0 && Norm(p) == Norm(kept[^1])) { if (++run >= 2) break; continue; }
            if (run >= 2) break;
            run = 0;
            kept.Add(p);
        }
        return string.Join(" ", kept).Trim();
    }

    internal static string TranscriptLanguage(string text, string requested)
    {
        if (requested != "ko") return IsMostlyHangul(text) ? "ko" : "en";
        // Cohere can return English even with a Korean hint. Keep mixed Korean / English terms.
        if (text.Any(c => c is >= '\uAC00' and <= '\uD7A3' or >= '\u1100' and <= '\u11FF' or >= '\u3130' and <= '\u318F')) return "ko";
        return text.Any(char.IsAsciiLetter) ? "en" : "ko";
    }

    static bool IsMostlyHangul(string text)
    {
        int hangul = 0, latin = 0;
        foreach (var ch in text)
        {
            if (ch is >= '\uAC00' and <= '\uD7A3' or >= '\u1100' and <= '\u11FF' or >= '\u3130' and <= '\u318F') hangul++;
            else if (char.IsAsciiLetter(ch)) latin++;
        }
        return hangul > 0 && hangul * 2 >= latin;
    }

    static byte[] PcmToWav(short[] samples)
    {
        var floats = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++) floats[i] = samples[i] / 32768f;
        return SupertonicTts.ToWav(floats, VadSegmenter.SampleRate);
    }

    readonly Dictionary<int, Queue<string>> _logs = new();

    Process StartProcess(string exe, string args, string tag)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
#if MACOS
        MacEngines.Supervise(psi);
#endif
        var p = Process.Start(psi) ?? throw new InvalidOperationException(string.Format(Strings.ProcessStartFailed, exe));
#if !MACOS
        _job.Add(p);
#endif
        var q = new Queue<string>();
        lock (_logs) _logs[p.Id] = q;
        void OnLine(object? _, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            lock (q) { q.Enqueue(e.Data); while (q.Count > 30) q.Dequeue(); }
        }
        p.OutputDataReceived += OnLine;
        p.ErrorDataReceived += OnLine;
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => RaiseLog(string.Format(Strings.LogEngineProcessExited, tag, SafeExitCode(p)));
        return p;
    }

    string Tail(Process p)
    {
        lock (_logs)
            if (_logs.TryGetValue(p.Id, out var q))
                lock (q) return string.Join(" | ", q.TakeLast(5));
        return "";
    }

    static int SafeExitCode(Process p) { try { return p.ExitCode; } catch { return -1; } }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    void KillWhisper(string id)
    {
        if (!_whispers.Remove(id, out var w)) return;
        var p = (Process?)w.Process;
        Kill(ref p);
    }

    static void Kill(ref Process? p)
    {
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(true); } catch { }
        p.Dispose();
        p = null;
    }

    void RaiseLog(string text) => Log?.Invoke(text);

    public ValueTask DisposeAsync()
    {
        foreach (var id in _whispers.Keys.ToList()) KillWhisper(id);
        Kill(ref _llama);
        _tts?.Dispose();
        _tts = null;
#if !MACOS
        _job.Dispose();
#endif
        return ValueTask.CompletedTask;
    }

#if !MACOS
    /// <summary>Kill-on-close job: if this app crashes, Windows terminates the engine processes too.</summary>
    sealed class JobObject : IDisposable
    {
        readonly IntPtr _handle = CreateJobObject(IntPtr.Zero, null);

        public JobObject()
        {
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION { BasicLimitInformation = { LimitFlags = 0x2000 /* KILL_ON_JOB_CLOSE */ } };
            int len = Marshal.SizeOf(info);
            var ptr = Marshal.AllocHGlobal(len);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                SetInformationJobObject(_handle, 9 /* ExtendedLimitInformation */, ptr, (uint)len);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }

        public void Add(Process p) { try { AssignProcessToJobObject(_handle, p.Handle); } catch { } }
        public void Dispose() => CloseHandle(_handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string? name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint len);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS { public ulong a, b, c, d, e, f; }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
    }
#endif
}
