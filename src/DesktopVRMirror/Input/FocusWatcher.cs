using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using static DesktopVRMirror.Input.Native;

namespace DesktopVRMirror.Input;

// UI Automation focus: is a text field focused
sealed class FocusWatcher : IDisposable
{
    // ListLike: autocomplete lists and menus near a field
    public sealed record FocusInfo(bool IsEdit, IntPtr Window, string Title, bool FromVrClick, bool ListLike, string Kind, bool Recheck = false);

    UIA3Automation? _automation;
    FlaUI.Core.EventHandlers.FocusChangedEventHandlerBase? _handler;
    readonly Thread _thread;
    readonly ManualResetEventSlim _stop = new();
    readonly AutoResetEvent _recheck = new(false);

    public event Action<FocusInfo>? Changed;

    // report current focus again
    public void Recheck() => _recheck.Set();

    public FocusWatcher()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "UIA" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    void Run()
    {
        try
        {
            _automation = new UIA3Automation();
            _handler = _automation.RegisterFocusChangedEvent(OnFocus);
            Log.Info("UIA focus watcher ready");
            var waits = new WaitHandle[] { _stop.WaitHandle, _recheck };
            while (WaitHandle.WaitAny(waits) == 1)
            {
                try { if (_automation.FocusedElement() is { } e) OnFocus(e, true); }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Error("UIA focus watcher", ex);
        }
    }

    void OnFocus(AutomationElement e) => OnFocus(e, false);

    void OnFocus(AutomationElement e, bool recheck)
    {
        try
        {
            var fromVr = Environment.TickCount64 - InputInjector.LastInjectTicks < 700;
            var fg = GetForegroundWindow();
            var title = Capture.WindowSource.TitleOf(fg);
            var ct = e.Properties.ControlType.ValueOrDefault;
            var listLike = ct is ControlType.ListItem or ControlType.List or ControlType.MenuItem or ControlType.Menu or ControlType.DataItem;
            // consoles expose a read-only Document
            var edit = IsEdit(e) || (InputInjector.IsConsole(fg) && e.Properties.IsKeyboardFocusable.ValueOrDefault);
            Changed?.Invoke(new FocusInfo(edit, fg, title, fromVr, listLike, $"{ct} pid {e.Properties.ProcessId.ValueOrDefault}", recheck));
        }
        catch
        {
            // elements vanish mid-query
        }
    }

    static bool IsEdit(AutomationElement e)
    {
        var ct = e.Properties.ControlType.ValueOrDefault;
        if (!e.Properties.IsKeyboardFocusable.ValueOrDefault) return false;
        if (ct == ControlType.Edit) return true;
        if (ct is ControlType.Document or ControlType.ComboBox or ControlType.Custom or ControlType.Pane)
        {
            // web pages are Documents too, need a writable value
            if (e.Patterns.Value.IsSupported && !e.Patterns.Value.Pattern.IsReadOnly.ValueOrDefault) return true;
        }
        return false;
    }

    public void Dispose()
    {
        try
        {
            _handler?.Dispose();
            _automation?.Dispose();
        }
        catch { }
        _stop.Set();
    }
}
