using System.Threading.Channels;

namespace SpeedwagonSts.Client.Core;

/// Fan out one committed utterance. Reuse both sides of the spoken pair,
/// deduplicate other targets across the presenter and every connected device,
/// and keep a slow language from blocking audio capture or board frames.
internal sealed class CaptionRelay : IDisposable
{
    internal delegate Task<string> Translate(string source, CaptionLanguage language, int lane, CancellationToken ct);
    readonly Translate _translate;
    readonly Action<string, string, string> _local;
    readonly CancellationTokenSource _stop = new();
    readonly Channel<Batch> _pending = Channel.CreateBounded<Batch>(new BoundedChannelOptions(6) { SingleReader = true });
    sealed record Destination(string Code, Action<string> Deliver);
    sealed record Batch(string Source, Destination[] Destinations, long Arrived);

    public CaptionRelay(Translate translate, Action<string, string, string> local)
    {
        _translate = translate;
        _local = local;
        _ = ProcessAsync();
    }

    public void Publish(string id, string source, string from, string translation, string to, IEnumerable<string> selected,
                        Dictionary<string, List<Action<string>>> audience, bool onDevice)
    {
        if (_stop.IsCancellationRequested || from is not ("ko" or "en") || to is not ("ko" or "en") || from == to
            || string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(translation) ||
            source.Length > 4000 || translation.Length > 8000) return;
        DeliverOriginal(from, source, audience);
        DeliverOriginal(to, translation, audience);
        Queue(id, source, selected.Where(CaptionLanguage.Extra), audience, onDevice);
    }

    public void Guest(string id, string source, string from, string to, IEnumerable<string> selected,
                      Dictionary<string, List<Action<string>>> audience, bool onDevice)
    {
        if (!CaptionLanguage.ByCode.ContainsKey(from) || to is not ("en" or "ko") || from == to ||
            string.IsNullOrWhiteSpace(source) || source.Length > 1500) return;
        DeliverOriginal(from, source, audience);
        Queue(id, source, selected.Where(x => CaptionLanguage.Extra(x) && x != from).Prepend(to), audience, onDevice);
    }

    static void DeliverOriginal(string code, string text, Dictionary<string, List<Action<string>>> audience)
    {
        if (audience.Remove(code, out var callbacks))
            foreach (var deliver in callbacks) deliver(text);
    }

    void Queue(string id, string source, IEnumerable<string> selected, Dictionary<string, List<Action<string>>> audience,
               bool onDevice)
    {
        var local = selected.ToHashSet();
        // Give the primary translation of a participant reply first priority.
        var targets = selected.Take(1).Concat(audience.Keys).Concat(local).Where(CaptionLanguage.ByCode.ContainsKey)
            .Distinct().Select(code =>
            new Destination(code, value =>
            {
                if (local.Contains(code)) _local(id, code, value);
                if (audience.TryGetValue(code, out var callbacks))
                    foreach (var deliver in callbacks) deliver(value);
            })).ToArray();
        if (targets.Length == 0) return;
        if (!onDevice || !_pending.Writer.TryWrite(new Batch(source, targets, Environment.TickCount64)))
            foreach (var target in targets) target.Deliver("");
    }

    async Task ProcessAsync()
    {
        try
        {
            await foreach (var batch in _pending.Reader.ReadAllAsync(_stop.Token))
            {
                int next = -1;
                async Task Work(int lane)
                {
                    while (true)
                    {
                        int i = Interlocked.Increment(ref next);
                        if (i >= batch.Destinations.Length) return;
                        _stop.Token.ThrowIfCancellationRequested();
                        var item = batch.Destinations[i];
                        string result = "";
                        if (Environment.TickCount64 - batch.Arrived < 15000)
                        {
                            using var time = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                            time.CancelAfter(TimeSpan.FromSeconds(20));
                            try
                            {
                                result = await _translate(batch.Source, CaptionLanguage.ByCode[item.Code], lane, time.Token);
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException) { /* Mark this destination as unavailable. */ }
                        }
                        _stop.Token.ThrowIfCancellationRequested();
                        item.Deliver(result.Length <= 8000 ? result : "");
                    }
                }
                await Task.WhenAll(Work(0), Work(1));
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    public void Dispose()
    {
        _pending.Writer.TryComplete();
        _stop.Cancel();
    }
}
