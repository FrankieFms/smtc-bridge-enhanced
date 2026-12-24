using System.Runtime.InteropServices;

namespace SmtcBridge;

/// <summary>
/// Windows 11's Media Player only tells Windows its position about every six seconds, also after a seek. Its own seek
/// slider moves at once, so this reads that slider through UI Automation, the interface screen readers use.
/// </summary>
internal sealed class MediaPlayerSlider
{
    const int AutomationId = 30011, RangeValue = 30047, RangeMaximum = 30050; // UIA_...PropertyId
    const int Descendants = 4;

    bool _busy, _logged;
    long _nextAttempt;
    IUIAutomation? _automation;
    IUIAutomationElement? _slider;
    nint _window;
    public DirectTrack? Latest { get; private set; }

    // Called on the monitor STA. The reads run on a pool thread, because Windows can suspend Media Player, which would
    // keep them waiting while the other players must still be read.
    public async Task PollAsync(Action publish, CancellationToken stop)
    {
        if (_busy || Environment.TickCount64 < _nextAttempt) return;
        _busy = true;
        try
        {
            var reading = await Task.Run(Read, stop);
            if (stop.IsCancellationRequested || (reading == null && Latest == null)) return;
            Latest = reading;
            publish();
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _slider = null;
            _nextAttempt = Environment.TickCount64 + 3000;
            if (Latest != null) { Latest = null; publish(); }
            if (!_logged) Log.Debug($"Media Player's slider unavailable ({ex.GetType().Name} 0x{ex.HResult:X8})");
            _logged = true;
        }
        finally { _busy = false; }
    }

    DirectTrack? Read()
    {
        var window = NativePlayers.CoreWindow("Microsoft.Media.Player");
        if (window != _window) _slider = null;
        _window = window;
        if (window == 0) return null;
        if (_slider == null)
        {
            _automation ??= (IUIAutomation)new CUIAutomation();
            _slider = _automation.ElementFromHandle(window)?
                .FindFirst(Descendants, _automation.CreatePropertyCondition(AutomationId, "ProgressSlider"));
            if (_slider == null) return null;
        }
        if (_slider.GetCurrentPropertyValue(RangeValue) is not double value ||
            _slider.GetCurrentPropertyValue(RangeMaximum) is not double maximum || !(maximum > 0)) return null;
        return new("Microsoft.ZuneMusic.exe", "", "", "", true, 0, 0) { Fraction = Math.Clamp(value / maximum, 0, 1) };
    }
}

// UIAutomationClient.h. The methods in between are never called; they only keep the others in their place.
[ComImport, Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")]
internal class CUIAutomation;

[ComImport, Guid("352FFBA8-0973-437C-A61F-F64CAFD81DF9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationCondition;

[ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomation
{
    void CompareElements();
    void CompareRuntimeIds();
    void GetRootElement();
    IUIAutomationElement? ElementFromHandle(nint window);
    void ElementFromPoint();
    void GetFocusedElement();
    void GetRootElementBuildCache();
    void ElementFromHandleBuildCache();
    void ElementFromPointBuildCache();
    void GetFocusedElementBuildCache();
    void CreateTreeWalker();
    void GetControlViewWalker();
    void GetContentViewWalker();
    void GetRawViewWalker();
    void GetRawViewCondition();
    void GetControlViewCondition();
    void GetContentViewCondition();
    void CreateCacheRequest();
    void CreateTrueCondition();
    void CreateFalseCondition();
    IUIAutomationCondition CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
}

[ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationElement
{
    void SetFocus();
    void GetRuntimeId();
    IUIAutomationElement? FindFirst(int scope, IUIAutomationCondition condition);
    void FindAll();
    void FindFirstBuildCache();
    void FindAllBuildCache();
    void BuildUpdatedCache();
    [return: MarshalAs(UnmanagedType.Struct)] object? GetCurrentPropertyValue(int property);
}
