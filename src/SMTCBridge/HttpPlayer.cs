using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace SmtcBridge;

/// <summary>Read only the local player's API. No proxies, cookies, remote hosts or redirects.</summary>
internal sealed class HttpPlayer : IDisposable
{
    readonly string _name;
    readonly int _port;
    readonly HttpClient _client;
    bool _busy, _connected;
    long _nextAttempt;
    string? _artKey, _cover;
    long _retryArt;
    public DirectTrack? Latest { get; private set; }

    public HttpPlayer(string name, int port, string user, string password)
    {
        _name = name;
        _port = port;
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false };
        if (user.Length != 0 || password.Length != 0)
        {
            handler.Credentials = new NetworkCredential(user, password);
            handler.PreAuthenticate = true;
        }
        _client = new HttpClient(handler)
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = TimeSpan.FromMilliseconds(800),
            MaxResponseContentBufferSize = 20_000_000
        };
    }

    // Called on the monitor STA. Async continuations return there, independently of other players.
    public async Task PollAsync(Action publish, CancellationToken stop)
    {
        if (_busy || Environment.TickCount64 < _nextAttempt) return;
        _busy = true;
        try
        {
            // Nothing listens when the player is closed or has no web interface. Looking for that first is much cheaper
            // than listing processes, or than a refused connection, which Windows retries until the timeout. Once the
            // player has answered, its next failed answer shows that it closed.
            if (!_connected && !(Listening() && DirectPlayers.Running(_name)))
            {
                _nextAttempt = Environment.TickCount64 + 5000;
                _cover = _artKey = null;
                if (Latest != null) { Latest = null; publish(); }
                return;
            }
            bool vlc = _name == "vlc";
            string url = vlc ? "requests/status.json" :
                "api/player?columns=" + Uri.EscapeDataString("%title%,[%artist%],[%album%],[%album artist%]");
            var json = await _client.GetByteArrayAsync(url, stop);
            using var doc = JsonDocument.Parse(json);
            _connected = true;
            var track = vlc ? ReadVlc(doc.RootElement) : ReadBeefweb(doc.RootElement.GetProperty("player"));
            if (stop.IsCancellationRequested) return;
            if (track == null)
            {
                _cover = _artKey = null;
                if (Latest != null) { Latest = null; publish(); }
                return;
            }
            var key = $"{track.Title}\u0001{track.Artist}\u0001{track.Album}";
            if (key != _artKey)
            {
                _artKey = key;
                _cover = null;
                _retryArt = 0;
            }
            Latest = track with { Cover = _cover };
            publish();
            if (Environment.TickCount64 < _retryArt) return;
            _retryArt = Environment.TickCount64 + 5000;
            try
            {
                var bytes = await _client.GetByteArrayAsync(vlc ? "art" : "api/artwork/current", stop);
                if (stop.IsCancellationRequested || bytes.Length == 0) return;
                _cover = Thumbnail.ToDataUrl(bytes, null);
                _retryArt = long.MaxValue;
                Latest = track with { Cover = _cover };
                publish();
            }
            catch (Exception) { /* missing or late artwork must not discard the track */ }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            _connected = false;
            _nextAttempt = Environment.TickCount64 + 5000;
            if (Latest != null) { Latest = null; publish(); }
            Log.Debug($"{_name} local API unavailable ({ex.GetType().Name}), retrying in 5 seconds");
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
        finally { _busy = false; }
    }

    bool Listening() =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == _port);

    static string Text(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()?.Trim() ?? "" : "";

    static double Number(JsonElement element, string key) =>
        element.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Number &&
        p.TryGetDouble(out var n) && double.IsFinite(n) && n > 0 ? n : 0;

    static long Milliseconds(double seconds) => (long)Math.Min(seconds * 1000, TimeSpan.MaxValue.TotalMilliseconds);

    static DirectTrack? ReadBeefweb(JsonElement player)
    {
        string state = Text(player, "playbackState");
        if (state is not ("playing" or "paused")) return null;
        var item = player.GetProperty("activeItem");
        var columns = item.GetProperty("columns");
        string Column(int index) => columns.GetArrayLength() > index ? columns[index].GetString()?.Trim() ?? "" : "";
        string artist = Column(1);
        return new("foobar2000.exe", Column(0), artist.Length > 0 ? artist : Column(3), Column(2),
            state == "playing", Milliseconds(Number(item, "position")), Milliseconds(Number(item, "duration")));
    }

    static DirectTrack? ReadVlc(JsonElement root)
    {
        string state = Text(root, "state");
        if (state is not ("playing" or "paused")) return null;
        JsonElement tags = default;
        if (root.TryGetProperty("information", out var info) && info.TryGetProperty("category", out var category))
            category.TryGetProperty("meta", out tags);
        var title = Text(tags, "title");
        if (title.Length == 0) title = Text(tags, "filename");
        double seconds = Number(root, "length"), fraction = Number(root, "position"), rate = Number(root, "rate");
        var position = seconds > 0 && fraction is > 0 and <= 1 ? seconds * fraction : Number(root, "time");
        return new("vlc.exe", title, Text(tags, "artist"), Text(tags, "album"), state == "playing",
            Milliseconds(position), Milliseconds(seconds), Rate: rate > 0 ? rate : 1);
    }

    public void Dispose() => _client.Dispose();
}
