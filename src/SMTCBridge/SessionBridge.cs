using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace SmtcBridge;

/// <summary>
/// Every Windows media session, in the JSON shape of the original Python SMTC Bridge, so widgets built for it keep
/// working. Field names, types and fallbacks follow SMTC Bridge 1.0.1.
///
/// The Python version read every session, cover included, again on each request (at most every 0.5 s). Here sessions are
/// read on their change events (plus a light poll of playback state and timeline), and a request returns the last
/// payload built. Tracking starts with the first request and stops after <see cref="IdleAfter"/> without one, so the app
/// does almost nothing while no widget is open.
///
/// Sessions of apps in "ignoredapps" are left out, and an app in "preferredapps" that is playing becomes the current
/// session. Direct player samples are merged at serialization time so the original Windows data stays available.
/// </summary>
public sealed partial class SessionBridge : IDisposable
{
    /// <summary>
    /// Media session objects come from other processes and hold native memory until the .NET finalizer releases them.
    /// The app's own heap is tiny, so a collection would rarely happen by itself; one every 30 ticks keeps memory flat.
    /// </summary>
    const int CollectEveryTicks = 30;

    static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(2);
    static readonly TimeSpan FullReadEvery = TimeSpan.FromSeconds(15);
    /// <summary>Media property events often arrive in pairs with stale data first; wait for the burst to settle.</summary>
    const long MediaSettleMs = 150;
    /// <summary>Many players attach the cover a moment after the title, so a changed track is read again after this.</summary>
    static readonly TimeSpan CoverRecheck = TimeSpan.FromSeconds(2);
    /// <summary>A media read that failed, or a cover that couldn't be fetched, is tried again after this.</summary>
    static readonly TimeSpan MediaRetry = TimeSpan.FromSeconds(2);
    /// <summary>
    /// The longest a refresh waits for one player's media. A slower read goes on by itself and is used when it ends, so a
    /// player that hangs doesn't hold up the others.
    /// </summary>
    static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(1);
    /// <summary>
    /// The longest a request waits for a connection to Windows' media sessions, and for a newer one when there is one
    /// already. It normally takes well under 0.1 seconds.
    /// </summary>
    static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(2), RenewLimit = TimeSpan.FromSeconds(0.5);
    static readonly TimeSpan ReconnectEvery = TimeSpan.FromSeconds(10);
    /// <summary>
    /// Only when <see cref="MediaService"/> can't tell whether the service restarted: a connection older than this is
    /// replaced as a precaution. Each new one leaves a few kilobytes behind in Windows' code, so not more often.
    /// </summary>
    static readonly TimeSpan RenewAfter = TimeSpan.FromMinutes(5);
    const int RpcServerUnavailable = unchecked((int)0x800706BA), RpcCallFailed = unchecked((int)0x800706BE),
        CallCanceled = unchecked((int)0x80010002);
    const int ThumbCacheSize = 8;
    /// <summary>The longest the first request waits for the direct player readers; their HTTP calls time out at 0.8 s.</summary>
    static readonly TimeSpan FirstPollWait = TimeSpan.FromSeconds(1.5);

    // Covers go out as base64 data URLs; the default encoder would escape every "+" as a six-character sequence.
    static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>Recently encoded covers, newest first: hash of the player's bytes → data URL.</summary>
    readonly LinkedList<(string Hash, string Url)> _thumbs = new();
    /// <summary>
    /// Kept while idle too: Windows refuses a new one for as long as any app with a media session is frozen, while one
    /// from before still works.
    /// </summary>
    SessionManager? _manager;
    /// <summary>The request for a manager that is still running, if any.</summary>
    Task<SessionManager>? _connecting;
    bool _subscribed;
    List<Entry> _entries = new();
    System.Threading.Timer? _tick;
    volatile bool _active, _rebuildPending;
    long _lastRequest; // Environment.TickCount64
    DateTime _lastFullRead;
    /// <summary>Windows' own pick of the current session.</summary>
    string? _current;
    bool _currentFailed;
    /// <summary>The next refresh gets a new manager, for when the Windows service behind the old one has gone.</summary>
    bool _reconnect;
    DateTime _nextReconnect, _connectedAt;
    readonly MediaService _service = new();
    /// <summary>The service's process when <see cref="_manager"/> was made, or null when unknown.</summary>
    int? _servicePid;
    bool _listFailed;
    volatile byte[]? _payload;
    int _ticks;
    volatile AppFilter _filter = AppFilter.None;
    volatile bool _filterChanged;
    volatile NowPlaying? _nowPlaying;
    volatile PlayerOptions _options = new();
    PlayerOptions? _runningOptions;
    DirectPlayers? _players;
    DirectTrack[] _samples = [];
    volatile string[] _appIds = [];
    /// <summary>The last cover Firefox gave together with an artist; see <see cref="DropLeftoverCover"/>.</summary>
    string? _firefoxCover;

    internal void Configure(Settings settings)
    {
        var next = settings.Players;
        var previous = _options;
        if (previous.Native.SequenceEqual(next.Native, StringComparer.OrdinalIgnoreCase))
            next = next with { Native = previous.Native };
        if (next != previous)
        {
            _options = next;
            if (_active) _ = RefreshSafeAsync(0, skipIfBusy: false);
        }
        SetFilter(settings.IgnoredApps, settings.PreferredApps);
    }

    /// <summary>What the current session is playing, or null when nothing is or no widget is asking.</summary>
    public NowPlaying? Current => _nowPlaying;

    /// <summary>True while sessions are being tracked, which is while widgets (or the tray icon) keep asking.</summary>
    public bool IsTracking => _active;

    /// <summary>Raised, on a background thread, when <see cref="Current"/> or <see cref="IsTracking"/> changes.</summary>
    public event Action? CurrentChanged;

    /// <summary>Applies "ignoredapps" and "preferredapps". Takes effect with the next payload, built at once.</summary>
    public void SetFilter(IReadOnlyList<string> ignored, IReadOnlyList<string> preferred)
    {
        var filter = new AppFilter(ignored, preferred);
        if (filter.SameAs(_filter)) return;
        _filter = filter;
        _filterChanged = true;
        if (_active) _ = RefreshSafeAsync(0, skipIfBusy: false);
    }

    /// <summary>Counts as a request without asking for the payload: starts tracking, or keeps it going.</summary>
    public void KeepAlive()
    {
        Interlocked.Exchange(ref _lastRequest, Environment.TickCount64);
        if (!_active) _ = ActivateSafeAsync();
    }

    async Task ActivateSafeAsync()
    {
        try { await ActivateAsync(); }
        catch (Exception ex) { Log.Write($"Starting to track media sessions failed: {ex.Message}"); }
    }

    /// <summary>
    /// The current payload. The first call after a quiet spell starts tracking and waits for the first full read.
    /// </summary>
    public async Task<byte[]> GetPayloadAsync()
    {
        Interlocked.Exchange(ref _lastRequest, Environment.TickCount64);
        if (!_active) await ActivateAsync();
        if (_payload is null) await RefreshAsync(skipIfBusy: false);
        return _payload ?? ErrorPayload("media sessions not ready");
    }

    /// <summary>The app ids of the current sessions, each once, for the /sessions page, and whether "ignoredapps" hides each.</summary>
    public async Task<IReadOnlyList<(string AppId, bool Ignored)>> ListAppsAsync()
    {
        await GetPayloadAsync();
        var filter = _filter;
        return _appIds.Select(id => (id, filter.IsIgnored(id))).ToList();
    }

    /// <summary>
    /// Back onto a pool thread. A Windows media call can finish on a thread of the player's media plumbing (often an STA),
    /// and the code after its await runs there; the next session call from that thread fails with RPC_E_WRONG_THREAD
    /// ("marshalled for a different thread"), so every read hops back first. Already on a pool thread: carries on.
    /// Methods that take the lock also hop first: started from the tray (UI thread), their wait for the lock would resume
    /// on the UI thread, and on Quit <see cref="Dispose"/> blocks that thread waiting for the same lock.
    /// </summary>
    static PoolHop ToPool() => default;

    readonly struct PoolHop : INotifyCompletion
    {
        public PoolHop GetAwaiter() => this;
        public bool IsCompleted => Thread.CurrentThread.IsThreadPoolThread;
        public void OnCompleted(Action continuation) => ThreadPool.UnsafeQueueUserWorkItem(_ => continuation(), null);
        public void GetResult() { }
    }

    async Task ActivateAsync()
    {
        await ToPool();
        await _gate.WaitAsync();
        try
        {
            if (_active) return;
            _reconnect |= IsConnectionOld; // the service may have restarted while idle
            _rebuildPending = true;
            _lastFullRead = DateTime.UtcNow;
            _payload = null;
            _active = true;
            _tick = new System.Threading.Timer(_ => Tick(), null, 1000, 1000);
            Log.Write("A widget asked for data, tracking all media sessions");
            RaiseCurrentChanged();
        }
        catch (Exception ex)
        {
            Log.Write($"Media session access failed: {ex.Message}");
            _payload = ErrorPayload(ex.Message);
            return;
        }
        finally { _gate.Release(); }
        await RefreshAsync(skipIfBusy: false);

        // The refresh above started the direct player readers. Give their first poll a moment, so the first answer
        // after a quiet spell already has, say, Winamp's progress instead of 0/0.
        if (_players is { } players && !players.FirstPoll.IsCompleted)
        {
            await Task.WhenAny(players.FirstPoll, Task.Delay(FirstPollWait));
            await RefreshAsync(skipIfBusy: false);
        }
    }

    /// <summary>
    /// Connects to Windows' media sessions before a widget asks. It is best done early, see <see cref="_manager"/>.
    /// </summary>
    public async Task PrepareAsync()
    {
        await ToPool();
        await _gate.WaitAsync();
        try
        {
            if (_manager is not null) return;
            await ConnectAsync();
            Collect();
        }
        catch (Exception ex) { Log.Write($"Connecting to Windows' media sessions failed: {ex.Message}"); }
        finally { _gate.Release(); }
    }

    /// <summary>Gets a new session manager. When that fails, the old one stays in use. Call with the gate held.</summary>
    async Task ConnectAsync()
    {
        if (_connecting is { IsFaulted: true, Exception: not null }) _connecting = null; // an earlier try, failed since
        var request = _connecting ??= Task.Run(async () => await SessionManager.RequestAsync());
        try { await request.WaitAsync(_manager is null ? ConnectLimit : RenewLimit); }
        catch (TimeoutException) when (!request.IsCompleted)
        {
            // It goes on, and the next try waits for the same one.
            throw new TimeoutException("Windows' media sessions don't answer. An app that plays media may have frozen.");
        }
        catch
        {
            _connecting = null;
            throw;
        }
        finally { await ToPool(); }
        _connecting = null;
        var manager = await request ?? throw new InvalidOperationException("media session manager unavailable");
        Unsubscribe();
        _manager = manager;
        _connectedAt = DateTime.UtcNow;
        _servicePid = _service.ProcessId;
    }

    bool IsConnectionOld => _servicePid is null && DateTime.UtcNow - _connectedAt > RenewAfter;

    /// <summary>Connects again with the next refresh, but not again and again when that doesn't help.</summary>
    void ServiceGone()
    {
        if (DateTime.UtcNow < _nextReconnect) return;
        Log.Write("Windows' media session service has gone or restarted, connecting again");
        _nextReconnect = DateTime.UtcNow + ReconnectEvery;
        _reconnect = _rebuildPending = true;
    }

    /// <summary>Call with the gate held.</summary>
    void Subscribe()
    {
        if (_subscribed || _manager is not { } manager) return;
        manager.SessionsChanged += OnSessionsChanged;
        manager.CurrentSessionChanged += OnCurrentChanged;
        _subscribed = true;
    }

    /// <summary>Call with the gate held.</summary>
    void Unsubscribe()
    {
        if (!_subscribed || _manager is not { } manager) return;
        _subscribed = false;
        try
        {
            manager.SessionsChanged -= OnSessionsChanged;
            manager.CurrentSessionChanged -= OnCurrentChanged;
        }
        catch { /* the Windows service behind it may be gone */ }
    }

    /// <summary>The current sessions, from a new manager when there is none or <see cref="_reconnect"/> asks for it. Call with the gate held.</summary>
    async Task<IReadOnlyList<Session>> ListSessionsAsync()
    {
        if (_manager is null || _reconnect)
        {
            try { await ConnectAsync(); }
            catch (Exception ex) when (_manager is not null) { Log.Write($"Keeping the earlier connection: {ex.Message}"); }
            _reconnect = false;
        }
        try
        {
            Subscribe();
            return _manager!.GetSessions();
        }
        catch
        {
            _reconnect = true;
            throw;
        }
    }

    void Tick()
    {
        if (Environment.TickCount64 - Interlocked.Read(ref _lastRequest) > IdleAfter.TotalMilliseconds)
        {
            _ = DeactivateAsync();
            return;
        }
        if (++_ticks % CollectEveryTicks == 0) Collect();
        _ = RefreshSafeAsync(0, skipIfBusy: true);
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    async Task DeactivateAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!_active || Environment.TickCount64 - Interlocked.Read(ref _lastRequest) <= IdleAfter.TotalMilliseconds) return;
            StopTracking();
            Log.Write("No requests for a while, stopped tracking media sessions");
            Collect();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Call with the gate held.</summary>
    void StopTracking()
    {
        _active = false;
        _tick?.Dispose();
        _tick = null;
        _players?.Dispose();
        _players = null;
        _runningOptions = null;
        _samples = [];
        _appIds = [];
        Unsubscribe();
        foreach (var e in _entries) e.Unsubscribe();
        _entries = new();
        _thumbs.Clear();
        _firefoxCover = null;
        _current = null;
        _payload = null;
        _nowPlaying = null;
        RaiseCurrentChanged();
    }

    void OnSessionsChanged(SessionManager m, SessionsChangedEventArgs e)
    {
        _rebuildPending = true;
        _ = RefreshSafeAsync(50, skipIfBusy: false);
    }

    void OnCurrentChanged(SessionManager m, CurrentSessionChangedEventArgs e) => _ = RefreshSafeAsync(30, skipIfBusy: false);

    async Task RefreshSafeAsync(int delayMs, bool skipIfBusy)
    {
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            await RefreshAsync(skipIfBusy);
        }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { Log.Write($"Refresh failed: {ex.Message}"); }
    }

    /// <summary>
    /// Reads what changed and rebuilds the payload when anything did. Playback state and timeline are cheap and read
    /// every time; media properties and the cover only when their event fired, after a track change, or every 15 seconds.
    /// </summary>
    async Task RefreshAsync(bool skipIfBusy)
    {
        await ToPool();
        if (skipIfBusy) { if (!await _gate.WaitAsync(0)) return; }
        else await _gate.WaitAsync();
        try
        {
            if (!_active) return;
            var changed = false;
            var options = _options;
            if (_runningOptions != options)
            {
                _players?.Dispose();
                _players = new DirectPlayers(options, () => _ = RefreshSafeAsync(0, skipIfBusy: true));
                _players.Start();
                _runningOptions = options;
                changed = true;
            }
            if (_players is { } players && players.Latest != _samples)
            {
                _samples = players.Latest;
                changed = true;
            }
            if (_filterChanged)
            {
                _filterChanged = false;
                changed = true;
            }

            var now = DateTime.UtcNow;
            var full = now - _lastFullRead > FullReadEvery;
            if (full) _lastFullRead = now;

            // After the Windows service behind them restarted, an old manager still lists the sessions it had, and no new ones.
            if (_manager is not null && _servicePid is { } pid && _service.ProcessId != pid) ServiceGone();
            if (full && _entries.Count == 0 && IsConnectionOld) _reconnect = _rebuildPending = true;

            if (_rebuildPending)
            {
                // Sessions come and go rarely, so every entry is made again; the cover cache spares re-encoding art.
                var sessions = await ListSessionsAsync();
                foreach (var e in _entries) e.Unsubscribe();
                _entries = sessions
                    .Select(s => new Entry(s,
                        mediaChanged: () => _ = RefreshSafeAsync((int)MediaSettleMs + 10, skipIfBusy: false),
                        stateChanged: () => _ = RefreshSafeAsync(30, skipIfBusy: false)))
                    .ToList();
                _rebuildPending = false;
                changed = true;
            }

            foreach (var e in _entries)
            {
                try
                {
                    await ToPool();
                    if (e.RecheckAt is { } due && now >= due)
                    {
                        e.RecheckAt = null;
                        e.MarkMediaDirty(settled: true);
                    }
                    // Playback state first: it is cheap, and a failed media read below must not hold it back.
                    var playback = ReadPlayback(e.Session);
                    var timeline = ReadTimeline(e.Session);
                    if (playback != e.Playback || timeline != e.Timeline)
                    {
                        e.Playback = playback;
                        e.Timeline = timeline;
                        changed = true;
                    }
                    // While a cover is still being fetched, a new track must not wait for it.
                    if (!e.PropertiesRead.IsRunning &&
                        ((full && !e.CoverRead.IsRunning) || (e.MediaDirty && Environment.TickCount64 - e.MediaDirtyAt >= MediaSettleMs)))
                    {
                        e.MediaDirty = false;
                        await ReadMediaAsync(e);
                        changed = true;
                        e.LastError = null;
                    }
                }
                catch (Exception ex)
                {
                    // A session that closed mid-read (SessionsChanged rebuilds the list), or a player that failed this
                    // once: foobar2000 can fail the first read with RPC_E_WRONG_THREAD. Try its media again shortly
                    // instead of waiting for the next track.
                    if (e.LastError is null) Log.Write($"Reading {e.AppId} failed: {ex.Message}"); // once, until it works again
                    e.LastError = ex.Message;
                    e.RecheckAt ??= DateTime.UtcNow + RetryAfter(ex);
                    if (ex.HResult is RpcServerUnavailable or RpcCallFailed) ServiceGone();
                }
            }

            var current = _current;
            try
            {
                current = _manager?.GetCurrentSession()?.SourceAppUserModelId;
                _currentFailed = false;
            }
            catch
            {
                // Either that session has just closed, or the manager is dead; listing the sessions again finds out.
                if (!_currentFailed) _rebuildPending = true;
                _currentFailed = true;
            }
            if (current != _current) { _current = current; changed = true; }

            if (changed || _payload is null) _payload = Build();
            _listFailed = false;
        }
        catch (Exception ex)
        {
            if (!_listFailed) Log.Write($"Listing media sessions failed: {ex.Message}"); // once, not every second
            _listFailed = true;
            _payload = ErrorPayload(ex.Message);
        }
        finally { _gate.Release(); }
    }

    async Task ReadMediaAsync(Entry e)
    {
        var props = await e.PropertiesRead.GetAsync("", () => e.Session.TryGetMediaPropertiesAsync().AsTask(), () => ReadAgain(e));
        await ToPool();
        if (props is null)
        {
            e.Media = MediaSnap.Missing;
            e.TrackKey = "";
            return;
        }
        var key = $"{props.Title}\u0001{props.Artist}\u0001{props.AlbumTitle}";
        var sameTrack = key == e.TrackKey;
        if (!sameTrack)
        {
            e.TrackKey = key;
            e.RecheckAt = DateTime.UtcNow + CoverRecheck;
        }
        // The text goes out even when the cover or genres can't be read: the cover is an object the player hands over,
        // and fetching it may fail where the title doesn't. Without this, one failure left the whole track "Unknown".
        var genres = TryRead(() => props.Genres?.ToArray(), e, "genres") ?? [];
        string? cover;
        try { cover = DropLeftoverCover(e.AppId, props.Artist, await ReadThumbAsync(e, key, props.Thumbnail)); }
        catch (Exception ex)
        {
            await ToPool();
            ReadFailed(e, "cover", ex);
            cover = sameTrack ? e.Media.Thumbnail : null; // one failed read must not take away a cover already shown
        }
        e.Media = new MediaSnap(
            props.Title ?? "", props.Artist ?? "", props.AlbumTitle ?? "", props.AlbumArtist ?? "",
            props.TrackNumber, props.AlbumTrackCount, genres, props.Subtitle ?? "",
            cover);
    }

    /// <summary>
    /// Firefox keeps publishing the previous cover when it moves to a page that gives none, so a video on a plain page
    /// would show the last song's artwork. Such a page gives no artist either: the last cover that came with an artist is
    /// left out when it comes back without one.
    /// </summary>
    string? DropLeftoverCover(string appId, string? artist, string? cover)
    {
        if (cover is null || AppNames.Firefox(appId) is null) return cover;
        if (string.IsNullOrEmpty(artist)) return cover == _firefoxCover ? null : cover;
        _firefoxCover = cover;
        return cover;
    }

    /// <summary>One media property, or null when reading it fails; the media are then read again shortly.</summary>
    static T? TryRead<T>(Func<T?> read, Entry e, string what) where T : class
    {
        try { return read(); }
        catch (Exception ex)
        {
            ReadFailed(e, what, ex);
            return null;
        }
    }

    static void ReadFailed(Entry e, string what, Exception ex)
    {
        var message = $"Could not read the {what} of {e.AppId}: {ex.Message}";
        if (e.LastPropertyError != message) Log.Write(message); // once, not on every retry
        e.LastPropertyError = message;
        e.RecheckAt ??= DateTime.UtcNow + RetryAfter(ex);
    }

    /// <summary>Windows gives up on a frozen player after 10 seconds; each new try makes the others wait a little.</summary>
    static TimeSpan RetryAfter(Exception ex) => ex.HResult == CallCanceled ? FullReadEvery : MediaRetry;

    /// <summary>A slow read has ended: uses its result now.</summary>
    void ReadAgain(Entry e)
    {
        e.MarkMediaDirty(settled: true);
        _ = RefreshSafeAsync(0, skipIfBusy: false);
    }

    /// <summary>
    /// A read that waits for the player. <see cref="GetAsync"/> waits for at most <see cref="ReadLimit"/> and then throws
    /// TimeoutException, but the read goes on, and the next call for the same key gets its result.
    /// </summary>
    sealed class PlayerRead<T>
    {
        Task<T>? _task;
        string? _key;
        bool _late;

        /// <summary>True while a read that took too long still runs.</summary>
        public bool IsRunning => _task is { IsCompleted: false };

        public async Task<T> GetAsync(string key, Func<Task<T>> read, Action endedLate)
        {
            if (_task is null || _key != key)
            {
                _task = Task.Run(read); // its own thread, because the call itself can block too
                _key = key;
                _late = false;
            }
            var task = _task;
            try { await task.WaitAsync(_late ? TimeSpan.Zero : ReadLimit); }
            catch (TimeoutException) when (!task.IsCompleted)
            {
                if (_late) throw;
                _late = true;
                _ = task.ContinueWith(_ => endedLate(), TaskScheduler.Default);
                throw;
            }
            catch
            {
                _task = null;
                throw;
            }
            _task = null;
            return await task;
        }
    }

    /// <summary>
    /// The cover as a data URL. Large artwork is scaled down first (SMTC Bridge sends it at full size on every request),
    /// and recently seen covers are not encoded again. Null when there is none; throws when it can't be read.
    /// </summary>
    async Task<string?> ReadThumbAsync(Entry e, string track, IRandomAccessStreamReference? thumb)
    {
        if (thumb is null) return null;
        var (bytes, type) = await e.CoverRead.GetAsync(track, () => LoadThumbAsync(thumb), () => ReadAgain(e));
        await ToPool();
        if (bytes is null) return null;

        var hash = Convert.ToHexString(SHA1.HashData(bytes));
        for (var node = _thumbs.First; node is not null; node = node.Next)
        {
            if (node.Value.Hash != hash) continue;
            _thumbs.Remove(node);
            _thumbs.AddFirst(node);
            return node.Value.Url;
        }

        var url = Thumbnail.ToDataUrl(bytes, type);
        _thumbs.AddFirst((hash, url));
        while (_thumbs.Count > ThumbCacheSize) _thumbs.RemoveLast();
        return url;
    }

    /// <summary>The player's own bytes. It can go on after its caller stopped waiting, so it uses nothing of this class.</summary>
    static async Task<(byte[]? Bytes, string? Type)> LoadThumbAsync(IRandomAccessStreamReference thumb)
    {
        using var stream = await thumb.OpenReadAsync();
        await ToPool();
        if (stream.Size is 0 or > 20_000_000) return default;
        var type = stream.ContentType;
        using var net = stream.AsStreamForRead();
        using var ms = new MemoryStream();
        await net.CopyToAsync(ms);
        return (ms.ToArray(), type);
    }

    static PlaybackSnap ReadPlayback(Session s)
    {
        var pb = s.GetPlaybackInfo();
        if (pb is null) return PlaybackSnap.Missing;
        return new PlaybackSnap((int?)pb.AutoRepeatMode ?? 0, pb.IsShuffleActive, pb.PlaybackRate,
            (int)pb.PlaybackStatus, (int?)pb.PlaybackType ?? 0);
    }

    static TimelineSnap ReadTimeline(Session s)
    {
        var t = s.GetTimelineProperties();
        if (t is null) return TimelineSnap.Missing;
        return new TimelineSnap(Ms(t.EndTime), PythonTime(t.LastUpdatedTime), Ms(t.MaxSeekTime), Ms(t.MinSeekTime),
            Ms(t.Position), Ms(t.StartTime));
    }

    /// <summary>Whole milliseconds, cut toward zero like SMTC Bridge's int(total_seconds() * 1000).</summary>
    static long Ms(TimeSpan t) => (long)(t.TotalSeconds * 1000);

    /// <summary>
    /// SMTC Bridge sends this time as Python's str(datetime): "2026-12-11 10:23:45.123456+00:00", with the fraction left
    /// out when it is zero. Widgets may parse it, so the format is copied exactly.
    /// </summary>
    static string PythonTime(DateTimeOffset t)
    {
        var utc = t.ToUniversalTime();
        var micro = utc.Ticks % TimeSpan.TicksPerSecond / 10;
        return utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
               + (micro != 0 ? "." + micro.ToString("D6", CultureInfo.InvariantCulture) : "") + "+00:00";
    }

    /// <summary>Call with the gate held. Also updates <see cref="Current"/>.</summary>
    byte[] Build()
    {
        var filter = _filter;
        var all = _entries.Select(e => new Snapshot(e.AppId, e.Media, e.Playback, e.Timeline, e.LastError)).ToList();
        MergePlayers(all, _samples);
        _appIds = all.Select(e => e.AppId).Distinct().ToArray();
        var visible = filter.Ignored.Count == 0 ? all : all.Where(e => !filter.IsIgnored(e.AppId)).ToList();
        var current = PickCurrent(visible, filter);
        UpdateNowPlaying(visible, current);

        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("app_version", AppInfo.Version);
            w.WriteString("os", AppInfo.Os);
            WriteNullable(w, "current_session_id", current);
            w.WriteStartArray("sessions");
            foreach (var e in visible)
            {
                w.WriteStartObject();
                w.WriteString("source_app_id", e.AppId);

                var p = e.Playback;
                w.WriteStartObject("playback_info");
                w.WriteNumber("AutoRepeatMode", p.AutoRepeatMode);
                if (p.IsShuffleActive is { } shuffle) w.WriteBoolean("IsShuffleActive", shuffle); else w.WriteNull("IsShuffleActive");
                if (p.PlaybackRate is { } rate) w.WriteNumber("PlaybackRate", rate); else w.WriteNull("PlaybackRate");
                w.WriteNumber("PlaybackStatus", p.PlaybackStatus);
                w.WriteNumber("PlaybackType", p.PlaybackType);
                w.WriteEndObject();

                var t = e.Timeline;
                w.WriteStartObject("timeline_properties");
                w.WriteNumber("EndTime", t.EndTime);
                WriteNullable(w, "LastUpdatedTime", t.LastUpdatedTime);
                w.WriteNumber("MaxSeekTime", t.MaxSeekTime);
                w.WriteNumber("MinSeekTime", t.MinSeekTime);
                w.WriteNumber("Position", t.Position);
                w.WriteNumber("StartTime", t.StartTime);
                w.WriteEndObject();

                var m = e.Media;
                w.WriteStartObject("media_properties");
                w.WriteString("Title", m.Title);
                w.WriteString("Artist", m.Artist);
                w.WriteString("AlbumTitle", m.AlbumTitle);
                w.WriteString("AlbumArtist", m.AlbumArtist);
                w.WriteNumber("TrackNumber", m.TrackNumber);
                w.WriteNumber("AlbumTrackCount", m.AlbumTrackCount);
                w.WriteStartArray("Genres");
                foreach (var g in m.Genres) w.WriteStringValue(g);
                w.WriteEndArray();
                w.WriteString("Subtitle", m.Subtitle);
                WriteNullable(w, "Thumbnail", m.Thumbnail);
                w.WriteEndObject();

                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        var payload = ms.ToArray();
        if (Log.Verbose) DebugSnapshot(payload, all, visible, current);
        return payload;
    }

    string? _lastDebugSummary;

    /// <summary>
    /// Debug builds: logs what each session holds whenever that changes (the timeline aside, which changes constantly),
    /// and keeps the latest payload in logs\last-payload.json, with covers shortened to their type and length.
    /// </summary>
    void DebugSnapshot(byte[] payload, List<Snapshot> all, List<Snapshot> visible, string? current)
    {
        static string Cover(string? url) => url is null ? "none" : $"{url[..Math.Max(0, url.IndexOf(';'))]} {url.Length} chars";
        var summary = $"current_session_id={current ?? "null"} (Windows picked {_current ?? "null"}), {all.Count} session(s)" +
                      string.Concat(all.Select(e =>
                          $"\n    {e.AppId}{(visible.Contains(e) ? "" : " [ignored]")}: status={e.Playback.PlaybackStatus} " +
                          $"type={e.Playback.PlaybackType} title=\"{e.Media.Title}\" artist=\"{e.Media.Artist}\" " +
                          $"album=\"{e.Media.AlbumTitle}\" cover={Cover(e.Media.Thumbnail)} end={e.Timeline.EndTime} ms" +
                          (e.LastError is null ? "" : $" lastError=\"{e.LastError}\"")));
        if (summary == _lastDebugSummary) return;
        _lastDebugSummary = summary;
        Log.Debug("Sessions: " + summary);
        try
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(payload);
            foreach (var session in root?["sessions"]?.AsArray() ?? new System.Text.Json.Nodes.JsonArray())
                if (session?["media_properties"] is System.Text.Json.Nodes.JsonObject media && media["Thumbnail"]?.GetValue<string>() is { } url)
                    media["Thumbnail"] = $"<{Cover(url)}>";
            Log.DebugFile("last-payload.json", root?.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "");
        }
        catch (Exception ex) { Log.Debug($"Could not write last-payload.json: {ex.Message}"); }
    }

    /// <summary>
    /// The session widgets should show. Without filters, Windows' own pick, as in SMTC Bridge. With them: a preferred app
    /// that is playing, in the order listed; else Windows' pick; and when Windows picked an ignored app, another session,
    /// playing ones first.
    /// </summary>
    string? PickCurrent(List<Snapshot> visible, AppFilter filter)
    {
        const int Playing = 4; // GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
        foreach (var wanted in filter.Preferred)
            if (visible.FirstOrDefault(e => e.Playback.PlaybackStatus == Playing && AppFilter.Matches(e.AppId, wanted)) is { } preferred)
                return preferred.AppId;
        var windows = visible.FirstOrDefault(e => e.AppId == _current);
        if (windows?.Playback.PlaybackStatus == Playing) return _current;
        if (visible.FirstOrDefault(e => e.DirectOnly && e.Playback.PlaybackStatus == Playing) is { } direct)
            return direct.AppId;
        if (_current is null) return visible.FirstOrDefault(e => e.DirectOnly)?.AppId;
        if (!filter.IsIgnored(_current)) return _current;
        return (visible.FirstOrDefault(e => e.Playback.PlaybackStatus == Playing)
                ?? visible.FirstOrDefault(e => filter.IsPreferred(e.AppId))
                ?? visible.FirstOrDefault())?.AppId;
    }

    void UpdateNowPlaying(List<Snapshot> visible, string? currentId)
    {
        var e = currentId is null ? null : visible.FirstOrDefault(x => x.AppId == currentId);
        var now = e is null
            ? null
            : new NowPlaying(e.AppId, e.Media.Title, e.Media.Artist, e.Media.AlbumTitle, e.Playback.PlaybackStatus, e.Media.Thumbnail);
        if (now == _nowPlaying) return;
        _nowPlaying = now;
        RaiseCurrentChanged();
    }

    void RaiseCurrentChanged()
    {
        try { CurrentChanged?.Invoke(); }
        catch (Exception ex) { Log.Write($"Updating the now-playing display failed: {ex.Message}"); }
    }

    /// <summary>SMTC Bridge's answer when reading the sessions fails.</summary>
    static byte[] ErrorPayload(string message)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteNull("current_session_id");
            w.WriteStartArray("sessions");
            w.WriteEndArray();
            w.WriteString("error", message);
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    static void WriteNullable(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null) w.WriteNull(name); else w.WriteString(name, value);
    }

    public void Dispose()
    {
        // Runs on the UI thread at exit. A wait without a limit could hang the app there, still holding its mutex and
        // port, so after 2 seconds tracking stops anyway.
        var held = _gate.Wait(TimeSpan.FromSeconds(2));
        if (!held) Log.Write("A media session read was still running at exit; stopping anyway");
        try { StopTracking(); }
        finally { if (held) _gate.Release(); }
        _service.Dispose();
    }

    /// <summary>One media session and what was last read from it.</summary>
    sealed class Entry
    {
        public readonly Session Session;
        public readonly string AppId;
        public MediaSnap Media = MediaSnap.Missing;
        public PlaybackSnap Playback = PlaybackSnap.Missing;
        public TimelineSnap Timeline = TimelineSnap.Missing;
        public string TrackKey = "";
        public DateTime? RecheckAt;
        public readonly PlayerRead<GlobalSystemMediaTransportControlsSessionMediaProperties?> PropertiesRead = new();
        public readonly PlayerRead<(byte[]? Bytes, string? Type)> CoverRead = new();
        public string? LastError;
        public string? LastPropertyError;
        public volatile bool MediaDirty = true;
        public long MediaDirtyAt; // Environment.TickCount64; 0 reads at once

        readonly TypedEventHandler<Session, MediaPropertiesChangedEventArgs> _onMedia;
        readonly TypedEventHandler<Session, PlaybackInfoChangedEventArgs> _onPlayback;
        readonly TypedEventHandler<Session, TimelinePropertiesChangedEventArgs> _onTimeline;

        public Entry(Session session, Action mediaChanged, Action stateChanged)
        {
            Session = session;
            AppId = session.SourceAppUserModelId ?? "";
            _onMedia = (_, _) => { MarkMediaDirty(settled: false); mediaChanged(); };
            _onPlayback = (_, _) => stateChanged();
            _onTimeline = (_, _) => stateChanged();
            Session.MediaPropertiesChanged += _onMedia;
            Session.PlaybackInfoChanged += _onPlayback;
            Session.TimelinePropertiesChanged += _onTimeline;
        }

        public void MarkMediaDirty(bool settled)
        {
            Interlocked.Exchange(ref MediaDirtyAt, settled ? 0 : Environment.TickCount64);
            MediaDirty = true;
        }

        public void Unsubscribe()
        {
            try
            {
                Session.MediaPropertiesChanged -= _onMedia;
                Session.PlaybackInfoChanged -= _onPlayback;
                Session.TimelinePropertiesChanged -= _onTimeline;
            }
            catch { /* the session may already be gone */ }
        }
    }

    /// <summary>
    /// "ignoredapps" and "preferredapps": parts of app ids, matched ignoring case. The names in
    /// <see cref="AppNames.Known"/> match too, such as "firefox", whose id is only a code.
    /// </summary>
    sealed record AppFilter(IReadOnlyList<string> Ignored, IReadOnlyList<string> Preferred)
    {
        public static readonly AppFilter None = new([], []);

        public bool IsEmpty => Ignored.Count == 0 && Preferred.Count == 0;
        public bool IsIgnored(string appId) => Ignored.Any(i => Matches(appId, i));
        public bool IsPreferred(string appId) => Preferred.Any(p => Matches(appId, p));
        public bool SameAs(AppFilter other) => Ignored.SequenceEqual(other.Ignored) && Preferred.SequenceEqual(other.Preferred);
        public static bool Matches(string appId, string part) =>
            appId.Contains(part, StringComparison.OrdinalIgnoreCase) ||
            AppNames.Known(appId)?.Contains(part, StringComparison.OrdinalIgnoreCase) == true;
    }

    sealed record MediaSnap(string Title, string Artist, string AlbumTitle, string AlbumArtist, int TrackNumber,
        int AlbumTrackCount, string[] Genres, string Subtitle, string? Thumbnail)
    {
        /// <summary>SMTC Bridge's values when a session has no media properties.</summary>
        public static readonly MediaSnap Missing = new("Unknown", "Unknown", "Unknown", "Unknown", 0, 0, [], "", null);
    }

    readonly record struct PlaybackSnap(int AutoRepeatMode, bool? IsShuffleActive, double? PlaybackRate, int PlaybackStatus, int PlaybackType)
    {
        public static readonly PlaybackSnap Missing = new(0, false, 1.0, 0, 0);
    }

    readonly record struct TimelineSnap(long EndTime, string? LastUpdatedTime, long MaxSeekTime, long MinSeekTime, long Position, long StartTime)
    {
        public static readonly TimelineSnap Missing = new(0, null, 0, 0, 0, 0);
    }
}

/// <summary>What the current session is playing, for the tray tooltip and the status page.</summary>
public sealed record NowPlaying(string AppId, string Title, string Artist, string Album, int PlaybackStatus, string? Thumbnail)
{
    public string Status => PlaybackStatus switch
    {
        0 => "Closed", 1 => "Opened", 2 => "Changing", 3 => "Stopped", 4 => "Playing", 5 => "Paused", _ => "Unknown",
    };

    public string AppName => AppNames.Short(AppId);
}
