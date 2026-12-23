using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using SpeedwagonSts.Client.Core.Local;

namespace SpeedwagonSts.Client.Core;

// Only a flattened image of the board and pen strokes travel over this connection.
// The interpreter, desktop, file system and app command API are not exposed.
internal sealed class BoardServer
{
    internal record Stroke(int color, int width, double[][] points);
    public static string TunnelExe => Path.Combine(LocalEngineCatalog.EnginesDir, "cloudflared-2026.12.2", "cloudflared");
    static readonly byte[] Page = LoadPage();
    readonly string _viewer = RandomNumberGenerator.GetHexString(48);
    readonly string _editor = RandomNumberGenerator.GetHexString(48);
    readonly ConcurrentDictionary<WebSocket, Channel<byte[]>> _clients = new();
    readonly SemaphoreSlim _capacity = new(16);
    readonly CancellationTokenSource _stop = new();
    readonly Action<string, object> _notify;
    readonly bool _korean;
    string _origin = "";
    public int Count => _clients.Count;
    public string ViewLink => _origin + "/#" + _viewer;
    public string EditLink => _origin + "/#" + _editor;

    public BoardServer(Action<string, object> notify, bool korean)
    {
        _notify = notify;
        _korean = korean;
    }

    static byte[] LoadPage()
    {
        using var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("Speedwagon.Board.html")!;
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        return bytes.ToArray();
    }

    public static IEnumerable<IPAddress> Addresses()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up))
        foreach (var endpoint in adapter.GetIPProperties().UnicastAddresses)
        {
            var ip = endpoint.Address;
            if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
            var b = ip.GetAddressBytes();
            if (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31
                || b[0] == 100 && b[1] is >= 64 and <= 127) yield return ip;
        }
    }

    public void Stop() => _stop.Cancel();

    public void Publish(IntPtr pointer, int size)
    {
        if (_stop.IsCancellationRequested || _clients.IsEmpty || size is <= 0 or > 4_000_000) return;
        var bytes = new byte[size];
        Marshal.Copy(pointer, bytes, 0, size);
        Publish(bytes);
    }

    internal void Publish(byte[] bytes)
    {
        foreach (var stream in _clients.Values) stream.Writer.TryWrite(bytes);
    }

    public async Task RunAsync(IPAddress address, bool internet)
    {
        var ct = _stop.Token;
        if (internet && !IPAddress.IsLoopback(address)) throw new ArgumentException("Loopback required");
        using var probe = new TcpListener(address, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        string local = $"http://{address}:{port}";
        using var listener = new HttpListener();
        listener.Prefixes.Add(local + "/");
        listener.Start();
        Process? tunnel = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            if (internet)
            {
                if (!File.Exists(TunnelExe)) throw new FileNotFoundException(_korean
                    ? "인터넷 공유 도구를 설치하세요. ./script/install_board_tunnel.sh"
                    : "Install the internet share helper with ./script/install_board_tunnel.sh");
                var start = new ProcessStartInfo(TunnelExe,
                    $"tunnel --no-autoupdate --url {local} --http-host-header 127.0.0.1:{port}")
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                MacEngines.Supervise(start);
                var url = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                tunnel = new Process { StartInfo = start, EnableRaisingEvents = true };
                void Read(object _, DataReceivedEventArgs line)
                {
                    if (line.Data == null || url.Task.IsCompleted) return;
                    var match = Regex.Match(line.Data, @"https://[a-z0-9-]+\.trycloudflare\.com\b");
                    if (match.Success) url.TrySetResult(match.Value);
                }
                tunnel.OutputDataReceived += Read;
                tunnel.ErrorDataReceived += Read;
                tunnel.Exited += (_, _) => {
                    url.TrySetException(new IOException("Cloudflare Quick Tunnel"));
                    _stop.Cancel();
                };
                tunnel.Start();
                tunnel.BeginErrorReadLine();
                tunnel.BeginOutputReadLine();
                _origin = await url.Task.WaitAsync(TimeSpan.FromSeconds(35), ct);
            }
            else _origin = local;
            ct.ThrowIfCancellationRequested();
            _notify("links", new { view = ViewLink, draw = EditLink });
            while (!ct.IsCancellationRequested)
            {
                var context = await listener.GetContextAsync().WaitAsync(ct);
                if (!_capacity.Wait(0)) { context.Response.StatusCode = 503; context.Response.Close(); continue; }
                _ = Serve(context, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            _stop.Cancel();
            listener.Close();
            foreach (var peer in _clients.Keys) peer.Abort();
            if (tunnel != null)
            {
                try { tunnel.StandardInput.Close(); } catch (InvalidOperationException) { }
                tunnel.Dispose();
            }
        }
    }

    async Task Serve(HttpListenerContext ctx, CancellationToken ct)
    {
        var request = ctx.Request;
        var response = ctx.Response;
        WebSocket? socket = null;
        try
        {
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self' " +
                (_origin.StartsWith("https:") ? "wss://" : "ws://") + new Uri(_origin).Authority + "; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            if (request.HttpMethod != "GET" || request.HasEntityBody) { response.StatusCode = 405; return; }
            if (request.Url?.AbsolutePath == "/")
            {
                response.ContentType = "text/html; charset=utf-8";
                response.ContentLength64 = Page.Length;
                await response.OutputStream.WriteAsync(Page, ct);
                return;
            }
            if (request.Url?.AbsolutePath != "/board" || !request.IsWebSocketRequest
                || request.Headers["Origin"] != _origin) { response.StatusCode = 403; return; }
            socket = (await ctx.AcceptWebSocketAsync(null).WaitAsync(ct)).WebSocket;
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lifetime.CancelAfter(TimeSpan.FromSeconds(8));
            var buffer = new byte[8192];
            int size = await Receive(socket, buffer, lifetime.Token);
            if (size != 48) return;
            var key = Encoding.ASCII.GetString(buffer, 0, size);
            bool editor = key == _editor;
            if (!editor && key != _viewer) return;
            await socket.SendAsync(Encoding.ASCII.GetBytes(editor ? "draw" : "view").AsMemory(), WebSocketMessageType.Text, true, lifetime.Token);
            lifetime.CancelAfter(Timeout.Infinite);
            var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
            _clients[socket] = queue;
            _notify("peers", Count);
            var outgoing = SendFrames(socket, queue.Reader, lifetime.Token);
            var incoming = ReadStrokes(socket, buffer, editor, lifetime.Token);
            await Task.WhenAny(outgoing, incoming);
            lifetime.Cancel();
            socket.Abort();
            await Task.WhenAll(outgoing, incoming);
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or OperationCanceledException or WebSocketException
                                       or JsonException or ObjectDisposedException or InvalidOperationException) { }
        finally
        {
            if (socket != null)
            {
                if (_clients.TryRemove(socket, out _)) _notify("peers", Count);
                socket.Dispose();
            }
            else { try { response.Close(); } catch { } }
            _capacity.Release();
        }
    }

    static async Task<int> Receive(WebSocket socket, byte[] bytes, CancellationToken ct)
    {
        int offset = 0;
        while (offset < bytes.Length)
        {
            var part = await socket.ReceiveAsync(bytes.AsMemory(offset), ct);
            if (part.MessageType != WebSocketMessageType.Text || part.Count == 0) return 0;
            offset += part.Count;
            if (part.EndOfMessage) return offset;
        }
        return 0;
    }

    async Task ReadStrokes(WebSocket socket, byte[] buffer, bool editor, CancellationToken ct)
    {
        while (true)
        {
            int length = await Receive(socket, buffer, ct);
            if (!editor || length == 0) return;
            var stroke = JsonSerializer.Deserialize<Stroke>(buffer.AsSpan(0, length));
            if (stroke == null || stroke.color is < 0 or > 4 || stroke.width is < 2 or > 14 ||
                stroke.points is not { Length: > 0 and <= 128 } ||
                stroke.points.Any(p => p is not { Length: 2 } || p.Any(n => !double.IsFinite(n) || n is < 0 or > 1))) return;
            _notify("stroke", stroke);
            await Task.Delay(40, ct);
        }
    }

    static async Task SendFrames(WebSocket socket, ChannelReader<byte[]> queue, CancellationToken ct)
    {
        await foreach (var frame in queue.ReadAllAsync(ct))
            await socket.SendAsync(frame.AsMemory(), WebSocketMessageType.Binary, true, ct);
    }
}
