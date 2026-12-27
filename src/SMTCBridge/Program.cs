using System.Diagnostics;
using System.Net.Sockets;

namespace SmtcBridge;

static class Program
{
    [STAThread]
    static void Main()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) Log.Crash(ex); };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Write($"Background task failed: {e.Exception.GetBaseException().Message}");
            e.SetObserved();
        };
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Crash(e.Exception);
        ApplicationConfiguration.Initialize();

        // The Python version named its lock after its version, so two different versions could run at once, and it
        // recorded a second launch as a crash. This name stays the same across versions; a second launch just says so.
        using var single = new Mutex(true, @"Local\SMTCBridgeEnhanced", out var first);
        if (!first)
        {
            MessageBox.Show(
                "SMTC Bridge is already running.\n\nLook for its icon in the system tray. You may need to click the ^ arrow to see it.",
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Log.Debug(AppInfo.Describe());
        var settings = Settings.Load();
        Log.Debug($"Settings: {settings.Describe()}");
        using var sessions = new SessionBridge();
        sessions.Configure(settings);
        using var server = new Server(settings, sessions);
        try { server.Start(); }
        catch (SocketException ex)
        {
            // The Python version wrote this to error.txt and kept a tray icon running with no server behind it.
            Log.Write($"Server could not start on {settings.Host}:{settings.Port}: {ex.SocketErrorCode} {ex.Message}");
            MessageBox.Show(
                $"SMTC Bridge couldn't start its server on {settings.Host}:{settings.Port}.\n\n{Describe(ex, settings)}\n\n" +
                $"To use another host or port, change them in:\n{Settings.FilePath}",
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Log.Write($"{AppInfo.Name} {AppInfo.Version}{AppInfo.BuildSuffix} started on {settings.Host}:{settings.Port}");
        _ = sessions.PrepareAsync();
        Application.Run(new TrayContext(settings, server, sessions));
    }

    /// <summary>Why the server couldn't listen, in words a person can act on.</summary>
    public static string Describe(SocketException ex, Settings settings) => ex.SocketErrorCode switch
    {
        SocketError.AddressAlreadyInUse or SocketError.AccessDenied =>
            $"Another program is using port {settings.Port}. If the original SMTC Bridge is running, quit it first.",
        SocketError.AddressNotAvailable => $"{settings.Host} is not an address of this PC.",
        _ => ex.Message,
    };

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"Could not open {target}: {ex.Message}"); }
    }
}

sealed class TrayContext : ApplicationContext
{
    /// <summary>Windows cuts tray tooltips at 127 characters; WinForms refuses longer text.</summary>
    const int TooltipMax = 127;

    readonly Server _server;
    readonly SessionBridge _sessions;
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _startup, _notify, _network, _update, _checkUpdates;
    readonly SettingsWatcher _watcher;
    readonly UpdateChecker _updates = new();
    readonly SynchronizationContext _ui;
    /// <summary>What settings.ini says. The server's own copy has the host and port it actually listens on.</summary>
    Settings _settings;
    Version? _newVersion;
    /// <summary>What clicking the notification on screen does, if anything.</summary>
    Action? _onNotificationClick;

    string LocalUrl => _server.Settings.LocalUrl;

    public TrayContext(Settings settings, Server server, SessionBridge sessions)
    {
        _settings = settings;
        _server = server;
        _sessions = sessions;

        var menu = new ContextMenuStrip();
        // Creating the first control installed the WinForms context; events from other threads come back through it.
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _network = new ToolStripMenuItem("Copy network address", null, (_, _) => CopyNetworkAddress());
        _startup = new ToolStripMenuItem("Start with Windows", null, (_, _) => StartupShortcut.Set(!StartupShortcut.Enabled));
        _notify = new ToolStripMenuItem("Show startup notification", null, (_, _) => Toggle(Settings.StartupNotificationKey, _settings.StartupNotification));
        _checkUpdates = new ToolStripMenuItem("Check for updates", null, (_, _) => Toggle(Settings.CheckForUpdatesKey, _settings.CheckForUpdates));
        _update = new ToolStripMenuItem("Update available", null, (_, _) => Program.Open(UpdateChecker.DownloadPage)) { Visible = false };

        menu.Items.Add(new ToolStripMenuItem($"{AppInfo.Name} v{AppInfo.Version}{AppInfo.BuildSuffix}", null, (_, _) => Program.Open(LocalUrl)));
        menu.Items.Add(_update);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("View Data (JSON)", null, (_, _) => Program.Open($"{LocalUrl}/now-playing"))
            { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripMenuItem("View Active Sessions", null, (_, _) => Program.Open($"{LocalUrl}/sessions")));
        menu.Items.Add(_network);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("★ Customize Overlay", null, (_, _) => Program.Open("https://widgets.nutty.gg/now-playing/settings/")));
        menu.Items.Add(new ToolStripMenuItem("★ nutty's stream widgets", null, (_, _) => Program.Open("https://nutty.gg/collections/member-exclusive-widgets")));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Edit settings", null, (_, _) => EditSettings()));
        menu.Items.Add(new ToolStripMenuItem("Open logs folder", null, (_, _) =>
        {
            Directory.CreateDirectory(Log.Folder);
            Program.Open(Log.Folder);
        }));
        menu.Items.Add(_startup);
        menu.Items.Add(_notify);
        menu.Items.Add(_checkUpdates);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quit", null, (_, _) => ExitThread()));
        // Read each time the menu opens: the shortcut can be removed outside the app, and settings.ini can change.
        menu.Opening += (_, _) =>
        {
            _startup.Checked = StartupShortcut.Enabled;
            _notify.Checked = _settings.StartupNotification;
            _checkUpdates.Checked = _settings.CheckForUpdates;
            _update.Visible = _newVersion is not null && _settings.CheckForUpdates;
            var network = _server.IsListening ? _server.Settings.NetworkUrl : null;
            _network.Visible = network is not null;
            if (network is not null) _network.Text = $"Copy network address ({network})";
        };

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "SMTC Bridge",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => Program.Open($"{LocalUrl}/now-playing");
        _icon.BalloonTipClicked += (_, _) => _onNotificationClick?.Invoke();
        // Hovering counts as a request, so the tooltip can show the track even with no widget open.
        _icon.MouseMove += (_, _) => _sessions.KeepAlive();
        _sessions.CurrentChanged += OnCurrentChanged;
        UpdateTooltip();

        _watcher = new SettingsWatcher();
        _watcher.Changed += OnSettingsFileChanged;

        _updates.Found += OnUpdateFound;
        _updates.Enabled = settings.CheckForUpdates;

        if (settings.StartupNotification)
            Notify(5000, $"SMTC Bridge v{AppInfo.Version}", $"Server successfully started on port {settings.Port}", ToolTipIcon.Info);
    }

    void OnCurrentChanged() => _ui.Post(_ => UpdateTooltip(), null);

    void OnSettingsFileChanged() => _ui.Post(_ => ReloadSettings(), null);

    void OnUpdateFound(Version version) => _ui.Post(_ =>
    {
        if (!_settings.CheckForUpdates) return; // turned off while the check was running
        _newVersion = version;
        _update.Text = $"Update available: {version}";
        if (UpdateChecker.ShouldAnnounce(version))
            Notify(8000, $"SMTC Bridge {version} is available", $"You have {AppInfo.Version}. Click to open the download page.",
                ToolTipIcon.Info, () => Program.Open(UpdateChecker.DownloadPage));
    }, null);

    void Notify(int milliseconds, string title, string text, ToolTipIcon icon, Action? onClick = null)
    {
        _onNotificationClick = onClick;
        _icon.ShowBalloonTip(milliseconds, title, text, icon);
    }

    /// <summary>The track in the tray tooltip, so you can see what widgets get without opening a browser.</summary>
    void UpdateTooltip()
    {
        string text;
        if (!_server.IsListening) text = "SMTC Bridge\nServer stopped: check settings.ini";
        else if (_sessions.Current is { } now)
        {
            text = Clip(now.Title, 60);
            if (now.Artist.Length > 0) text += "\n" + Clip(now.Artist, 40);
            text += $"\n{Clip(now.AppName, 16)} · {now.Status}";
        }
        else if (_sessions.IsTracking) text = "SMTC Bridge\nNothing is playing";
        else text = $"SMTC Bridge\nListening on port {_server.Settings.Port}";
        _icon.Text = Clip(text, TooltipMax);
    }

    static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>
    /// Applies a saved settings.ini. Origins and app filters take effect at once; a changed host or port moves the
    /// server, and if the new one can't be used the old one is kept.
    /// </summary>
    async void ReloadSettings()
    {
        try
        {
            Settings? next = null;
            // An editor may still hold the file for a moment after saving.
            for (var attempt = 0; attempt < 3 && next is null; attempt++)
            {
                if (!File.Exists(Settings.FilePath)) return; // deleted or being replaced: keep what is in use
                if (attempt > 0) await Task.Delay(300);
                next = Settings.Read(createIfMissing: false);
            }
            if (next is null)
            {
                Log.Write("settings.ini changed but could not be read; keeping the settings in use");
                return;
            }

            _settings = next;
            Log.Debug($"Settings reloaded: {next.Describe()}");
            _sessions.Configure(next);
            _updates.Enabled = next.CheckForUpdates;
            var before = _server.Settings;
            var wasListening = _server.IsListening;
            try
            {
                _server.Apply(next);
                if (!before.SameEndpoint(next) || !wasListening)
                {
                    Log.Write($"Settings changed, now listening on {next.Host}:{next.Port}");
                    Notify(4000, "SMTC Bridge", $"Now listening on {next.Host}:{next.Port}", ToolTipIcon.Info);
                }
                else Log.Write("Settings changed and applied");
            }
            catch (SocketException ex)
            {
                Log.Write($"Could not move the server to {next.Host}:{next.Port}: {ex.SocketErrorCode} {ex.Message}");
                var still = _server.IsListening
                    ? $"Still listening on {_server.Settings.Host}:{_server.Settings.Port}."
                    : "The server is stopped until settings.ini is fixed and saved.";
                Notify(8000, $"SMTC Bridge couldn't use {next.Host}:{next.Port}",
                    $"{Program.Describe(ex, next)} {still}", ToolTipIcon.Warning);
            }
            UpdateTooltip();
        }
        catch (Exception ex) { Log.Write($"Applying settings.ini failed: {ex.Message}"); }
    }

    void Toggle(string key, bool on)
    {
        Settings.SetValue(key, on ? "false" : "true");
        ReloadSettings(); // at once, so the tick is right if the menu is opened again straight away
    }

    void CopyNetworkAddress()
    {
        if (_server.Settings.NetworkUrl is not { } network) return;
        try
        {
            Clipboard.SetText($"{network}/now-playing");
            Notify(3000, "SMTC Bridge", $"Copied {network}/now-playing", ToolTipIcon.Info);
        }
        catch (Exception ex) { Log.Write($"Could not copy to the clipboard: {ex.Message}"); }
    }

    void EditSettings()
    {
        if (!File.Exists(Settings.FilePath)) Settings.Load(); // writes the default file
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Settings.FilePath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"Could not open settings.ini: {ex.Message}"); }
        Notify(4000, "SMTC Bridge", "Changes apply as soon as you save the file.", ToolTipIcon.Info);
    }

    static Icon LoadIcon()
    {
        using var stream = typeof(TrayContext).Assembly.GetManifestResourceStream("smtc-bridge.ico");
        return stream is null ? SystemIcons.Application : new Icon(stream, SystemInformation.SmallIconSize);
    }

    protected override void ExitThreadCore()
    {
        _watcher.Dispose();
        _updates.Dispose();
        _sessions.CurrentChanged -= OnCurrentChanged;
        _icon.Visible = false;
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
