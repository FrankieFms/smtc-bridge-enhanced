using System.Reflection;
using System.Runtime.InteropServices;

namespace SmtcBridge;

static class AppInfo
{
    public const string Name = "SMTC Bridge Enhanced";

    /// <summary>From &lt;Version&gt; in the project file; also sent to widgets as "app_version".</summary>
    public static readonly string Version =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0.0.0";

    /// <summary>Shown after the version in the tray and in logs; never sent to widgets, so they see the same version.</summary>
#if DEBUGLOG
    public const string BuildSuffix = " (debug build)";
#else
    public const string BuildSuffix = "";
#endif

    /// <summary>"Windows 10" or "Windows 11". Python's platform.release() reports 10 on Windows 11 in older Pythons.</summary>
    public static readonly string Os = $"Windows {(Environment.OSVersion.Version.Build >= 22000 ? "11" : "10")}";

    /// <summary>Everything about this PC and build that could explain a problem seen only on one PC.</summary>
    public static string Describe() =>
        $"{Name} {Version}{BuildSuffix}; {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}); " +
        $"{RuntimeInformation.FrameworkDescription}; exe {Environment.ProcessPath}";
}
