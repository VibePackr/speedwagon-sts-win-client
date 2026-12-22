using System.Text.Json.Nodes;

namespace SpeedwagonSts.Client.Core;

/// <summary>
/// One interpretation session. Implemented by <see cref="StsSession"/> (remote speedwagon-sts server)
/// and <see cref="Local.LocalSession"/> (everything on this PC). Both emit the same JSON event
/// stream as the server protocol (spec §3.3), so the pipeline and UI don't care which is used.
/// </summary>
public interface IStsSession : IAsyncDisposable
{
    ConnectionState State { get; }
    string? SessionId { get; }

    event Action<ConnectionState>? StateChanged;
    event Action<JsonObject>? MessageReceived;
    /// <summary>Synthesized audio for one clause (MP3 from the server, WAV locally) with its audio_meta.</summary>
    event Action<JsonObject?, byte[]>? AudioReceived;
    event Action<string>? Log;
    /// <summary>Audio still waiting to be heard on the client (ms). The local engine speeds up its voice when this grows.</summary>
    Func<int>? PlaybackBacklogMs { get; set; }
    /// <summary>When set, the local engine saves each chunk's audio there (the server keeps its chunks to itself).</summary>
    DiagnosticsRecorder? Diagnostics { get; set; }

    void Start();
    bool TrySendAudio(byte[] pcm16k);
    bool SendJson(JsonObject msg);
    bool SendConfig();
    Task<bool> FlushAsync(TimeSpan timeout);
}

/// <summary>Creates a session that reads the pipeline's current settings on demand.</summary>
public delegate IStsSession SessionFactory(Func<PipelineSettings> currentSettings);
