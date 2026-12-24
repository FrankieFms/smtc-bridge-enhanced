using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace SmtcBridge;

/// <summary>
/// Reads iTunes for Windows through its COM interface. Two things make that delicate:
/// creating the COM object starts iTunes if it isn't running, and starts a second, hidden one if it is just closing;
/// and iTunes asks "One or more applications are using the iTunes scripting interface" when it closes with a program
/// attached. So this attaches once per iTunes process, and lets go when iTunes announces that it is closing.
/// </summary>
internal sealed class ITunesPlayer : IDisposable
{
    /// <summary>iTunes refuses or postpones calls while one of its dialogs is open.</summary>
    static readonly int[] BusyErrors =
        [unchecked((int)0x80010001), unchecked((int)0x8001010A), unchecked((int)0x8001010B)];

    bool _busy;
    long _nextAttempt;
    string? _artKey, _cover;
    long _retryArt;
    public DirectTrack? Latest { get; private set; }

    // Guards everything below. iTunes keeps answering calls while it waits for its events to be handled, so an event
    // can wait here for a read to finish.
    readonly Lock _gate = new();
    object? _app;
    IConnectionPoint? _events;
    int _cookie;
    /// <summary>The iTunes process that said it was closing, left alone until <see cref="_leftUntil"/>.</summary>
    int _left;
    long _leftUntil;

    // Called on the monitor STA. The COM calls run on a pool thread, because iTunes can leave them waiting while it
    // starts or shows a dialog, and the other players must keep being read.
    public async Task PollAsync(Action publish, CancellationToken stop)
    {
        if (_busy || Environment.TickCount64 < _nextAttempt) return;
        _busy = true;
        try
        {
            var track = await Task.Run(ReadLocked, stop);
            if (stop.IsCancellationRequested || (track == null && Latest == null)) return;
            Latest = track;
            publish();
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
        catch (COMException ex) when (BusyErrors.Contains(ex.HResult)) { /* still playing: keep the last reading */ }
        catch (Exception ex)
        {
            _nextAttempt = Environment.TickCount64 + 5000;
            if (Latest != null) { Latest = null; publish(); }
            Log.Debug($"iTunes unavailable ({ex.GetType().Name} 0x{ex.HResult:X8}), retrying in 5 seconds");
        }
        finally { _busy = false; }
    }

    DirectTrack? ReadLocked()
    {
        lock (_gate)
        {
            try { return Read(); }
            catch (COMException ex) when (BusyErrors.Contains(ex.HResult)) { throw; }
            catch
            {
                Detach();
                throw;
            }
        }
    }

    DirectTrack? Read()
    {
        int process = NativePlayers.WindowOwner("iTunes", "iTunes", out bool visible);
        if (process == 0) Detach();
        if (process == 0 || (process == _left && Environment.TickCount64 < _leftUntil)) return Forget();
        if (_app == null)
        {
            // While closing, iTunes hides its window and keeps running for several seconds. Don't attach then.
            if (!visible) return Forget();
            Attach(process);
        }
        var app = _app!;

        var held = new List<object>();
        object? Get(object target, string name, params object[] args)
        {
            var value = Call(target, name, BindingFlags.GetProperty, args);
            if (value != null && Marshal.IsComObject(value)) held.Add(value);
            return value;
        }

        try
        {
            // Paused and stopped are the same state. Only a paused player has a current track.
            if (Get(app, "CurrentTrack") is not { } track) return Forget();
            bool playing = Convert.ToInt32(Get(app, "PlayerState")) != 0;
            long position = Convert.ToInt64(Get(app, "PlayerPositionMS"));
            long duration = Convert.ToInt64(Get(track, "Duration")) * 1000;
            string Text(string name) => (Get(track, name) as string)?.Trim() ?? "";
            string title = Text("Name"), artist = Text("Artist"), album = Text("Album");

            var key = $"{title}\u0001{artist}\u0001{album}";
            if (key != _artKey)
            {
                _artKey = key;
                _cover = null;
                _retryArt = 0;
            }
            if (_cover == null && Environment.TickCount64 >= _retryArt)
            {
                _retryArt = Environment.TickCount64 + 5000;
                try
                {
                    if (Get(track, "Artwork") is { } artwork && Convert.ToInt32(Get(artwork, "Count")) > 0 &&
                        Get(artwork, "Item", 1) is { } image)
                        _cover = Export(image);
                }
                catch (Exception ex) { Log.Debug($"iTunes cover unavailable ({ex.GetType().Name})"); }
            }
            return new("iTunes.exe", title, artist, album, playing, Math.Max(0, position), Math.Max(0, duration), _cover);
        }
        finally
        {
            for (int i = held.Count - 1; i >= 0; i--) Marshal.ReleaseComObject(held[i]);
        }
    }

    void Attach(int process)
    {
        _app = Activator.CreateInstance(Type.GetTypeFromProgID("iTunes.Application", true)!)!;
        var id = typeof(IITunesEvents).GUID;
        ((IConnectionPointContainer)_app).FindConnectionPoint(ref id, out _events!);
        _events.Advise(new ITunesEvents(() => Leave(process)), out _cookie);
    }

    /// <summary>
    /// iTunes said it is closing. Letting go before this returns is what stops its prompt. If it is still open after a
    /// while, because another program's prompt was answered with Don't Quit, the next poll attaches again.
    /// </summary>
    void Leave(int process)
    {
        lock (_gate)
        {
            _left = process;
            _leftUntil = Environment.TickCount64 + 30_000;
            Detach();
        }
    }

    void Detach()
    {
        var (app, events) = (_app, _events);
        (_app, _events) = (null, null);
        if (events != null)
        {
            try { events.Unadvise(_cookie); }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException) { /* iTunes has gone */ }
            Marshal.ReleaseComObject(events);
        }
        if (app != null) Marshal.ReleaseComObject(app);
    }

    public void Dispose() => Task.Run(() => { lock (_gate) Detach(); }).Wait(1000);

    DirectTrack? Forget()
    {
        _artKey = _cover = null;
        return null;
    }

    /// <summary>iTunes only hands over artwork by saving it to a file.</summary>
    static string? Export(object image)
    {
        var path = Path.Combine(Path.GetTempPath(), $"smtc-bridge-{Guid.NewGuid():N}.tmp");
        try
        {
            Call(image, "SaveArtworkToFile", BindingFlags.InvokeMethod, path);
            var bytes = File.ReadAllBytes(path);
            return bytes.Length == 0 ? null : Thumbnail.ToDataUrl(bytes, null);
        }
        finally
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // Not C#'s dynamic: it keeps COM references of its own, which iTunes would count as still attached.
    static object? Call(object target, string name, BindingFlags kind, params object[] args)
    {
        try { return target.GetType().InvokeMember(name, kind, null, target, args); }
        catch (TargetInvocationException ex) when (ex.InnerException is COMException inner) { throw inner; }
    }
}

// From the iTunes type library. The other events pass COM objects, which would count as attached until the garbage
// collector ran, so they are left out on purpose; iTunes gets "member not found" for them.
[ComVisible(true), Guid("5846EB78-317E-4B6F-B0C3-11EE8C8FEEF2"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IITunesEvents
{
    [DispId(8)] void OnQuittingEvent();
    [DispId(9)] void OnAboutToPromptUserToQuitEvent();
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ITunesEvents(Action leave) : IITunesEvents
{
    public void OnQuittingEvent() => leave();
    public void OnAboutToPromptUserToQuitEvent() => leave();
}
