// Adapted from the Supertonic C# example (https://github.com/supertone-inc/supertonic, MIT License).
// Model weights: Supertone Supertonic 2/3 (BigScience OpenRAIL-M).
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SpeedwagonSts.Client.Core.Local;

/// <summary>On-device text-to-speech (ONNX Runtime, CPU). Thread-safe: synthesis calls are serialized.</summary>
public sealed class SupertonicTts : IDisposable
{
    public static readonly string[] VoiceStyles = { "F1", "F2", "F3", "F4", "F5", "M1", "M2", "M3", "M4", "M5" };

    readonly InferenceSession _dp, _textEnc, _vectorEst, _vocoder;
    readonly Dictionary<int, long> _indexer = new();
    readonly Dictionary<string, (DenseTensor<float> Ttl, DenseTensor<float> Dp)> _styles = new();
    readonly string _dir;
    readonly int _baseChunkSize, _chunkCompressFactor, _latentDim;
    readonly object _lock = new();
    readonly Random _random = new();

    public int SampleRate { get; }

    public SupertonicTts(string modelDir, int threads)
    {
        _dir = modelDir;
        var onnx = Path.Combine(modelDir, "onnx");
        using (var cfg = JsonDocument.Parse(File.ReadAllText(Path.Combine(onnx, "tts.json"))))
        {
            var ae = cfg.RootElement.GetProperty("ae");
            var ttl = cfg.RootElement.GetProperty("ttl");
            SampleRate = ae.GetProperty("sample_rate").GetInt32();
            _baseChunkSize = ae.GetProperty("base_chunk_size").GetInt32();
            _chunkCompressFactor = ttl.GetProperty("chunk_compress_factor").GetInt32();
            _latentDim = ttl.GetProperty("latent_dim").GetInt32();
        }
        var indexer = JsonSerializer.Deserialize<long[]>(File.ReadAllText(Path.Combine(onnx, "unicode_indexer.json")))!;
        for (int i = 0; i < indexer.Length; i++) _indexer[i] = indexer[i];

        var opts = new SessionOptions
        {
            IntraOpNumThreads = Math.Max(1, threads),
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        _dp = new InferenceSession(Path.Combine(onnx, "duration_predictor.onnx"), opts);
        _textEnc = new InferenceSession(Path.Combine(onnx, "text_encoder.onnx"), opts);
        _vectorEst = new InferenceSession(Path.Combine(onnx, "vector_estimator.onnx"), opts);
        _vocoder = new InferenceSession(Path.Combine(onnx, "vocoder.onnx"), opts);
    }

    /// <summary>Synthesize one clause. Returns mono float samples at <see cref="SampleRate"/>.</summary>
    public float[] Synthesize(string text, string lang, string voice, int steps = 5, float speed = 1.05f)
    {
        lock (_lock)
        {
            var style = Style(voice);
            int maxLen = lang is "ko" or "ja" ? 120 : 300;
            var output = new List<float>();
            foreach (var piece in ChunkText(text, maxLen))
            {
                if (output.Count > 0) output.AddRange(new float[(int)(0.08f * SampleRate)]);
                output.AddRange(Infer(piece, lang, style, steps, speed));
            }
            return output.ToArray();
        }
    }

    (DenseTensor<float> Ttl, DenseTensor<float> Dp) Style(string voice)
    {
        if (!VoiceStyles.Contains(voice)) voice = "F1";
        if (_styles.TryGetValue(voice, out var s)) return s;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(_dir, "voice_styles", voice + ".json")));
        static DenseTensor<float> Load(JsonElement e)
        {
            var dims = e.GetProperty("dims").EnumerateArray().Select(x => x.GetInt32()).ToArray();
            var data = new List<float>();
            foreach (var a in e.GetProperty("data").EnumerateArray())
            foreach (var b in a.EnumerateArray())
            foreach (var c in b.EnumerateArray())
                data.Add(c.GetSingle());
            return new DenseTensor<float>(data.ToArray(), dims);
        }
        s = (Load(doc.RootElement.GetProperty("style_ttl")), Load(doc.RootElement.GetProperty("style_dp")));
        _styles[voice] = s;
        return s;
    }

    float[] Infer(string text, string lang, (DenseTensor<float> Ttl, DenseTensor<float> Dp) style, int steps, float speed)
    {
        var processed = Preprocess(text, lang);
        int len = processed.Length;
        var ids = new long[len];
        for (int i = 0; i < len; i++) ids[i] = _indexer.TryGetValue(processed[i], out var v) ? v : 0;
        var textIds = new DenseTensor<long>(ids, new[] { 1, len });
        var textMask = new DenseTensor<float>(Enumerable.Repeat(1f, len).ToArray(), new[] { 1, 1, len });

        float duration;
        using (var dpOut = _dp.Run(new[]
               {
                   NamedOnnxValue.CreateFromTensor("text_ids", textIds),
                   NamedOnnxValue.CreateFromTensor("style_dp", style.Dp),
                   NamedOnnxValue.CreateFromTensor("text_mask", textMask),
               }))
        {
            duration = dpOut.First(o => o.Name == "duration").AsTensor<float>().GetValue(0) / speed;
        }

        using var encOut = _textEnc.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor("text_ids", textIds),
            NamedOnnxValue.CreateFromTensor("style_ttl", style.Ttl),
            NamedOnnxValue.CreateFromTensor("text_mask", textMask),
        });
        var textEmb = encOut.First(o => o.Name == "text_emb").AsTensor<float>();

        long wavLen = (long)(duration * SampleRate);
        int chunk = _baseChunkSize * _chunkCompressFactor;
        int latentLen = (int)((wavLen + chunk - 1) / chunk);
        int latentDim = _latentDim * _chunkCompressFactor;
        // Single item: every latent frame is valid (mask = 1).
        var latentMask = new DenseTensor<float>(Enumerable.Repeat(1f, latentLen).ToArray(), new[] { 1, 1, latentLen });
        var xt = new float[latentDim * latentLen];
        for (int i = 0; i < xt.Length; i++)
        {
            double u1 = 1.0 - _random.NextDouble(), u2 = 1.0 - _random.NextDouble();
            xt[i] = (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        var totalStep = new DenseTensor<float>(new[] { (float)steps }, new[] { 1 });
        for (int step = 0; step < steps; step++)
        {
            using var vOut = _vectorEst.Run(new[]
            {
                NamedOnnxValue.CreateFromTensor("noisy_latent", new DenseTensor<float>(xt, new[] { 1, latentDim, latentLen })),
                NamedOnnxValue.CreateFromTensor("text_emb", textEmb),
                NamedOnnxValue.CreateFromTensor("style_ttl", style.Ttl),
                NamedOnnxValue.CreateFromTensor("text_mask", textMask),
                NamedOnnxValue.CreateFromTensor("latent_mask", latentMask),
                NamedOnnxValue.CreateFromTensor("total_step", totalStep),
                NamedOnnxValue.CreateFromTensor("current_step", new DenseTensor<float>(new[] { (float)step }, new[] { 1 })),
            });
            var denoised = vOut.First(o => o.Name == "denoised_latent").AsTensor<float>();
            xt = denoised.ToArray();
        }

        using var vocOut = _vocoder.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor("latent", new DenseTensor<float>(xt, new[] { 1, latentDim, latentLen })),
        });
        var wav = vocOut.First(o => o.Name == "wav_tts").AsTensor<float>().ToArray();
        return wav.Length > wavLen ? wav[..(int)wavLen] : wav;
    }

    static readonly (string, string)[] Replacements =
    {
        ("–", "-"), ("‑", "-"), ("—", "-"), ("_", " "), ("\u201C", "\""), ("\u201D", "\""), ("\u2018", "'"), ("\u2019", "'"),
        ("´", "'"), ("`", "'"), ("[", " "), ("]", " "), ("|", " "), ("/", " "), ("#", " "), ("→", " "), ("←", " "),
        ("@", " at "), ("e.g.,", "for example, "), ("i.e.,", "that is, "),
    };

    static string Preprocess(string text, string lang)
    {
        text = text.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.IsSurrogatePair(text, i) ? char.ConvertToUtf32(text, i++) : text[i];
            bool emoji = cp is >= 0x1F300 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF or >= 0x1F1E6 and <= 0x1F1FF;
            if (!emoji) sb.Append(char.ConvertFromUtf32(cp));
        }
        text = sb.ToString();
        foreach (var (a, b) in Replacements) text = text.Replace(a, b);
        text = Regex.Replace(text, @"[♥☆♡©\\]", "");
        text = Regex.Replace(text, @" ([,.!?;:'])", "$1");
        text = Regex.Replace(text, "\"{2,}", "\"");
        text = Regex.Replace(text, "'{2,}", "'");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        if (!Regex.IsMatch(text, @"[.!?;:,'""\u201C\u201D\u2018\u2019)\]}…。」』】〉》›»]$")) text += ".";
        return $"<{lang}>{text}</{lang}>";
    }

    static readonly Regex SentenceSplit = new(
        @"(?<!Mr\.|Mrs\.|Ms\.|Dr\.|Prof\.|Sr\.|Jr\.|Ph\.D\.|etc\.|e\.g\.|i\.e\.|vs\.|Inc\.|Ltd\.|Co\.|Corp\.|St\.|Ave\.|Blvd\.)(?<!\b[A-Z]\.)(?<=[.!?])\s+");

    static List<string> ChunkText(string text, int maxLen)
    {
        var chunks = new List<string>();
        string current = "";
        foreach (var s in SentenceSplit.Split(text.Trim()).Where(s => s.Length > 0))
        {
            if (current.Length + s.Length + 1 <= maxLen) current = current.Length == 0 ? s : current + " " + s;
            else { if (current.Length > 0) chunks.Add(current); current = s; }
        }
        if (current.Length > 0) chunks.Add(current);
        if (chunks.Count == 0) chunks.Add(text.Trim());
        return chunks;
    }

    /// <summary>16-bit PCM WAV bytes (what the playback queue consumes).</summary>
    public static byte[] ToWav(float[] samples, int sampleRate)
    {
        using var ms = new MemoryStream(44 + samples.Length * 2);
        using var w = new BinaryWriter(ms);
        int dataSize = samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + dataSize); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(sampleRate); w.Write(sampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataSize);
        foreach (var s in samples) w.Write((short)(Math.Clamp(s, -1f, 1f) * 32767));
        w.Flush();
        return ms.ToArray();
    }

    public void Dispose()
    {
        _dp.Dispose(); _textEnc.Dispose(); _vectorEst.Dispose(); _vocoder.Dispose();
    }
}
