using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace SpeedwagonSts.Client.Core;

// Never decode an uploaded image on the host. A thumbnail is exactly 64 × 64
// opaque RGBA pixels with no container, file name, URL or metadata.
internal sealed record Participant(string id, string name, string pixels)
{
    public const int PixelBytes = 64 * 64 * 4;
    public static bool ValidPhoto(string photo)
    {
        if (photo == "") return true;
        if (photo.Length != (PixelBytes + 2) / 3 * 4) return false;
        var bytes = new byte[PixelBytes];
        if (!Convert.TryFromBase64String(photo, bytes, out int length) || length != PixelBytes) return false;
        for (int i = 3; i < length; i += 4) if (bytes[i] != 255) return false;
        return true;
    }

    public static string Clean(string raw)
    {
        var result = new StringBuilder();
        foreach (char c in raw)
        {
            if (c is '\u061c' or '\u200e' or '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069') continue;
            result.Append(char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c);
        }
        return result.ToString().Trim();
    }
}

internal sealed partial class BoardServer
{
    Participant _presenter = new("host", "Host", "");
    int _serial;
    string? _replies;
    CancellationTokenSource? _replyStop;
    BoardPeer? _speaker;
    long _turn;
    readonly SemaphoreSlim _processing = new(3);
    // The delegate runs local engines only. A null audio buffer warms the
    // translator for text replies, without opening any audio device.
    readonly Func<short[]?, string, CancellationToken, Task<string>>? _prepare;

    public void Presenter(string name, string pixels)
    {
        lock (_gate)
        {
            if (Profile(_presenter, "Host", name, pixels) is not { } person) return;
            _presenter = person;
            Roster();
        }
    }

    static Participant? Profile(Participant person, string fallback, string name, string pixels)
    {
        if (name.Length > 40 || !Participant.ValidPhoto(pixels)) return null;
        string clean = Participant.Clean(name);
        return person with { name = clean.Length > 0 ? clean : fallback, pixels = pixels };
    }

    // Called under _gate. Share one encoded snapshot among all writers.
    void Roster()
    {
        var people = _clients.Values.Where(p => p.Joined).Select(p => p.Person).Prepend(_presenter).ToArray();
        var packet = JsonSerializer.SerializeToUtf8Bytes(new { type = "people", people });
        foreach (var peer in _clients.Values) if (peer.Joined) peer.Roster(packet);
        _notify("people", people);
    }

    void AnnounceSpeaker(BoardPeer? peer)
    {
        _speaker = peer;
        long turn = ++_turn;
        string id = peer?.Person.id ?? "";
        foreach (var recipient in _clients.Values)
            if (recipient.Joined) recipient.Queue(new { type = "speaking", id });
        _notify("speaking", id);
        if (peer != null) _ = ExpireTurn(turn);
    }

    async Task ExpireTurn(long turn)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(17), _stop.Token); }
        catch (OperationCanceledException) { return; }
        lock (_gate) if (_turn == turn) AnnounceSpeaker(null);
    }

    static string Field(JsonElement item, string key) =>
        item.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString()! : "";

    async Task<bool> ParticipantMessage(BoardPeer peer, string type, JsonElement packet, CancellationToken ct)
    {
        string code = Field(packet, "code"), permit = Field(packet, "permit");
        CancellationToken revoked;
        string grant;
        Participant speaker;
        lock (_gate)
        {
            if (type == "join" && !peer.Joined)
            {
                peer.Joined = true;
                peer.Queue(new { type = "joined", id = peer.Person.id, speaking = _speaker?.Person.id ?? "" });
                Roster();
                return true;
            }
            if (!peer.Joined) return false;
            if (type == "profile")
            {
                if (peer.LastProfile != 0 && Environment.TickCount64 - peer.LastProfile < 700)
                {
                    peer.Queue(new { type = "profile", ok = false });
                    return true;
                }
                peer.LastProfile = Environment.TickCount64;
                var person = Profile(peer.Person, peer.DefaultName, Field(packet, "name"), Field(packet, "pixels"));
                peer.Queue(new { type = "profile", ok = person != null });
                if (person != null) { peer.Person = person; Roster(); }
                return true;
            }
            if (type == "release")
            {
                if (_speaker == peer) AnnounceSpeaker(null);
                return true;
            }
            if (type is not ("request" or "voice" or "text")) return false;
            if (permit == "" || _replies != permit || _session == null || _replyStop == null || _prepare == null ||
                !CaptionLanguage.ByCode.ContainsKey(code) || (type != "text" && !CaptionLanguage.Spoken.Contains(code)))
            {
                peer.Queue(new { type = "reply", status = "disabled" });
                return true;
            }
            if (type == "request")
            {
                if (_speaker == null) AnnounceSpeaker(peer);
                else peer.Queue(new { type = "reply", status = "busy" });
                return true;
            }
            if (type == "voice")
            {
                if (_speaker != peer) { peer.Queue(new { type = "reply", status = "expired" }); return true; }
                AnnounceSpeaker(null);
            }
            if ((peer.LastReply != 0 && Environment.TickCount64 - peer.LastReply < 600) || !_processing.Wait(0))
            {
                peer.Queue(new { type = "reply", status = "busy" });
                return true;
            }
            peer.LastReply = Environment.TickCount64;
            speaker = peer.Person;
            grant = _session;
            revoked = _replyStop.Token;
        }
        try
        {
            var text = Participant.Clean(Field(packet, "text"));
            short[]? samples = null;
            if (type == "voice")
            {
                samples = ReadSpeech(Field(packet, "audio"));
                if (samples == null) { peer.Queue(new { type = "reply", status = "silent" }); return true; }
            }
            else if (text.Length is < 1 or > 500)
            {
                peer.Queue(new { type = "reply", status = "invalid" });
                return true;
            }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, revoked);
            limit.CancelAfter(TimeSpan.FromSeconds(45));
            var transcript = await _prepare(samples, code, limit.Token);
            if (samples != null) text = Participant.Clean(transcript);
            lock (_gate)
            {
                if (limit.IsCancellationRequested || _replies != permit || _session != grant) return true;
                if (text.Length is < 1 or > 1500 || !text.EnumerateRunes().Any(Rune.IsLetterOrDigit))
                {
                    peer.Queue(new { type = "reply", status = "silent" });
                    return true;
                }
                _notify("reply", new { grant, permit, code, text, guest = speaker.id, name = speaker.name, voice = samples != null });
                peer.Queue(new { type = "reply", status = "ok", text });
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!ct.IsCancellationRequested && !revoked.IsCancellationRequested)
                peer.Queue(new { type = "reply", status = "unavailable" });
        }
        finally { _processing.Release(); }
        return true;
    }

    // Little-endian mono 16 kHz for 0.25–12 s. Require at least 120 ms of
    // changing signal, so a silent hold, DC offset or click cannot trigger ASR.
    internal static short[]? ReadSpeech(string encoded)
    {
        if (encoded.Length is < 10668 or > 512000) return null;
        var raw = new byte[encoded.Length * 3 / 4];
        if (!Convert.TryFromBase64String(encoded, raw, out int size) || size is < 8000 or > 384000 || size % 2 != 0) return null;
        var pcm = new short[size / 2];
        int voiced = 0;
        for (int i = 0; i < pcm.Length; i += 320)
        {
            long sum = 0, power = 0;
            int n = Math.Min(320, pcm.Length - i);
            for (int j = i; j < i + n; j++)
            {
                int v = pcm[j] = BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(2 * j));
                sum += v;
                power += v * v;
            }
            if (power * n - sum * sum > 120L * 120 * n * n) voiced += n;
        }
        return voiced >= 1920 ? pcm : null;
    }
}
