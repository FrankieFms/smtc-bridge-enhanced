using System.Net;
using System.Text.Json;

namespace SmtcBridge;

/// <summary>
/// Asks GitHub for the newest release a minute after the app starts and then once a day, while turned on. It only
/// reports a newer version: nothing is downloaded or installed. This is the app's only connection to the internet.
/// </summary>
sealed class UpdateChecker : IDisposable
{
    const string Repository = "FrankieFms/smtc-bridge-enhanced";
    /// <summary>What "Update available" opens. Fixed here, so an answer can't send anyone elsewhere.</summary>
    public const string DownloadPage = $"https://github.com/{Repository}/releases/latest";

    static readonly TimeSpan Interval = TimeSpan.FromDays(1);
#if DEBUGLOG
    // Debug builds can be pointed at a test server, to try this without publishing a release.
    static readonly string? TestApi = Environment.GetEnvironmentVariable("SMTCBRIDGE_TEST_UPDATE_URL");
    static readonly string Api = TestApi ?? $"https://api.github.com/repos/{Repository}/releases/latest";
    static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(TestApi is null ? 60 : 3);
#else
    const string Api = $"https://api.github.com/repos/{Repository}/releases/latest";
    static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(60);
#endif

    /// <summary>The version last shown in a notification, so each one is announced once, not at every start.</summary>
    static string NoticeFile => Path.Combine(Log.Folder, "last-update-notice.txt");

    readonly System.Threading.Timer _timer;
    bool _enabled;
    int _checking;

    /// <summary>Raised on a background thread when GitHub has a newer version than this one.</summary>
    public event Action<Version>? Found;

    public UpdateChecker() => _timer = new System.Threading.Timer(_ => _ = CheckAsync());

    /// <summary>Turning it on checks after the usual minute; turning it off stops the timer.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled) return;
            _enabled = value;
            _timer.Change(value ? FirstDelay : Timeout.InfiniteTimeSpan, value ? Interval : Timeout.InfiniteTimeSpan);
        }
    }

    async Task CheckAsync()
    {
        if (Interlocked.Exchange(ref _checking, 1) == 1) return;
        try
        {
            // Made for each check: one request a day isn't worth keeping a connection pool for.
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1 << 20 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"SMTC-Bridge-Enhanced/{AppInfo.Version}"); // GitHub requires one
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.GetAsync(Api).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                Log.Debug("Update check: no release published");
                return;
            }
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
            var tag = json.RootElement.GetProperty("tag_name").GetString();
            var latest = ParseVersion(tag);
            Log.Debug($"Update check: newest release is {tag}, this is {AppInfo.Version}");
            if (latest is null) Log.Write($"Update check: \"{tag}\" is not a version number");
            else if (latest > ParseVersion(AppInfo.Version)) Found?.Invoke(latest);
        }
        catch (Exception ex) { Log.Write($"Update check failed, trying again tomorrow: {ex.Message}"); }
        finally { Volatile.Write(ref _checking, 0); }
    }

    /// <summary>"v1.2" and "1.2.0.0" both become 1.2.0. A suffix such as "-beta" is ignored. Null for anything else.</summary>
    static Version? ParseVersion(string? text) =>
        Version.TryParse(text?.Trim().TrimStart('v', 'V').Split('-', '+')[0], out var v)
            ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;

    /// <summary>True the first time it is asked about a version, also across restarts.</summary>
    public static bool ShouldAnnounce(Version version)
    {
        try
        {
            if (File.Exists(NoticeFile) && File.ReadAllText(NoticeFile).Trim() == version.ToString()) return false;
            Directory.CreateDirectory(Log.Folder);
            File.WriteAllText(NoticeFile, version.ToString());
        }
        catch (Exception ex) { Log.Write($"Could not remember the update notice: {ex.Message}"); }
        return true;
    }

    public void Dispose() => _timer.Dispose();
}
