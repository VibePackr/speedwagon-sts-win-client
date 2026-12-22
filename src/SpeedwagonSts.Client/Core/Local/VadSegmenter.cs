namespace SpeedwagonSts.Client.Core.Local;

public sealed record SpeechChunk(short[] Samples, string Reason, int VoicedMs, float PeakRms, float Threshold = 0, float NoiseRms = 0, int PitchedMs = 0)
{
    public int DurationMs => Samples.Length * 1000 / VadSegmenter.SampleRate;
}

/// <summary>
/// Audio-time VAD chunker with the same rules as the speedwagon-sts server (spec §1.2):
/// 20 ms RMS frames; a chunk is cut after <c>silenceMs</c> of silence or when speech reaches
/// <c>maxChunkMs</c> (split at the quietest frame of the tail).
/// Unlike the server, the threshold adapts to the input: it follows the background noise floor
/// (≈6× noise, never below 0.003) with the configured value as the upper limit, so a quiet
/// microphone isn't ignored. Speech ends when the level falls 20 dB below the utterance's own
/// loudness (or under the onset threshold): room echo and breathing between sentences of a loud
/// speaker no longer keep a chunk open until the max-length cut splits a word.
/// Chunks shorter than 300 ms, with less than 120 ms voiced, with a peak barely above the
/// threshold, or with less than 100 ms of pitched sound (breath, keyboard, desk knocks have no
/// vocal-fold periodicity) are dropped before recognition.
/// Not thread-safe: call from one thread (the capture thread).
/// </summary>
public sealed class VadSegmenter
{
    public const int SampleRate = 16000;
    const int FrameSamples = 320; // 20 ms
    const int FrameMs = 20;
    const int PreRollFrames = 10; // keep 200 ms before speech onset
    const int MinChunkMs = 300, MinVoicedMs = 120;
    const float MinThreshold = 0.003f, NoiseFactor = 6f, PeakFactor = 1.5f;
    const float EndRatio = 0.1f;     // -20 dB under the utterance level = silence
    const float OnsetRatio = 0.03f;  // onset at least -30 dB under the recent speech level
    const int MinPitchedMs = 100;
    const int WeakPitchedMs = 300;
    const float MinPitchedRatio = 0.35f;
    const float PitchCorrelation = 0.5f;

    readonly short[] _partial = new short[FrameSamples];
    int _partialFill;
    readonly Queue<short[]> _preRoll = new();
    readonly List<short[]> _frames = new();
    readonly List<float> _rms = new();
    readonly List<bool> _voiced = new();
    readonly List<bool> _pitched = new();
    float _noise = -1; // background RMS estimate (frames outside speech)
    bool _inSpeech;
    int _silentFrames;
    float _chunkThreshold;
    float _uttLevel;     // loudness of the current utterance (3-frame average, decaying max)
    float _speechLevel;  // loudness of recent utterances, slow decay

    /// <summary>Upper limit of the (adaptive) speech threshold.</summary>
    public double Threshold { get; set; } = 0.012;
    public bool Adaptive { get; set; } = true;
    public float NoiseRms => Math.Max(_noise, 0);

    /// <summary>Threshold in use right now.</summary>
    public float EffectiveThreshold
    {
        get
        {
            float max = (float)Threshold;
            if (!Adaptive || _noise < 0) return max;
            float t = Math.Max(MinThreshold, Math.Max(_noise * NoiseFactor, _speechLevel * OnsetRatio));
            return Math.Min(max, t);
        }
    }

    void TrackNoise(float rms)
    {
        if (_noise < 0) { _noise = rms; return; }
        // Follow drops quickly, rises slowly (speech bursts that slip under the threshold barely move it).
        _noise = rms < _noise ? _noise * 0.9f + rms * 0.1f : _noise * 0.998f + rms * 0.002f;
    }
    public int SilenceMs { get; set; } = 400;
    public int MaxChunkMs { get; set; } = 3800;

    /// <summary>Feed little-endian PCM16 mono 16 kHz bytes; returns chunks completed by this audio.</summary>
    public List<SpeechChunk> Push(ReadOnlySpan<byte> pcm)
    {
        var output = new List<SpeechChunk>();
        for (int i = 0; i + 1 < pcm.Length; i += 2)
        {
            _partial[_partialFill++] = (short)(pcm[i] | pcm[i + 1] << 8);
            if (_partialFill < FrameSamples) continue;
            _partialFill = 0;
            OnFrame((short[])_partial.Clone(), output);
        }
        return output;
    }

    void OnFrame(short[] frame, List<SpeechChunk> output)
    {
        float rms = Rms(frame);
        float threshold = EffectiveThreshold;

        if (!_inSpeech)
        {
            bool onset = rms >= threshold;
            if (!onset) TrackNoise(rms);
            _preRoll.Enqueue(frame);
            if (_preRoll.Count > PreRollFrames) _preRoll.Dequeue();
            if (!onset) return;
            _inSpeech = true;
            _silentFrames = 0;
            _chunkThreshold = threshold;
            _uttLevel = rms;
            foreach (var f in _preRoll) { float r = Rms(f); bool v = r >= threshold; _frames.Add(f); _rms.Add(r); _voiced.Add(v); _pitched.Add(v && IsPitched(f)); }
            _preRoll.Clear();
            return;
        }

        _frames.Add(frame);
        _rms.Add(rms);
        _voiced.Add(rms >= _chunkThreshold);
        _pitched.Add(rms >= _chunkThreshold && IsPitched(frame));
        int n = _rms.Count;
        float smooth = (_rms[n - 1] + _rms[Math.Max(0, n - 2)] + _rms[Math.Max(0, n - 3)]) / 3;
        _uttLevel = Math.Max(_uttLevel * 0.995f, smooth); // ~4 s to fall 20 dB: follows a speaker who trails off
        _speechLevel = Math.Max(_speechLevel * 0.9995f, _uttLevel);
        bool voiced = rms >= Math.Max(_chunkThreshold, _uttLevel * EndRatio);
        _silentFrames = voiced ? 0 : _silentFrames + 1;

        if (_silentFrames * FrameMs >= SilenceMs)
        {
            // Keep ~100 ms of the trailing silence; drop the rest.
            int keep = Math.Max(0, _frames.Count - _silentFrames + 5);
            Emit(keep, "silence", output);
            ResetUtterance();
        }
        else if (_frames.Count * FrameMs >= MaxChunkMs)
        {
            int cut = SoftSplitPoint();
            Emit(cut, "max_chunk", output);
            RemoveFront(cut);
            _silentFrames = 0;
        }
    }

    /// <summary>Quietest frame in the last 40% of the buffer (never the very first frames).</summary>
    int SoftSplitPoint()
    {
        int from = _frames.Count * 6 / 10, best = _frames.Count;
        float bestRms = float.MaxValue;
        for (int i = from; i < _frames.Count; i++)
        {
            // Average over 3 frames so a single click doesn't win.
            float a = (_rms[i] + _rms[Math.Max(0, i - 1)] + _rms[Math.Min(_rms.Count - 1, i + 1)]) / 3;
            if (a < bestRms) { bestRms = a; best = i + 1; }
        }
        return Math.Clamp(best, 1, _frames.Count);
    }

    /// <summary>End of input ({"type":"end"}): flush everything buffered, splitting long buffers.</summary>
    public List<SpeechChunk> Flush()
    {
        var output = new List<SpeechChunk>();
        if (_partialFill > 0)
        {
            var f = new short[FrameSamples];
            Array.Copy(_partial, f, _partialFill);
            _partialFill = 0;
            if (_inSpeech) { float r = Rms(f); _frames.Add(f); _rms.Add(r); _voiced.Add(r >= _chunkThreshold); _pitched.Add(false); }
        }
        bool split = false;
        while (_frames.Count * FrameMs > MaxChunkMs)
        {
            int cut = SoftSplitPoint();
            Emit(cut, "end_split", output);
            RemoveFront(cut);
            split = true;
        }
        if (_frames.Count > 0) Emit(_frames.Count, split ? "end_split" : "end", output);
        ResetUtterance();
        _preRoll.Clear();
        return output;
    }

    public void Reset()
    {
        _partialFill = 0;
        _preRoll.Clear();
        ResetUtterance();
    }

    void RemoveFront(int n)
    {
        _frames.RemoveRange(0, n);
        _rms.RemoveRange(0, n);
        _voiced.RemoveRange(0, n);
        _pitched.RemoveRange(0, n);
    }

    void ResetUtterance()
    {
        _frames.Clear();
        _rms.Clear();
        _voiced.Clear();
        _pitched.Clear();
        _inSpeech = false;
        _silentFrames = 0;
    }

    void Emit(int frameCount, string reason, List<SpeechChunk> output)
    {
        if (frameCount <= 0) return;
        int voiced = 0, pitched = 0;
        float peak = 0;
        for (int i = 0; i < frameCount; i++)
        {
            if (_voiced[i]) voiced++;
            if (_pitched[i]) pitched++;
            peak = Math.Max(peak, _rms[i]);
        }
        int durationMs = frameCount * FrameMs, voicedMs = voiced * FrameMs;
        if (durationMs < MinChunkMs || voicedMs < MinVoicedMs || peak < _chunkThreshold * PeakFactor) return; // silence
        if (pitched * FrameMs < MinPitchedMs) return; // breath / clicks / knocks: no voice in it
        // Mostly unpitched sound with a little voice in it (coughs, sighs, keyboard + room noise): whisper turns
        // these into "아", "*쾌*" or "다음 영상에서 만나요". Real short words are pitched for most of their length.
        if (pitched * FrameMs < WeakPitchedMs && pitched < voiced * MinPitchedRatio) return;

        var samples = new short[frameCount * FrameSamples];
        for (int i = 0; i < frameCount; i++) Array.Copy(_frames[i], 0, samples, i * FrameSamples, FrameSamples);
        output.Add(new SpeechChunk(samples, reason, voicedMs, peak, _chunkThreshold, NoiseRms, pitched * FrameMs));
    }

    /// <summary>
    /// Voiced speech is periodic (vocal folds, 60–400 Hz): normalized autocorrelation over that lag range.
    /// One 20 ms frame covers one or more pitch periods only down to 50 Hz, so the window spans
    /// the frame plus the maximum lag inside the frame itself (lags up to 266 samples on 320).
    /// </summary>
    static bool IsPitched(short[] f)
    {
        const int minLag = SampleRate / 400, maxLag = SampleRate / 70; // 40..228
        int n = f.Length;
        double mean = 0;
        foreach (var s in f) mean += s;
        mean /= n;
        Span<float> x = stackalloc float[n];
        for (int i = 0; i < n; i++) x[i] = (float)(f[i] - mean);
        float best = 0;
        for (int lag = minLag; lag <= maxLag; lag++)
        {
            double num = 0, e1 = 0, e2 = 0;
            for (int i = 0; i + lag < n; i++) { num += x[i] * x[i + lag]; e1 += x[i] * x[i]; e2 += x[i + lag] * x[i + lag]; }
            if (e1 <= 0 || e2 <= 0) continue;
            float r = (float)(num / Math.Sqrt(e1 * e2));
            if (r > best) best = r;
        }
        return best >= PitchCorrelation;
    }

    static float Rms(short[] f)
    {
        double acc = 0;
        foreach (var s in f) acc += (double)s * s;
        return (float)(Math.Sqrt(acc / f.Length) / 32768.0);
    }
}
