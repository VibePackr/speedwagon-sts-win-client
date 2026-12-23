using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SpeedwagonSts.Client.Core;

internal static partial class SmokeTests
{
    static async Task CheckConference(BoardServer board, ClientWebSocket reader, ClientWebSocket writer,
                                      ConcurrentQueue<JsonNode> replies, CancellationToken ct)
    {
        async Task Send(ClientWebSocket client, object value) =>
            await client.SendAsync(JsonSerializer.SerializeToUtf8Bytes(value).AsMemory(), WebSocketMessageType.Text, true, ct);
        async Task<JsonNode> Until(ClientWebSocket client, string type)
        {
            var bytes = new byte[128000];
            while (true)
            {
                int offset = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    part = await client.ReceiveAsync(bytes.AsMemory(offset), ct);
                    Check(part.MessageType == WebSocketMessageType.Text && part.Count > 0, "Board metadata");
                    offset += part.Count;
                } while (!part.EndOfMessage);
                var node = JsonNode.Parse(bytes.AsSpan(0, offset))!;
                if (node["type"]?.GetValue<string>() == type) return node;
            }
        }
        await Send(reader, new { type = "join" });
        var id = (await Until(reader, "joined"))["id"]!.GetValue<string>();
        await Send(writer, new { type = "join" });
        await Until(writer, "joined");
        Check(!Participant.ValidPhoto("file:///tmp/picture") && !Participant.ValidPhoto(Convert.ToBase64String(new byte[16384])),
              "Invalid profile accepted");
        var photo = Convert.ToBase64String(Enumerable.Repeat((byte)255, Participant.PixelBytes).ToArray());
        await Send(reader, new { type = "profile", name = " Alex\u202e\r\n ", pixels = photo });
        Check((bool)(await Until(reader, "profile"))["ok"]!, "Profile rejected");
        JsonArray roster;
        do { roster = (await Until(writer, "people"))["people"]!.AsArray(); }
        while (!roster.Any(p => (string?)p?["name"] == "Alex"));
        Check(roster.Count == 3 && roster.Any(p => (string?)p?["id"] == id && (string?)p?["pixels"] == photo), "Profile isolation");

        var reply = new { type = "text", code = "en", permit = "p", text = "Six feet." };
        await Send(reader, reply);
        Check((string?)(await Until(reader, "reply"))["status"] == "disabled" && replies.IsEmpty, "Unexpected text input");
        board.OfferCaptions("a", false, "p");
        var offer = await Until(reader, "languages");
        Check(offer["choices"]!.AsArray().Count == 2 && offer["replies"] == null, "Server-mode restrictions");
        await Send(reader, new { type = "listen", code = "es" });
        await Send(reader, new { type = "listen", code = "ko" });
        Check((string?)(await Until(reader, "listening"))["code"] == "ko", "Unoffered language");
        var stale = board.Audience("a")["ko"].Single();
        board.OfferCaptions("b", true, "p");
        foreach (var user in new[] { reader, writer })
        {
            do { offer = await Until(user, "languages"); } while (offer["replies"] == null);
            var languages = offer["choices"]!.AsArray();
            Check(languages.Count == 102 && languages.Count(n => (bool)n!["spoken"]!) == 14, "Language coverage");
            await Send(user, new { type = "listen", code = "ja" });
            await Until(user, "listening");
        }
        stale("forbidden");
        var previous = board.Audience("b")["ja"];
        foreach (var code in new[] { "", "ja" })
        {
            await Send(reader, new { type = "listen", code });
            await Until(reader, "listening");
        }
        foreach (var deliver in previous) deliver("old");
        Check((string?)(await Until(writer, "caption"))["text"] == "old", "Unaffected listener");
        int calls = 0;
        var delivered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var relay = new CaptionRelay((text, language, _, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(text + " · " + language.Code);
        }, (_, code, text) => { if (code == "ja") delivered.TrySetResult(text); });
        const string height = "6 ft ≈ 1.829 m";
        relay.Publish("introduction", "Hi", "en", "안녕", "ko", ["ja","ja"], board.Audience("b", hints: [height]), true);
        Check(await delivered.Task.WaitAsync(ct) == "Hi · ja" && calls == 1, "Duplicate local translation");
        foreach (var user in new[] { reader, writer })
        {
            var caption = await Until(user, "caption");
            Check((string?)caption["text"] == "Hi · ja" && (string?)caption["hints"]?[0] == height, "Caption and conversion delivery");
        }

        await Send(reader, reply);
        Check((string?)(await Until(reader, "reply"))["status"] == "ok" &&
            replies.TryDequeue(out var textReply) && (string?)textReply["guest"] == id && (string?)textReply["text"] == reply.text,
            "Text reply");
        var mic = new { type = "request", code = "en", permit = "p" };
        await Send(reader, mic);
        Check((string?)(await Until(reader, "speaking"))["id"] == id, "First speaker");
        await Send(writer, mic);
        Check((string?)(await Until(writer, "reply"))["status"] == "busy", "Simultaneous speech");
        await Send(reader, new { type = "release" });
        Check((string?)(await Until(writer, "speaking"))["id"] == "", "Release floor");
        await Send(writer, mic);
        await Until(writer, "speaking");
        string silent = Convert.ToBase64String(new byte[16000]);
        await Send(writer, new { type = "voice", code = "en", permit = "p", audio = silent });
        Check((string?)(await Until(writer, "reply"))["status"] == "silent" && replies.IsEmpty, "Silent input");
        Check(BoardServer.ReadSpeech("AA==") == null && BoardServer.ReadSpeech(new string('a',512004)) == null,
              "Audio duration");
        await Task.Delay(610, ct);
        await Send(writer, mic);
        await Until(writer, "speaking");
        var samples = new byte[32000];
        for (int i = 1; i < samples.Length; i += 2) samples[i] = (byte)(i % 55);
        var audio = Convert.ToBase64String(samples);
        await Send(writer, new { type = "voice", code = "en", permit = "p", audio });
        Check((string?)(await Until(writer, "reply"))["status"] == "ok" && replies.TryDequeue(out var voiceReply)
              && (bool)voiceReply["voice"]! && (string?)voiceReply["text"] == "Voice check.", "Press-to-talk");
        var delayed = board.Audience("b", id, "p")["ja"];
        board.OfferCaptions("b", true);
        await Until(reader, "languages");
        foreach (var deliver in delayed) deliver("private");
        relay.Publish("end", "Bye", "en", "안녕", "ko", [], board.Audience("b"), true);
        Check((string?)(await Until(reader, "caption"))["text"] == "Bye · ja", "Reply crossed a revoke");
        await Send(reader, reply);
        Check((string?)(await Until(reader, "reply"))["status"] == "disabled" && replies.IsEmpty, "Expired grant");
        board.OfferCaptions(null, false);
        Check(board.Audience("b").Count == 0, "Unexpected audience after shutdown");
        Console.WriteLine("PASS · profiles, text, exclusive voice turns, silence, permission revocation and deduplicated multilingual captions");
    }
}
