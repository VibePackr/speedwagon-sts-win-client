using SpeedwagonSts.Client.Resources;
using System.IO.Compression;

namespace SpeedwagonSts.Client.Core.Local;

/// <summary>
/// A speech recognition model. Engine "whisper" runs in whisper-server, "cohere" in crispasr --server,
/// "llama" in llama-server (an encoder-decoder audio model: <see cref="Mmproj"/> is its audio encoder file).
/// </summary>
public sealed record SttModelInfo(string Id, string File, int MinAudioCtx, long ApproxBytes, string Engine = "whisper", string? Url = null,
    string? Mmproj = null, string? MmprojUrl = null, long MmprojBytes = 0)
{
    public bool IsCohere => Engine == "cohere";
    public bool IsLlama => Engine == "llama";
    /// <summary>Whisper takes an initial prompt (the term hint); Cohere models ignore one.</summary>
    public bool AcceptsPrompt => Engine == "whisper";
    public string Folder => Engine switch { "cohere" => "cohere", "llama" => Id, _ => "whisper" };
}

/// <summary>Which STT model handles each spoken language (auto = language not fixed for the direction).</summary>
public sealed record SttProfile(string Id, string Label, string KoModel, string EnModel, string AutoModel)
{
    public string ModelFor(string language) => language switch { "ko" => KoModel, "en" => EnModel, _ => AutoModel };
    public IEnumerable<string> Models => new[] { KoModel, EnModel, AutoModel }.Distinct();
}
public sealed record TtsModelInfo(string Id, string Label, string Repo, string Revision, long ApproxBytes);

/// <summary>A file or archive the local engine needs, with where it comes from.</summary>
public sealed record EngineComponent(string Name, string Url, string TargetPath, long ApproxBytes, bool IsZip = false, string? ZipMarker = null)
{
    public string? Sha256 { get; init; }
    public bool Installed => IsZip ? File.Exists(Path.Combine(TargetPath, ZipMarker!)) : File.Exists(TargetPath);
}

/// <summary>
/// Pinned engine binaries and models. Everything lives under %LOCALAPPDATA%\SpeedwagonSts.
/// Speed measured on a Ryzen 5 7430U (6 cores, no discrete GPU) for a ~4 s utterance:
/// whisper small 0.46 s, large-v3-turbo q8_0 3.4 s (audio_ctx 448); Hy-MT3 1.8B Q4_K_M ~1 s per sentence;
/// Supertonic 2 0.3 s, 3 ~1 s. Korean test set: small 4/6 sentences right ("기탑의 플리 퀘스트",
/// "9번의 Disk Cluster"), turbo q8_0 6/6 (GitHub, Kubernetes, 풀 리퀘스트). English: both ~equal.
/// turbo below audio_ctx 448 loops ("…합니다. …합니다. …"), q5_0 loops even at 448 — so q8_0 / 448.
/// </summary>
public static class LocalEngineCatalog
{
    public const string WhisperBuild = "b5907";
    public const string LlamaBuild = "b13589";
    /// <summary>CrispASR: ggml runtime for Cohere Transcribe 2 (Apache-2.0 model, MIT runtime).</summary>
    public const string CrispAsrBuild = "v0.8.61";
    const string CohereRevision = "22225efed010d41d55c7b6e188111088fab07be4";
    const string CohereNanoRevision = "b136349f147af4160b079e667e00601eda37a4a8";

    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpeedwagonSts");
    public static string EnginesDir => Path.Combine(Root, "engines");
    public static string ModelsDir => Path.Combine(Root, "models");
#if MACOS
    public static string CrispAsrExe => Path.Combine(EnginesDir, $"crispasr-{CrispAsrBuild}", "crispasr");
    public static string LlamaServerExe => Path.Combine(EnginesDir, $"llama-{LlamaBuild}", "llama-server");
    public static bool VulkanSttAvailable => false;
    public static bool VulkanDriverAvailable => false;
    public static bool GpuAvailableFor(SttModelInfo stt) => !stt.IsLlama;
#else
    public static string WhisperServerExe => Path.Combine(EnginesDir, "whisper", "whisper-server.exe");
    /// <summary>
    /// whisper.cpp built locally with GGML_VULKAN (no official Windows Vulkan release exists).
    /// Needs only the GPU driver's vulkan-1.dll at run time; the Vulkan SDK is a build-time dependency.
    /// </summary>
    public static string WhisperVulkanExe => Path.Combine(EnginesDir, "whisper-vulkan", "whisper-server.exe");
    public static bool VulkanSttAvailable => File.Exists(WhisperVulkanExe) &&
        File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll"));
    public static string CrispAsrExe => Path.Combine(EnginesDir, "crispasr", "crispasr.exe");
    public static string CrispAsrVulkanExe => Path.Combine(EnginesDir, "crispasr-vulkan", "crispasr.exe");
    /// <summary>The GPU driver's Vulkan loader: all the official CrispASR Vulkan build needs.</summary>
    public static bool VulkanDriverAvailable => File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll"));
    /// <summary>Whether this model can run on the GPU here (whisper needs the locally built Vulkan whisper-server).</summary>
    public static bool GpuAvailableFor(SttModelInfo stt) => stt.IsCohere ? VulkanDriverAvailable : VulkanSttAvailable;
    public static string LlamaServerExe => Path.Combine(EnginesDir, "llama", "llama-server.exe");
#endif
    public static string MtModelPath => Path.Combine(ModelsDir, "mt", "Hy-MT3-1.8B-Q4_K_M.gguf");

    public static readonly SttModelInfo[] SttModels =
    {
        new("small", "ggml-small-q5_1.bin", 256, 190_000_000),
        new("turbo-q8_0", "ggml-large-v3-turbo-q8_0.bin", 448, 874_000_000),
        // Cohere Transcribe 2 (2.15B) Q5_K. Measured here on Korean: recorded meeting chunks clearly better than turbo
        // ("자논 본역기" → "자동 번역기", "페일을 위해서는" → "회의를 위해서는"); news-sentence CER 3.41% vs turbo 4.76%;
        // 0.52 s per chunk on the iGPU (Vulkan), 0.78 s on the CPU, turbo 1.55 s on the iGPU. Ignores prompts.
        new("cohere-2b", "cohere-transcribe-2-q5_k.gguf", 0, 1_517_371_360, "cohere",
            $"https://huggingface.co/cstr/cohere-transcribe-2.0-GGUF/resolve/{CohereRevision}/cohere-transcribe-2-q5_k.gguf"),
        // Cohere Transcribe 2 Nano (450M) Q8_0 on llama-server (the MT engine's binary), CPU. On 571 English chunks of a recorded
        // meeting, against Cohere 2B: WER 15.0% vs Whisper small 33.7%; 230 ms per chunk (p50) vs 439 ms, worst 0.5 s vs 6.3 s
        // (small loops). The iGPU was slower (285 ms) and is busy with the Korean model. Writes Korean speech in Hangul
        // (small said "(speaking in foreign language)" or made up English) and fillers ("uh") verbatim.
        new("cohere-nano", "cohere-transcribe-2.0-nano-Q8_0.gguf", 0, 89_564_544, "llama",
            $"https://huggingface.co/ggml-org/cohere-transcribe-2.0-nano-GGUF/resolve/{CohereNanoRevision}/cohere-transcribe-2.0-nano-Q8_0.gguf",
            "mmproj-cohere-transcribe-2.0-nano-Q8_0.gguf",
            $"https://huggingface.co/ggml-org/cohere-transcribe-2.0-nano-GGUF/resolve/{CohereNanoRevision}/mmproj-cohere-transcribe-2.0-nano-Q8_0.gguf",
            383_457_888),
    };

    public static readonly SttProfile[] SttProfiles =
    {
        new("ko-cohere", Strings.ProfileKoCohere, "cohere-2b", "cohere-nano", "cohere-2b"),
        new("ko-turbo", Strings.ProfileKoTurbo, "turbo-q8_0", "small", "turbo-q8_0"),
        new("turbo", Strings.ProfileTurbo, "turbo-q8_0", "turbo-q8_0", "turbo-q8_0"),
        new("small", Strings.ProfileSmall, "small", "small", "small"),
    };

    public static SttProfile Profile(string id) => SttProfiles.FirstOrDefault(p => p.Id == id) ?? SttProfiles[0];

    public static readonly TtsModelInfo[] TtsModels =
    {
        new("supertonic-2", Strings.TtsSupertonic2, "Supertone/supertonic-2", "75e6727618a02f323c720cba9478152d4bc16ca4", 255_000_000),
        new("supertonic-3", Strings.TtsSupertonic3, "supertone-oss-archive/supertonic-3", "aafc6e32416a594460b32413efc49d7fe4ce6d46", 380_000_000),
    };

    public static SttModelInfo Stt(string id) => SttModels.FirstOrDefault(m => m.Id == id) ?? SttModels[0];
    public static TtsModelInfo Tts(string id) => TtsModels.FirstOrDefault(m => m.Id == id) ?? TtsModels[0];
    public static string SttModelPath(string id) => Path.Combine(ModelsDir, Stt(id).Folder, Stt(id).File);
    public static string? SttMmprojPath(string id) => Stt(id).Mmproj is { } f ? Path.Combine(ModelsDir, Stt(id).Folder, f) : null;
    /// <summary>Whether this model runs on the GPU with these settings (small and Nano stay on the CPU: no gain on this class of GPU).</summary>
    public static bool WantsGpu(SttModelInfo stt, LocalEngineSettings s) => s.SttGpu && stt.Id != "small" && !stt.IsLlama && GpuAvailableFor(stt);
    public static string TtsModelDir(string id) => Path.Combine(ModelsDir, Tts(id).Id);

    static readonly string[] TtsFiles =
        new[] { "onnx/duration_predictor.onnx", "onnx/text_encoder.onnx", "onnx/vector_estimator.onnx", "onnx/vocoder.onnx", "onnx/tts.json", "onnx/unicode_indexer.json", "LICENSE" }
        .Concat(SupertonicTts.VoiceStyles.Select(v => $"voice_styles/{v}.json")).ToArray();

    public static List<EngineComponent> Components(LocalEngineSettings s)
    {
        var tts = Tts(s.TtsModel);
        var list = new List<EngineComponent>
        {
#if MACOS
            new($"CrispASR {CrispAsrBuild} (arm64)",
                $"https://github.com/CrispStrobe/CrispASR/releases/download/{CrispAsrBuild}/crispasr-macos-arm64.tar.gz",
                CrispAsrExe, 20_000_000)
                { Sha256 = "d01952d298a0e9f865b0bb73fb83996acc9e54119445e6582405fdc6068f3e5e" },
            new($"llama.cpp {LlamaBuild} (arm64)",
                $"https://github.com/ggml-org/llama.cpp/releases/download/{LlamaBuild}/llama-{LlamaBuild}-bin-macos-arm64.tar.gz",
                LlamaServerExe, 18_000_000)
                { Sha256 = "333f031154906af5e36eaab3474e3fdd9bf91a001b90e8a09075f2bf037f94b3" },
#else
            new($"whisper.cpp {WhisperBuild} (BLAS)",
                $"https://github.com/ggml-org/whisper.cpp/releases/download/{WhisperBuild}/whisper-blas-bin-x64.zip",
                Path.Combine(EnginesDir, "whisper"), 22_000_000, true, "whisper-server.exe"),
            new($"llama.cpp {LlamaBuild} (CPU)",
                $"https://github.com/ggml-org/llama.cpp/releases/download/{LlamaBuild}/llama-{LlamaBuild}-bin-win-cpu-x64.zip",
                Path.Combine(EnginesDir, "llama"), 40_000_000, true, "llama-server.exe"),
#endif
            new(Strings.ComponentMtModel,
                "https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/resolve/main/Hy-MT3-1.8B-Q4_K_M.gguf",
                MtModelPath, 1_350_000_000),
        };
        var models = Profile(s.SttModel).Models.Select(Stt).ToList();
        foreach (var stt in models)
            list.Insert(2, new(string.Format(Strings.ComponentSttModel, stt.File),
                stt.Url ?? $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{stt.File}",
                SttModelPath(stt.Id), stt.ApproxBytes));
        foreach (var stt in models.Where(m => m.Mmproj != null))
            list.Insert(2, new(string.Format(Strings.ComponentSttModel, stt.Mmproj), stt.MmprojUrl!, SttMmprojPath(stt.Id)!, stt.MmprojBytes));
#if !MACOS
        if (models.Any(m => m.IsCohere))
        {
            // The CPU build is always installed: it is the fallback when the GPU cannot run the model.
            list.Insert(1, new($"CrispASR {CrispAsrBuild} (CPU)",
                $"https://github.com/CrispStrobe/CrispASR/releases/download/{CrispAsrBuild}/crispasr-windows-x86_64-cpu.zip",
                Path.Combine(EnginesDir, "crispasr"), 10_057_571, true, "crispasr.exe"));
            if (s.SttGpu && VulkanDriverAvailable)
                list.Insert(2, new($"CrispASR {CrispAsrBuild} (GPU Vulkan)",
                    $"https://github.com/CrispStrobe/CrispASR/releases/download/{CrispAsrBuild}/crispasr-windows-x86_64-vulkan.zip",
                    Path.Combine(EnginesDir, "crispasr-vulkan"), 38_348_609, true, "crispasr.exe"));
        }
#endif
        foreach (var f in TtsFiles)
            list.Add(new(string.Format(Strings.ComponentTtsModel, tts.Id, f),
                $"https://huggingface.co/{tts.Repo}/resolve/{tts.Revision}/{f}",
                Path.Combine(TtsModelDir(tts.Id), f.Replace('/', Path.DirectorySeparatorChar)),
                f.EndsWith(".onnx") ? tts.ApproxBytes / 4 : 300_000));
        return list;
    }

    public static bool IsInstalled(LocalEngineSettings s) => Components(s).All(c => c.Installed);
}

public sealed class LocalEngineSettings
{
    /// <summary>An <see cref="SttProfile"/> id (kept under the old name for settings compatibility).</summary>
    public string SttModel { get; set; } = "ko-cohere";
    public string TtsModel { get; set; } = "supertonic-2";
    /// <summary>Flow-matching steps for Supertonic (quality vs speed); 5 is near-default quality.</summary>
    public int TtsSteps { get; set; } = 5;
    /// <summary>Normal (unhurried) speaking rate of Korean speech.</summary>
    public float TtsSpeed { get; set; } = 1.05f;
    /// <summary>
    /// Normal speaking rate of English speech. Supertonic English runs ~154 wpm at 1.05×, brisk for
    /// listeners following an interpretation; 0.9× ≈ 132 wpm.
    /// </summary>
    public float TtsSpeedEn { get; set; } = 0.9f;
    /// <summary>
    /// Names and terms that come up in Korean speech (comma-separated) so they are spelled consistently
    /// ("캐츠워즈리서치" instead of 개초어즈 / 캐처즈): whisper gets them as a prompt; for every model, near-miss
    /// spellings of the Hangul terms are corrected in the transcript (<see cref="KoreanTermFixer"/>). Empty = none.
    /// </summary>
    public string SttHintKo { get; set; } = "";

    public float BaseSpeed(string lang) => Math.Clamp(lang == "en" ? TtsSpeedEn : TtsSpeed, 0.7f, 1.3f);
    /// <summary>Fastest speaking rate allowed when playback falls behind (1.0–2.0).</summary>
    public float TtsMaxSpeed { get; set; } = 2.0f;
    /// <summary>
    /// Above this the Supertonic model itself starts dropping words (re-recognition CER: 1.05× 2.3%, 1.5× 12.7%,
    /// 2.0× 54.8%), so faster rates are reached by pitch-preserving time-stretch of 1.3× speech (2.0× total: 2.3%).
    /// </summary>
    public const float ModelSpeedLimit = 1.3f;
    public int Threads { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
#if MACOS
    public bool SttGpu { get; set; } = true;
#else
    /// <summary>Run the Korean STT model (Cohere / turbo) on the GPU through Vulkan to leave the CPU to MT / TTS.</summary>
    public bool SttGpu { get; set; } = VulkanDriverAvailableSafe();

    static bool VulkanDriverAvailableSafe() { try { return LocalEngineCatalog.VulkanDriverAvailable; } catch { return false; } }
#endif

    public LocalEngineSettings Clone() => (LocalEngineSettings)MemberwiseClone();

    public string Signature => $"{SttModel}|{TtsModel}|{Threads}|{SttGpu}";
}

/// <summary>Downloads missing components with progress. Files are written to *.part and renamed when complete.</summary>
public static class LocalEngineInstaller
{
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public sealed record Progress(string Component, long Done, long Total, int Index, int Count);

    public static async Task InstallAsync(LocalEngineSettings settings, IProgress<Progress> progress, CancellationToken ct)
    {
        var missing = LocalEngineCatalog.Components(settings).Where(c => !c.Installed).ToList();
        for (int i = 0; i < missing.Count; i++)
        {
            var c = missing[i];
            var download = c.IsZip || c.Sha256 != null ? Path.Combine(LocalEngineCatalog.Root, "downloads", Path.GetFileName(new Uri(c.Url).LocalPath)) : c.TargetPath;
            progress.Report(new Progress(c.Name, 0, c.ApproxBytes, i + 1, missing.Count));
            await DownloadAsync(c, download, p => progress.Report(new Progress(c.Name, p.Done, p.Total, i + 1, missing.Count)), ct);
#if MACOS
            if (c.Sha256 != null)
            {
                try { MacEngines.Extract(download, c.TargetPath, c.Sha256); }
                finally { File.Delete(download); }
            }
#endif
            if (c.IsZip)
            {
                ExtractFlattened(download, c.TargetPath, c.ZipMarker!);
                File.Delete(download);
            }
        }
    }

    static async Task DownloadAsync(EngineComponent c, string path, Action<(long Done, long Total)> report, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        using var res = await Http.GetAsync(c.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        long total = res.Content.Headers.ContentLength ?? c.ApproxBytes;
        await using (var src = await res.Content.ReadAsStreamAsync(ct))
        await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
        {
            var buf = new byte[1 << 20];
            long done = 0, lastReport = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (done - lastReport > 2_000_000 || done == total) { report((done, total)); lastReport = done; }
            }
            if (res.Content.Headers.ContentLength is long expected && done != expected)
                throw new IOException(string.Format(Strings.DownloadInterrupted, c.Name, done, expected));
        }
        File.Move(part, path, overwrite: true);
    }

    /// <summary>Extract a release zip, copying the folder that contains <paramref name="marker"/> into <paramref name="target"/>.</summary>
    static void ExtractFlattened(string zip, string target, string marker)
    {
        var temp = Path.Combine(LocalEngineCatalog.Root, "downloads", "x-" + Guid.NewGuid().ToString("N")[..8]);
        ZipFile.ExtractToDirectory(zip, temp);
        try
        {
            var markerFile = Directory.EnumerateFiles(temp, marker, SearchOption.AllDirectories).FirstOrDefault()
                             ?? throw new FileNotFoundException($"{marker} not found in {Path.GetFileName(zip)}");
            var srcDir = Path.GetDirectoryName(markerFile)!;
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.CreateDirectory(target);
            foreach (var f in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(target, Path.GetRelativePath(srcDir, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Move(f, dest);
            }
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }
}
