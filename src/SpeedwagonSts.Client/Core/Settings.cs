using SpeedwagonSts.Client.Resources;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SpeedwagonSts.Client.Core;

/// <summary>How interpreted speech is played for one direction.</summary>
public enum TtsPlayback
{
    /// <summary>Every clause is played, however far behind (required when the listener is the other party).</summary>
    Always,
    /// <summary>Old clauses are skipped once playback falls more than MaxPlaybackLagSec behind; subtitles stay complete.</summary>
    SkipWhenBehind,
    /// <summary>No speech at all: subtitles only (local engine skips synthesis entirely).</summary>
    Off,
}

public enum InputKind
{
    /// <summary>A recording device: a microphone, or "CABLE Output" of VB-Audio Virtual Cable.</summary>
    CaptureDevice,
    /// <summary>WASAPI loopback of a playback device (everything played on it).</summary>
    RenderLoopback,
    /// <summary>Process loopback: audio of one application (and its child processes).</summary>
    AppAudio,
    /// <summary>Process loopback: all system audio except this client's own TTS output.</summary>
    SystemExceptSelf,
}

public sealed class PipelineSettings
{
    public string Name { get; set; } = Strings.DefaultDirectionName;
    public InputKind InputKind { get; set; } = InputKind.CaptureDevice;
    /// <summary>MMDevice ID; null = system default.</summary>
    public string? InputDeviceId { get; set; }
    public string? ProcessName { get; set; }
    /// <summary>Playback device for the translated voice; "" = none, null = system default.</summary>
    public string? OutputDeviceId { get; set; }
    /// <summary>Optional second playback device (e.g. your headphones); null/"" = none.</summary>
    public string? MonitorDeviceId { get; set; }
    public int OutputVolume { get; set; } = 100;
    public int MonitorVolume { get; set; } = 100;

    public string SourceLang { get; set; } = "auto";
    public string EnVoice { get; set; } = "en-US-AvaNeural";
    public string KoVoice { get; set; } = "ko-KR-SunHiNeural";
    /// <summary>Supertonic voice style (F1–F5, M1–M5) used by the local engine.</summary>
    public string LocalEnVoice { get; set; } = "F1";
    public string LocalKoVoice { get; set; } = "F1";

    static readonly string[] MaleEdgeNames = { "InJoon", "Hyunsu", "Andrew", "Brian", "Guy", "Christopher", "Eric", "Roger", "Steffan", "Ryan" };

    /// <summary>Closest local voice for a server (edge-tts) voice: same gender.</summary>
    public static string LocalVoiceFor(string edgeVoice) =>
        MaleEdgeNames.Any(n => edgeVoice.Contains(n, StringComparison.OrdinalIgnoreCase)) ? "M1" : "F1";
    public double VadThreshold { get; set; } = 0.012;
#if MACOS
    // Leave room for short pauses within a sentence (dates and deadlines in particular).
    public int VadSilenceMs { get; set; } = 650;
    public int MaxChunkMs { get; set; } = 6000;
#else
    public int VadSilenceMs { get; set; } = 400;
    public int MaxChunkMs { get; set; } = 3800;
#endif
    /// <summary>Send silence while this pipeline is playing TTS (prevents feedback loops).</summary>
    public bool HalfDuplex { get; set; }
#if MACOS
    public bool PreventSpeakerEcho { get; set; } = true;
#endif
    /// <summary>Max seconds of interpreted speech allowed to wait for playback; older clauses are skipped beyond it (0 = off).</summary>
    public int MaxPlaybackLagSec { get; set; } = 8;
    /// <summary>Forced to Always by the pipeline when the output goes to the other party (virtual cable).</summary>
    public TtsPlayback TtsPlayback { get; set; } = TtsPlayback.SkipWhenBehind;
    /// <summary>Record chunk audio and events to %LOCALAPPDATA%\SpeedwagonSts\diagnostics (applies at the next start).</summary>
    public bool Diagnostics { get; set; }

    public JsonObject ToConfigMessage() => new()
    {
        ["type"] = "config",
        ["source_lang"] = SourceLang,
        ["format"] = "pcm16",
        ["sample_rate"] = Pcm16kFramer.TargetRate,
        ["en_voice"] = EnVoice,
        ["ko_voice"] = KoVoice,
        ["vad"] = true,
        ["vad_threshold"] = Math.Clamp(VadThreshold, 0.0, 1.0),
        ["vad_silence_ms"] = Math.Clamp(VadSilenceMs, 150, 3000),
        ["max_chunk_ms"] = Math.Clamp(MaxChunkMs, 1500, 15000),
        ["audio_encoding"] = "binary",
    };

    public PipelineSettings Clone() => (PipelineSettings)MemberwiseClone();
}

public sealed class AppSettings
{
    public const string DefaultServerUrl = "https://speedwagon-sts.catswords.net";

    const int CurrentVersion = 6;
    // Names of the two preset directions in settings written before v2 (Korean UI only), for Migrate.
    public const string MeToRemoteName = "나 → 상대방";
    public const string RemoteToMeName = "상대방 → 나";

    /// <summary>0 = files written before versioning (missing field).</summary>
    public int SettingsVersion { get; set; }
    public string ServerUrl { get; set; } = DefaultServerUrl;
    /// <summary>Display language: "" follows Windows, else "en" or "ko" (UI.UiCulture). Applies at the next start.</summary>
    public string UiLanguage { get; set; } = "";
    /// <summary>"local" = everything on this PC; "server" = speedwagon-sts server.</summary>
    public string EngineMode { get; set; } = "local";
    public Local.LocalEngineSettings Local { get; set; } = new();
    public List<PipelineSettings> Pipelines { get; set; } = new();

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpeedwagonSts", "settings.json");

    /// <summary>Only the display language, read before the UI culture is set (Load builds localized default names).</summary>
    public static string PeekUiLanguage()
    {
        try
        {
            if (!File.Exists(FilePath)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            foreach (var p in doc.RootElement.EnumerateObject())
                if (string.Equals(p.Name, nameof(UiLanguage), StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                    return p.Value.GetString() ?? "";
        }
        catch { /* defaults */ }
        return "";
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                if (s != null && s.Pipelines.Count > 0)
                {
                    if (s.Migrate()) { try { s.Save(); } catch { } }
                    return s;
                }
            }
        }
        catch { /* fall through to defaults */ }
        return CreateDefault();
    }

    /// <summary>
    /// v2 (server update 2026-12-22): explicit source_lang is ~0.4 s/chunk faster than "auto" with the
    /// large-v3-turbo STT model, so the two preset directions get their fixed language.
    /// </summary>
    bool Migrate()
    {
        if (SettingsVersion >= CurrentVersion) return false;
        if (SettingsVersion < 2)
            foreach (var p in Pipelines.Where(p => p.SourceLang == "auto"))
            {
                if (p.Name == MeToRemoteName) p.SourceLang = "ko";
                else if (p.Name == RemoteToMeName) p.SourceLang = "en";
            }
        if (SettingsVersion < 3)
        {
            // v3: on-device engine added and made the default; local voices follow the server voices' gender.
            EngineMode = "local";
            foreach (var p in Pipelines)
            {
                p.LocalEnVoice = PipelineSettings.LocalVoiceFor(p.EnVoice);
                p.LocalKoVoice = PipelineSettings.LocalVoiceFor(p.KoVoice);
            }
        }
        if (SettingsVersion < 4 && Local.SttModel is "small" or "turbo-q5_0")
            Local.SttModel = "ko-turbo"; // v4: Korean speech on large-v3-turbo q8_0 (server did the same upgrade)
        if (SettingsVersion < 5)
            Local.SttGpu = global::SpeedwagonSts.Client.Core.Local.LocalEngineCatalog.VulkanSttAvailable; // v5: turbo STT on the iGPU when the Vulkan build is installed
        if (SettingsVersion < 6 && Local.SttModel == "ko-turbo")
        {
            // v6: Korean speech on Cohere Transcribe 2 (more accurate and ~3× faster than turbo here); its GPU build needs only the driver.
            Local.SttModel = "ko-cohere";
            Local.SttGpu = global::SpeedwagonSts.Client.Core.Local.LocalEngineCatalog.VulkanDriverAvailable;
        }
        SettingsVersion = CurrentVersion;
        return true;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
    }

    /// <summary>
    /// Two-way meeting preset:
    ///  1) my mic → translated voice into VB-CABLE ("CABLE Input"), which the meeting app uses as its microphone;
    ///  2) system audio (meeting app, excluding this client) → translated voice to my default speakers/headphones.
    /// </summary>
    public static AppSettings CreateDefault()
    {
        var cable = AudioDeviceCatalog.FindVirtualCableInput();
        return new AppSettings
        {
            SettingsVersion = CurrentVersion,
            Pipelines =
            {
                new PipelineSettings
                {
                    Name = Strings.DefaultMeToRemote,
                    SourceLang = "ko",
                    InputKind = InputKind.CaptureDevice,
                    InputDeviceId = null,
                    OutputDeviceId = cable?.Id,
                    EnVoice = "en-US-BrianNeural",
                    KoVoice = "ko-KR-InJoonNeural",
                    LocalEnVoice = "M1",
                    LocalKoVoice = "M1",
                },
                new PipelineSettings
                {
                    Name = Strings.DefaultRemoteToMe,
                    SourceLang = "en",
                    InputKind = InputKind.SystemExceptSelf,
                    OutputDeviceId = null,
                },
            },
        };
    }
}
