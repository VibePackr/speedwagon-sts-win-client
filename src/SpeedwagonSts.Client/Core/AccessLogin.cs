using System.Diagnostics;
using System.Text.Json.Nodes;
using NaCl;

namespace SpeedwagonSts.Client.Core;

/// <summary>
/// User sign-in to Cloudflare Access with the default browser and plain HTTPS: the same flow as
/// <c>cloudflared access login</c> (token/transfer.go), without cloudflared.
///  1. Look up the application's AUD (HEAD with <c>cf-access-metadata-request</c>; no redirects).
///  2. Make a one-off X25519 key pair and open <c>https://host/cdn-cgi/access/cli?token=&lt;public key&gt;&amp;aud=…</c> in the
///     browser. The user signs in there (one-time PIN, Microsoft Entra ID, …).
///  3. Poll Cloudflare's transfer service <c>login.cloudflareaccess.org/transfer/&lt;public key&gt;</c>: it returns the tokens
///     sealed for our key (NaCl box), so they are useless to anyone else who sees the response.
/// The application token goes in the <c>cf-access-token</c> header. It is kept in Windows Credential Manager until
/// it expires (the app's session duration), so restarts within that time need no browser.
/// Needs no change to the Access application.
/// </summary>
public static class AccessLogin
{
    const string TransferStore = "https://login.cloudflareaccess.org/transfer/";
    /// <summary>speedwagon-sts application AUD, used if the metadata lookup fails (not a secret).</summary>
    const string KnownAud = "b90369dcefcede34f1573757936579c82cd81f50acd61e5fbcf2e7c8926bac5a";
    static readonly Uri AppUri = new("https://" + CloudflareAccess.Host + "/");
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(70), // the transfer service holds each poll open for a while
        DefaultRequestHeaders = { { "User-Agent", "SpeedwagonSts-Client" } },
    };

    /// <summary>The saved token if it is still valid for at least a minute.</summary>
    public static string? SavedToken()
    {
        var token = CloudflareAccess.ReadUserToken();
        if (token != null && Jwt.IsValid(token)) return token;
        if (token != null) CloudflareAccess.DeleteUserToken();
        return null;
    }

    public static void Logout() => CloudflareAccess.DeleteUserToken();

    /// <summary>Sign in in the default browser. <paramref name="status"/> gets progress text. Returns the application token.</summary>
    public static async Task<string> LoginAsync(Action<string> status, CancellationToken ct)
    {
        status("Cloudflare Access 확인 중…");
        var aud = await FetchAudAsync(ct) ?? KnownAud;
        var (secretKey, publicKey) = Curve25519XSalsa20Poly1305.KeyPair();
        var key = Convert.ToBase64String(publicKey).Replace('+', '-').Replace('/', '_'); // Go base64.URLEncoding (padded)
        var url = LoginUrl(key, aud);
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { status("브라우저를 열지 못했습니다. 이 주소를 브라우저에서 여세요: " + url); }
        status("브라우저에서 Cloudflare Access 로그인을 마치세요… (5분 안에)");

        var deadline = DateTime.UtcNow.AddMinutes(5);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            HttpResponseMessage res;
            try { res = await Http.GetAsync(TransferStore + key, ct); }
            catch (HttpRequestException) { await Task.Delay(2000, ct); continue; }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { continue; } // long poll ran out: ask again
            using (res)
            {
                if ((int)res.StatusCode >= 500)
                    throw new InvalidOperationException($"Cloudflare 로그인 서비스 오류 (HTTP {(int)res.StatusCode}).");
                if (res.StatusCode != System.Net.HttpStatusCode.OK) { await Task.Delay(1000, ct); continue; } // not signed in yet
                var body = await res.Content.ReadAsStringAsync(ct);
                var serverKey = res.Headers.TryGetValues("service-public-key", out var v) ? v.FirstOrDefault() : null;
                if (serverKey == null) throw new InvalidOperationException("Cloudflare 로그인 응답에 서명 키가 없습니다.");
                var json = Open(Convert.FromBase64String(body.Trim()), FromUrlBase64(serverKey), secretKey);
                var token = (JsonNode.Parse(json) as JsonObject)?["app_token"]?.ToString();
                if (token == null || !Jwt.IsValid(token)) throw new InvalidOperationException("Cloudflare 로그인 응답에 유효한 토큰이 없습니다.");
                CloudflareAccess.SaveUserToken(token);
                return token;
            }
        }
        throw new TimeoutException("Cloudflare Access 로그인 시간(5분)이 지났습니다. 다시 시도하세요.");
    }

    /// <summary>Same URL as cloudflared's buildRequestURL(cli: true, autoClose: true).</summary>
    internal static string LoginUrl(string key, string aud)
    {
        static string E(string s) => Uri.EscapeDataString(s);
        var back = $"{AppUri.GetLeftPart(UriPartial.Authority)}?aud={E(aud)}&token={E(key)}";
        return $"{AppUri.GetLeftPart(UriPartial.Authority)}/cdn-cgi/access/cli?aud={E(aud)}&close_interstitial=true&edge_token_transfer=true" +
               $"&redirect_url={E(back)}&send_org_token=true&token={E(key)}";
    }

    /// <summary>NaCl box open: data = 24-byte nonce ‖ tag ‖ ciphertext (Go box.Open layout).</summary>
    internal static byte[] Open(byte[] data, byte[] senderPublicKey, byte[] secretKey)
    {
        if (data.Length < 24 + 16) throw new InvalidDataException("Cloudflare 로그인 응답이 너무 짧습니다.");
        using var box = new Curve25519XSalsa20Poly1305(secretKey, senderPublicKey);
        var plain = new byte[data.Length - 24 - 16];
        if (!box.TryDecrypt(plain, data.AsSpan(24), data.AsSpan(0, 24)))
            throw new InvalidDataException("Cloudflare 로그인 응답을 복호화하지 못했습니다.");
        return plain;
    }

    /// <summary>The application AUD from Access's metadata header (unverified: it only selects the app to sign in to).</summary>
    static async Task<string?> FetchAudAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, AppUri);
            req.Headers.Add("cf-access-metadata-request", "true");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(7));
            using var res = await Http.SendAsync(req, cts.Token);
            if (!res.Headers.TryGetValues("cf-access-metadata", out var v) || Jwt.Payload(v.First()) is not { } claims) return null;
            if (!string.Equals(claims["hostname"]?.ToString(), CloudflareAccess.Host, StringComparison.OrdinalIgnoreCase)) return null;
            return claims["aud"]?.ToString() is { Length: > 0 } aud ? aud : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    static byte[] FromUrlBase64(string s)
    {
        s = s.Trim().Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
