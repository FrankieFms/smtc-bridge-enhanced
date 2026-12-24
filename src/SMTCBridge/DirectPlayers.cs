using System.Diagnostics;

namespace SmtcBridge;

internal sealed record PlayerOptions
{
    public string[] Native { get; init; } = ["aimp", "winamp", "wacup", "wmplayer", "itunes", "mediaplayer"];
    public int BeefwebPort { get; init; } = 8880;
    public string BeefwebUser { get; init; } = "";
    public string BeefwebPassword { get; init; } = "";
    public int VlcPort { get; init; } = 8080;
    public string VlcPassword { get; init; } = "";
    public bool Enabled(string name) => Native.Contains(name, StringComparer.OrdinalIgnoreCase);
    public override string ToString() => $"nativeplayers=[{string.Join(", ", Native)}] beefwebport={BeefwebPort} " +
        $"vlc={(VlcPassword.Length == 0 ? "disabled" : VlcPort)}";
}

// Times use the same units as the bridge's timeline. Never export local filenames or API URLs.
internal sealed record DirectTrack(string App, string Title, string Artist, string Album,
    bool Playing, long Position, long Duration, string? Cover = null, double Rate = 1)
{
    public DateTimeOffset Sampled { get; } = DateTimeOffset.UtcNow;
    /// <summary>Set when only the position is known, as a part of the duration (0 to 1). It never adds a session.</summary>
    public double? Fraction { get; init; }
}

/// <summary>
/// One worker per active tracking period. The STA pumps messages for Windows Media Player and AIMP.
/// No player calls run under SessionBridge's gate or on the tray thread.
/// </summary>
internal sealed class DirectPlayers(PlayerOptions options, Action changed) : IDisposable
{
    readonly CancellationTokenSource _stop = new();
    readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task FirstPoll => _ready.Task;
    volatile DirectTrack[] _latest = [];
    public DirectTrack[] Latest => _latest;
    readonly HashSet<string> _errors = new();

    public void Start()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "Direct media players" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    void Run()
    {
        try
        {
            using var native = new NativePlayers();
            using var legacy = new LegacyPlayer();
            using var itunes = new ITunesPlayer();
            var slider = new MediaPlayerSlider();
            using var beefweb = new HttpPlayer("foobar2000", options.BeefwebPort, options.BeefwebUser, options.BeefwebPassword);
            using var vlc = new HttpPlayer("vlc", options.VlcPort, "", options.VlcPassword);
            using var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            using var context = new ApplicationContext();
            using var dispatcher = new Control();
            dispatcher.CreateControl();
            using var registration = _stop.Token.Register(() => dispatcher.BeginInvoke(context.ExitThread));

            var tracks = new List<DirectTrack>();
            void Publish()
            {
                if (_stop.IsCancellationRequested) return;
                var all = new List<DirectTrack>(tracks);
                if (beefweb.Latest is { } fb) all.Add(fb);
                if (vlc.Latest is { } video) all.Add(video);
                if (itunes.Latest is { } song) all.Add(song);
                if (slider.Latest is { } seek) all.Add(seek);
                if (all.SequenceEqual(_latest)) return;
                _latest = all.ToArray();
                changed();
            }

            async Task PollAsync()
            {
                if (_stop.IsCancellationRequested) return;
                tracks.Clear();
                void Read(string name, Func<DirectTrack?> read)
                {
                    try
                    {
                        if (read() is { } track) tracks.Add(track);
                        _errors.Remove(name);
                    }
                    catch (Exception ex)
                    {
                        if (_errors.Add(name)) Log.Debug($"{name} unavailable ({ex.GetType().Name})");
                    }
                }

                if (options.Enabled("aimp")) Read("AIMP", native.ReadAimp);
                if (options.Enabled("winamp")) Read("Winamp", () => NativePlayers.ReadWinamp("winamp"));
                if (options.Enabled("wacup")) Read("WACUP", () => NativePlayers.ReadWinamp("wacup"));
                if (options.Enabled("wmplayer")) Read("Windows Media Player", legacy.Read);
                Publish();
                var foo = options.BeefwebPort > 0 ? beefweb.PollAsync(Publish, _stop.Token) : Task.CompletedTask;
                var video = options.VlcPassword.Length != 0 && options.VlcPort > 0
                    ? vlc.PollAsync(Publish, _stop.Token) : Task.CompletedTask;
                var song = options.Enabled("itunes") ? itunes.PollAsync(Publish, _stop.Token) : Task.CompletedTask;
                var seek = options.Enabled("mediaplayer") ? slider.PollAsync(Publish, _stop.Token) : Task.CompletedTask;
                await Task.WhenAll(foo, video, song, seek);
                _ready.TrySetResult();
            }
            timer.Tick += (_, _) => _ = PollAsync();
            timer.Start();
            dispatcher.BeginInvoke(() => _ = PollAsync());
            Application.Run(context);
        }
        catch (Exception ex) { Log.Write($"Direct player monitoring stopped: {ex.GetType().Name}"); }
        finally { _ready.TrySetResult(); }
    }

    static readonly int SessionId = GetSessionId();
    static int GetSessionId()
    {
        using var process = Process.GetCurrentProcess();
        return process.SessionId;
    }

    /// <summary>Slow: Windows collects every process and thread, 5 ms on a busy PC. Not for every poll.</summary>
    internal static bool Running(string name)
    {
        var processes = Process.GetProcessesByName(name);
        try
        {
            return processes.Any(p => p.SessionId == SessionId);
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    public void Dispose() => _stop.Cancel();
}
