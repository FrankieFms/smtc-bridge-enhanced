namespace SmtcBridge;

/// <summary>
/// "Start with Windows": a shortcut in the user's Startup folder, with the same name the Python version used, so the
/// setting carries over. The Python version built it through a PowerShell command, which failed for paths containing
/// an apostrophe; here it goes straight through the Windows Script Host shortcut object.
/// </summary>
static class StartupShortcut
{
    static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "SMTCBridge.lnk");

    public static bool Enabled => File.Exists(ShortcutPath);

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
            var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is unavailable");
            dynamic shell = Activator.CreateInstance(shellType)!;
            try
            {
                dynamic shortcut = shell.CreateShortcut(ShortcutPath);
                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
                shortcut.Description = AppInfo.Name;
                shortcut.Save();
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        }
        catch (Exception ex)
        {
            Log.Write($"Could not {(enable ? "add" : "remove")} the Start with Windows shortcut: {ex.Message}");
        }
    }
}
