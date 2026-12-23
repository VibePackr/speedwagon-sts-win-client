using SpeedwagonSts.Client.Resources;
using System.Runtime.InteropServices;
using System.Threading.Channels;
#if !MACOS
using NAudio.CoreAudioApi;
#endif
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SpeedwagonSts.Client.Core;

/// <summary>
/// Strict FIFO MP3 player on one output device (spec §4.3: never play clips concurrently).
/// A single always-running WASAPI stream renders queued clips back-to-back (silence when idle),
/// so there is no per-clip device open latency and no gap between consecutive clauses.
/// </summary>
public sealed class ClipPlayer : IDisposable
{
#if MACOS
    readonly MacOutput _out;
#else
    readonly WasapiOut _out;
#endif
    readonly ClipQueueProvider _provider;
    readonly Channel<(byte[] Bytes, object? Tag)> _decodeQueue = Channel.CreateUnbounded<(byte[], object?)>(new UnboundedChannelOptions { SingleReader = true });
    readonly Task _decodeTask;
    int _pendingDecode;

    public string DeviceName { get; }
    public event Action<string>? Log;
    /// <summary>A queued clip was dropped (or cut short) to keep playback within <see cref="MaxLagMs"/>.</summary>
    public event Action<object?>? Skipped;

#if MACOS
    public ClipPlayer(AudioDeviceInfo device, int volumePercent)
    {
        DeviceName = device.Name;
        _provider = new ClipQueueProvider(WaveFormat.CreateIeeeFloatWaveFormat(48000, 1)) { Volume = volumePercent / 100f };
        _provider.Skipped += tag => Skipped?.Invoke(tag);
        _out = new MacOutput(device, _provider);
        _decodeTask = Task.Run(DecodeLoopAsync);
    }
#else
    public ClipPlayer(MMDevice device, int volumePercent)
    {
        DeviceName = device.FriendlyName;
        WaveFormat mix;
        using (var ac = device.AudioClient) mix = ac.MixFormat;
        bool mixIsFloat = mix.BitsPerSample == 32 &&
                          (mix.Encoding == WaveFormatEncoding.IeeeFloat ||
                           (mix is WaveFormatExtensible e && e.SubFormat == Pcm16kFramer.KsDataFormatIeeeFloat));
        var format = mixIsFloat ? mix : WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, Math.Min(mix.Channels, 2));

        _provider = new ClipQueueProvider(format) { Volume = volumePercent / 100f };
        _provider.Skipped += tag => { try { Skipped?.Invoke(tag); } catch { } };
        _out = new WasapiOut(device, AudioClientShareMode.Shared, true, 60);
        _out.Init(_provider);
        _out.Play();
        _decodeTask = Task.Run(DecodeLoopAsync);
    }
#endif

    public int Volume { set => _provider.Volume = Math.Clamp(value, 0, 200) / 100f; }

    public int SampleRate => _provider.WaveFormat.SampleRate;

    /// <summary>Copy of the rendered signal (mono, <see cref="SampleRate"/>), for diagnostics. Audio thread: keep it cheap.</summary>
    public Action<float[], int>? Tap { set => _provider.Tap = value; }

    /// <summary>
    /// Upper bound for audio waiting to be heard (0 = unlimited). When a new clip would push the
    /// backlog past it, the oldest waiting clips are skipped so playback catches up with the speaker.
    /// </summary>
    public int MaxLagMs { get => _provider.MaxLagMs; set => _provider.MaxLagMs = Math.Max(0, value); }

    /// <summary>Audio not yet heard: rest of the current clip + queued clips (+ clips still decoding).</summary>
    public int QueuedMs => _provider.QueuedMs + Volatile.Read(ref _pendingDecodeMs);
    int _pendingDecodeMs;

    /// <summary>True while a clip is queued, decoding, playing, or just finished (short tail).</summary>
    public bool IsBusy => Volatile.Read(ref _pendingDecode) > 0 || _provider.IsBusy;

    public void Enqueue(byte[] mp3, object? tag = null)
    {
        Interlocked.Increment(ref _pendingDecode);
        int est = Mp3Decoder.WavDurationMs(mp3);
        Interlocked.Add(ref _pendingDecodeMs, est);
        if (!_decodeQueue.Writer.TryWrite((mp3, tag)))
        {
            Interlocked.Decrement(ref _pendingDecode);
            Interlocked.Add(ref _pendingDecodeMs, -est);
        }
    }

    public void Clear() => _provider.Clear();

    /// <summary>Wait until everything queued has been played (or timeout).</summary>
    public async Task DrainAsync(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (IsBusy && DateTime.UtcNow < until) await Task.Delay(100);
    }

    async Task DecodeLoopAsync()
    {
        await foreach (var (mp3, tag) in _decodeQueue.Reader.ReadAllAsync())
        {
            int est = Mp3Decoder.WavDurationMs(mp3);
            try { _provider.Add(Mp3Decoder.DecodeMono(mp3, _provider.WaveFormat.SampleRate), tag); }
            catch (Exception ex) { Log?.Invoke(string.Format(Strings.Mp3DecodeFailed, mp3.Length, ex.Message)); }
            finally
            {
                Interlocked.Add(ref _pendingDecodeMs, -est);
                Interlocked.Decrement(ref _pendingDecode);
            }
        }
    }

    public void Dispose()
    {
        _decodeQueue.Writer.TryComplete();
        try { _decodeTask.Wait(1000); } catch { }
        try { _out.Stop(); } catch { }
        _out.Dispose();
    }

    /// <summary>Play one MP3 on a device and wait for it to finish (voice preview).</summary>
    public static async Task PlayOnceAsync(byte[] mp3, string? deviceId)
    {
        var device = AudioDeviceCatalog.Open(deviceId, DataFlow.Render);
        using var player = new ClipPlayer(device, 100);
        player.Enqueue(mp3);
        await Task.Delay(200);
        await player.DrainAsync(TimeSpan.FromSeconds(30));
    }
}

static class Mp3Decoder
{
    public static float[] DecodeMono(byte[] mp3, int targetRate)
    {
        using var ms = new MemoryStream(mp3, writable: false);
#if MACOS
        if (WavDurationMs(mp3) == 0)
        {
            using var file = new NLayer.MpegFile(ms);
            return Resample(new MpegSamples(file), targetRate);
        }
        using var wave = new WaveFileReader(ms);
        return Resample(wave.ToSampleProvider(), targetRate);
    }

    sealed class MpegSamples(NLayer.MpegFile file) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(file.SampleRate, file.Channels);
        public int Read(float[] buffer, int offset, int count) => file.ReadSamples(buffer, offset, count);
    }
#else
        WaveStream reader;
        if (mp3.Length > 12 && mp3[0] == 'R' && mp3[1] == 'I' && mp3[2] == 'F' && mp3[3] == 'F')
        {
            reader = new WaveFileReader(ms); // local TTS clips
        }
        else
        {
            try { reader = new Mp3FileReader(ms); }
            catch
            {
                ms.Position = 0;
                reader = new StreamMediaFoundationReader(ms); // fallback if the ACM MP3 codec is unavailable
            }
        }
        using (reader) return Resample(reader.ToSampleProvider(), targetRate);
    }
#endif

    static float[] Resample(ISampleProvider sp, int targetRate)
    {
        if (sp.WaveFormat.Channels == 2) sp = new StereoToMonoSampleProvider(sp) { LeftVolume = 0.5f, RightVolume = 0.5f };
        else if (sp.WaveFormat.Channels > 2) throw new NotSupportedException(Strings.MultichannelMp3);
        if (sp.WaveFormat.SampleRate != targetRate) sp = new WdlResamplingSampleProvider(sp, targetRate);

        var result = new List<float>(targetRate * 4);
        var buf = new float[targetRate / 4];
        int n;
        while ((n = sp.Read(buf, 0, buf.Length)) > 0) result.AddRange(buf.AsSpan(0, n));
        return TrimSilence(result, targetRate);
    }

    /// <summary>
    /// Cut leading/trailing near-silence (TTS engines pad every clip), keeping a short margin so
    /// consonants aren't clipped, and add a fixed short gap so consecutive clauses don't run together.
    /// </summary>
    static float[] TrimSilence(List<float> s, int rate)
    {
        const float threshold = 0.006f;           // ~ -44 dBFS
        int win = rate / 100;                      // 10 ms windows
        int keepHead = rate * 30 / 1000, keepTail = rate * 60 / 1000, gap = rate * 80 / 1000;
        bool Loud(int start)
        {
            int end = Math.Min(start + win, s.Count);
            for (int i = start; i < end; i++) if (Math.Abs(s[i]) > threshold) return true;
            return false;
        }
        int first = 0;
        while (first < s.Count && !Loud(first)) first += win;
        if (first >= s.Count) return Array.Empty<float>();
        int last = s.Count - win;
        while (last > first && !Loud(Math.Max(last, 0))) last -= win;
        int from = Math.Max(0, first - keepHead);
        int to = Math.Min(s.Count, last + win + keepTail);
        var result = new float[to - from + gap];
        s.CopyTo(from, result, 0, to - from);
        return result;
    }

    /// <summary>Duration of a RIFF/WAV clip from its header (0 for MP3 or unknown).</summary>
    public static int WavDurationMs(byte[] b)
    {
        if (b.Length < 44 || b[0] != 'R' || b[1] != 'I' || b[2] != 'F' || b[3] != 'F') return 0;
        int byteRate = BitConverter.ToInt32(b, 28);
        return byteRate > 0 ? (int)((b.Length - 44) * 1000L / byteRate) : 0;
    }
}

sealed class ClipQueueProvider : IWaveProvider
{
    const int TailMs = 400;
    readonly object _lock = new();
    const int FadeMs = 30;
    readonly Queue<(float[] Samples, object? Tag)> _clips = new();
    readonly int _channels;
    float[]? _current;
    int _pos;
    long _lastAudioTick;

    public int MaxLagMs { get; set; }
    public event Action<object?>? Skipped;

    long QueuedSamplesLocked()
    {
        long n = _current != null ? _current.Length - _pos : 0;
        foreach (var c in _clips) n += c.Samples.Length;
        return n;
    }

    public int QueuedMs
    {
        get { lock (_lock) return (int)(QueuedSamplesLocked() * 1000 / WaveFormat.SampleRate); }
    }

    public ClipQueueProvider(WaveFormat format)
    {
        WaveFormat = format;
        _channels = format.Channels;
    }

    public WaveFormat WaveFormat { get; }
    public float Volume { get; set; } = 1f;

    public bool IsBusy
    {
        get
        {
            lock (_lock)
                return _current != null || _clips.Count > 0 || Environment.TickCount64 - _lastAudioTick < TailMs;
        }
    }

    public void Add(float[] clip, object? tag = null)
    {
        if (clip.Length == 0) return;
        var skipped = new List<object?>();
        lock (_lock)
        {
            if (MaxLagMs > 0)
            {
                long limit = (long)MaxLagMs * WaveFormat.SampleRate / 1000;
                long total = QueuedSamplesLocked() + clip.Length;
                // Oldest waiting clips go first; the newest clause is always kept.
                while (total > limit && _clips.Count > 0)
                {
                    var old = _clips.Dequeue();
                    total -= old.Samples.Length;
                    skipped.Add(old.Tag);
                }
                // Still too far behind: fade out the clip that is playing right now.
                if (total > limit && _current != null && _current.Length - _pos > WaveFormat.SampleRate * FadeMs / 1000)
                {
                    int fade = WaveFormat.SampleRate * FadeMs / 1000;
                    var tail = new float[fade];
                    for (int i = 0; i < fade; i++) tail[i] = _current[_pos + i] * (1f - (float)i / fade);
                    _current = tail;
                    _pos = 0;
                    skipped.Add(_currentTag);
                }
            }
            _clips.Enqueue((clip, tag));
        }
        foreach (var t in skipped) Skipped?.Invoke(t);
    }

    object? _currentTag;

    public void Clear()
    {
        lock (_lock) { _clips.Clear(); _current = null; }
    }

    /// <summary>Receives exactly what is rendered (mono, device rate, silence included). Called on the audio thread.</summary>
    public Action<float[], int>? Tap;
    float[]? _tapBuf;

    public int Read(byte[] buffer, int offset, int count)
    {
        var dst = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count - count % 4));
        int frames = dst.Length / _channels;
        float vol = Volume;
        var tap = Tap;
        if (tap != null && (_tapBuf == null || _tapBuf.Length < frames)) _tapBuf = new float[frames];
        lock (_lock)
        {
            for (int f = 0; f < frames; f++)
            {
                if (_current == null && _clips.Count > 0) { (_current, _currentTag) = _clips.Dequeue(); _pos = 0; }
                float s = 0;
                if (_current != null)
                {
                    s = _current[_pos++] * vol;
                    if (_pos >= _current.Length) _current = null;
                    _lastAudioTick = Environment.TickCount64;
                }
                int b = f * _channels;
                for (int c = 0; c < _channels; c++) dst[b + c] = s;
                if (tap != null) _tapBuf![f] = s;
            }
            dst[(frames * _channels)..].Clear();
        }
        if (tap != null) try { tap(_tapBuf!, frames); } catch { }
        return count; // always full: the stream keeps running and outputs silence between clips
    }
}
