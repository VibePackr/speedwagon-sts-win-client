using SpeedwagonSts.Client.Resources;
using System.Text.Json.Nodes;
#if !MACOS
using NAudio.CoreAudioApi;
#endif

namespace SpeedwagonSts.Client.Core;

/// <summary>
/// One interpretation direction: capture source → 16 kHz PCM16 → WebSocket session →
/// translated MP3 clauses → FIFO playback on an output device (e.g. VB-CABLE) and an optional monitor.
/// </summary>
public sealed class InterpreterPipeline : IAsyncDisposable
{
    readonly SessionFactory _sessionFactory;
    PipelineSettings _settings;
    ICaptureSource? _source;
    Pcm16kFramer? _framer;
    IStsSession? _session;
    ClipPlayer? _output, _monitor;
    System.Threading.Timer? _gapTimer;
    bool _toOtherParty;
#if MACOS
    bool _microphone;
#endif
    /// <summary>Set before <see cref="StartAsync"/> to record this run; disposed with the pipeline.</summary>
    public DiagnosticsRecorder? Diagnostics { get; set; }

    public InterpreterPipeline(PipelineSettings settings, SessionFactory sessionFactory)
    {
        _settings = settings.Clone();
        _sessionFactory = sessionFactory;
    }

    public event Action<ConnectionState>? StateChanged;
    public event Action<JsonObject>? ServerEvent;
    public event Action<string>? Log;
#if MACOS
    public event Action<Exception>? CaptureFailed;
#endif
    /// <summary>Input RMS (0..1) of each frame actually sent; 0 while half-duplex muted.</summary>
    public event Action<float, bool>? Level;

    public bool IsSpeaking => (_output?.IsBusy ?? false) || (_monitor?.IsBusy ?? false);

    /// <summary>Interpreted speech still waiting to be heard (ms), on the slower of output / monitor.</summary>
    public int BacklogMs => Math.Max(_output?.QueuedMs ?? 0, _monitor?.QueuedMs ?? 0);

    /// <summary>
    /// True when this direction's speech goes to the other party (output or monitor is a virtual cable).
    /// Their only channel is the voice, so nothing may be skipped or muted there.
    /// </summary>
    public bool DeliversToOtherParty => _toOtherParty;

    public TtsPlayback EffectivePlayback => _settings.TtsPlayback;

    void Normalize(PipelineSettings s)
    {
        if (_toOtherParty) s.TtsPlayback = TtsPlayback.Always;
    }

    public async Task StartAsync()
    {
        try
        {
            await Task.Run(OpenPlayers);
            // Create WASAPI objects on an MTA thread-pool thread, not the STA UI thread.
            _source = await Task.Run(() => CaptureSourceFactory.CreateAsync(_settings));
            RaiseLog(string.Format(Strings.LogInput, _source.Description, _source.WaveFormat));

            _framer = new Pcm16kFramer(_source.WaveFormat);
            _framer.FrameReady += OnFrame;
            _source.DataAvailable += (buf, n) => _framer.Write(buf, 0, n);
            _source.Stopped += ex => { if (ex != null) RaiseLog(string.Format(Strings.LogInputStopped, ex.Message)); };
#if MACOS
            _source.Stopped += ex => { if (ex != null) CaptureFailed?.Invoke(ex); };
#endif

            _session = _sessionFactory(() => _settings);
            _session.Log += RaiseLog;
            _session.StateChanged += s => StateChanged?.Invoke(s);
            _session.MessageReceived += OnServerMessage;
            _session.AudioReceived += OnAudio;
            _session.PlaybackBacklogMs = () => BacklogMs;
            _session.Diagnostics = Diagnostics;
            _session.Start();

            _source.Start();
            _gapTimer = new System.Threading.Timer(_ => _framer?.FillGaps(), null, 50, 50);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    void OpenPlayers()
    {
#if MACOS
        _microphone = _settings.InputKind == InputKind.CaptureDevice &&
            !AudioDeviceCatalog.IsVirtualCable(AudioDeviceCatalog.Open(_settings.InputDeviceId, DataFlow.Capture).Name);
#endif
        if (_settings.OutputDeviceId != "")
        {
            _output = new ClipPlayer(AudioDeviceCatalog.Open(_settings.OutputDeviceId, DataFlow.Render), _settings.OutputVolume);
            _output.Log += RaiseLog;
            _output.Skipped += OnSkipped;
            RaiseLog(string.Format(Strings.LogOutput, _output.DeviceName));
        }
        if (!string.IsNullOrEmpty(_settings.MonitorDeviceId) && _settings.MonitorDeviceId != _settings.OutputDeviceId)
        {
            _monitor = new ClipPlayer(AudioDeviceCatalog.Open(_settings.MonitorDeviceId, DataFlow.Render), _settings.MonitorVolume);
            _monitor.Log += RaiseLog;
            if (_output == null) _monitor.Skipped += OnSkipped; // report once, from the primary player
            RaiseLog(string.Format(Strings.LogMonitor, _monitor.DeviceName));
        }
        _toOtherParty = AudioDeviceCatalog.IsVirtualCable(_output?.DeviceName ?? "") ||
                        AudioDeviceCatalog.IsVirtualCable(_monitor?.DeviceName ?? "");
        Normalize(_settings);
        if (_toOtherParty) RaiseLog(Strings.LogNoSkipForRemote);
        ApplyLagLimit();
        if (Diagnostics != null && (_output ?? _monitor) is ClipPlayer recorded) Diagnostics.AttachOutput(recorded);
    }

    void OnFrame(byte[] pcm, float rms)
    {
        bool muted = _settings.HalfDuplex && IsSpeaking;
#if MACOS
        muted |= SpeakerGuard.Mute(_settings, _microphone);
#endif
        if (muted)
        {
            // Keep the server's audio timeline moving with silence so its VAD still flushes.
            Array.Clear(pcm);
            rms = 0;
        }
        Level?.Invoke(rms, muted);
        if (_session?.TrySendAudio(pcm) == true) Diagnostics?.WriteInput(pcm);
    }

    void OnAudio(JsonObject? meta, byte[] mp3)
    {
        bool off = _settings.TtsPlayback == TtsPlayback.Off;
        Diagnostics?.SaveTts(meta, mp3, off ? "off" : "queued");
        if (off) return; // subtitles only
        _output?.Enqueue(mp3, meta);
        _monitor?.Enqueue(mp3, meta);
    }

    void ApplyLagLimit()
    {
        int ms = _settings.TtsPlayback == TtsPlayback.SkipWhenBehind ? Math.Clamp(_settings.MaxPlaybackLagSec, 0, 120) * 1000 : 0;
        if (_output != null) _output.MaxLagMs = ms;
        if (_monitor != null) _monitor.MaxLagMs = ms;
    }

    /// <summary>A clause was dropped to keep up: surface it like a server event so the UI can mark the row.</summary>
    void OnSkipped(object? tag)
    {
        var meta = tag as JsonObject;
        var ev = new JsonObject
        {
            ["type"] = "playback_skipped",
            ["chunk_index"] = meta?.Int("chunk_index"),
            ["clause_index"] = meta?.Int("clause_index"),
            ["text"] = meta?.Str("text"),
        };
        Diagnostics?.Event(ev);
        try { ServerEvent?.Invoke(ev); } catch { }
    }

    void OnServerMessage(JsonObject msg)
    {
        Diagnostics?.Event(msg);
        switch (msg.Str("type"))
        {
            case "config_ack" when msg["warnings"] is JsonArray w && w.Count > 0:
                RaiseLog(Strings.LogConfigWarning + string.Join(" / ", w.Select(x => x?.ToString())));
                break;
            case "error":
                RaiseLog(string.Format(Strings.LogServerError, msg.Int("chunk_index")?.ToString() ?? "-", msg.Str("message")));
                break;
        }
        ServerEvent?.Invoke(msg);
    }

    /// <summary>Apply language / voice / VAD / volume / half-duplex changes without restarting.</summary>
    public void ApplyLiveSettings(PipelineSettings s)
    {
        var next = s.Clone();
        Normalize(next);
        bool turnedOff = next.TtsPlayback == TtsPlayback.Off && _settings.TtsPlayback != TtsPlayback.Off;
        _settings = next;
        if (turnedOff) { _output?.Clear(); _monitor?.Clear(); }
        if (_output != null) _output.Volume = s.OutputVolume;
        if (_monitor != null) _monitor.Volume = s.MonitorVolume;
        ApplyLagLimit();
        _session?.SendConfig();
    }

    /// <summary>Force the server to process what it has buffered now ({"type":"end"}).</summary>
    public void Flush() => _session?.SendJson(new JsonObject { ["type"] = "end" });

    /// <summary>Discard un-flushed input on the server and stop local playback.</summary>
    public void ClearAll()
    {
        _session?.SendJson(new JsonObject { ["type"] = "clear" });
        _output?.Clear();
        _monitor?.Clear();
    }

    /// <summary>Stop capturing, let the server finish the last utterance, and play it out.</summary>
    public async Task StopGracefullyAsync()
    {
        _gapTimer?.Dispose();
        _gapTimer = null;
        _source?.Stop();
        if (_session is { State: ConnectionState.Ready })
        {
            RaiseLog(Strings.WaitingForRemainingSpeech);
            // Server notes: allow 15–20 s per chunk (STT ~1–1.5 s + streaming MT + clause TTS + retries).
            await _session.FlushAsync(TimeSpan.FromSeconds(20));
            var drains = new List<Task>();
            if (_output != null) drains.Add(_output.DrainAsync(TimeSpan.FromSeconds(15)));
            if (_monitor != null) drains.Add(_monitor.DrainAsync(TimeSpan.FromSeconds(15)));
            await Task.WhenAll(drains);
        }
        await DisposeAsync();
    }

    void RaiseLog(string text) => Log?.Invoke(text);

    public async ValueTask DisposeAsync()
    {
        _gapTimer?.Dispose();
        _gapTimer = null;
        var source = _source; _source = null;
        if (source != null)
        {
            source.Stop();
            source.Dispose();
        }
        var session = _session; _session = null;
        if (session != null) await session.DisposeAsync();
        _output?.Dispose(); _output = null;
        _monitor?.Dispose(); _monitor = null;
        Diagnostics?.Dispose();
        StateChanged?.Invoke(ConnectionState.Stopped);
    }
}
