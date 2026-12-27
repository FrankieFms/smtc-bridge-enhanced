using System.Net;
using System.Net.Sockets;

namespace SmtcBridge;

/// <summary>
/// settings.ini next to the exe, in SMTC Bridge's format, so an existing file keeps working:
/// <code>
/// [SERVER]
/// host = 127.0.0.1
/// port = 5000
/// </code>
/// Keys are case-insensitive, "=" or ":" separates key and value, and lines starting with ";" or "#" are comments,
/// as with Python's configparser. Settings this version adds are written into an existing file, below the old ones.
/// A Settings object never changes; a changed file is read into a new one (see <see cref="SettingsWatcher"/>).
/// </summary>
sealed class Settings
{
    const string Section = "SERVER";
    const string DefaultHost = "127.0.0.1";
    const int DefaultPort = 5000;
    static readonly string[] DefaultOrigins = ["https://widgets.nutty.gg"];

    public const string StartupNotificationKey = "startupnotification";
    public const string CheckForUpdatesKey = "checkforupdates";

    /// <summary>Settings added since SMTC Bridge, with the comment written above each.</summary>
    static readonly (string Key, string Value, string Comment)[] Added =
    [
        ("allowedorigins", string.Join(", ", DefaultOrigins),
            "; Websites allowed to read what is playing, separated by commas. * allows every website; null allows a widget opened from a file."),
        ("ignoredapps", "",
            "; Apps never sent to widgets, separated by commas. Part of a name is enough, such as discord or chrome. The /sessions page lists the names."),
        ("preferredapps", "",
            "; Apps shown first whenever they are playing, most wanted first, separated by commas, such as spotify, foobar2000."),
        (StartupNotificationKey, "true",
            "; Show a notification when SMTC Bridge starts: true or false."),
        (CheckForUpdatesKey, "true",
            "; Ask GitHub once a day whether there is a new version: true or false. Nothing is installed by itself."),
        ("nativeplayers", "aimp, winamp, wacup, wmplayer, itunes, mediaplayer",
            "; Local player integrations. Remove any you don't want, or leave empty for none."),
        ("beefwebport", "8880", "; Check foobar2000's Beefweb API on this PC. Set to 0 to disable."),
        ("beefwebuser", "", "; Optional Beefweb username."),
        ("beefwebpassword", "", "; Optional Beefweb password. Passwords in this file are plain text."),
        ("vlcport", "8080", "; VLC's local web interface port. Only used with a password."),
        ("vlcpassword", "", "; Leave blank to disable VLC web access. Use a unique password."),
    ];

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "settings.ini");

    /// <summary>The host as written in the file.</summary>
    public string Host { get; private set; } = DefaultHost;
    public IPAddress BindAddress { get; private set; } = IPAddress.Loopback;
    public int Port { get; private set; } = DefaultPort;
    public IReadOnlyList<string> AllowedOrigins { get; private set; } = DefaultOrigins;
    /// <summary>Parts of app ids whose sessions are left out.</summary>
    public IReadOnlyList<string> IgnoredApps { get; private set; } = [];
    /// <summary>Parts of app ids that become the current session while playing, most wanted first.</summary>
    public IReadOnlyList<string> PreferredApps { get; private set; } = [];
    public bool StartupNotification { get; private set; } = true;
    public bool CheckForUpdates { get; private set; } = true;
    public PlayerOptions Players { get; private set; } = new();

    /// <summary>True when other PCs can connect (host 0.0.0.0 or a network address).</summary>
    public bool ListensOnNetwork => !IPAddress.IsLoopback(BindAddress);

    /// <summary>Every value in use, for the debug log.</summary>
    public string Describe() =>
        $"host={Host} (binds {BindAddress}) port={Port} allowedorigins=[{string.Join(", ", AllowedOrigins)}] " +
        $"ignoredapps=[{string.Join(", ", IgnoredApps)}] preferredapps=[{string.Join(", ", PreferredApps)}] " +
        $"startupnotification={StartupNotification} checkforupdates={CheckForUpdates} {Players} machine={Environment.MachineName}";

    /// <summary>True when both listen on the same address and port.</summary>
    public bool SameEndpoint(Settings other) => BindAddress.Equals(other.BindAddress) && Port == other.Port;

    /// <summary>These settings, but listening where <paramref name="other"/> does.</summary>
    public Settings WithEndpointOf(Settings other)
    {
        var copy = (Settings)MemberwiseClone();
        (copy.Host, copy.BindAddress, copy.Port) = (other.Host, other.BindAddress, other.Port);
        return copy;
    }

    /// <summary>The address to open in a browser on this PC.</summary>
    public string LocalUrl
    {
        get
        {
            // "::" answers IPv6 only, so 127.0.0.1 would be refused.
            var address = BindAddress.Equals(IPAddress.Any) ? IPAddress.Loopback
                : BindAddress.Equals(IPAddress.IPv6Any) ? IPAddress.IPv6Loopback
                : BindAddress;
            return $"http://{FormatHost(address)}:{Port}";
        }
    }

    /// <summary>The address other PCs on the network use, or null when only this PC can connect.</summary>
    public string? NetworkUrl
    {
        get
        {
            if (!ListensOnNetwork) return null;
            var address = BindAddress.Equals(IPAddress.Any) || BindAddress.Equals(IPAddress.IPv6Any)
                ? LocalNetworkAddress(BindAddress.AddressFamily) : BindAddress;
            return address is null ? null : $"http://{FormatHost(address)}:{Port}";
        }
    }

    /// <summary>Reads settings.ini, writing a default one when there is none. Defaults when it can't be read.</summary>
    public static Settings Load() => Read(createIfMissing: true) ?? new Settings();

    /// <summary>
    /// Reads settings.ini, or returns null when it can't be read (an editor may still be saving it) or, without
    /// <paramref name="createIfMissing"/>, when there is none.
    /// </summary>
    public static Settings? Read(bool createIfMissing)
    {
        var settings = new Settings();
        List<string> lines;
        try
        {
            if (!File.Exists(FilePath))
            {
                if (!createIfMissing) return null;
                File.WriteAllLines(FilePath, DefaultFile());
                return settings;
            }
            lines = File.ReadAllLines(FilePath).ToList();
        }
        catch (Exception ex)
        {
            Log.Write($"settings.ini unreadable: {ex.Message}");
            return null;
        }

        var values = Parse(lines, out var sectionEnd, out _);
        if (sectionEnd < 0) Log.Write("settings.ini has no [SERVER] section, using defaults");

        if (values.TryGetValue("host", out var host)) settings.Host = host;
        if (host is not null)
        {
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) settings.BindAddress = IPAddress.Loopback;
            else if (IPAddress.TryParse(host.Trim('[', ']'), out var ip)) settings.BindAddress = ip;
            else Log.Write($"settings.ini: host \"{host}\" is not an IP address, using {DefaultHost}");
        }

        if (values.TryGetValue("port", out var port))
        {
            if (int.TryParse(port, out var p) && p is > 0 and <= 65535) settings.Port = p;
            else Log.Write($"settings.ini: port \"{port}\" is not a port number, using {DefaultPort}");
        }

        if (values.TryGetValue("allowedorigins", out var origins))
            settings.AllowedOrigins = SplitList(origins).Select(o => o.TrimEnd('/')).ToList();
        if (values.TryGetValue("ignoredapps", out var ignored)) settings.IgnoredApps = SplitList(ignored);
        if (values.TryGetValue("preferredapps", out var preferred)) settings.PreferredApps = SplitList(preferred);

        int PlayerPort(string key, int fallback)
        {
            if (!values.TryGetValue(key, out var raw)) return fallback;
            if (int.TryParse(raw, out var number) && number is >= 0 and <= 65535) return number;
            Log.Write($"settings.ini: invalid {key}, disabling this connection");
            return 0;
        }
        settings.Players = new PlayerOptions
        {
            Native = values.TryGetValue("nativeplayers", out var names) ? SplitList(names).ToArray() : settings.Players.Native,
            BeefwebPort = PlayerPort("beefwebport", 8880),
            BeefwebUser = values.GetValueOrDefault("beefwebuser", ""),
            BeefwebPassword = values.GetValueOrDefault("beefwebpassword", ""),
            VlcPort = PlayerPort("vlcport", 8080),
            VlcPassword = values.GetValueOrDefault("vlcpassword", "")
        };

        bool Switch(string key)
        {
            if (!values.TryGetValue(key, out var raw)) return true;
            if (ParseBool(raw) is { } on) return on;
            Log.Write($"settings.ini: {key} \"{raw}\" is not true or false, using true");
            return true;
        }
        settings.StartupNotification = Switch(StartupNotificationKey);
        settings.CheckForUpdates = Switch(CheckForUpdatesKey);

        // Write settings added since SMTC Bridge into the file, so they can be found and changed.
        var missing = Added.Where(a => !values.ContainsKey(a.Key)).ToList();
        if (missing.Count > 0 && sectionEnd >= 0)
        {
            lines.InsertRange(sectionEnd, missing.SelectMany(m => new[] { m.Comment, $"{m.Key} = {m.Value}" }));
            try { File.WriteAllLines(FilePath, lines); }
            catch (Exception ex) { Log.Write($"Could not add new settings to settings.ini: {ex.Message}"); }
        }
        return settings;
    }

    /// <summary>Writes one [SERVER] key, keeping the rest of the file as it is.</summary>
    public static void SetValue(string key, string value)
    {
        try
        {
            var lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath).ToList() : DefaultFile().ToList();
            Parse(lines, out var sectionEnd, out var keyLines);
            var line = $"{key} = {value}";
            if (keyLines.TryGetValue(key, out var at)) lines[at] = line;
            else
            {
                var added = Added.FirstOrDefault(a => a.Key == key).Comment is { } comment ? new[] { comment, line } : [line];
                if (sectionEnd >= 0) lines.InsertRange(sectionEnd, added);
                else lines.AddRange([$"[{Section}]", .. added]);
            }
            File.WriteAllLines(FilePath, lines);
        }
        catch (Exception ex) { Log.Write($"Could not write {key} to settings.ini: {ex.Message}"); }
    }

    /// <summary>
    /// The [SERVER] keys, lower-cased, and the line each is on. <paramref name="sectionEnd"/> is the line after its last
    /// key, or -1 without one.
    /// </summary>
    static Dictionary<string, string> Parse(List<string> lines, out int sectionEnd, out Dictionary<string, int> keyLines)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        keyLines = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        sectionEnd = -1;
        var inSection = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inSection = line[1..^1].Trim().Equals(Section, StringComparison.OrdinalIgnoreCase);
                if (inSection && sectionEnd < 0) sectionEnd = i + 1;
                continue;
            }
            if (!inSection) continue;
            var split = line.IndexOfAny(['=', ':']);
            if (split <= 0) continue;
            var key = line[..split].Trim();
            values[key] = line[(split + 1)..].Trim();
            keyLines[key] = i;
            sectionEnd = i + 1;
        }
        return values;
    }

    static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>The words Python's configparser accepts as booleans.</summary>
    static bool? ParseBool(string value) => value.ToLowerInvariant() switch
    {
        "1" or "yes" or "true" or "on" => true,
        "0" or "no" or "false" or "off" => false,
        _ => null,
    };

    static IEnumerable<string> DefaultFile()
    {
        yield return $"[{Section}]";
        yield return "; 127.0.0.1: this PC only. 0.0.0.0: other PCs on the network too.";
        yield return $"host = {DefaultHost}";
        yield return $"port = {DefaultPort}";
        foreach (var (key, value, comment) in Added)
        {
            yield return comment;
            yield return $"{key} = {value}";
        }
    }

    static string FormatHost(IPAddress ip) => ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();

    /// <summary>This PC's address on its main network. Connecting a UDP socket sends nothing; it only picks the route.</summary>
    static IPAddress? LocalNetworkAddress(AddressFamily family)
    {
        try
        {
            using var socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(IPAddress.Parse(family == AddressFamily.InterNetworkV6 ? "2001:4860:4860::8888" : "8.8.8.8"), 80);
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch { return null; }
    }
}
