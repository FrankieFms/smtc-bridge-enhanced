namespace SmtcBridge;

/// <summary>
/// Logs go in a "logs" folder next to the exe. SMTC Bridge used the working folder, so logs landed wherever it was
/// started from. smtc-bridge.log holds everyday events; each crash gets its own crash_*.txt, and only the 10 newest are kept.
/// A full log is renamed to smtc-bridge.old.log, so the latest events before it are kept too.
///
/// A debug build (build-debug.bat) also writes <see cref="Debug"/> lines: every request with its headers, and what the
/// media sessions hold. They show what a widget asked for and got when something works on one PC but not another.
/// </summary>
static class Log
{
#if DEBUGLOG
    public static readonly bool Verbose = true;
    const long MaxLogBytes = 8 * 1024 * 1024;
#else
    public static readonly bool Verbose = false;
    const long MaxLogBytes = 512 * 1024;
#endif
    const int KeepCrashLogs = 10;

    static readonly object Gate = new();
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "logs");
    static string LogPath => Path.Combine(Folder, "smtc-bridge.log");
    static string OldLogPath => Path.Combine(Folder, "smtc-bridge.old.log");

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}";
        System.Diagnostics.Debug.WriteLine(line);
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxLogBytes) File.Move(LogPath, OldLogPath, overwrite: true);
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
            catch { /* logging must never take the app down */ }
        }
    }

    /// <summary>Written only by a debug build.</summary>
    public static void Debug(string message)
    {
        if (Verbose) Write("[debug] " + message);
    }

    /// <summary>Writes a file in the logs folder, replacing it. Debug builds only.</summary>
    public static void DebugFile(string name, string content)
    {
        if (!Verbose) return;
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, name), content);
            }
            catch { }
        }
    }

    public static void Crash(Exception ex)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                File.WriteAllText(Path.Combine(Folder, $"crash_{stamp}.txt"),
                    $"--- CRASH DETECTED ---\nTime: {stamp}\nVersion: {AppInfo.Version}{AppInfo.BuildSuffix}\nOS: {AppInfo.Os}\n\n{ex}\n");
                foreach (var old in new DirectoryInfo(Folder).GetFiles("crash_*.txt")
                             .OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepCrashLogs))
                {
                    try { old.Delete(); } catch { /* locked or already gone */ }
                }
            }
            catch { }
        }
        Write($"Crashed: {ex.GetType().Name}: {ex.Message}");
    }
}
