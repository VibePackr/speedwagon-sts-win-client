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
                new("ko-KR-SunHiNeural", "SunHi", "female", "ko-KR", "SunHi · 여성 · ko-KR"),
                new("ko-KR-InJoonNeural", "InJoon", "male", "ko-KR", "InJoon · 남성 · ko-KR"),
                new("ko-KR-HyunsuMultilingualNeural", "Hyunsu (Multilingual)", "male", "ko-KR", "Hyunsu (Multilingual) · 남성 · ko-KR"),
            },
            ["en"] = new()
            {
                new("en-US-AvaNeural", "Ava", "female", "en-US", "Ava · 여성 · en-US"),
                new("en-US-EmmaNeural", "Emma", "female", "en-US", "Emma · 여성 · en-US"),
                new("en-US-JennyNeural", "Jenny", "female", "en-US", "Jenny · 여성 · en-US"),
                new("en-US-AndrewNeural", "Andrew", "male", "en-US", "Andrew · 남성 · en-US"),
                new("en-US-BrianNeural", "Brian", "male", "en-US", "Brian · 남성 · en-US"),
                new("en-US-GuyNeural", "Guy", "male", "en-US", "Guy · 남성 · en-US"),
            },
        },
        Defaults = new() { ["en"] = "en-US-AvaNeural", ["ko"] = "ko-KR-SunHiNeural" },
    };
}

public sealed class ServerApi
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public ServerApi(string baseUrl)
    {
        BaseUri = new Uri(baseUrl.TrimEnd('/') + "/");
    }

    public Uri BaseUri { get; }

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
        using var res = await Http.GetAsync(new Uri(BaseUri, "health"), ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if ((int)res.StatusCode == 530 || body.Contains("1033"))
            return (false, "HTTP 530 · Cloudflare 터널 끊김 — 서버 워치독이 보통 30~60초 안에 복구합니다");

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
        var r = await Http.GetFromJsonAsync<VoicesResponse>(new Uri(BaseUri, "api/voices"), JsonOptions, ct)
                ?? throw new InvalidDataException("빈 응답");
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
        using var res = await Http.GetAsync(new Uri(BaseUri, q), ct);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException($"미리듣기 실패 (HTTP {(int)res.StatusCode}): {await res.Content.ReadAsStringAsync(ct)}");
        return await res.Content.ReadAsByteArrayAsync(ct);
    }
}
