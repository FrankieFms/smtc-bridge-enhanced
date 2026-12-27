using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SmtcBridge;

/// <summary>
/// A small HTTP/1.1 server for the two SMTC Bridge endpoints: GET /now-playing (JSON of every media session) and
/// GET /sessions (a page listing them), plus a status page at /. A trailing slash works too.
///
/// The Python version let any website read what is playing (CORS "*"). Here a web page may read it only from an origin in
/// "allowedorigins" in settings.ini, and the Host check accepts only an IP address, localhost or this PC's name, which
/// stops a website from reaching the port through DNS rebinding.
/// </summary>
sealed class Server : IDisposable
{
    /// <summary>An idle keep-alive connection is closed after this, so other PCs can't hold connections open forever.</summary>
    static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The pages hold no scripts; they load only inline styles and the cover, which is a data URL.</summary>
    const string PageHeaders =
        "Cache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; img-src data:; style-src 'unsafe-inline'\r\n";

    readonly SessionBridge _sessions;
    readonly object _bindGate = new();
    volatile Settings _settings;
    TcpListener? _listener;
    /// <summary>Ends the current listener's accept loop and the connections it accepted.</summary>
    CancellationTokenSource _stop = new();

    public Server(Settings settings, SessionBridge sessions)
    {
        _settings = settings;
        _sessions = sessions;
    }

    /// <summary>The settings in use: after a failed <see cref="Apply"/>, still the old host and port.</summary>
    public Settings Settings => _settings;

    /// <summary>False when a changed host or port could not be bound and the old one could not be bound again either.</summary>
    public bool IsListening { get { lock (_bindGate) return _listener is not null; } }

    /// <summary>Throws SocketException when the port is taken or the address is not on this PC.</summary>
    public void Start()
    {
        lock (_bindGate) _listener = Listen(_settings);
    }

    /// <summary>
    /// Uses changed settings. Allowed origins apply to the next request. A changed host or port closes the listener and
    /// opens a new one, and closes the connections made through it, so a PC that may no longer connect is cut off. If
    /// that fails, the old one is opened again with the other settings applied, and the SocketException is thrown.
    /// </summary>
    public void Apply(Settings next)
    {
        lock (_bindGate)
        {
            var old = _settings;
            if (old.SameEndpoint(next) && _listener is not null)
            {
                _settings = next;
                return;
            }
            _stop.Cancel();
            _listener?.Stop();
            _listener = null;
            try
            {
                _listener = Listen(next);
                _settings = next;
            }
            catch (SocketException)
            {
                _settings = next.WithEndpointOf(old);
                try { _listener = Listen(old); }
                catch (SocketException ex) { Log.Write($"Could not listen on {old.Host}:{old.Port} again: {ex.Message}"); }
                throw;
            }
        }
    }

    TcpListener Listen(Settings settings)
    {
        var listener = new TcpListener(settings.BindAddress, settings.Port);
        listener.Start();
        _stop = new CancellationTokenSource();
        _ = AcceptLoop(listener, _stop.Token);
        return listener;
    }

    static readonly TimeSpan AcceptRetry = TimeSpan.FromMilliseconds(500);

    async Task AcceptLoop(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(stop);
                _ = Task.Run(() => Handle(client, stop));
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; } // stopped, or replaced by Apply
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted)
            {
                // The client gave up before its turn. Go on at once, or a few of these would keep the others waiting.
                Log.Debug($"A connection was closed before it was accepted: {ex.SocketErrorCode}");
            }
            catch (Exception ex)
            {
                Log.Write($"Accepting a connection failed: {ex.Message}");
                await Task.Delay(AcceptRetry);
            }
        }
    }

    async Task Handle(TcpClient client, CancellationToken stop)
    {
        using var _ = client;
        var remote = "?";
        var served = 0;
        try
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            var reader = new HeadReader(stream);
            remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
            while (!stop.IsCancellationRequested)
            {
                string? head;
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    idle.CancelAfter(IdleTimeout);
                    head = await reader.ReadAsync(idle.Token);
                }
                if (head is null)
                {
                    Log.Debug($"{remote}: closed by the client after {served} request(s)");
                    return;
                }
                var lines = head.Split("\r\n");
                var parts = lines[0].Split(' ');
                if (parts.Length < 3)
                {
                    Log.Debug($"{remote}: not an HTTP request: {Clip(lines[0], 200)}");
                    return;
                }
                var x = new Exchange(remote, parts[0], parts[1], lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0].Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First()[1].Trim(), StringComparer.OrdinalIgnoreCase));
                bool keepOpen;
                try { keepOpen = await Respond(stream, x); }
                finally
                {
                    served++;
                    if (Log.Verbose) LogExchange(x);
                }
                if (!keepOpen) return;
            }
        }
        catch (OperationCanceledException)
        {
            Log.Debug($"{remote}: {(stop.IsCancellationRequested ? "connection closed, the server moved or stopped," : "idle connection closed")} after {served} request(s)");
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            Log.Debug($"{remote}: connection ended after {served} request(s): {ex.GetType().Name}: {ex.Message}");
        }
        catch (Exception ex) { Log.Write($"Request failed: {ex}"); }
    }

    /// <summary>Answers one request. False when the connection should close afterwards.</summary>
    async Task<bool> Respond(NetworkStream stream, Exchange x)
    {
        var method = x.Method;
        var headers = x.Headers;
        var settings = _settings; // settings.ini may be changed while the app runs

        var host = headers.GetValueOrDefault("Host");
        if (!HostAllowed(host, settings))
        {
            x.Note = $"Host \"{host}\" refused: not an IP address, localhost or this PC's name with port {settings.Port}";
            Log.Write($"Refused a request from {x.Remote} for host \"{host}\": only an IP address, localhost or this PC's name with port {settings.Port} is answered");
            await Reply(stream, x, 403, "text/plain", "Forbidden"u8.ToArray());
            return false;
        }

        // Requests without an Origin (OBS opening the URL itself, a browser tab, curl) are not cross-site reads.
        var cors = "";
        if (headers.GetValueOrDefault("Origin") is { } origin)
        {
            if (AllowedOrigin(origin, settings) is not { } allowed)
            {
                x.Note = $"Origin \"{origin}\" refused: allowedorigins is \"{string.Join(", ", settings.AllowedOrigins)}\"";
                Log.Write($"Refused a request from {origin}: not in allowedorigins in settings.ini");
                await Reply(stream, x, 403, "text/plain",
                    "This website is not in allowedorigins in SMTC Bridge's settings.ini"u8.ToArray());
                return false;
            }
            cors = $"Access-Control-Allow-Origin: {allowed}\r\nVary: Origin\r\n";
        }

        if (method == "OPTIONS")
        {
            // CORS preflight. Chromium also asks before a public website may reach a local address.
            var extra = cors + "Access-Control-Allow-Methods: GET, HEAD\r\nAccess-Control-Max-Age: 600\r\n";
            if (headers.GetValueOrDefault("Access-Control-Request-Headers") is { Length: > 0 } wanted)
            {
                if (IsToken(wanted)) extra += $"Access-Control-Allow-Headers: {wanted}\r\n";
                else x.Note = $"Access-Control-Request-Headers \"{wanted}\" not echoed: unexpected characters";
            }
            if (headers.GetValueOrDefault("Access-Control-Request-Private-Network") == "true")
                extra += "Access-Control-Allow-Private-Network: true\r\n";
            await Reply(stream, x, 200, "text/plain", [], extra);
        }
        else if (method is not ("GET" or "HEAD"))
        {
            await Reply(stream, x, 405, "text/plain", "Method not allowed"u8.ToArray(), cors);
            return false;
        }
        else
        {
            var path = Uri.UnescapeDataString(x.Target.Split('?', 2)[0]);
            if (path.Length > 1) path = path.TrimEnd('/');
            switch (path)
            {
                case "/now-playing":
                    await Reply(stream, x, 200, "application/json", await _sessions.GetPayloadAsync(), cors + "Cache-Control: no-store\r\n");
                    break;
                case "/sessions":
                    await Reply(stream, x, 200, "text/html; charset=utf-8", await SessionsPage(), cors + PageHeaders);
                    break;
                case "/":
                    await Reply(stream, x, 200, "text/html; charset=utf-8", await StatusPage(settings), cors + PageHeaders);
                    break;
                default:
                    await Reply(stream, x, 404, "text/plain", "Not found. Try /, /now-playing or /sessions"u8.ToArray(), cors);
                    break;
            }
        }
        return headers.GetValueOrDefault("Connection")?.Equals("close", StringComparison.OrdinalIgnoreCase) != true;
    }

    static Task Reply(NetworkStream stream, Exchange x, int status, string type, byte[] body, string extra = "")
    {
        x.Status = status;
        x.Bytes = body.Length;
        x.Sent = extra;
        return Send(stream, status, type, body, x.Method, extra);
    }

    /// <summary>One request and its answer, for the debug log.</summary>
    sealed class Exchange(string remote, string method, string target, Dictionary<string, string> headers)
    {
        public string Remote { get; } = remote;
        public string Method { get; } = method;
        public string Target { get; } = target;
        public Dictionary<string, string> Headers { get; } = headers;
        public long Started { get; } = System.Diagnostics.Stopwatch.GetTimestamp();
        public int Status;
        public int Bytes;
        public string Sent = "";
        public string? Note;
    }

    readonly object _debugGate = new();
    string? _lastSignature;
    int _repeats;

    /// <summary>
    /// Debug builds: one line per request. The first of a kind lists every request header and the CORS headers sent back;
    /// a widget polling the same way again gets a short line, with the full one repeated every 100 requests.
    /// </summary>
    void LogExchange(Exchange x)
    {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(x.Started).TotalMilliseconds;
        var summary = $"{x.Remote} {x.Method} {Clip(x.Target, 200)} -> {(x.Status == 0 ? "no answer" : x.Status.ToString())} {x.Bytes} B {ms:0} ms";
        var headers = string.Join(" | ", x.Headers
            .Where(h => !h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase) && !h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            .Select(h => $"{h.Key}: {Clip(h.Value, 300)}"));
        var sent = x.Sent.Replace("\r\n", " | ").TrimEnd(' ', '|');
        var signature = $"{x.Method} {x.Target} {x.Status} {headers} {sent} {x.Note}";
        lock (_debugGate)
        {
            if (signature == _lastSignature && ++_repeats % 100 != 0)
            {
                Log.Debug($"{summary} (same as before)");
                return;
            }
            if (signature != _lastSignature) _repeats = 0;
            _lastSignature = signature;
        }
        Log.Debug($"{summary}\n    request: {headers}\n    sent: {(sent.Length == 0 ? "(no extra headers)" : sent)}" +
                  (x.Note is null ? "" : $"\n    note: {x.Note}"));
    }

    static string Clip(string s, int max) => s.Length <= max ? s : s[..max] + "...";

    /// <summary>The "Active Audio Sources" page. App ids are HTML-encoded; the Python version inserted them as they were.</summary>
    async Task<byte[]> SessionsPage()
    {
        var html = new StringBuilder(
            "<!DOCTYPE html><meta charset='utf-8'><title>SMTC Bridge sessions</title>" +
            "<body style='background-color: #121212; color: white; font-family: sans-serif; padding: 20px;'>" +
            "<h3 style='margin-top: 0;'>Active Audio Sources:</h3><ul>");
        try
        {
            var apps = await _sessions.ListAppsAsync();
            if (apps.Count == 0) html.Append("<li style='color: #888;'>No active audio sources found.</li>");
            foreach (var (app, ignored) in apps)
            {
                html.Append("<li style='margin-bottom: 8px; font-size: 1.1em;'>")
                    .Append(WebUtility.HtmlEncode(AppNames.Firefox(app) is { } firefox ? $"{firefox} ({app})" : app));
                if (ignored) html.Append(" <span style='color: #888;'>(in ignoredapps, not sent to widgets)</span>");
                html.Append("</li>");
            }
            html.Append("</ul></body>");
        }
        catch (Exception ex)
        {
            html.Clear().Append("<!DOCTYPE html><meta charset='utf-8'><body style='background-color: #121212; color: #ff5555;'>Error: ")
                .Append(WebUtility.HtmlEncode(ex.Message)).Append("</body>");
        }
        return Encoding.UTF8.GetBytes(html.ToString());
    }

    /// <summary>
    /// What a person sees at the root address: the version, what is playing, the endpoints and the settings in use.
    /// It reloads itself every 5 seconds. The Python version answered 404 here.
    /// </summary>
    async Task<byte[]> StatusPage(Settings settings)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        static string ListOrNone(IReadOnlyList<string> items) =>
            items.Count == 0 ? "<span class='muted'>none</span>" : E(string.Join(", ", items));

        await _sessions.GetPayloadAsync(); // starts tracking, so Current is up to date
        var html = new StringBuilder(
            "<!DOCTYPE html><html lang='en'><meta charset='utf-8'><meta http-equiv='refresh' content='5'>" +
            $"<title>{E(AppInfo.Name)}</title><style>" +
            "body{background:#121212;color:#eee;font-family:sans-serif;padding:20px;max-width:680px;line-height:1.4}" +
            "a{color:#8ab4f8}h1{font-size:1.4em;margin:0 0 4px}h2{font-size:1.1em;margin:28px 0 8px}.muted{color:#888}" +
            ".track{display:flex;gap:16px;align-items:center}.track img{width:96px;height:96px;object-fit:cover;border-radius:6px}" +
            ".title{font-size:1.15em;font-weight:bold}dl{display:grid;grid-template-columns:max-content 1fr;gap:6px 16px;margin:0}" +
            "dt{color:#888}dd{margin:0;word-break:break-word}</style><body>");
        html.Append($"<h1>{E(AppInfo.Name)} v{E(AppInfo.Version)}</h1><div class='muted'>{E(AppInfo.Os)}</div>");

        html.Append("<h2>Now playing</h2>");
        if (_sessions.Current is { } now)
        {
            html.Append("<div class='track'>");
            if (now.Thumbnail is { } cover && cover.StartsWith("data:image/", StringComparison.Ordinal))
                html.Append($"<img alt='' src='{E(cover)}'>");
            html.Append($"<div><div class='title'>{E(now.Title)}</div><div>{E(now.Artist)}</div>");
            if (now.Album.Length > 0) html.Append($"<div class='muted'>{E(now.Album)}</div>");
            html.Append($"<div class='muted'>{E(now.AppName)} · {E(now.Status)}</div></div></div>");
        }
        else html.Append("<p class='muted'>Nothing is playing.</p>");

        html.Append("<h2>Endpoints</h2><ul>" +
                    "<li><a href='/now-playing'>/now-playing</a>: the JSON widgets read</li>" +
                    "<li><a href='/sessions'>/sessions</a>: every app with a media session</li></ul>");

        html.Append("<h2>Settings</h2><dl>");
        html.Append($"<dt>Listening on</dt><dd>{E(settings.Host)}:{settings.Port}</dd>");
        if (settings.NetworkUrl is { } network) html.Append($"<dt>Network address</dt><dd>{E(network)}/now-playing</dd>");
        html.Append($"<dt>Allowed websites</dt><dd>{ListOrNone(settings.AllowedOrigins)}</dd>");
        html.Append($"<dt>Ignored apps</dt><dd>{ListOrNone(settings.IgnoredApps)}</dd>");
        html.Append($"<dt>Preferred apps</dt><dd>{ListOrNone(settings.PreferredApps)}</dd>");
        html.Append($"<dt>Direct players</dt><dd>{ListOrNone(settings.Players.Native)}</dd>");
        html.Append($"<dt>Beefweb</dt><dd>{(settings.Players.BeefwebPort > 0 ? $"Port {settings.Players.BeefwebPort}" : "Disabled")}</dd>");
        html.Append($"<dt>VLC web interface</dt><dd>{(settings.Players.VlcPassword.Length > 0 && settings.Players.VlcPort > 0 ? $"Port {settings.Players.VlcPort}" : "Disabled")}</dd></dl>");
        html.Append("<p class='muted'>Change these with Edit settings in the tray menu. They apply as soon as settings.ini is saved.</p>");
        html.Append("</body></html>");
        return Encoding.UTF8.GetBytes(html.ToString());
    }

    /// <summary>
    /// Only names a website cannot point at this PC by itself: an IP address, localhost, or this PC's name. A rebinding
    /// attack needs the attacker's own domain in the Host header.
    /// </summary>
    static bool HostAllowed(string? host, Settings settings)
    {
        if (string.IsNullOrEmpty(host)) return false;
        string name, port;
        if (host.StartsWith('['))
        {
            var end = host.IndexOf(']');
            if (end < 0) return false;
            name = host[1..end];
            port = host[(end + 1)..].TrimStart(':');
        }
        else
        {
            var colon = host.LastIndexOf(':');
            name = colon >= 0 ? host[..colon] : host;
            port = colon >= 0 ? host[(colon + 1)..] : "";
        }
        if ((port.Length == 0 ? 80 : int.TryParse(port, out var p) ? p : -1) != settings.Port) return false;
        return IPAddress.TryParse(name, out _)
               || name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The value for Access-Control-Allow-Origin, or null when the origin is not allowed. The request's Origin is
    /// sent back only when it matches a configured entry, so no unchecked text reaches the response headers.</summary>
    static string? AllowedOrigin(string origin, Settings settings)
    {
        foreach (var o in settings.AllowedOrigins)
        {
            if (o == "*") return "*";
            // Browsers compare this header to their Origin exactly, so answer with the request's own spelling.
            if (string.Equals(o, origin, StringComparison.OrdinalIgnoreCase)) return origin;
        }
        return null;
    }

    /// <summary>A header list safe to echo back: letters, digits, '-', ',' and spaces only.</summary>
    static bool IsToken(string s) => s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or ',' or ' ');

    /// <summary>
    /// Reads request heads from one connection. It reads whatever has arrived, not a byte per call, and keeps bytes past
    /// the blank line for the next request on the same keep-alive connection. Requests here have no body.
    /// </summary>
    sealed class HeadReader(NetworkStream stream)
    {
        /// <summary>A head longer than this is refused by closing the connection.</summary>
        readonly byte[] _buffer = new byte[16 * 1024];
        int _length;

        /// <summary>The head without its closing blank line, or null when the connection ends or the head is too long.</summary>
        public async Task<string?> ReadAsync(CancellationToken ct)
        {
            while (true)
            {
                var end = _buffer.AsSpan(0, _length).IndexOf("\r\n\r\n"u8);
                if (end >= 0)
                {
                    // Latin-1 maps each byte to the char of the same value, as the byte-at-a-time reader did.
                    var head = Encoding.Latin1.GetString(_buffer, 0, end);
                    _length -= end + 4;
                    Buffer.BlockCopy(_buffer, end + 4, _buffer, 0, _length);
                    return head;
                }
                if (_length == _buffer.Length) return null;
                var n = await stream.ReadAsync(_buffer.AsMemory(_length), ct);
                if (n == 0) return null;
                _length += n;
            }
        }
    }

    static async Task Send(NetworkStream stream, int status, string type, byte[] body, string method, string extra = "")
    {
        var reason = status switch
        {
            200 => "OK", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "OK",
        };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n" +
                   $"X-Content-Type-Options: nosniff\r\n{extra}\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        if (method != "HEAD" && body.Length > 0) await stream.WriteAsync(body);
    }

    public void Dispose()
    {
        lock (_bindGate)
        {
            _stop.Cancel();
            try { _listener?.Stop(); } catch { }
            _listener = null;
        }
    }
}
