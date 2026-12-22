using System.Text.Json.Nodes;

namespace SpeedwagonSts.Client.Core;

/// <summary>Reads (does not verify) an Access application token: the server and Cloudflare verify it.</summary>
public static class Jwt
{
    public static JsonObject? Payload(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var b64 = parts[1].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            return JsonNode.Parse(Convert.FromBase64String(b64)) as JsonObject;
        }
        catch (Exception) { return null; }
    }

    public static DateTimeOffset? Expires(string token) =>
        Payload(token)?["exp"] is JsonValue v && v.TryGetValue<long>(out var exp) ? DateTimeOffset.FromUnixTimeSeconds(exp) : null;

    public static string? Email(string token) => Payload(token)?["email"]?.ToString();

    public static bool IsValid(string token) => Expires(token) is { } exp && exp > DateTimeOffset.UtcNow.AddMinutes(1);
}
