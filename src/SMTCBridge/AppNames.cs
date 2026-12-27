using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SmtcBridge;

/// <summary>Readable names for app ids. Only for display and the app filters; widgets get the id unchanged.</summary>
static partial class AppNames
{
    static readonly ConcurrentDictionary<string, string> FirefoxNames = new();

    /// <summary>Apps whose id doesn't show the name people know them by.</summary>
    static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["com.github.th-ch.youtube-music"] = "Pear Desktop",
        ["com.squirrel.youtube_music_desktop_app.youtube-music-desktop-app"] = "YTMDesktop",
    };

    /// <summary>The app's own name when its id hides it, as with Firefox's codes, or null for any other id.</summary>
    public static string? Known(string appId) => KnownNames.GetValueOrDefault(appId) ?? Firefox(appId);

    /// <summary>
    /// "chrome.exe" becomes "Chrome", "MSEdge" becomes "Edge", and Firefox's code becomes "Firefox". A Store app's
    /// "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" becomes "Spotify". Many end in just "!App"; those get the package's
    /// name, so "AppleInc.AppleMusicWin_nzyj5cx40ttqa!App" becomes "AppleMusicWin", and a site installed from Edge, such as
    /// "music.youtube.com-2E663909_t2g18p662acfw!App", its address. The code browsers add when installed for one user, as in
    /// "Vivaldi.3AI6UDTOGLVIYZMCW3IRB5TTE4", and to installed sites, as in "Chrome._crx_pmafgokggmpg", is left out.
    /// </summary>
    public static string Short(string appId)
    {
        if (Known(appId) is { } known) return known;
        if (appId.Equals("MSEdge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        var name = appId;
        var bang = name.LastIndexOf('!');
        if (bang >= 0 && bang < name.Length - 1)
        {
            var package = name[..bang].Split('_')[0];
            name = name[(bang + 1)..];
            if (name.Equals("App", StringComparison.OrdinalIgnoreCase) && package.Length > 0)
                name = EdgeSite().Match(package) is { Success: true } site ? site.Groups[1].Value : package[(package.LastIndexOf('.') + 1)..];
        }
        name = BrowserCode().Replace(name, "");
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0) return appId;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>
    /// The browser behind an id like "308046B0AF4A39CB", or null for any other id. Firefox and browsers built on it use a
    /// hash of their install folder as their id, so it differs between PCs. A private window can add
    /// ";PrivateBrowsingAUMID". The Store version has an ordinary Store id.
    /// </summary>
    public static string? Firefox(string appId)
    {
        if (appId.StartsWith("Mozilla.MozillaFirefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        var code = appId.Split(';')[0];
        return FirefoxCode().IsMatch(code) ? FirefoxNames.GetOrAdd(code, c => InstalledName(c) ?? "Firefox") : null;
    }

    /// <summary>
    /// The installer records each install folder and its code under Software\Mozilla\(name)\TaskBarIDs. Browsers built on
    /// Firefox can use Firefox's own key, as Zen does, so a folder without firefox.exe gives its own name, such as
    /// "Zen Browser". A copy unpacked from a zip has no entry.
    /// </summary>
    static string? InstalledName(string code)
    {
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var mozilla = root.OpenSubKey(@"Software\Mozilla");
                foreach (var name in mozilla?.GetSubKeyNames() ?? [])
                {
                    using var ids = mozilla!.OpenSubKey(name + @"\TaskBarIDs");
                    if (ids?.GetValueNames().FirstOrDefault(v => ids.GetValue(v) as string == code) is not { } folder) continue;
                    if (File.Exists(Path.Combine(folder, "firefox.exe"))) return "Firefox";
                    return Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } browser ? browser : null;
                }
            }
            catch (Exception ex) { Log.Write($"Looking up the browser name for {code} failed: {ex.Message}"); }
        }
        return null;
    }

    /// <summary>A 64-bit hash in hexadecimal. Firefox leaves out leading zeros, so a few are shorter than 16 digits.</summary>
    [GeneratedRegex("^[0-9A-F]{14,16}$")]
    private static partial Regex FirefoxCode();

    [GeneratedRegex("^(.+)-[0-9A-F]{8}$")]
    private static partial Regex EdgeSite();

    [GeneratedRegex(@"\.([A-Z2-7]{26}|_crx_[a-z]+)$")]
    private static partial Regex BrowserCode();
}
