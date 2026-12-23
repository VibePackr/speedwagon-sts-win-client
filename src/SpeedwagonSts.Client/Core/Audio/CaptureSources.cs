#if !MACOS
using SpeedwagonSts.Client.Resources;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
#endif
using NAudio.Wave;

namespace SpeedwagonSts.Client.Core;

public interface ICaptureSource : IDisposable
{
    string Description { get; }
    WaveFormat WaveFormat { get; }
    /// <summary>(buffer, byteCount) on the capture thread.</summary>
    event Action<byte[], int>? DataAvailable;
    event Action<Exception?>? Stopped;
    void Start();
    void Stop();
}

#if !MACOS
public static class CaptureSourceFactory
{
    public static async Task<ICaptureSource> CreateAsync(PipelineSettings s)
    {
        switch (s.InputKind)
        {
            case InputKind.CaptureDevice:
            {
                var dev = AudioDeviceCatalog.Open(s.InputDeviceId, DataFlow.Capture);
                return new WasapiSource(new WasapiCapture(dev, true, 50), dev.FriendlyName);
            }
            case InputKind.RenderLoopback:
            {
                var dev = AudioDeviceCatalog.Open(s.InputDeviceId, DataFlow.Render);
                return new WasapiSource(new WasapiLoopbackCapture(dev), string.Format(Strings.SourceLoopback, dev.FriendlyName));
            }
            case InputKind.AppAudio:
            {
                if (string.IsNullOrWhiteSpace(s.ProcessName)) throw new InvalidOperationException(Strings.SelectAppToCapture);
                var pid = AudioDeviceCatalog.ResolveProcessId(s.ProcessName)
                          ?? throw new InvalidOperationException(string.Format(Strings.ProcessNotRunning, s.ProcessName));
                return await ProcessLoopbackSource.CreateAsync(pid, include: true, string.Format(Strings.SourceAppAudio, s.ProcessName, pid));
            }
            case InputKind.SystemExceptSelf:
                return await ProcessLoopbackSource.CreateAsync(Environment.ProcessId, include: false, Strings.SourceSystemExceptSelf);
            default:
                throw new ArgumentOutOfRangeException(nameof(s));
        }
    }
}

sealed class WasapiSource : ICaptureSource
{
    readonly WasapiCapture _capture;

    public WasapiSource(WasapiCapture capture, string description)
    {
        _capture = capture;
        Description = description;
        _capture.DataAvailable += (_, e) => DataAvailable?.Invoke(e.Buffer, e.BytesRecorded);
        _capture.RecordingStopped += (_, e) => Stopped?.Invoke(e.Exception);
    }

    public string Description { get; }
    public WaveFormat WaveFormat => _capture.WaveFormat;
    public event Action<byte[], int>? DataAvailable;
    public event Action<Exception?>? Stopped;
    public void Start() => _capture.StartRecording();
    public void Stop() { try { _capture.StopRecording(); } catch { } }
    public void Dispose() => _capture.Dispose();
}

/// <summary>
/// WASAPI process loopback (Windows 10 2004+ / build 19041+): capture one app's audio tree,
/// or everything except a given process tree. "Everything except this client" lets the
/// "remote → me" direction hear the meeting without re-capturing our own TTS output.
/// </summary>
sealed class ProcessLoopbackSource : ICaptureSource
{
    const string VirtualAudioDeviceProcessLoopback = "VAD\\Process_Loopback";
    static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");

    readonly AudioClient _client;
    readonly AudioCaptureClient _captureClient;
    readonly EventWaitHandle _event = new(false, EventResetMode.AutoReset);
    Thread? _thread;
    volatile bool _running;

    public string Description { get; }
    public WaveFormat WaveFormat { get; }
    public event Action<byte[], int>? DataAvailable;
    public event Action<Exception?>? Stopped;

    ProcessLoopbackSource(AudioClient client, WaveFormat format, string description)
    {
        _client = client;
        WaveFormat = format;
        Description = description;
        _client.Initialize(AudioClientShareMode.Shared,
            AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback |
            AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
            200 * 10_000, 0, format, Guid.Empty);
        _client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle());
        _captureClient = _client.AudioCaptureClient;
    }

    public static bool IsSupported => Environment.OSVersion.Version.Build >= 19041;

    public static async Task<ICaptureSource> CreateAsync(int processId, bool include, string description)
    {
        if (!IsSupported) throw new PlatformNotSupportedException(Strings.ProcessLoopbackNeedsWin10);
        // The process-loopback IAudioClient has no proxy for STA apartments: every call on it must come
        // from an MTA thread (thread pool / our capture thread), never from the WinForms UI thread.
        var audioClient = await Task.Run(() => ActivateAsync(processId, include)).ConfigureAwait(false);
        // AUTOCONVERTPCM lets us ask for the server's native format directly: 16 kHz mono 16-bit.
        return await Task.Run(() => new ProcessLoopbackSource(
            new AudioClient(audioClient), new WaveFormat(Pcm16kFramer.TargetRate, 16, 1), description)).ConfigureAwait(false);
    }

    static async Task<IAudioClient> ActivateAsync(int processId, bool include)
    {
        var p = new AudioClientActivationParamsNative
        {
            ActivationType = 1, // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            TargetProcessId = (uint)processId,
            ProcessLoopbackMode = include ? 0 : 1, // INCLUDE_TARGET_PROCESS_TREE : EXCLUDE_TARGET_PROCESS_TREE
        };
        int paramsSize = Marshal.SizeOf<AudioClientActivationParamsNative>();
        IntPtr pParams = Marshal.AllocHGlobal(paramsSize);
        IntPtr pVariant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariantBlob>());
        try
        {
            Marshal.StructureToPtr(p, pParams, false);
            Marshal.StructureToPtr(new PropVariantBlob { vt = 65 /* VT_BLOB */, cbSize = (uint)paramsSize, pBlobData = pParams }, pVariant, false);

            var handler = new ActivationHandler();
            ActivateAudioInterfaceAsync(VirtualAudioDeviceProcessLoopback, IID_IAudioClient, pVariant, handler, out var op);
            try
            {
                var timeout = Task.Delay(TimeSpan.FromSeconds(5));
                if (await Task.WhenAny(handler.Result.Task, timeout).ConfigureAwait(false) == timeout)
                    throw new TimeoutException(Strings.ProcessLoopbackTimeout);
                return await handler.Result.Task.ConfigureAwait(false);
            }
            finally
            {
                Marshal.ReleaseComObject(op);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(pVariant);
            Marshal.FreeHGlobal(pParams);
        }
    }

    public void Start()
    {
        if (_running || _thread != null) return;
        _running = true;
        _thread = new Thread(CaptureLoop) { IsBackground = true, Name = "ProcessLoopbackCapture", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    void CaptureLoop()
    {
        Exception? error = null;
        var buffer = new byte[WaveFormat.AverageBytesPerSecond / 2];
        try
        {
            _client.Start();
            while (_running)
            {
                _event.WaitOne(100);
                int packet;
                while (_running && (packet = _captureClient.GetNextPacketSize()) > 0)
                {
                    var ptr = _captureClient.GetBuffer(out int frames, out var flags);
                    int bytes = frames * WaveFormat.BlockAlign;
                    if (buffer.Length < bytes) buffer = new byte[bytes];
                    if ((flags & AudioClientBufferFlags.Silent) != 0) Array.Clear(buffer, 0, bytes);
                    else Marshal.Copy(ptr, buffer, 0, bytes);
                    _captureClient.ReleaseBuffer(frames);
                    if (bytes > 0) DataAvailable?.Invoke(buffer, bytes);
                }
            }
        }
        catch (Exception ex) { error = ex; }
        finally
        {
            try { _client.Stop(); } catch { }
            ReleaseCom();
            Stopped?.Invoke(error);
        }
    }

    int _released;

    void ReleaseCom()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0) return;
        try { _captureClient.Dispose(); } catch { }
        try { _client.Dispose(); } catch { }
    }

    public void Stop()
    {
        _running = false;
        if (_thread != null && Thread.CurrentThread != _thread) _thread.Join(1000);
    }

    public void Dispose()
    {
        Stop();
        if (_thread == null) Task.Run(ReleaseCom).Wait(1000); // never started: release on an MTA thread
        _event.Dispose();
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    [StructLayout(LayoutKind.Sequential)]
    struct AudioClientActivationParamsNative
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariantBlob
    {
        public ushort vt;
        public ushort wReserved1, wReserved2, wReserved3;
        public uint cbSize;
        public IntPtr pBlobData;
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { }

    sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly TaskCompletionSource<IAudioClient> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op)
        {
            try
            {
                op.GetActivateResult(out int hr, out object iface);
                if (hr != 0) Result.TrySetException(Marshal.GetExceptionForHR(hr) ?? new COMException(Strings.ActivationFailed, hr));
                else Result.TrySetResult((IAudioClient)iface);
            }
            catch (Exception ex) { Result.TrySetException(ex); }
        }
    }
}
#endif
