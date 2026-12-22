using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace SpeedwagonSts.Client.Core;

public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault)
{
    public bool IsVirtualCable => AudioDeviceCatalog.IsVirtualCable(Name);
}

public sealed record AudioAppInfo(string ProcessName, string Title, bool HasAudioSession);

public static class AudioDeviceCatalog
{
    public static List<AudioDeviceInfo> CaptureDevices() => List(DataFlow.Capture);
    public static List<AudioDeviceInfo> RenderDevices() => List(DataFlow.Render);

    static List<AudioDeviceInfo> List(DataFlow flow)
    {
        var list = new List<AudioDeviceInfo>();
        using var en = new MMDeviceEnumerator();
        string? defId = null;
        try
        {
            if (en.HasDefaultAudioEndpoint(flow, Role.Multimedia))
                defId = en.GetDefaultAudioEndpoint(flow, Role.Multimedia).ID;
        }
        catch { }
        foreach (var d in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            try { list.Add(new AudioDeviceInfo(d.ID, d.FriendlyName, d.ID == defId)); }
            catch { }
            finally { d.Dispose(); }
        }
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    /// <summary>Open a device by ID, or the default endpoint if id is null/empty or missing.</summary>
    public static MMDevice Open(string? id, DataFlow flow)
    {
        using var en = new MMDeviceEnumerator();
        if (!string.IsNullOrEmpty(id))
        {
            try { return en.GetDevice(id); }
            catch { /* unplugged: fall back to default */ }
        }
        return en.GetDefaultAudioEndpoint(flow, flow == DataFlow.Capture ? Role.Communications : Role.Multimedia);
    }

    public static bool IsVirtualCable(string name) =>
        name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase);

    /// <summary>"CABLE Input (VB-Audio Virtual Cable)" — the playback side other apps can record from.</summary>
    public static AudioDeviceInfo? FindVirtualCableInput()
    {
        try
        {
            var render = RenderDevices();
            return render.FirstOrDefault(d => d.Name.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase))
                   ?? render.FirstOrDefault(d => d.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase) &&
                                                 d.Name.Contains("Input", StringComparison.OrdinalIgnoreCase));
        }
        catch { return null; }
    }

    /// <summary>
    /// Identifies one VB-Audio cable: "CABLE Input (VB-Audio Virtual Cable)" and
    /// "CABLE Output (VB-Audio Virtual Cable)" share the key "VB-Audio Virtual Cable".
    /// </summary>
    public static string? CableKey(string? deviceName)
    {
        if (deviceName == null || !IsVirtualCable(deviceName)) return null;
        int open = deviceName.IndexOf('('), close = deviceName.LastIndexOf(')');
        var key = open >= 0 && close > open ? deviceName[(open + 1)..close] : deviceName;
        return key.Trim();
    }

    /// <summary>Applications for process-loopback capture; those with an active audio session first.</summary>
    public static List<AudioAppInfo> AudioApps()
    {
        var withAudio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                try
                {
                    var sessions = d.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var pid = (int)sessions[i].GetProcessID;
                        if (pid == 0) continue;
                        try { withAudio.Add(Process.GetProcessById(pid).ProcessName); } catch { }
                    }
                }
                catch { }
                finally { d.Dispose(); }
            }
        }
        catch { }

        var self = Process.GetCurrentProcess().ProcessName;
        var apps = new Dictionary<string, AudioAppInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.ProcessName.Equals(self, StringComparison.OrdinalIgnoreCase)) continue;
                bool audio = withAudio.Contains(p.ProcessName);
                string title = p.MainWindowHandle != IntPtr.Zero ? p.MainWindowTitle : "";
                if (!audio && title.Length == 0) continue;
                if (!apps.TryGetValue(p.ProcessName, out var existing) || (existing.Title.Length == 0 && title.Length > 0))
                    apps[p.ProcessName] = new AudioAppInfo(p.ProcessName, title, audio);
            }
            catch { }
            finally { p.Dispose(); }
        }
        return apps.Values.OrderByDescending(a => a.HasAudioSession).ThenBy(a => a.ProcessName).ToList();
    }

    /// <summary>Pick the root process of an app (earliest started) so "include tree" covers its children.</summary>
    public static int? ResolveProcessId(string processName)
    {
        var procs = Process.GetProcessesByName(processName);
        try
        {
            return procs
                .Select(p => { try { return (p.Id, Start: p.StartTime); } catch { return (p.Id, Start: DateTime.MaxValue); } })
                .OrderBy(x => x.Start)
                .Select(x => (int?)x.Id)
                .FirstOrDefault();
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }
}
