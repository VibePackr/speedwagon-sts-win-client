using SpeedwagonSts.Client.Resources;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;

namespace SpeedwagonSts.Client.Core;

/// <summary>
/// Cloudflare Access credentials for the speedwagon-sts server, sent on every HTTP request and on the WebSocket
/// upgrade, and only to <see cref="Host"/> over TLS: never to another host, and redirects are never followed
/// (a 302 to *.cloudflareaccess.com means the credentials are missing or wrong). Two kinds:
///  • user sign-in (normal use): the application token from <see cref="AccessLogin"/> (browser sign-in), sent as
///    <c>cf-access-token</c> and kept in Windows Credential Manager until it expires;
///  • service token (automation): <c>CF-Access-Client-Id</c> / <c>CF-Access-Client-Secret</c>, kept in Windows
///    Credential Manager (never in settings.json or diagnostics), or the environment variables
///    CF_ACCESS_CLIENT_ID / CF_ACCESS_CLIENT_SECRET.
/// Secrets and tokens are never logged or shown.
/// </summary>
public sealed class CloudflareAccess
{
    public const string Host = "speedwagon-sts.catswords.net";
    const string CredentialTarget = "SpeedwagonSts/CloudflareAccess/" + Host;
    const string UserTokenTarget = "SpeedwagonSts/CloudflareAccess/" + Host + "/user";
    public const string IdHeader = "CF-Access-Client-Id";
    public const string SecretHeader = "CF-Access-Client-Secret";
    public const string TokenHeader = "cf-access-token";

    public string ClientId { get; }
    readonly string _secret;
    readonly string? _userToken;
    /// <summary>"로그인", "저장됨" (Credential Manager) or "환경 변수".</summary>
    public string Source { get; }
    public bool IsUser => _userToken != null;
    /// <summary>Signed-in user's email (user sign-in only).</summary>
    public string? Email => _userToken != null ? Jwt.Email(_userToken) : null;
    public DateTimeOffset? Expires => _userToken != null ? Jwt.Expires(_userToken) : null;

    CloudflareAccess(string id, string secret, string source) { ClientId = id; _secret = secret; Source = source; }
    CloudflareAccess(string userToken) { ClientId = ""; _secret = ""; _userToken = userToken; Source = Strings.SourceSignIn; }

    public static CloudflareAccess FromUserToken(string token) => new(token);

    /// <summary>The saved service token, else the environment variables, else null.</summary>
    public static CloudflareAccess? LoadServiceToken()
    {
        if (CredentialStore.Read(CredentialTarget) is { } saved && saved.User.Length > 0 && saved.Secret.Length > 0)
            return new CloudflareAccess(saved.User, saved.Secret, Strings.SourceSaved);
        var envId = Environment.GetEnvironmentVariable("CF_ACCESS_CLIENT_ID")?.Trim();
        var envSecret = Environment.GetEnvironmentVariable("CF_ACCESS_CLIENT_SECRET")?.Trim();
        if (!string.IsNullOrEmpty(envId) && !string.IsNullOrEmpty(envSecret))
            return new CloudflareAccess(envId, envSecret, Strings.SourceEnvironment);
        return null;
    }

    public static bool HasSaved => CredentialStore.Read(CredentialTarget) != null;
    /// <summary>The saved Client ID (not secret) for showing in the settings dialog.</summary>
    public static string? SavedClientId => CredentialStore.Read(CredentialTarget)?.User;

    public static void Save(string clientId, string secret) => CredentialStore.Write(CredentialTarget, clientId.Trim(), secret.Trim());
    public static void Delete() => CredentialStore.Delete(CredentialTarget);

    public static string? ReadUserToken() => CredentialStore.ReadBytes(UserTokenTarget) is { } b ? Encoding.UTF8.GetString(b) : null;
    /// <summary>Keep the sign-in across restarts. A token too large for Credential Manager (2560 bytes) stays in memory only.</summary>
    public static void SaveUserToken(string token)
    {
        try { CredentialStore.Write(UserTokenTarget, Jwt.Email(token) ?? "user", Encoding.UTF8.GetBytes(token)); }
        catch (InvalidOperationException) { }
    }
    public static void DeleteUserToken() => CredentialStore.Delete(UserTokenTarget);

    /// <summary>Headers go only to the Access-protected host over TLS.</summary>
    public static bool AppliesTo(Uri uri) =>
        string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase) && uri.Scheme is "https" or "wss";

    public void Apply(HttpRequestMessage req)
    {
        if (req.RequestUri == null || !AppliesTo(req.RequestUri)) return;
        if (_userToken != null) { req.Headers.TryAddWithoutValidation(TokenHeader, _userToken); return; }
        req.Headers.TryAddWithoutValidation(IdHeader, ClientId);
        req.Headers.TryAddWithoutValidation(SecretHeader, _secret);
    }

    public void Apply(ClientWebSocketOptions options, Uri uri)
    {
        if (!AppliesTo(uri)) return;
        if (_userToken != null) { options.SetRequestHeader(TokenHeader, _userToken); return; }
        options.SetRequestHeader(IdHeader, ClientId);
        options.SetRequestHeader(SecretHeader, _secret);
    }

    /// <summary>A clear message for an Access rejection, or null if the response is not one.</summary>
    public static string? AuthFailure(HttpStatusCode status, Uri? location, CloudflareAccess? access)
    {
        bool toLogin = location?.Host.EndsWith(".cloudflareaccess.com", StringComparison.OrdinalIgnoreCase) == true;
        int code = (int)status;
        if (!(code is 401 or 403 || (code is 301 or 302 or 303 or 307 or 308 && (toLogin || location == null)))) return null;
        return Explain($"HTTP {code}", access);
    }

    /// <summary>WebSocket closed by the origin's own Access check (code 1008, policy violation).</summary>
    public static string AuthClosed(CloudflareAccess? access) => Explain("WebSocket 1008", access);

    static string Explain(string what, CloudflareAccess? access) => access switch
    {
        null => string.Format(Strings.AccessAuthRequired, what),
        { IsUser: true } => string.Format(Strings.AccessAuthFailedUser, what),
        _ => string.Format(Strings.AccessAuthFailedToken, what),
    };

#if !MACOS
    /// <summary>Generic credentials in Windows Credential Manager (CRED_TYPE_GENERIC, per user, local machine only).</summary>
    static class CredentialStore
    {
        public static (string User, string Secret)? Read(string target)
        {
            if (!CredRead(target, 1, 0, out var ptr)) return null;
            try
            {
                var c = Marshal.PtrToStructure<CREDENTIAL>(ptr);
                var secret = c.CredentialBlobSize > 0 ? Marshal.PtrToStringUni(c.CredentialBlob, (int)c.CredentialBlobSize / 2) : "";
                return (c.UserName ?? "", secret);
            }
            finally { CredFree(ptr); }
        }

        public static byte[]? ReadBytes(string target)
        {
            if (!CredRead(target, 1, 0, out var ptr)) return null;
            try
            {
                var c = Marshal.PtrToStructure<CREDENTIAL>(ptr);
                var b = new byte[c.CredentialBlobSize];
                if (b.Length > 0) Marshal.Copy(c.CredentialBlob, b, 0, b.Length);
                return b;
            }
            finally { CredFree(ptr); }
        }

        public static void Write(string target, string user, string secret) => Write(target, user, Encoding.Unicode.GetBytes(secret));

        public static void Write(string target, string user, byte[] blob)
        {
            var mem = Marshal.AllocHGlobal(blob.Length);
            try
            {
                Marshal.Copy(blob, 0, mem, blob.Length);
                var c = new CREDENTIAL
                {
                    Type = 1, TargetName = target, UserName = user, Persist = 2 /* LOCAL_MACHINE: this user, not roamed */,
                    CredentialBlob = mem, CredentialBlobSize = (uint)blob.Length, Comment = "Speedwagon STS Cloudflare Access",
                };
                if (!CredWrite(ref c, 0)) throw new InvalidOperationException(string.Format(Strings.CredentialSaveFailed, Marshal.GetLastWin32Error()));
            }
            finally
            {
                Marshal.Copy(new byte[blob.Length], 0, mem, blob.Length);
                Marshal.FreeHGlobal(mem);
            }
        }

        public static void Delete(string target) => CredDelete(target, 1, 0);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDENTIAL
        {
            public uint Flags, Type;
            public string TargetName, Comment;
            public long LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes;
            public string? TargetAlias, UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref CREDENTIAL credential, uint flags);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, uint type, uint flags);
        [DllImport("advapi32.dll")]
        static extern void CredFree(IntPtr buffer);
    }
#endif
}
