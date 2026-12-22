using SpeedwagonSts.Client.Resources;
using System.Diagnostics;
using NAudio.Dsp;
using NAudio.Wave;

namespace SpeedwagonSts.Client.Core;

/// <summary>
/// Converts any captured PCM/float stream into 16 kHz mono signed 16-bit little-endian frames
/// (spec §4.1) of a fixed duration, and fills capture gaps with silence so the server's
/// audio-time VAD still sees the end of an utterance when a loopback source goes quiet.
/// </summary>
public sealed class Pcm16kFramer
{
    public const int TargetRate = 16000;
    const int GapFillAfterMs = 200;

    enum SampleKind { Float32, Pcm16, Pcm24, Pcm32 }

    internal static readonly Guid KsDataFormatIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");

    readonly object _lock = new();
    readonly int _srcRate, _channels, _blockAlign;
    readonly SampleKind _kind;
    readonly WdlResampler? _resampler;
    readonly short[] _frame;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    float[] _mono = Array.Empty<float>();
    float[] _resampled = Array.Empty<float>();
    int _frameFill;
    long _lastDataMs, _timelineMs;

    /// <summary>(pcm16 frame bytes, RMS 0..1). Raised on the capture thread.</summary>
    public event Action<byte[], float>? FrameReady;

    public Pcm16kFramer(WaveFormat source, int frameMs = 100)
    {
        _srcRate = source.SampleRate;
        _channels = source.Channels;
        _blockAlign = source.BlockAlign;
        _kind = Classify(source);
        _frame = new short[TargetRate * frameMs / 1000];
        if (_srcRate != TargetRate)
        {
            _resampler = new WdlResampler();
            _resampler.SetMode(true, 2, false);
            _resampler.SetFilterParms();
            _resampler.SetFeedMode(true); // input-driven
            _resampler.SetRates(_srcRate, TargetRate);
        }
    }

    static SampleKind Classify(WaveFormat f)
    {
        bool isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (f is WaveFormatExtensible ext && ext.SubFormat == KsDataFormatIeeeFloat);
        if (isFloat && f.BitsPerSample == 32) return SampleKind.Float32;
        return f.BitsPerSample switch
        {
            16 => SampleKind.Pcm16,
            24 => SampleKind.Pcm24,
            32 => SampleKind.Pcm32,
            _ => throw new NotSupportedException(string.Format(Strings.UnsupportedCaptureFormat, f)),
        };
    }

    public void Write(byte[] buffer, int offset, int count)
    {
        int frames = count / _blockAlign;
        if (frames == 0) return;
        lock (_lock)
        {
            _lastDataMs = _timelineMs = _clock.ElapsedMilliseconds;
            if (_mono.Length < frames) _mono = new float[frames];
            Downmix(buffer.AsSpan(offset, frames * _blockAlign), frames);

            if (_resampler == null)
            {
                Push(_mono, frames);
                return;
            }
            _resampler.ResamplePrepare(frames, 1, out var inBuf, out var inOff);
            Array.Copy(_mono, 0, inBuf, inOff, frames);
            int maxOut = (int)((long)frames * TargetRate / _srcRate) + 64;
            if (_resampled.Length < maxOut) _resampled = new float[maxOut];
            int produced = _resampler.ResampleOut(_resampled, 0, frames, maxOut, 1);
            Push(_resampled, produced);
        }
    }

    /// <summary>Call periodically (~50 ms). Emits silence when the source has delivered nothing for a while.</summary>
    public void FillGaps()
    {
        lock (_lock)
        {
            long now = _clock.ElapsedMilliseconds;
            if (now - _lastDataMs < GapFillAfterMs) return;
            long ms = Math.Min(now - _timelineMs, 1000);
            _timelineMs = now;
            int samples = (int)(ms * TargetRate / 1000);
            for (int i = 0; i < samples; i++) PushOne(0);
        }
    }

    void Downmix(ReadOnlySpan<byte> data, int frames)
    {
        int bps = _blockAlign / _channels;
        float scale = 1f / _channels;
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            int basePos = f * _blockAlign;
            for (int c = 0; c < _channels; c++)
            {
                var s = data.Slice(basePos + c * bps, bps);
                sum += _kind switch
                {
                    SampleKind.Float32 => BitConverter.ToSingle(s),
                    SampleKind.Pcm16 => BitConverter.ToInt16(s) / 32768f,
                    SampleKind.Pcm24 => ((s[0] << 8 | s[1] << 16 | s[2] << 24) >> 8) / 8388608f,
                    _ => BitConverter.ToInt32(s) / 2147483648f,
                };
            }
            _mono[f] = sum * scale;
        }
    }

    void Push(float[] samples, int n)
    {
        for (int i = 0; i < n; i++)
        {
            float v = samples[i] * 32767f;
            PushOne((short)(v > 32767f ? 32767 : v < -32768f ? -32768 : v));
        }
    }

    void PushOne(short s)
    {
        _frame[_frameFill++] = s;
        if (_frameFill < _frame.Length) return;
        _frameFill = 0;

        double acc = 0;
        foreach (var x in _frame) acc += (double)x * x;
        float rms = (float)Math.Sqrt(acc / _frame.Length) / 32768f;

        var bytes = new byte[_frame.Length * 2];
        Buffer.BlockCopy(_frame, 0, bytes, 0, bytes.Length); // little-endian on all Windows targets
        FrameReady?.Invoke(bytes, rms);
    }
}
