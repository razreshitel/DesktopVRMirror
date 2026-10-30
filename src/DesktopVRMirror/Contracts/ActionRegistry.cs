namespace DesktopVRMirror.Contracts;

public sealed record ActionInfo(string Id, string Title, string Icon, Action Invoke, Func<bool>? IsActive = null);

public sealed class ActionRegistry
{
    readonly Dictionary<string, ActionInfo> _actions = new();
    readonly object _lock = new();

    public void Register(ActionInfo action)
    {
        lock (_lock) _actions[action.Id] = action;
    }

    public ActionInfo? Get(string id)
    {
        lock (_lock) return _actions.GetValueOrDefault(id);
    }

    public IReadOnlyList<ActionInfo> All()
    {
        lock (_lock) return _actions.Values.ToList();
    }

    public bool Invoke(string id)
    {
        var a = Get(id);
        if (a == null) return false;
        a.Invoke();
        return true;
    }
}

public static class ActionIds
{
    public const string ToggleAllLocked = "windows.lockAll";
    public const string ToggleAllClickThrough = "windows.clickThroughAll";
    public const string Recenter = "windows.recenter";
    public const string ToggleGridView = "windows.grid";
    public const string ToggleInteract = "input.interact";
    public const string HideAll = "windows.hideAll";
    public const string ResetSelected = "windows.resetSelected";
    public const string ResetAll = "windows.resetAll";
    public const string UndoReset = "windows.undoReset";
    public const string ArrangeAll = "windows.arrange";
    public const string SelectedLock = "selected.lock";
    public const string SelectedClickThrough = "selected.clickThrough";
    public const string SelectedToHand = "selected.toHand";
    public const string SelectedFaceMe = "selected.faceMe";
    public const string FaceAll = "windows.faceAll";
    public const string SelectedClose = "selected.close";
    public const string ToggleKeyboard = "keyboard.toggle";
    public const string ResetKeyboard = "keyboard.reset";
    public const string NextLayout = "layouts.next";
    public const string ToggleWatch = "watch.toggle";
    public const string MediaPlayPause = "media.playPause";
    public const string MediaNext = "media.next";
    public const string MediaPrevious = "media.previous";

    // pause every playing session
    public const string MediaStopAll = "media.stopAll";
    public const string OpenSettings = "app.settings";
    public const string ToggleDictation = "voice.toggle";
    public const string SpaceReset = "space.reset";
    public const string SpaceToggle = "space.toggle";
    public const string WatchLock = "watch.lock";
    public const string DismissNotifications = "notify.dismissAll";
    public const string AdminMode = "input.elevated";
    public const string SlimeResetYaw = "slime.resetYaw";
    public const string SlimeResetFull = "slime.resetFull";
    public const string SlimeResetMounting = "slime.resetMounting";
    public const string SlimeTracking = "slime.tracking";
    public const string SlimePause = "slime.pause";
    public const string Quit = "app.quit";
}
