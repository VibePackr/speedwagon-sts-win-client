using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SpeedwagonSts.Client.Core;

internal static class CredentialStore
{
    [DllImport(Native.Library)] static extern IntPtr sw_key_read(string target);
    [DllImport(Native.Library)] static extern int sw_key_write(string target, string? value);

    public static (string User, string Secret)? Read(string target)
    {
        var ptr = sw_key_read(target);
        if (ptr == IntPtr.Zero) return null;
        var pair = JsonSerializer.Deserialize<string[]>(Native.Read(ptr));
        return pair is { Length: 2 } ? (pair[0], pair[1]) : null;
    }

    public static byte[]? ReadBytes(string target) => Read(target) is { } pair ? Encoding.UTF8.GetBytes(pair.Secret) : null;
    public static void Write(string target, string user, byte[] value) => Write(target, user, Encoding.UTF8.GetString(value));
    public static void Write(string target, string user, string secret) => Save(target, JsonSerializer.Serialize(new[] { user, secret }));
    public static void Delete(string target) => Save(target, null);

    static void Save(string target, string? value)
    {
        int status = sw_key_write(target, value);
        if (status != 0) throw new InvalidOperationException($"Keychain · OSStatus {status}");
    }
}
