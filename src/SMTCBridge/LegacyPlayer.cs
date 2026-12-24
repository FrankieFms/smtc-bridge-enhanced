using System.Runtime.InteropServices;

namespace SmtcBridge;

/// <summary>Attach the Windows Media Player ActiveX control to an already open Legacy player.</summary>
internal sealed class LegacyPlayer : IDisposable
{
    /// <summary>Creating the control loads all of Windows Media Player, so a failed attach waits this long.</summary>
    const long AttachRetryMs = 10_000;

    object? _player;
    readonly WmpSite _site = new();
    long _nextAttach;

    public DirectTrack? Read()
    {
        // A remote control can keep the playback engine alive. Detach when the player window closes.
        if (!NativePlayers.HasMainWindow("wmplayer", "WMPlayerApp", "WMP Skin Host", "WMP Skin Host BIDI"))
        {
            Dispose();
            _nextAttach = 0;
            return null;
        }
        if (_player == null && Environment.TickCount64 < _nextAttach) return null;
        try
        {
            if (_player == null)
            {
                _nextAttach = Environment.TickCount64 + AttachRetryMs;
                _player = Activator.CreateInstance(Type.GetTypeFromProgID("WMPlayer.OCX", true)!)!;
                ((IWmpOleObject)_player).SetClientSite(_site);
            }
            dynamic player = _player;
            if (!player.isRemote) { Dispose(); return null; }
            int state = (int)player.playState;
            if (state is not (2 or 3)) return null;
            dynamic? media = player.currentMedia;
            if (media == null) return null;
            try
            {
                dynamic controls = player.controls;
                try
                {
                    return new DirectTrack("wmplayer.exe", (string?)media.name ?? "",
                        (string?)media.getItemInfo("Author") ?? "", (string?)media.getItemInfo("WM/AlbumTitle") ?? "",
                        state == 3, Math.Max(0, (long)(controls.currentPosition * 1000)),
                        Math.Max(0, (long)(media.duration * 1000)));
                }
                finally { Marshal.ReleaseComObject(controls); }
            }
            finally { Marshal.ReleaseComObject(media); }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_player is not { } player) return;
        _player = null;
        try { ((IWmpOleObject)player).SetClientSite(null); }
        catch (COMException) { }
        finally { Marshal.ReleaseComObject(player); }
    }
}

// WMP SDK remoting contracts. Only the first IOleObject method is used.
// COM calls the site via its interface IDs, so these interfaces must be visible to COM.
[ComImport, Guid("00000112-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IWmpOleObject
{
    void SetClientSite([MarshalAs(UnmanagedType.Interface)] IWmpClientSite? site);
}

[ComVisible(true), Guid("00000118-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWmpClientSite
{
    void SaveObject();
    void GetMoniker(int assign, int which, out nint ptr);
    void GetContainer(out nint ptr);
    void ShowObject();
    void OnShowWindow(int show);
    void RequestNewObjectLayout();
}

[ComVisible(true), Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWmpServiceProvider
{
    [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out nint ptr);
}

[ComVisible(true), Guid("CBB92747-741F-44FE-AB5B-F1A48F3B2A59"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWmpRemoteMediaServices
{
    void GetServiceType([MarshalAs(UnmanagedType.BStr)] out string result);
    void GetApplicationName([MarshalAs(UnmanagedType.BStr)] out string result);
    void GetScriptableObject([MarshalAs(UnmanagedType.BStr)] out string name, out nint ptr);
    void GetCustomUIMode([MarshalAs(UnmanagedType.BStr)] out string file);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class WmpSite : IWmpClientSite, IWmpServiceProvider, IWmpRemoteMediaServices
{
    const int NoInterface = unchecked((int)0x80004002);
    public void SaveObject() { }
    public void GetMoniker(int assign, int which, out nint ptr) => throw new NotImplementedException();
    public void GetContainer(out nint ptr) => throw new COMException("No container", NoInterface);
    public void ShowObject() { }
    public void OnShowWindow(int show) { }
    public void RequestNewObjectLayout() { }
    public int QueryService(ref Guid service, ref Guid iid, out nint ptr)
    {
        ptr = 0;
        if (iid != typeof(IWmpRemoteMediaServices).GUID) return NoInterface;
        ptr = Marshal.GetComInterfaceForObject(this, typeof(IWmpRemoteMediaServices));
        return 0;
    }
    public void GetServiceType(out string result) => result = "Remote";
    public void GetApplicationName(out string result) => result = "SMTC Bridge Enhanced";
    public void GetScriptableObject(out string name, out nint ptr) => throw new NotImplementedException();
    public void GetCustomUIMode(out string file) => throw new NotImplementedException();
}
