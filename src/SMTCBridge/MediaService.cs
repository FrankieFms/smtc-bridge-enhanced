using System.Runtime.InteropServices;

namespace SmtcBridge;

/// <summary>
/// The Windows service behind the media sessions, "Now Playing Session Manager" (NPSMSvc_ and a code, one per signed-in
/// user). When it restarts, its process id changes. Windows doesn't tell an old session manager about that, so the
/// bridge asks for the id. One question takes some microseconds and needs no admin rights.
/// </summary>
sealed class MediaService : IDisposable
{
    const string NamePrefix = "NPSMSvc_";
    const uint ManagerConnect = 0x1, ManagerEnumerate = 0x4, QueryStatus = 0x4;
    const uint Services = 0xF0; // SERVICE_WIN32 and the types of per-user services
    const uint Running = 0x1; // SERVICE_ACTIVE
    const int MoreData = 234;

    nint _manager, _service;

    /// <summary>The service's process id, 0 while it is stopped, or null when Windows doesn't say.</summary>
    public int? ProcessId
    {
        get
        {
            if (_service == 0 && !Find()) return null;
            return QueryServiceStatusEx(_service, 0, out var status, Marshal.SizeOf<Status>(), out _) ? status.ProcessId : null;
        }
    }

    /// <summary>Finds the running one in this Windows session; other signed-in users have their own.</summary>
    bool Find()
    {
        if (_manager == 0) _manager = OpenSCManager(null, null, ManagerConnect | ManagerEnumerate);
        if (_manager == 0) return false;
        var resume = 0;
        EnumServicesStatusEx(_manager, 0, Services, Running, 0, 0, out var needed, out _, ref resume, null);
        if (Marshal.GetLastPInvokeError() != MoreData) return false;
        var size = needed + 4096; // one may start in between
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            resume = 0;
            if (!EnumServicesStatusEx(_manager, 0, Services, Running, buffer, size, out _, out var count, ref resume, null)) return false;
            for (var i = 0; i < count; i++)
            {
                var entry = Marshal.PtrToStructure<Entry>(buffer + i * Marshal.SizeOf<Entry>());
                if (Marshal.PtrToStringUni(entry.Name) is not { } name || !name.StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (!ProcessIdToSessionId(entry.Status.ProcessId, out var session) || session != Session) continue;
                _service = OpenService(_manager, name, QueryStatus);
                return _service != 0;
            }
            return false;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static readonly int Session = ProcessIdToSessionId(Environment.ProcessId, out var session) ? session : -1;

    public void Dispose()
    {
        if (_service != 0) CloseServiceHandle(_service);
        if (_manager != 0) CloseServiceHandle(_manager);
        _service = _manager = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Status
    {
        public int Type, State, Controls, ExitCode, ServiceExitCode, CheckPoint, WaitHint, ProcessId, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Entry
    {
        public nint Name, DisplayName;
        public Status Status;
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint OpenService(nint manager, string name, uint access);
    [DllImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool EnumServicesStatusEx(nint manager, int level, uint type, uint state, nint buffer, int size,
        out int needed, out int count, ref int resume, string? group);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool QueryServiceStatusEx(nint service, int level, out Status status, int size, out int needed);
    [DllImport("advapi32.dll")]
    static extern bool CloseServiceHandle(nint handle);
    [DllImport("kernel32.dll")]
    static extern bool ProcessIdToSessionId(int process, out int session);
}
