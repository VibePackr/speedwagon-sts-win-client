using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NAudio.Wave;

namespace SpeedwagonSts.Client.Core;

/// <summary>
/// Records one interpretation run for troubleshooting recognition errors. Everything stays on this PC:
/// <code>
/// %LOCALAPPDATA%\SpeedwagonSts\diagnostics\yyyyMMdd-HHmmss_name\
///   session.json     settings and engine in use
///   input.wav        everything sent to the recognizer (16 kHz mono, after half-duplex muting)
///   chunk_0001.wav   each chunk exactly as whisper received it (local engine only)
///   output.wav       what the output device actually played (16 kHz mono, same timeline as input.wav:
///                    adaptive speed, silence trimming and skipped clips all show here)
///   tts_0001_00.wav  each synthesized clip as received (chunk 1, clause 0; .mp3 from the server)
///   events.jsonl     chunk / transcript / translation / tts_audio / chunk_done / error events with timestamps
///   marks.jsonl      rows the user marked as misrecognized, with the correct text
/// </code>
/// Old runs are pruned (more than 30 runs or older than 14 days).
/// </summary>
public sealed class DiagnosticsRecorder : IDisposable
{
    const int KeepRuns = 30;
    static readonly TimeSpan KeepAge = TimeSpan.FromDays(14);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly JsonSerializerOptions Line = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly HashSet<string> LoggedTypes = new()
    {
        "ready", "config_ack", "chunk", "transcript", "translation", "audio_meta", "chunk_done", "error", "done", "playback_skipped",
        "tts_audio",
    };

    readonly object _lock = new();
    readonly WaveFileWriter _input;
    WaveFileWriter? _output;
    string? _outputDevice;
    // Output tap: audio thread → queue → writer task (no disk I/O on the audio thread).
    readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _outQueue = new();
    readonly SemaphoreSlim _outSignal = new(0);
    Task? _outTask;
    int _outRate;
    double _outAcc, _outPhase;
    int _outCount;
    readonly StreamWriter _events;
    readonly DateTime _start = DateTime.Now;
    bool _disposed;

    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpeedwagonSts", "diagnostics");
    public string Folder { get; }

    public DiagnosticsRecorder(string name, PipelineSettings settings, bool localEngine, string engineDescription)
    {
        Prune();
        var safe = System.Text.RegularExpressions.Regex.Replace(
            new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c).ToArray()).Replace("→", "-"), @"\s+", "").Trim('-');
        if (safe.Length == 0) safe = "pipeline";
        Folder = Path.Combine(Root, $"{_start:yyyyMMdd-HHmmss}_{safe}");
        Directory.CreateDirectory(Folder);
        var info = new JsonObject
        {
            ["started"] = _start.ToString("o"),
            ["engine"] = localEngine ? "local" : "server",
            ["engine_description"] = engineDescription,
            ["app_version"] = typeof(DiagnosticsRecorder).Assembly.GetName().Version?.ToString(),
            ["settings"] = JsonSerializer.SerializeToNode(settings),
        };
        File.WriteAllText(Path.Combine(Folder, "session.json"), info.ToJsonString(Json), Encoding.UTF8);
        _input = new WaveFileWriter(Path.Combine(Folder, "input.wav"), new WaveFormat(16000, 16, 1));
        _events = new StreamWriter(Path.Combine(Folder, "events.jsonl"), append: false, new UTF8Encoding(false)) { AutoFlush = true };
    }

    double Elapsed => (DateTime.Now - _start).TotalSeconds;

    /// <summary>16 kHz mono PCM16 frame as sent to the engine.</summary>
    public void WriteInput(byte[] pcm16k)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _input.Write(pcm16k, 0, pcm16k.Length);
        }
    }

    /// <summary>
    /// Start recording what <paramref name="player"/> renders into output.wav. The track is padded with
    /// silence up to the input's current length so both files share one timeline.
    /// </summary>
    public void AttachOutput(ClipPlayer player)
    {
        lock (_lock)
        {
            if (_disposed || _output != null) return;
            _output = new WaveFileWriter(Path.Combine(Folder, "output.wav"), new WaveFormat(16000, 16, 1));
            _outputDevice = player.DeviceName;
            _outRate = player.SampleRate;
            long pad = _input.Length;
            if (pad > 0) _output.Write(new byte[pad], 0, (int)pad);
        }
        _outTask = Task.Run(OutputWriterAsync);
        player.Tap = OnRendered;
        try
        {
            var path = Path.Combine(Folder, "session.json");
            var info = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            info["output_device"] = _outputDevice;
            File.WriteAllText(path, info.ToJsonString(Json), Encoding.UTF8);
        }
        catch { }
    }

    /// <summary>Audio thread: box-filter down to 16 kHz PCM16, hand off to the writer task.</summary>
    void OnRendered(float[] mono, int n)
    {
        if (_disposed) return;
        double step = 16000.0 / _outRate;
        var bytes = new byte[(int)(n * step + 2) * 2];
        int w = 0;
        for (int i = 0; i < n; i++)
        {
            _outAcc += mono[i]; _outCount++;
            _outPhase += step;
            if (_outPhase < 1) continue;
            _outPhase -= 1;
            short v = (short)Math.Clamp(_outAcc / _outCount * 32767, -32768, 32767);
            _outAcc = 0; _outCount = 0;
            if (w + 1 >= bytes.Length) break;
            bytes[w++] = (byte)v; bytes[w++] = (byte)(v >> 8);
        }
        if (w == 0) return;
        Array.Resize(ref bytes, w);
        _outQueue.Enqueue(bytes);
        _outSignal.Release();
    }

    async Task OutputWriterAsync()
    {
        while (true)
        {
            await _outSignal.WaitAsync();
            lock (_lock)
            {
                if (_disposed || _output == null) return;
                while (_outQueue.TryDequeue(out var b)) try { _output.Write(b, 0, b.Length); } catch { }
            }
        }
    }

    /// <summary>Save one synthesized clip as received; logs a tts_audio event pointing to it.</summary>
    public void SaveTts(JsonObject? meta, byte[] audio, string playback)
    {
        if (_disposed) return;
        bool wav = audio.Length > 12 && audio[0] == 'R' && audio[1] == 'I' && audio[2] == 'F' && audio[3] == 'F';
        int chunk = meta?.Int("chunk_index") ?? -1, clause = meta?.Int("clause_index") ?? Interlocked.Increment(ref _ttsSeq);
        var file = $"tts_{(chunk < 0 ? 0 : chunk):D4}_{clause:D2}.{(wav ? "wav" : "mp3")}";
        try { File.WriteAllBytes(Path.Combine(Folder, file), audio); } catch { file = null!; }
        var ev = new JsonObject
        {
            ["type"] = "tts_audio", ["chunk_index"] = chunk < 0 ? null : chunk, ["clause_index"] = clause,
            ["text"] = meta?.Str("text"), ["language"] = meta?.Str("language"), ["voice"] = meta?.Str("voice"),
            ["duration_ms"] = meta?.Int("duration_ms"), ["speed"] = meta?["speed"]?.DeepClone(), ["backlog_ms"] = meta?.Int("backlog_ms"),
            ["playback"] = playback, ["output_device"] = _outputDevice, ["file"] = file,
            ["output_s"] = Math.Round(OutputSeconds, 3),
        };
        Event(ev);
    }
    int _ttsSeq;

    double OutputSeconds
    {
        get { lock (_lock) return _disposed || _output == null ? 0 : _output.Length / 32000.0; }
    }

    /// <summary>Save the audio of one chunk; returns the file name (relative to <see cref="Folder"/>).</summary>
    public string? SaveChunk(int index, short[] samples)
    {
        if (_disposed) return null;
        var file = $"chunk_{index:D4}.wav";
        try
        {
            using var w = new WaveFileWriter(Path.Combine(Folder, file), new WaveFormat(16000, 16, 1));
            var bytes = new byte[samples.Length * 2];
            Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            w.Write(bytes, 0, bytes.Length);
            return file;
        }
        catch { return null; }
    }

    public void Event(JsonObject msg)
    {
        if (!LoggedTypes.Contains(msg.Str("type") ?? "")) return;
        var line = new JsonObject { ["t"] = Math.Round(Elapsed, 3), ["input_s"] = Math.Round(InputSeconds, 3) };
        foreach (var (k, v) in msg)
            if (k != "data") line[k] = v?.DeepClone(); // server audio_meta can carry the whole MP3 as base64
        lock (_lock)
        {
            if (_disposed) return;
            try { _events.WriteLine(line.ToJsonString(Line)); } catch { }
        }
    }

    /// <summary>Seconds of audio written to input.wav so far (lets events be lined up with the recording).</summary>
    double InputSeconds
    {
        get { lock (_lock) return _disposed ? 0 : _input.Length / 32000.0; }
    }

    /// <summary>Append a "this was misrecognized" note. Works after the run has stopped too.</summary>
    public static void Mark(string folder, int epoch, int chunkIndex, string? language, string? transcript, string? translation, string? correct)
    {
        var line = new JsonObject
        {
            ["marked"] = DateTime.Now.ToString("o"),
            ["epoch"] = epoch, ["chunk_index"] = chunkIndex, ["language"] = language,
            ["transcript"] = transcript, ["translation"] = translation, ["correct"] = correct,
            ["audio_file"] = File.Exists(Path.Combine(folder, $"chunk_{chunkIndex:D4}.wav")) ? $"chunk_{chunkIndex:D4}.wav" : null,
        };
        File.AppendAllText(Path.Combine(folder, "marks.jsonl"), line.ToJsonString(Line) + "\n", new UTF8Encoding(false));
    }

    static void Prune()
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            var runs = new DirectoryInfo(Root).GetDirectories().OrderByDescending(d => d.CreationTimeUtc).ToList();
            foreach (var (d, i) in runs.Select((d, i) => (d, i)))
                if (i >= KeepRuns || DateTime.UtcNow - d.CreationTimeUtc > KeepAge)
                    try { d.Delete(recursive: true); } catch { }
        }
        catch { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            try { _input.Dispose(); } catch { }
            try { while (_outQueue.TryDequeue(out var b)) _output?.Write(b, 0, b.Length); } catch { }
            try { _output?.Dispose(); } catch { }
            _outSignal.Release();
            try { _events.Dispose(); } catch { }
        }
    }
}
