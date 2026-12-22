namespace SpeedwagonSts.Client.Core;

/// <summary>
/// WSOLA time-scale modification: changes speaking rate without changing pitch.
/// Used on top of the TTS model's own rate control when speech must go faster than the model handles well.
/// </summary>
public static class TimeStretch
{
    /// <param name="samples">Mono samples.</param>
    /// <param name="rate">Sample rate.</param>
    /// <param name="factor">&gt; 1 makes the result shorter (faster): output length ≈ input / factor.</param>
    public static float[] Speedup(float[] samples, int rate, double factor)
    {
        if (factor <= 1.001 || samples.Length < rate / 10) return samples;
        int frame = rate * 30 / 1000;          // 30 ms windows
        int hopOut = frame / 2;                // 50 % overlap on the output side
        int hopIn = (int)Math.Round(hopOut * factor);
        int search = rate * 8 / 1000;          // ±8 ms alignment search
        var window = new float[frame];
        for (int i = 0; i < frame; i++) window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / frame);

        int outLen = (int)(samples.Length / factor) + frame * 2;
        var output = new float[outLen];
        var norm = new float[outLen];
        int inPos = 0, outPos = 0, prevIn = 0;
        bool first = true;
        while (inPos + frame + search < samples.Length && outPos + frame < outLen)
        {
            int best = 0;
            if (!first)
            {
                // Pick the offset whose frame best continues the previously copied one (natural next segment).
                int natural = prevIn + hopOut;
                double bestScore = double.NegativeInfinity;
                for (int d = -search; d <= search; d += 2)
                {
                    int cand = inPos + d;
                    if (cand < 0 || cand + frame >= samples.Length || natural + frame >= samples.Length) continue;
                    double s = 0;
                    for (int i = 0; i < frame; i += 2) s += samples[cand + i] * samples[natural + i];
                    if (s > bestScore) { bestScore = s; best = d; }
                }
            }
            int src = Math.Clamp(inPos + best, 0, samples.Length - frame - 1);
            for (int i = 0; i < frame; i++)
            {
                output[outPos + i] += samples[src + i] * window[i];
                norm[outPos + i] += window[i];
            }
            prevIn = src;
            first = false;
            inPos += hopIn;
            outPos += hopOut;
        }
        int len = Math.Min(outPos + frame, outLen);
        var result = new float[len];
        for (int i = 0; i < len; i++) result[i] = norm[i] > 1e-3f ? output[i] / norm[i] : 0;
        return result;
    }
}
