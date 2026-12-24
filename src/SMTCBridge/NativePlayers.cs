using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace SmtcBridge;

internal sealed class NativePlayers : NativeWindow, IDisposable
{
    const string AimpClass = "AIMP2_RemoteInfo";
    const int Property = 0x400 + 0x77;
    const int WinampIpc = 0x400;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint FindWindowEx(nint parent, nint after, string className, string? title);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(nint window, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendMessageTimeout(nint window, int message, nint wParam, nint lParam,
        uint flags, uint timeout, out nint result);

    static nint Window(string className, string name)
    {
        nint h = 0;
        while ((h = FindWindowEx(0, h, className, null)) != 0)
            if (OwnedBy(h, name)) return h;
        return 0;
    }

    static bool OwnedBy(nint window, string name)
    {
        GetWindowThreadProcessId(window, out var id);
        try
        {
            using var p = Process.GetProcessById(id);
            return name.Equals(p.ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; } // player closed during enumeration
    }

    /// <summary>A Store app's own window. Windows keeps it inside a frame window, except while it is minimised.</summary>
    public static nint CoreWindow(string name)
    {
        const string core = "Windows.UI.Core.CoreWindow";
        nint frame = 0;
        while ((frame = FindWindowEx(0, frame, "ApplicationFrameWindow", null)) != 0)
        {
            var inside = FindWindowEx(frame, 0, core, null);
            if (inside != 0 && OwnedBy(inside, name)) return inside;
        }
        return Window(core, name);
    }

    /// <summary>The process owning a window of this class, or 0. A minimised window is visible, one in the tray isn't.</summary>
    public static int WindowOwner(string className, string name, out bool visible)
    {
        var h = Window(className, name);
        visible = h != 0 && IsWindowVisible(h);
        if (h == 0) return 0;
        GetWindowThreadProcessId(h, out var id);
        return id;
    }

    /// <summary>Whether the program has its main window open. It is found by the classes its windows can have.</summary>
    public static bool HasMainWindow(string name, params string[] classes)
    {
        foreach (var className in classes)
        {
            var h = Window(className, name);
            if (h == 0) continue;
            GetWindowThreadProcessId(h, out var id);
            try
            {
                using var p = Process.GetProcessById(id);
                if (p.MainWindowHandle != 0) return true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { } // it has just closed
        }
        return false;
    }

    static int Query(nint h, int message, int parameter, nint command = 0)
    {
        // SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT. A disappearing or hung player is an absent sample.
        if (SendMessageTimeout(h, message, parameter, command, 0x22, 120, out var value) == 0)
            throw new TimeoutException();
        return (int)value;
    }

    // Winamp SDK wa_ipc.h. Only use integer replies that are valid across process boundaries.
    public static DirectTrack? ReadWinamp(string name)
    {
        var h = Window("Winamp v1.x", name);
        if (h == 0) return null;
        int state = Query(h, WinampIpc, 0, 104); // IPC_ISPLAYING
        if (state is not (1 or 3)) return null;
        var position = Query(h, WinampIpc, 0, 105); // IPC_GETOUTPUTTIME, milliseconds
        var seconds = Query(h, WinampIpc, 1, 105);
        var text = new StringBuilder(2048);
        GetWindowText(h, text, text.Capacity);
        var title = text.ToString();
        foreach (var suffix in new[] { " - Winamp", " - WACUP" })
        {
            var tail = title.LastIndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (tail >= 0) title = title[..tail];
        }
        var dot = title.IndexOf(". ", StringComparison.Ordinal);
        if (dot > 0 && int.TryParse(title.AsSpan(0, dot), out _)) title = title[(dot + 2)..];
        var split = title.IndexOf(" - ", StringComparison.Ordinal);
        var artist = split > 0 ? title[..split] : "";
        if (split > 0) title = title[(split + 3)..];
        return new(name + ".exe", title, artist, "", state == 1, Math.Max(0, position), Math.Max(0, seconds) * 1000L);
    }

    // AIMP SDK apiRemote.h: packed TAIMPRemoteFileInfo followed by six UTF-16 strings.
    public DirectTrack? ReadAimp()
    {
        var h = Window(AimpClass, "AIMP");
        var state = h == 0 ? 0 : Query(h, Property, 0x40);
        if (state is not (1 or 2))
        {
            _coverKey = null;
            _cover = null;
            return null;
        }

        var position = Query(h, Property, 0x20);
        var duration = Query(h, Property, 0x30);
        using var map = MemoryMappedFile.OpenExisting(AimpClass, MemoryMappedFileRights.Read);
        using var view = map.CreateViewAccessor(0, 2048, MemoryMappedFileAccess.Read);
        var data = new byte[2048];
        view.ReadArray(0, data, 0, data.Length);
        int offset = 88;
        string Field(int i)
        {
            int bytes = checked(BitConverter.ToInt32(data, 40 + i * 4) * 2);
            var value = Encoding.Unicode.GetString(data, offset, bytes);
            offset += bytes;
            return value;
        }
        string album = Field(0), artist = Field(1);
        Field(2);
        var file = Field(3);
        Field(4);
        var title = Field(5);
        var key = (h, file, title, artist, album);
        if (key != _coverKey)
        {
            _coverKey = key;
            _cover = null;
            _retry = 0;
        }
        if (_cover == null && Environment.TickCount64 >= _retry)
        {
            _retry = Environment.TickCount64 + 5000;
            if (Handle == 0) CreateHandle(new CreateParams { Parent = (nint)(-3) }); // message-only window
            _waiting = true;
            try { Query(h, 0x400 + 0x75, 29, Handle); } // AIMP_RA_CMD_GET_ALBUMART
            catch (TimeoutException) { _waiting = false; }
        }
        return new("AIMP.exe", title, artist, album, state == 2, Math.Max(0, position), Math.Max(0, duration), _cover);
    }

    (nint, string, string, string, string)? _coverKey;
    string? _cover;
    long _retry;
    bool _waiting;

    [StructLayout(LayoutKind.Sequential)]
    struct CopyData { public nint Id; public int Length; public nint Bytes; }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x4a && _waiting && m.LParam != 0) // WM_COPYDATA
        {
            var data = Marshal.PtrToStructure<CopyData>(m.LParam);
            if (data.Id == 0x41495043 && data.Length is > 0 and <= 20_000_000 && data.Bytes != 0)
            {
                _waiting = false;
                var bytes = new byte[data.Length];
                Marshal.Copy(data.Bytes, bytes, 0, bytes.Length);
                _cover = Thumbnail.ToDataUrl(bytes, "image/png");
                m.Result = 1;
                return;
            }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle != 0) DestroyHandle();
    }
}
