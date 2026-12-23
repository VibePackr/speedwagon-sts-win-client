using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using NAudio.Wave;
using SpeedwagonSts.Client.Core.Local;

namespace SpeedwagonSts.Client.Core;

internal static class SmokeTests
{
    sealed class Progress : IProgress<LocalEngineInstaller.Progress>
    {
        public void Report(LocalEngineInstaller.Progress p)
        {
            if (p.Done == 0) Console.WriteLine($"{p.Index}/{p.Count} · {p.Component}");
        }
    }

    static void Check(bool pass, string detail)
    {
        if (!pass) throw new InvalidOperationException(detail);
    }

    public static async Task BasicAsync()
    {
        foreach (var phrase in new[] { "bigger.", "The weather over there.", "over there.", "The weather over there, bigger." })
            Check(LocalEngineHost.TranscriptLanguage(phrase, "ko") == "en", phrase);
        Check(LocalEngineHost.TranscriptLanguage("GitHub에서 확인할게요.", "ko") == "ko", "Mixed Korean");
        Check(LocalEngineHost.TranscriptLanguage("네.", "ko") == "ko", "Short Korean");
        var mic = new PipelineSettings();
        SpeakerGuard.Rendered(new byte[3840]);
        Check(!SpeakerGuard.Mute(mic, true), "Idle output muted capture");
        SpeakerGuard.Rendered(BitConverter.GetBytes(0.1f));
        Check(SpeakerGuard.Mute(mic, true), "Speaker leakage");
        Check(!SpeakerGuard.Mute(mic, false), "System capture muted");
        Check(!SpeakerGuard.Mute(new() { PreventSpeakerEcho = false }, true), "Headphone opt-out");
        await Task.Delay(480);
        Check(!SpeakerGuard.Mute(mic, true), "Microphone did not reopen");

        int frames = 0;
        var framer = new Pcm16kFramer(WaveFormat.CreateIeeeFloatWaveFormat(48000, 1));
        framer.FrameReady += (bytes, rms) => { Check(bytes.Length == 3200 && rms > 0, "PCM frame"); frames++; };
        var tone = Enumerable.Range(0, 960).Select(i => 0.1f * (float)Math.Sin(i * Math.PI / 48)).ToArray();
        var source = MemoryMarshal.AsBytes(tone.AsSpan()).ToArray();
        for (int i = 0; i < 51; i++) framer.Write(source, 0, source.Length);
        Check(frames == 10, "Resampling");
        using var options = new Microsoft.ML.OnnxRuntime.SessionOptions();
        Console.WriteLine($"PASS · language, microphone gate, PCM, ONNX · devices {AudioDeviceCatalog.Devices(DataFlow.Capture).Length} in / {AudioDeviceCatalog.Devices(DataFlow.Render).Length} out");
        await ServerAsync();
    }

    static async Task ServerAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        var settings = new PipelineSettings { SourceLang = "ko" };
        await using var session = new StsSession(new ServerApi($"http://127.0.0.1:{port}").WebSocketUri, settings.ToConfigMessage);
        session.Log += Console.WriteLine;
        Console.WriteLine("WebSocket mock: " + new ServerApi($"http://127.0.0.1:{port}").WebSocketUri);
        var received = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.AudioReceived += (meta, bytes) => received.TrySetResult(meta?.Int("chunk_index") == 1 && bytes.SequenceEqual(new byte[] { 7, 8 }));
        session.Start();
        var ctx = await server.GetContextAsync().WaitAsync(ct);
        using var socket = (await ctx.AcceptWebSocketAsync(null).WaitAsync(ct)).WebSocket;
        Task Send(string msg) => socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(msg)), WebSocketMessageType.Text, true, ct);
        var buf = new byte[8192];
        await Send("""{"type":"ready","session_id":"mock"}""");
        var config = await socket.ReceiveAsync(new ArraySegment<byte>(buf), ct);
        Check(JsonNode.DeepEquals(JsonNode.Parse(buf.AsSpan(0, config.Count)), settings.ToConfigMessage()), "Server config");
        Check(session.TrySendAudio(new byte[3200]), "WebSocket queue");
        var pcm = await socket.ReceiveAsync(new ArraySegment<byte>(buf), ct);
        Check(pcm.MessageType == WebSocketMessageType.Binary && pcm.Count == 3200, "WebSocket audio");
        await Send("""{"type":"audio_meta","chunk_index":1}""");
        await socket.SendAsync(new ArraySegment<byte>(new byte[] { 7, 8 }), WebSocketMessageType.Binary, true, ct);
        Check(await received.Task.WaitAsync(ct), "Audio metadata pairing");
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", ct);
        Console.WriteLine("PASS · local WebSocket ready, config, audio frame, audio_meta");
    }

    public static async Task LocalAsync(bool install)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var ct = timeout.Token;
        await using var host = new LocalEngineHost();
        host.Log += Console.WriteLine;
        if (install) await LocalEngineInstaller.InstallAsync(host.Settings, new Progress(), ct);
        var clock = Stopwatch.StartNew();
        await host.EnsureStartedAsync(3800, ct);
        Console.WriteLine($"Ready · {clock.Elapsed.TotalSeconds:F1} s");
        foreach (var (lang, phrase, target) in new[]
        {
            ("en", "The meeting starts at nine tomorrow morning.", "ko"),
            ("ko", "오늘 날씨가 아주 좋습니다.", "en"),
        })
        {
            var audio = host.Synthesize(phrase, lang, "F1").Wav;
            var floats = Mp3Decoder.DecodeMono(audio, 16000);
            var input = floats.Select(f => (short)Math.Clamp(f * 32767, -32768, 32767)).ToArray();
            var stt = await host.TranscribeAsync(input, lang, ct);
            Check(stt.Language == lang && !string.IsNullOrWhiteSpace(stt.Text), "Transcript");
            var translation = await host.TranslateAsync(stt.Text, target, _ => { }, ct);
            Check(!string.IsNullOrWhiteSpace(translation), "Empty translation");
            var speech = host.Synthesize(translation, target, "M1");
            Check(speech.DurationMs > 100, "Missing speech");
            Console.WriteLine($"{lang} {stt.Device} · {stt.Text} → {translation} · {speech.DurationMs} ms");
        }
        await FeedbackAsync(host, ct);
    }

    static async Task FeedbackAsync(LocalEngineHost host, CancellationToken ct)
    {
        var settings = new PipelineSettings { SourceLang = "ko", InputKind = InputKind.CaptureDevice };
        await using var session = new LocalSession(host, () => settings);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int filtered = 0, spoken = 0, translated = 0;
        session.StateChanged += state => { if (state == ConnectionState.Ready) ready.TrySetResult(); };
        session.MessageReceived += e =>
        {
            if (e.Str("reason") == "target_language") filtered++;
            if (e.Str("type") == "translation") translated++;
        };
        session.AudioReceived += (_, _) => spoken++;
        session.Start();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        foreach (var phrase in new[] { "The weather over there.", "Bigger.", "The weather over there." })
        {
            var wav = host.Synthesize(phrase, "en", "M1").Wav;
            var mono = Mp3Decoder.DecodeMono(wav, 16000);
            var samples = mono.Select(f => (short)Math.Clamp(f * 32767, -32768, 32767)).ToArray();
            var bytes = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
            foreach (var frame in bytes.Chunk(3200)) session.TrySendAudio(frame);
            session.TrySendAudio(new byte[32000]);
        }
        Check(await session.FlushAsync(TimeSpan.FromSeconds(30)), "Feedback flush");
        Console.WriteLine($"Korean mic · filtered {filtered}, translated {translated}, spoken {spoken}");
        Check(filtered >= 2 && translated == 0 && spoken == 0, "English feedback regression");

        var spokenPhrase = host.Synthesize("내일 아침에 회의를 시작합니다.", "ko", "F1").Wav;
        var utterance = Mp3Decoder.DecodeMono(spokenPhrase, 16000).Select(v => (short)Math.Clamp(v * 32767, -32768, 32767)).ToArray();
        foreach (var frame in MemoryMarshal.AsBytes(utterance.AsSpan()).ToArray().Chunk(3200)) session.TrySendAudio(frame);
        Check(await session.FlushAsync(TimeSpan.FromSeconds(30)), "One phrase timeout");
        Check(translated == 1 && spoken > 0, "Missing Korean phrase");
        Console.WriteLine($"PASS · Korean phrase · translated {translated}, spoken {spoken}");
    }
}
