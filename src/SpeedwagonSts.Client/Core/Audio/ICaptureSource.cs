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
