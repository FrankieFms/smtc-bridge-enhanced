namespace SmtcBridge;

/// <summary>
/// Raises <see cref="Changed"/> once settings.ini has been saved, so changes apply without restarting the app.
/// Editors often write a file in several steps (or to a temporary file that is then renamed), so events are gathered
/// for half a second first. The event is raised on a thread-pool thread.
/// </summary>
sealed class SettingsWatcher : IDisposable
{
    const int SettleMs = 500;

    readonly FileSystemWatcher _watcher;
    readonly System.Threading.Timer _settle;

    public event Action? Changed;

    public SettingsWatcher()
    {
        _settle = new System.Threading.Timer(_ => Changed?.Invoke());
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(Settings.FilePath)!, Path.GetFileName(Settings.FilePath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        _watcher.Changed += (_, _) => Poke();
        _watcher.Created += (_, _) => Poke();
        _watcher.Renamed += (_, _) => Poke();
        _watcher.Error += (_, e) => Log.Write($"Watching settings.ini failed: {e.GetException().Message}");
        _watcher.EnableRaisingEvents = true;
    }

    void Poke() => _settle.Change(SettleMs, Timeout.Infinite);

    public void Dispose()
    {
        _watcher.Dispose();
        _settle.Dispose();
    }
}
