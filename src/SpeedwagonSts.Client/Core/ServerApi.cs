using SpeedwagonSts.Client.Resources;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SpeedwagonSts.Client.Core;

public sealed record VoiceInfo(string Id, string Name, string Gender, string Locale, string Label)
{
    public override string ToString() => string.IsNullOrEmpty(Label) ? Id : Label;
}

public sealed class VoiceCatalog
{
    public Dictionary<string, List<VoiceInfo>> Voices { get; init; } = new();
    public Dictionary<string, string> Defaults { get; init; } = new();
    public bool FromServer { get; init; }

    public IReadOnlyList<VoiceInfo> For(string lang) =>
        Voices.TryGetValue(lang, out var v) ? v : Array.Empty<VoiceInfo>();

    /// <summary>Used only until /api/voices answers (spec §2.2 says fetch dynamically).</summary>
    public static VoiceCatalog Fallback { get; } = new()
    {
        Voices = new()
        {
            ["ko"] = new()
            {
                new("ko-KR-SunHiNeural", "SunHi", "female", "ko-KR", Strings.VoiceSunHi),
                new("ko-KR-InJoonNeural", "InJoon", "male", "ko-KR", Strings.VoiceInJoon),
                new("ko-KR-HyunsuMultilingualNeural", "Hyunsu (Multilingual)", "male", "ko-KR", Strings.VoiceHyunsu),
            },
            ["en"] = new()
            {
                new("en-US-AvaNeural", "Ava", "female", "en-US", Strings.VoiceAva),
                new("en-US-EmmaNeural", "Emma", "female", "en-US", Strings.VoiceEmma),
                new("en-US-JennyNeural", "Jenny", "female", "en-US", Strings.VoiceJenny),
                new("en-US-AndrewNeural", "Andrew", "male", "en-US", Strings.VoiceAndrew),
                new("en-US-BrianNeural", "Brian", "male", "en-US", Strings.VoiceBrian),
                new("en-US-GuyNeural", "Guy", "male", "en-US", Strings.VoiceGuy),
            },
        },
        Defaults = new() { ["en"] = "en-US-AvaNeural", ["ko"] = "ko-KR-SunHiNeural" },
    };
}

public sealed class ServerApi
{
    // Redirects are never followed: Cloudflare Access answers a missing / wrong token with a 302 to its login page,
    // and the service-token headers must not travel to any other host.
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };
    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public ServerApi(string baseUrl, CloudflareAccess? access = null)
    {
        BaseUri = new Uri(baseUrl.TrimEnd('/') + "/");
        Access = access;
    }

    public Uri BaseUri { get; }
    public CloudflareAccess? Access { get; }

    /// <summary>GET with the Access headers; an Access rejection becomes a clear <see cref="AccessDeniedException"/>.</summary>
    async Task<HttpResponseMessage> GetAsync(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri, path));
        Access?.Apply(req);
        var res = await Http.SendAsync(req, ct);
        if (CloudflareAccess.AuthFailure(res.StatusCode, res.Headers.Location, Access) is { } msg)
        {
            res.Dispose();
            throw new AccessDeniedException(msg);
        }
        return res;
    }

    public Uri WebSocketUri
    {
        get
        {
            var b = new UriBuilder(new Uri(BaseUri, "ws"));
            b.Scheme = b.Scheme == "https" ? "wss" : b.Scheme == "http" ? "ws" : b.Scheme;
            b.Port = b.Uri.IsDefaultPort ? -1 : b.Port;
            return b.Uri;
        }
    }

    public async Task<(bool Healthy, string Summary)> GetHealthAsync(CancellationToken ct = default)
    {
        using var res = await GetAsync("health", ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if ((int)res.StatusCode == 530 || body.Contains("1033"))
            return (false, Strings.Http530TunnelDown);

        var parts = new List<string>();
        try
        {
            if (JsonNode.Parse(body) is JsonObject o)
            {
                parts.Add($"status={o.Str("status")}");
                if (o["services"] is JsonObject svcs)
                    foreach (var (name, node) in svcs)
                        if (node is JsonObject svc)
                        {
                            bool ok = svc["ok"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                            // Model names change server-side (e.g. whisper small → large-v3-turbo): always read them from /health.
                            var model = svc.Str("model") ?? svc.Str("engine");
                            parts.Add($"{name}={(ok ? "OK" : "FAIL " + svc.Str("error"))}{(model != null ? $" ({model})" : "")}");
                        }
            }
        }
        catch (JsonException) { parts.Add(body.Length > 120 ? body[..120] : body); }
        return (res.IsSuccessStatusCode, $"HTTP {(int)res.StatusCode} · " + string.Join(", ", parts));
    }

    sealed class VoicesResponse
    {
        public Dictionary<string, List<VoiceInfo>>? Voices { get; set; }
        public Dictionary<string, string>? Defaults { get; set; }
    }

    public async Task<VoiceCatalog> GetVoicesAsync(CancellationToken ct = default)
    {
        using var res = await GetAsync("api/voices", ct);
        res.EnsureSuccessStatusCode();
        var r = await res.Content.ReadFromJsonAsync<VoicesResponse>(JsonOptions, ct) ?? throw new InvalidDataException(Strings.EmptyResponse);
        return new VoiceCatalog
        {
            Voices = r.Voices ?? new(),
            Defaults = r.Defaults ?? new(),
            FromServer = true,
        };
    }

    public async Task<byte[]> GetPreviewAsync(string voice, string? text = null, CancellationToken ct = default)
    {
        var q = "api/tts/preview?voice=" + Uri.EscapeDataString(voice);
        if (!string.IsNullOrWhiteSpace(text)) q += "&text=" + Uri.EscapeDataString(text.Length > 300 ? text[..300] : text);
        using var res = await GetAsync(q, ct);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException(string.Format(Strings.PreviewFailedHttp, (int)res.StatusCode, await res.Content.ReadAsStringAsync(ct)));
        return await res.Content.ReadAsByteArrayAsync(ct);
    }
}

/// <summary>The server's Cloudflare Access rejected the request (no, wrong or revoked service token).</summary>
public sealed class AccessDeniedException(string message) : Exception(message);
