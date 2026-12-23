using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
using SpeedwagonSts.Client.Resources;

namespace SpeedwagonSts.Client.Core;

// Keep the same lifetime as the Windows WaveStream while sharing the
// channel mixing, resampling and trimming code in Mp3Decoder.
internal sealed class MacClipReader(ISampleProvider samples, IDisposable decoder) : IDisposable
{
    public static MacClipReader Open(Stream stream, bool wav)
    {
        if (wav)
        {
            var reader = new WaveFileReader(stream);
            return new MacClipReader(reader.ToSampleProvider(), reader);
        }
        var file = new NLayer.MpegFile(stream);
        return new MacClipReader(new MpegSamples(file), file);
    }

    public ISampleProvider ToSampleProvider() => samples;
    public void Dispose() => decoder.Dispose();

    sealed class MpegSamples(NLayer.MpegFile file) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(file.SampleRate, file.Channels);
        public int Read(float[] buffer, int offset, int count) => file.ReadSamples(buffer, offset, count);
    }
}

internal static class Native
{
    public const string Library = "SpeedwagonMac";
    internal delegate void AudioCallback(int token, IntPtr buffer, int count);

    [DllImport(Library)] internal static extern IntPtr sw_devices(int input);
    [DllImport(Library)] internal static extern IntPtr sw_start(int token, string kind, string id, AudioCallback callback, out IntPtr handle);
    [DllImport(Library)] internal static extern void sw_stop(IntPtr handle);
    [DllImport(Library)] internal static extern void sw_free(IntPtr value);

    public static string Read(IntPtr value)
    {
        try { return Marshal.PtrToStringUTF8(value) ?? ""; }
        finally { sw_free(value); }
    }

    static int _token;
    public static int NextToken() => Interlocked.Increment(ref _token);
}

public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault, bool Personal);
internal enum DataFlow { Capture, Render }

internal static class AudioDeviceCatalog
{
    public static AudioDeviceInfo[] Devices(DataFlow flow) =>
        JsonSerializer.Deserialize<AudioDeviceInfo[]>(Native.Read(Native.sw_devices(flow == DataFlow.Capture ? 1 : 0))) ?? [];

    public static AudioDeviceInfo Open(string? id, DataFlow flow) =>
        Devices(flow).FirstOrDefault(d => string.IsNullOrEmpty(id) ? d.IsDefault : d.Id == id)
        ?? throw new InvalidOperationException($"Core Audio · {flow} · {id ?? "Default"} · unavailable");

    public static bool IsVirtualCable(string name) =>
        new[] { "BlackHole", "Loopback", "VB-Audio", "VB-Cable", "CABLE Input", "CABLE Output", "Soundflower" }
            .Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

    public static AudioDeviceInfo PersonalOutput(string? monitor) =>
        Devices(DataFlow.Render).Where(d => d.Personal && !IsVirtualCable(d.Name))
            .OrderByDescending(d => d.Id == monitor).ThenByDescending(d => d.IsDefault).FirstOrDefault()
        ?? throw new InvalidOperationException("스피커 또는 헤드폰을 연결하세요. Connect a local speaker or headphones.");

    public static AudioDeviceInfo? FindVirtualCableInput() =>
        Devices(DataFlow.Render).FirstOrDefault(d => IsVirtualCable(d.Name));
}

// All physical outputs participate, including the monitor and voice preview. Mark only
// rendered audio so a long queue or an idle player never holds the microphone closed.
internal static class SpeakerGuard
{
    const int TailMs = 400; // 60 ms of AudioQueue buffering plus room reverberation
    static long _lastSound = -TailMs;

    public static void Rendered(ReadOnlySpan<byte> pcm)
    {
        foreach (var sample in MemoryMarshal.Cast<byte, float>(pcm))
            if (Math.Abs(sample) > 0.0001f)
            {
                Volatile.Write(ref _lastSound, Environment.TickCount64);
                return;
            }
    }

    public static bool Mute(PipelineSettings s, bool microphone) =>
        microphone && s.PreventSpeakerEcho && Environment.TickCount64 - Volatile.Read(ref _lastSound) < TailMs;
}

internal sealed class MacOutput : IDisposable
{
    static readonly ConcurrentDictionary<int, MacOutput> Active = new();
    static readonly Native.AudioCallback Fill = Render;
    readonly int _token = Native.NextToken();
    readonly ClipQueueProvider _provider;
    readonly bool _audible;
    readonly byte[] _buffer = new byte[48000 * sizeof(float) / 10];
    IntPtr _handle;

    public MacOutput(AudioDeviceInfo device, ClipQueueProvider provider)
    {
        _provider = provider;
        _audible = !AudioDeviceCatalog.IsVirtualCable(device.Name);
        Active[_token] = this;
        var error = Native.sw_start(_token, "Output", device.Id, Fill, out _handle);
        if (error == IntPtr.Zero) return;
        Active.TryRemove(_token, out _);
        throw new InvalidOperationException(Native.Read(error));
    }

    static void Render(int token, IntPtr buffer, int count)
    {
        if (!Active.TryGetValue(token, out var o) || count > o._buffer.Length) return;
        o._provider.Read(o._buffer, 0, count);
        if (o._audible) SpeakerGuard.Rendered(o._buffer.AsSpan(0, count));
        Marshal.Copy(o._buffer, 0, buffer, count);
    }

    public void Stop()
    {
        Active.TryRemove(_token, out _);
        var handle = Interlocked.Exchange(ref _handle, IntPtr.Zero);
        if (handle != IntPtr.Zero) Native.sw_stop(handle);
    }

    public void Dispose() => Stop();
}

internal static class CaptureSourceFactory
{
    public static Task<ICaptureSource> CreateAsync(PipelineSettings settings)
    {
        var id = settings.ProcessName ?? "";
        var name = Strings.SourceSystemExceptSelf;
        switch (settings.InputKind)
        {
            case InputKind.CaptureDevice:
                var device = AudioDeviceCatalog.Open(settings.InputDeviceId, DataFlow.Capture);
                (id, name) = (device.Id, device.Name);
                break;
            case InputKind.AppAudio:
                if (id.Length == 0) throw new InvalidOperationException(Strings.SelectAppToCapture);
                name = id;
                break;
            case InputKind.SystemExceptSelf: break;
            default: throw new NotSupportedException(settings.InputKind.ToString());
        }
        return Task.FromResult<ICaptureSource>(new MacCaptureSource(settings.InputKind.ToString(), id, name));
    }
}

internal sealed class MacCaptureSource(string kind, string id, string description) : ICaptureSource
{
    // Token lookup lets late ScreenCaptureKit callbacks safely drop data after stop.
    static readonly ConcurrentDictionary<int, MacCaptureSource> Active = new();
    static readonly Native.AudioCallback Receive = Read;
    readonly int _token = Native.NextToken();
    IntPtr _handle;
    public string Description => description;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);
    public event Action<byte[], int>? DataAvailable;
    public event Action<Exception?>? Stopped;

    public void Start()
    {
        Active[_token] = this;
        var error = Native.sw_start(_token, kind, id, Receive, out _handle);
        if (error == IntPtr.Zero) return;
        Active.TryRemove(_token, out _);
        throw new InvalidOperationException(Native.Read(error));
    }

    static void Read(int token, IntPtr data, int count)
    {
        if (!Active.TryGetValue(token, out var source)) return;
        try
        {
            if (count < 0) throw new IOException(Marshal.PtrToStringUTF8(data));
            var samples = new byte[count];
            Marshal.Copy(data, samples, 0, count);
            source.DataAvailable?.Invoke(samples, count);
        }
        catch (Exception e) { source.Stopped?.Invoke(e); }
    }

    public void Stop()
    {
        Active.TryRemove(_token, out _);
        var handle = Interlocked.Exchange(ref _handle, IntPtr.Zero);
        if (handle != IntPtr.Zero) Native.sw_stop(handle);
    }

    public void Dispose() => Stop();
}
