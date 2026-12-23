using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SpeedwagonSts.Client.Core.Local;

namespace SpeedwagonSts.Client.Core;

// Read visible captions with an installed system voice. Playback goes through the same
// guarded Core Audio path as live translation, never the meeting's virtual cable.
internal static class MacSpeech
{
    delegate void Complete(int token, IntPtr samples, int count, int rate);
    [DllImport(Native.Library)] static extern void sw_read(int token, string text, string lang, Complete callback);
    [DllImport(Native.Library)] static extern void sw_cancel_read(int token);
    static readonly ConcurrentDictionary<int, TaskCompletionSource<byte[]>> Pending = [];
    static readonly Complete Done = Finish;

    public static async Task<byte[]> Render(string text, string language, CancellationToken ct)
    {
        int id = Native.NextToken();
        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Pending[id] = result;
        try
        {
            sw_read(id, text, language, Done);
            return await result.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
        }
        finally
        {
            Pending.TryRemove(id, out _);
            sw_cancel_read(id);
        }
    }

    static void Finish(int token, IntPtr samples, int count, int rate)
    {
        if (!Pending.TryRemove(token, out var result)) return;
        if (count <= 0 || samples == IntPtr.Zero || rate <= 0)
        {
            result.TrySetException(new InvalidOperationException("macOS 음성을 확인하세요. No installed voice available."));
            return;
        }
        var audio = new float[count];
        Marshal.Copy(samples, audio, 0, count);
        result.TrySetResult(SupertonicTts.ToWav(audio, rate));
    }
}
