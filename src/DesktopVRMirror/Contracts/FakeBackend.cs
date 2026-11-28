using System.Numerics;

namespace DesktopVRMirror.Contracts;

// stub data for UI work
public sealed class FakeBackend : IBackend
{
    readonly object _lock = new();
    readonly List<MonitorInfo> _monitors = new()
    {
        new("\\\\.\\DISPLAY1", "DISPLAY1", 0, 0, 2560, 1440, true),
        new("\\\\.\\DISPLAY2", "DISPLAY2", 2560, 0, 1920, 1080, false),
        new("\\\\.\\DISPLAY3", "DISPLAY3", -1080, -240, 1080, 1920, false),
    };
    readonly List<WindowInfo> _windows = new()
    {
        new("0x1A2B", "Telegram", "Telegram", 900, 1200, false),
        new("0x3C4D", "YouTube - Google Chrome", "chrome", 1600, 1000, false),
        new("0x5E6F", "ПЛАН.md - DesktopVRMirror - Visual Studio Code", "Code", 1800, 1100, false),
        new("0x7081", "Discord", "Discord", 1280, 800, true),
    };
    readonly Dictionary<string, OverlayView> _overlays = new();
    AppState _state = AppState.Empty;
    bool _grid;
    int _next;

    public ActionRegistry Actions { get; } = new();

    public FakeBackend()
    {
        Actions.Register(new ActionInfo(ActionIds.ToggleAllLocked, "Заблокировать все окна", "lock", () => Toggle(0), () => _state.AllLocked));
        Actions.Register(new ActionInfo(ActionIds.ToggleAllClickThrough, "Ввод только в игру", "pointer-off", () => Toggle(1), () => _state.AllClickThrough));
        Actions.Register(new ActionInfo(ActionIds.ToggleGridView, "Все окна", "grid", () => Toggle(2), () => _grid));
        Actions.Register(new ActionInfo(ActionIds.Recenter, "Перецентровать", "target", () => { }));
        foreach (var (id, title, icon) in new[]
        {
            (ActionIds.HideAll, "Скрыть все окна", "eye-off"), (ActionIds.ResetSelected, "Сбросить окна, кроме рук", "reset"),
            (ActionIds.ResetAll, "Сбросить позиции всех окон", "reset-all"), (ActionIds.UndoReset, "Вернуть", "undo"),
            (ActionIds.ArrangeAll, "Расставить окна перед собой", "grid"),
            (ActionIds.SelectedLock, "Замок", "lock"), (ActionIds.SelectedClickThrough, "Клик сквозь", "pointer-off"),
            (ActionIds.SelectedToHand, "На руку / снять", "hand"), (ActionIds.SelectedFaceMe, "К себе", "face"),
            (ActionIds.SelectedClose, "Закрыть окно", "close"), (ActionIds.ToggleWatch, "Показать часы", "watch"),
            (ActionIds.OpenSettings, "Настройки", "settings"),
            (ActionIds.MediaPlayPause, "Пауза / играть", "play"), (ActionIds.MediaNext, "Следующий трек", "next"),
            (ActionIds.MediaPrevious, "Предыдущий трек", "previous"), (ActionIds.MediaStopAll, "Остановить всё", "stop"),
            (ActionIds.SlimeResetYaw, "Горизонтальный сброс", "reset"), (ActionIds.SlimeResetFull, "Полный сброс", "body"),
            (ActionIds.SlimeResetMounting, "Сброс крепления", "mounting"), (ActionIds.SlimePause, "Пауза трекинга", "pause"),
        })
            Actions.Register(new ActionInfo(id, title, icon, () => { }));
        Actions.Register(new ActionInfo(ActionIds.ToggleInteract, "Режим взаимодействия", "pointer", () => Toggle(3), () => _state.Input.InteractMode));
        Actions.Register(new ActionInfo(ActionIds.SlimeTracking, "Трекеры в VRChat", "tracker", () => SetSlimeSending(!_slimeSending), () => _slimeSending));
        SetMonitorEnabled(_monitors[0].Id, true);
        AddWindow(_windows[0].Id);
        UpdateOverlay(new OverlayPatch("win:w0", Anchor: AnchorKind.LeftHand, Preset: HandPreset.Watch));
    }

    public AppState State
    {
        get { lock (_lock) return _state; }
    }

    public void SetMonitorEnabled(string monitorId, bool enabled)
    {
        lock (_lock)
        {
            var id = "mon:" + monitorId;
            if (!enabled) _overlays.Remove(id);
            else if (!_overlays.ContainsKey(id))
            {
                var m = _monitors.First(x => x.Id == monitorId);
                _overlays[id] = New(id, m.Name, SourceKind.Monitor, m.Id, 2f, m.Width, m.Height,
                    new Vector3(0, 1.4f, -2f));
            }
            Rebuild();
        }
    }

    public void AddWindow(string windowId)
    {
        lock (_lock)
        {
            var w = _windows.First(x => x.Id == windowId);
            var id = "win:w" + _next++;
            _overlays[id] = New(id, w.Title, SourceKind.Window, w.Id, 0.6f, w.Width, w.Height, new Vector3(0, 1.5f, -1f)) with { CaptureFps = w.Minimized ? 0 : 30f };
            Rebuild();
        }
    }

    static OverlayView New(string id, string title, SourceKind kind, string src, float width, int w, int h, Vector3 pos) =>
        new(id, title, kind, src, AnchorKind.World, true, true, width, 1f, 0f, CropRect.Full, false, false, w, h, 60f, true)
        {
            Placement = OverlayPlacement.Default with { Position = pos },
        };

    public void RemoveOverlay(string overlayId)
    {
        lock (_lock)
        {
            _overlays.Remove(overlayId);
            Rebuild();
        }
    }

    public void SetOverlayListOrder(IReadOnlyList<string> overlayIds)
    {
        lock (_lock)
        {
            var pos = overlayIds.ToList();
            var old = _overlays.OrderBy(kv => pos.IndexOf(kv.Key) is var i && i >= 0 ? i : int.MaxValue).ToList();
            _overlays.Clear();
            foreach (var (k, v) in old) _overlays[k] = v;
            Rebuild();
        }
    }

    public void UpdateOverlay(OverlayPatch p)
    {
        lock (_lock)
        {
            if (!_overlays.TryGetValue(p.Id, out var o)) return;
            var pl = o.Placement;
            var anchor = p.Anchor ?? o.Anchor;
            var preset = p.Preset ?? (anchor != o.Anchor && anchor is AnchorKind.LeftHand or AnchorKind.RightHand ? HandPreset.Watch : pl.Preset);
            if (p.Position != null || p.RotationDeg != null) preset = HandPreset.Custom;
            _overlays[p.Id] = o with
            {
                Enabled = p.Enabled ?? o.Enabled,
                WidthMeters = p.WidthMeters ?? (preset == HandPreset.Watch && preset != pl.Preset ? 0.12f : o.WidthMeters),
                Alpha = p.Alpha ?? o.Alpha,
                Curvature = p.Curvature ?? o.Curvature,
                Crop = p.Crop ?? o.Crop,
                Cursor = p.Cursor ?? o.Cursor,
                Locked = p.Locked ?? o.Locked,
                ClickThrough = p.ClickThrough ?? o.ClickThrough,
                Hidden = p.Hidden ?? o.Hidden,
                GazeFade = p.GazeFade ?? o.GazeFade,
                GazeFadeMin = p.GazeFadeMin ?? o.GazeFadeMin,
                Anchor = anchor,
                Placement = pl with
                {
                    Preset = preset,
                    Position = p.Position ?? pl.Position,
                    RotationDeg = p.RotationDeg ?? pl.RotationDeg,
                    WristTurnOnly = p.WristTurnOnly ?? pl.WristTurnOnly,
                    WristAngleDeg = p.WristAngleDeg ?? pl.WristAngleDeg,
                },
            };
            Rebuild();
        }
    }

    public void SwapHand(string overlayId)
    {
        lock (_lock)
        {
            if (!_overlays.TryGetValue(overlayId, out var o)) return;
            var a = o.Anchor switch { AnchorKind.LeftHand => AnchorKind.RightHand, AnchorKind.RightHand => AnchorKind.LeftHand, _ => o.Anchor };
            _overlays[overlayId] = o with { Anchor = a, Placement = o.Placement with { Position = o.Placement.Position * new Vector3(-1, 1, 1) } };
            Rebuild();
        }
    }

    public void DetachToWorld(string overlayId) => UpdateOverlay(new OverlayPatch(overlayId, Anchor: AnchorKind.World));

    public void ResetPosition(string overlayId) =>
        UpdateOverlay(new OverlayPatch(overlayId, Anchor: AnchorKind.World, Position: new Vector3(0, 1.5f, -1f), RotationDeg: Vector3.Zero));

    public void FaceMe(string overlayId) { }

    public void SetInputOptions(InputOptions options)
    {
        lock (_lock) _state = _state with { Input = _state.Input with { Options = options } };
    }

    public void SetKeyboard(KeyboardSettings keyboard)
    {
        lock (_lock) _state = _state with { Keyboard = keyboard };
    }

    public void ShowKeyboard(bool show)
    {
        lock (_lock) _state = _state with { KeyboardStatus = _state.KeyboardStatus with { Visible = show } };
    }

    bool Chatbox => _state.Keyboard.Output == KeyboardOutput.VrcChatbox;

    public void UndoDictation()
    {
        lock (_lock) _state = _state with { KeyboardStatus = _state.KeyboardStatus with { CanUndoVoice = false } };
    }

    public void ToggleDictation()
    {
        lock (_lock)
        {
            var v = _state.KeyboardStatus.Voice == VoiceState.Idle ? VoiceState.Listening : VoiceState.Idle;
            _state = _state with { KeyboardStatus = _state.KeyboardStatus with { Voice = v, VoiceLevel = 0.5f } };
        }
    }

    public void TypeText(string text)
    {
        lock (_lock)
        {
            if (!Chatbox) return;
            var d = (_state.KeyboardStatus.ChatboxDraft + text);
            if (d.Length > KeyboardStatus.ChatboxMax) d = d[..KeyboardStatus.ChatboxMax];
            _state = _state with { KeyboardStatus = _state.KeyboardStatus with { ChatboxDraft = d } };
        }
    }

    public void Key(string code, bool down)
    {
        lock (_lock)
        {
            if (!Chatbox || !down) return;
            var d = _state.KeyboardStatus.ChatboxDraft;
            d = code switch
            {
                "Backspace" => d.Length > 0 ? d[..^1] : d,
                "Enter" or "NumpadEnter" or "Escape" => "",
                _ => d,
            };
            _state = _state with { KeyboardStatus = _state.KeyboardStatus with { ChatboxDraft = d } };
        }
    }

    // gradient test picture
    static ImageData FakeImage(int size, uint a, uint b)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var t = (x + y) / (2f * size);
            var i = (y * size + x) * 4;
            for (int c = 0; c < 3; c++)
            {
                var ca = (a >> (16 - c * 8)) & 0xFF;
                var cb = (b >> (16 - c * 8)) & 0xFF;
                px[i + c] = (byte)(ca + (cb - (float)ca) * t);
            }
            px[i + 3] = 255;
        }
        return new ImageData(ImageData.NextKey(), size, size, px);
    }

    static readonly ImageData FakeArt = FakeImage(128, 0x2B1B5A, 0xE0567A);
    static readonly ImageData FakeAvatar = FakeImage(64, 0x5865F2, 0x99AAFF);

    public void SetWindowsLayout(string klid) { }

    public void SetWatch(WatchSettings watch)
    {
        lock (_lock) _state = _state with { Watch = watch };
    }

    public void SaveWatchPreset(string name)
    {
        lock (_lock) _state = _state with { WatchUserPresets = _state.WatchUserPresets.Where(p => p.Name != name).Append(new NamedWatchPreset(name, _state.Watch)).ToList() };
    }

    public void DeleteWatchPreset(string name)
    {
        lock (_lock) _state = _state with { WatchUserPresets = _state.WatchUserPresets.Where(p => p.Name != name).ToList() };
    }

    public void SetWatchPage(int page)
    {
        lock (_lock) _state = _state with { WatchStatus = _state.WatchStatus with { Page = Math.Max(0, page) } };
    }

    static StatsHistory FakeHistory()
    {
        float[] Wave(float baseV, float amp, float period) => Enumerable.Range(0, 60).Select(i => baseV + amp * MathF.Sin(i / period)).ToArray();
        return new StatsHistory(new Dictionary<string, float[]>
        {
            [HistoryKeys.Cpu] = Wave(25, 10, 5), [HistoryKeys.Ram] = Wave(58, 2, 9), [HistoryKeys.Gpu] = Wave(80, 12, 4),
            [HistoryKeys.Vram] = Wave(60, 3, 11), [HistoryKeys.GpuTemp] = Wave(65, 3, 13), [HistoryKeys.Fps] = Wave(70, 4, 3),
            [HistoryKeys.Reproj] = Wave(4, 4, 6),
        });
    }

    public void SetMonitor(MonitorSettings monitor)
    {
        lock (_lock) _state = _state with { Monitor = monitor };
    }

    public void DismissToast(long id)
    {
        lock (_lock) _state = _state with { Toasts = _state.Toasts.Where(t => t.Id != id).ToList() };
    }

    public void ShowToast(Toast toast)
    {
        lock (_lock) _state = _state with { Toasts = _state.Toasts.Append(toast with { Id = _state.Toasts.Count + 1 }).ToList() };
    }

    public void SaveLayout(string name)
    {
        lock (_lock) _state = _state with { Layouts = _state.Layouts.Where(l => l.Name != name).Append(new LayoutInfo(name, 1, 1, DateTime.Now)).ToList(), ActiveLayout = name };
    }

    public void LoadLayout(string name)
    {
        lock (_lock) _state = _state with { ActiveLayout = name };
    }

    public void DeleteLayout(string name)
    {
        lock (_lock) _state = _state with { Layouts = _state.Layouts.Where(l => l.Name != name).ToList() };
    }

    public void SetAutoLayout(string appKey, string? layoutName)
    {
        lock (_lock) _state = _state with
        {
            Layouts = _state.Layouts.Select(l => l with
            {
                AutoForApps = l.Name == layoutName
                    ? l.AutoForApps.Where(k => k != appKey).Append(appKey).ToList()
                    : l.AutoForApps.Where(k => k != appKey).ToList(),
            }).ToList(),
        };
    }

    public void StartElevatedHelper()
    {
        lock (_lock) _state = _state with { Elevated = new ElevatedStatus(true, "ok") };
    }

    public void SetQuality(QualitySettings quality)
    {
        lock (_lock) _state = _state with { Quality = quality };
    }

    bool _slimeSending = true;

    public void SlimeReset(SlimeResetKind kind) { }

    public void SetSlimePaused(bool paused) { }

    public void SetSlimeSending(bool on)
    {
        lock (_lock)
        {
            _slimeSending = on;
            Rebuild();
        }
    }

    // screenshots: DVRM_UI_SLIME=off
    SlimeStatus FakeSlime() => Environment.GetEnvironmentVariable("DVRM_UI_SLIME") == "off" ? SlimeStatus.Off : new SlimeStatus(true, new[]
    {
        new SlimeTracker(1, "Грудь", "SlimeVR 1", 0.82f, 4.02f, false, true) { Runtime = TimeSpan.FromMinutes(410) },
        new SlimeTracker(2, "Таз", "SlimeVR 2", 0.76f, 3.98f, false, true) { Runtime = TimeSpan.FromMinutes(380) },
        new SlimeTracker(3, "Левое бедро", "SlimeVR 3", 0.64f, 3.9f, false, true),
        new SlimeTracker(4, "Правое бедро", "SlimeVR 4", 0.17f, 3.62f, false, true) { Runtime = TimeSpan.FromMinutes(52) },
        new SlimeTracker(5, "Левая голень", "SlimeVR 5", 0.91f, 4.35f, true, true),
        new SlimeTracker(6, "Правая голень", "SlimeVR 6", float.NaN, float.NaN, false, false),
    }, _slimeSending, true) { SteamVrShared = _slimeSending ? 5 : 0, Restorable = !_slimeSending };

    public void SetRoom(RoomSettings room)
    {
        lock (_lock) _state = _state with { Room = room };
    }

    public void RoomFloor(bool cancel = false)
    {
        lock (_lock) _state = _state with { RoomStatus = _state.RoomStatus with { Tool = _state.RoomStatus.Tool == RoomTool.Floor ? RoomTool.None : RoomTool.Floor } };
    }

    public void RoomDraw()
    {
        lock (_lock) _state = _state with { RoomStatus = _state.RoomStatus with { Tool = _state.RoomStatus.Tool == RoomTool.Draw ? RoomTool.None : RoomTool.Draw } };
    }

    public void RoomUndo() { }

    public void RoomClear() { }

    public void SetTheme(string themeId)
    {
        lock (_lock) _state = _state with { ThemeId = themeId };
    }

    void Toggle(int which)
    {
        lock (_lock)
        {
            if (which == 0) _state = _state with { AllLocked = !_state.AllLocked };
            else if (which == 1) _state = _state with { AllClickThrough = !_state.AllClickThrough };
            else if (which == 2) _grid = !_grid;
            else _state = _state with { Input = _state.Input with { InteractMode = !_state.Input.InteractMode } };
            Rebuild();
        }
    }

    void Rebuild() => _state = _state with
    {
        Monitors = _monitors,
        Overlays = _overlays.Values.ToList(),
        Vr = new VrStatus(VrConnection.Connected, null, true, 72f),
        Windows = _windows,
        Controllers = new ControllerStatus(true, true),
        GridView = _grid,
        Stats = new VrStats(71.6f, 72f, 8.4f, 5.1f, 3.2f, 0),
        CurrentApp = new VrAppInfo("steam.app.438100", "VRChat"),
        Media = new MediaInfo(true, "Midnight City", "M83", "Spotify.exe", true) { Art = FakeArt },
        Adb = AdbState.NoDevice,
        Slime = FakeSlime(),
        Notify = new NotifyStatus(true, 42069, null),
        Layouts = _state.Layouts.Count > 0 ? _state.Layouts : new[]
        {
            new LayoutInfo("VRChat", 1, 2, DateTime.Now.AddDays(-1)) { AutoForApps = new[] { "steam.app.438100" } },
            new LayoutInfo("Работа", 2, 3, DateTime.Now.AddHours(-3)),
        },
        Pc = new PcStats(23f, 18.4f, 31.9f, 81f, 9.6f, 16f, 66f, 245f, "NVIDIA GeForce RTX 4080 SUPER"),
        History = FakeHistory(),
        Toasts = _state.Toasts.Count > 0 ? _state.Toasts : new[]
        {
            new Toast(1, "Левый контроллер: 18%", "Низкий заряд", ToastLevel.Warn, DateTime.Now.AddMinutes(10)) { Icon = "battery" },
            new Toast(2, "Discord", "Новое сообщение от друга", ToastLevel.Info, DateTime.Now.AddMinutes(10)) { Source = "xso", Image = FakeAvatar },
        },
        Batteries = new[]
        {
            new BatteryInfo(BatteryDevice.Hmd, "Шлем", 0.64f, false, BatterySource.PicoLog, DateTime.Now),
            new BatteryInfo(BatteryDevice.LeftController, "Левый", 0.18f, false, BatterySource.PicoLog, DateTime.Now),
            new BatteryInfo(BatteryDevice.RightController, "Правый", 0.9f, true, BatterySource.PicoLog, DateTime.Now),
        },
        SelectedOverlayId = _overlays.Keys.FirstOrDefault(),
        // screenshots: DVRM_UI_VOICE=listening
        KeyboardStatus = _state.KeyboardStatus with
        {
            TargetTitle = "Блокнот", FocusIsEdit = true, VoiceLevel = 0.6f,
            CanUndoVoice = Environment.GetEnvironmentVariable("DVRM_UI_UNDO") == "1",
            Voice = Enum.TryParse<VoiceState>(Environment.GetEnvironmentVariable("DVRM_UI_VOICE"), true, out var vs) ? vs : VoiceState.Idle,
        },
        WatchStatus = _state.WatchStatus with { Visible = true },
        // screenshots: DVRM_UI_ROOM=floor|draw
        RoomStatus = new RoomStatus(Enum.TryParse<RoomTool>(Environment.GetEnvironmentVariable("DVRM_UI_ROOM"), true, out var rt) ? rt : _state.RoomStatus.Tool,
            0.012f, rt == RoomTool.Floor ? -0.004f : null, 3, 14.6f, 22) { CanUndo = true },
    };
}
