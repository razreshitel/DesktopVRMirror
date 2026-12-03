using DesktopVRMirror.Contracts;
using DesktopVRMirror.Vr;

namespace DesktopVRMirror;

// room boundary backend
sealed partial class App
{
    RoomBounds? _room;

    void StartRoom()
    {
        var s = _settings.Value;
        _room = new RoomBounds(_dev!, s.RoomFloor, s.RoomStrokes);
        _room.Changed += SaveRoom;
        if (_interaction != null) _interaction.Room = _room;
    }

    void StopRoom()
    {
        DrawToast(false);
        _room?.Dispose();
        _room = null;
    }

    void UpdateRoom()
    {
        if (_room == null) return;
        try
        {
            _room.Configure(_settings.Value.Room);
            _room.Update(_devices);
            DrawToast(_room.Tool == RoomTool.Draw);
        }
        catch (Exception ex)
        {
            Log.Error("Room bounds", ex);
            StopRoom();
            if (_interaction != null) _interaction.Room = null;
        }
    }

    bool _drawToast;

    // shown while drawing
    void DrawToast(bool drawing)
    {
        if (drawing == _drawToast) return;
        _drawToast = drawing;
        _toasts.RemoveAll(t => t.Source == "room");
        if (drawing)
            AddToast(new Toast(0, "Рисование стен", "Триггер по полу рисует обводку. Луч на окне кликает по окну.", ToastLevel.Info, DateTime.MaxValue) { Icon = "info", Source = "room" });
    }

    void SaveRoom()
    {
        var s = _settings.Value;
        s.RoomFloor = _room!.Floor;
        s.RoomStrokes = _room.Strokes.Select(st => st.SelectMany(p => new[] { MathF.Round(p.X, 3), MathF.Round(p.Y, 3) }).ToArray()).ToList();
        _settings.MarkDirty();
    }

    public void SetRoom(RoomSettings room) => Post(() =>
    {
        _settings.Value.Room = room with
        {
            NearDistance = Math.Clamp(room.NearDistance, 0.2f, 3f),
            Opacity = Math.Clamp(room.Opacity, 0.05f, 1f),
            Height = Math.Clamp(room.Height, 0f, RoomSettings.MaxHeight),
            Color = room.Color & 0xFFFFFF,
        };
        _settings.MarkDirty();
    });

    public void RoomFloor(bool cancel = false) => Post(() => _room?.ToggleFloor(cancel));

    public void RoomDraw() => Post(() => _room?.ToggleDraw());

    public void RoomUndo() => Post(() => _room?.Undo());

    public void RoomClear() => Post(() => _room?.Clear());
}
