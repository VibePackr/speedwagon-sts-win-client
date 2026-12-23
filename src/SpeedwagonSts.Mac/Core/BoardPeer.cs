using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace SpeedwagonSts.Client.Core;

// One bounded writer per socket. JPEG frames and roster snapshots coalesce
// independently, so neither can erase a caption or a microphone response.
internal sealed class BoardPeer(int number)
{
    readonly object _gate = new();
    readonly Queue<(byte[] Bytes, long? Revision)> _messages = new();
    readonly Channel<bool> _wake = Channel.CreateBounded<bool>(1);
    byte[]? _image, _people;
    string? _session, _replies;
    string _language = "";
    long _revision;
    bool _multi;

    // Participant state is mutated under the room lock.
    public Participant Person { get; set; } = new(Guid.NewGuid().ToString("N"), $"Guest {number}", "");
    public string DefaultName => $"Guest {number}";
    public bool Joined { get; set; }
    public long LastProfile, LastReply;
    public string Language { get { lock (_gate) return _language; } }

    public void Image(byte[] image)
    {
        lock (_gate) _image = image;
        _wake.Writer.TryWrite(true);
    }

    public void Roster(byte[] people)
    {
        lock (_gate) _people = people;
        _wake.Writer.TryWrite(true);
    }

    public void Queue(object payload, long? revision = null)
    {
        lock (_gate)
        {
            if (_messages.Count >= 32) _messages.Dequeue();
            _messages.Enqueue((JsonSerializer.SerializeToUtf8Bytes(payload), revision));
        }
        _wake.Writer.TryWrite(true);
    }

    public void Offer(string? session, bool multi, string? replies = null)
    {
        lock (_gate)
        {
            if (_session != session || _multi != multi)
            {
                _revision++;
                _language = "";
            }
            if (_replies != replies) _revision++;
            _replies = replies;
            _session = session;
            _multi = multi;
            var list = session == null ? Array.Empty<CaptionLanguage>() : multi ? CaptionLanguage.All : CaptionLanguage.Pair;
            Queue(new { type = "languages", replies, selected = _language, choices = list.Select(x =>
                new { code = x.Code, name = x.Name, tag = x.Tag ?? x.Code, spoken = CaptionLanguage.Spoken.Contains(x.Code) }) });
        }
    }

    public bool Select(string code)
    {
        lock (_gate)
        {
            if (_session == null || (code.Length > 0 && (!CaptionLanguage.ByCode.ContainsKey(code)
                    || !_multi && CaptionLanguage.Extra(code)))) return false;
            _revision++;
            _language = code;
            Queue(new { type = "listening", code });
            return true;
        }
    }

    // Re-selecting a language after opting out must not replay old content.
    public (string Code, Action<string> Deliver)? Subscribe(string session, Participant speaker,
        string? replies, string[]? hints)
    {
        lock (_gate)
        {
            if (_session != session || _language.Length == 0) return null;
            long revision = _revision;
            string code = _language;
            return (code, text =>
            {
                lock (_gate)
                {
                    if (_revision != revision || _session != session) return;
                    Queue(new { type = "caption", code, text, speaker = speaker.id, name = speaker.name, replies, hints }, revision);
                }
            });
        }
    }

    public async Task WriteAsync(WebSocket socket, CancellationToken ct)
    {
        await foreach (var _ in _wake.Reader.ReadAllAsync(ct))
        {
            while (true)
            {
                byte[] payload;
                var kind = WebSocketMessageType.Text;
                lock (_gate)
                {
                    if (_messages.TryDequeue(out var message))
                    {
                        if (message.Revision is long v && _revision != v) continue;
                        payload = message.Bytes;
                    }
                    else if (_people is { } roster) { payload = roster; _people = null; }
                    else if (_image is { } latest) { payload = latest; _image = null; kind = WebSocketMessageType.Binary; }
                    else break;
                }
                await socket.SendAsync(payload.AsMemory(), kind, true, ct);
            }
        }
    }
}
