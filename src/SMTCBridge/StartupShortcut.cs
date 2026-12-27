namespace SmtcBridge;

/// <summary>
/// "Start with Windows": a shortcut in the user's Startup folder, with the same name the Python version used, so turning
/// it on here replaces that version's and only one of them starts. The Python version built it through a PowerShell command, which failed for paths containing
/// an apostrophe; here it goes straight through the Windows Script Host shortcut object.
/// </summary>
static class StartupShortcut
{
    static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "SMTCBridge.lnk");

    /// <summary>
    /// True when the shortcut starts this exe. One left by the Python version, or by a copy since moved, starts something
    /// else; turning the setting on then replaces it.
    /// </summary>
    public static bool Enabled
    {
        get
        {
            if (!File.Exists(ShortcutPath)) return false;
            try
            {
                string? target = null;
                WithShortcut(shortcut => target = shortcut.TargetPath);
                return string.Equals(target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Write($"Could not read the Start with Windows shortcut: {ex.Message}");
                return true;
            }
        }
    }

    public static void Set(bool enable)
    {
        try
        {
            if (!enable)
            {
                if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath);
                return;
            }
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("the app's own path is unknown");
            WithShortcut(shortcut =>
            {
                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
                shortcut.Description = AppInfo.Name;
                shortcut.Save();
            });
        }
        catch (Exception ex)
        {
            Log.Write($"Could not {(enable ? "add" : "remove")} the Start with Windows shortcut: {ex.Message}");
        }
    }

    /// <summary>Opens the shortcut, or a new one when there is none.</summary>
    static void WithShortcut(Action<dynamic> use)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is unavailable");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(ShortcutPath);
            try { use(shortcut); }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut); }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }
}
