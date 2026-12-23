using System.Text.RegularExpressions;
using SpeedwagonSts.Client.Resources;

namespace SpeedwagonSts.Client.Core.Local;

// Keep the Mac translation slots, Metal configuration and conversation
// context in the Mac target. The shared host owns the process and HTTP stream.
public sealed partial class LocalEngineHost
{
    bool _mtMetalFailed;
    bool _mtMetal;

    string MetalDescription(string stt)
    {
        var label = string.Format(Strings.EngineDescription, stt, Settings.Threads, LocalEngineCatalog.Tts(Settings.TtsModel).Id);
        return Regex.Replace(label, @"Hy-MT3 1\.8B \([^)]+\)", "Hy-MT3 1.8B (Metal)");
    }

    WhisperProc StartMacRecognizer(SttModelInfo stt, int ctx, int threads, bool gpu, int port, string model)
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

    async Task WaitForMacTranslatorAsync(LocalEngineSettings settings, CancellationToken ct)
    {
        try { await WaitReadyAsync($"http://127.0.0.1:{_llamaPort}/health", _llama!, Strings.EngineNameMt, ct); }
        catch (Exception ex) when (_mtMetal && !ct.IsCancellationRequested && ex is InvalidOperationException or TimeoutException)
        {
            _mtMetalFailed = true;
            StartMacTranslator(settings);
            await WaitReadyAsync($"http://127.0.0.1:{_llamaPort}/health", _llama!, Strings.EngineNameMt, ct);
        }
    }

    internal static string TranscriptLanguage(string text, string requested)
    {
        if (requested != "ko") return IsMostlyHangul(text) ? "ko" : "en";
        // Cohere can return English even with a Korean hint. Keep mixed Korean / English terms.
        if (text.Any(c => c is >= '\uAC00' and <= '\uD7A3' or >= '\u1100' and <= '\u11FF' or >= '\u3130' and <= '\u318F')) return "ko";
        return text.Any(char.IsAsciiLetter) ? "en" : "ko";
    }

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

    public Task<string> TranslateAsync(string text, string targetLang, Action<string> onDelta, CancellationToken ct) =>
        TranslateTextAsync(text, targetLang == "ko" ? "Korean" : "English", targetLang == "ko" ? 0 : 1, onDelta, ct);

    internal Task<string> TranslateCaptionAsync(string text, CaptionLanguage language, int lane, CancellationToken ct)
    {
        if (lane is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(lane));
        return TranslateTextAsync(text, language.Name, 2 + lane, _ => { }, ct);
    }

    void RememberTranslation(string text, int slot, string result)
    {
        if (slot < 2 && IsReferenceText(text) && IsReferenceText(result))
        {
            lock (_examples)
            {
                _examples.Enqueue(slot == 0 ? (text, result) : (result, text));
                if (_examples.Count > 8) _examples.Dequeue();
            }
        }
    }
}
