using System.Diagnostics;
using System.Numerics;
using DesktopVRMirror.Capture;
using DesktopVRMirror.Config;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Vr;

namespace DesktopVRMirror;

// IBackend, runs on VR thread
sealed partial class App
{
    readonly Dictionary<string, (int frames, long ticks, float fps)> _fps = new();
    bool _grid;
    string? _selected;
    int _watchPage;
    Dictionary<string, (Matrix4x4 t, float w, AnchorKind a)>? _resetSnapshot;
    long _resetUndoUntil;

    void RegisterActions()
    {
        Actions.Register(new ActionInfo(ActionIds.Quit, "Выход", "power", Stop));
        // in VR: dashboard tab, else desktop window
        Actions.Register(new ActionInfo(ActionIds.OpenSettings, "Настройки", "settings", () => Post(() =>
        {
            if (_vr.Running && _dashboard != null) Valve.VR.OpenVR.Overlay.ShowDashboard(DashboardPanel.Key);
            else SettingsRequested?.Invoke();
        })));
        Actions.Register(new ActionInfo(ActionIds.ToggleAllLocked, "Заблокировать все окна", "lock",
            () => Post(() => { _settings.Value.AllLocked = !_settings.Value.AllLocked; _settings.MarkDirty(); }),
            () => _settings.Value.AllLocked));
        Actions.Register(new ActionInfo(ActionIds.ToggleAllClickThrough, "Ввод только в игру", "pointer-off",
            () => Post(() => SetAllClickThrough(!_settings.Value.AllClickThrough)),
            () => _settings.Value.AllClickThrough));
        Actions.Register(new ActionInfo(ActionIds.ToggleGridView, "Все окна", "grid", () => Post(ToggleGrid), () => _grid));
        Actions.Register(new ActionInfo(ActionIds.Recenter, "Перецентровать", "target", () => Post(Recenter)));
        Actions.Register(new ActionInfo(ActionIds.ToggleInteract, "Режим взаимодействия", "pointer",
            () => Post(() =>
            {
                _settings.Value.InteractMode = !_settings.Value.InteractMode;
                if (_interaction != null) _interaction.InteractMode = _settings.Value.InteractMode;
                _settings.MarkDirty();
            }),
            () => _settings.Value.InteractMode));
        Actions.Register(new ActionInfo(ActionIds.HideAll, "Скрыть все окна", "eye-off",
            () => Post(ToggleHideAll),
            () => _settings.Value.AllHidden));
        Actions.Register(new ActionInfo(ActionIds.ResetSelected, "Сбросить окна, кроме рук", "reset", () => Post(() => ResetAll(true))));
        Actions.Register(new ActionInfo(ActionIds.ResetAll, "Сбросить позиции всех окон", "reset-all", () => Post(() => ResetAll(false))));
        Actions.Register(new ActionInfo(ActionIds.UndoReset, "Вернуть", "undo", () => Post(UndoReset)));
        Actions.Register(new ActionInfo(ActionIds.ArrangeAll, "Расставить окна перед собой", "grid", () => Post(ArrangeAll)));
        Actions.Register(new ActionInfo(ActionIds.SelectedLock, "Замок", "lock", () => Post(() => EditSelected(s => s.Locked = !s.Locked)),
            () => FindSelected()?.Locked ?? false));
        Actions.Register(new ActionInfo(ActionIds.SelectedClickThrough, "Клик сквозь", "pointer-off", () => Post(() => EditSelected(s => s.ClickThrough = !s.ClickThrough)),
            () => FindSelected()?.ClickThrough ?? false));
        Actions.Register(new ActionInfo(ActionIds.SelectedToHand, "На руку / снять", "hand", () => Post(() =>
        {
            var s = FindSelected();
            if (s == null || _selected == null) return;
            if (s.Anchor is AnchorKind.LeftHand or AnchorKind.RightHand) SetAnchor(s, AnchorKind.World);
            else SetAnchor(s, _settings.Value.Watch.Hand == AnchorKind.LeftHand ? AnchorKind.RightHand : AnchorKind.LeftHand);
            Changed(_selected);
        }), () => FindSelected()?.Anchor is AnchorKind.LeftHand or AnchorKind.RightHand));
        Actions.Register(new ActionInfo(ActionIds.SelectedFaceMe, "К себе", "face", () => Post(() =>
        {
            if (_selected != null) FaceMeNow(_selected);
        })));
        Actions.Register(new ActionInfo(ActionIds.FaceAll, "Все окна к себе", "face", () => Post(() =>
        {
            foreach (var o in _overlays?.Overlays ?? Array.Empty<MirrorOverlay>())
                if (o.S.Anchor == AnchorKind.World && !o.S.Hidden) FaceMeNow(o.Id);
        })));
        Actions.Register(new ActionInfo(ActionIds.SelectedClose, "Закрыть окно", "close", () => Post(() =>
        {
            if (_selected != null) RemoveOverlayNow(_selected);
        })));
        Actions.Register(new ActionInfo(ActionIds.ToggleKeyboard, "Клавиатура", "keyboard", () => Post(() =>
        {
            if (_keyboard == null) return;
            if (_keyboard.Visible) _keyboard.Hide();
            else _keyboard.Show(_devices, WindowInView());
            _autoShown = false;
        }), () => _keyboard?.Visible ?? false));
        Actions.Register(new ActionInfo(ActionIds.ResetKeyboard, "Сброс позиции клавиатуры", "keyboard", () => Post(() => ResetKeyboardNow(true))));
        Actions.Register(new ActionInfo(ActionIds.MediaPlayPause, "Пауза / играть", "play", () => _media.PlayPause(), () => _media.Current.Playing));
        Actions.Register(new ActionInfo(ActionIds.MediaNext, "Следующий трек", "next", () => _media.Next()));
        Actions.Register(new ActionInfo(ActionIds.MediaPrevious, "Предыдущий трек", "previous", () => _media.Previous()));
        Actions.Register(new ActionInfo(ActionIds.MediaStopAll, "Остановить всё", "stop", () => _media.StopAll()));
        Actions.Register(new ActionInfo(ActionIds.NextLayout, "Следующая раскладка", "layouts", () => Post(NextLayout)));
        Actions.Register(new ActionInfo(ActionIds.ToggleDictation, "Голосовой ввод", "mic", ToggleDictation,
            () => _dictation is { State: not VoiceState.Idle }));
        Actions.Register(new ActionInfo(ActionIds.SpaceReset, "Сбросить сдвиг Space Drag", "reset", () => Post(() => _interaction?.ResetSpaceDrag())));
        Actions.Register(new ActionInfo(ActionIds.SpaceToggle, "Space Drag", "hand",
            () => Post(() =>
            {
                var o = _settings.Value.Input with { SpaceDrag = !_settings.Value.Input.SpaceDrag };
                _settings.Value.Input = o;
                if (_interaction != null) _interaction.Options = o;
                _settings.MarkDirty();
            }),
            () => _settings.Value.Input.SpaceDrag));
        Actions.Register(new ActionInfo(ActionIds.WatchLock, "Замок часов", "lock",
            () => Post(() => SetWatch(_settings.Value.Watch with { Locked = !_settings.Value.Watch.Locked })),
            () => _settings.Value.Watch.Locked));
        Actions.Register(new ActionInfo(ActionIds.DismissNotifications, "Убрать уведомления", "close", () => Post(() => _toasts.Clear())));
        Actions.Register(new ActionInfo(ActionIds.AdminMode, "Режим администратора", "shield", StartElevatedHelper,
            () => Input.ElevatedBridge.Connected));
        Actions.Register(new ActionInfo(ActionIds.ToggleWatch, "Показать часы", "watch", () => Post(() => _watch?.ToggleButtonVisibility())));
        Actions.Register(new ActionInfo(ActionIds.SlimeResetYaw, "Горизонтальный сброс", "reset", () => SlimeReset(SlimeResetKind.Yaw)));
        Actions.Register(new ActionInfo(ActionIds.SlimeResetFull, "Полный сброс", "body", () => SlimeReset(SlimeResetKind.Full)));
        Actions.Register(new ActionInfo(ActionIds.SlimeResetMounting, "Сброс крепления", "mounting", () => SlimeReset(SlimeResetKind.Mounting)));
        Actions.Register(new ActionInfo(ActionIds.SlimeTracking, "Трекеры в VRChat", "tracker",
            () => SetSlimeSending(!_slime.Status.Sending), () => _slime.Status.Sending));
        Actions.Register(new ActionInfo(ActionIds.SlimePause, "Пауза трекинга", "pause",
            () => SetSlimePaused(!_slime.Status.Paused), () => _slime.Status.Paused));
    }

    void StartSlime()
    {
        _slime.Saved = _settings.Value.SlimeOff;
        _slime.SavedChanged += saved => Post(() =>
        {
            _settings.Value.SlimeOff = saved;
            _settings.MarkDirty();
        });
        _slime.ResetUpdate += (kind, seconds, finished) => Post(() => SlimeResetToast(kind, seconds, finished));
        _slime.Start();
    }

    public static string SlimeResetName(SlimeResetKind kind) => kind switch
    {
        SlimeResetKind.Full => "Полный сброс",
        SlimeResetKind.Mounting => "Сброс крепления",
        _ => "Горизонтальный сброс",
    };

    // countdown, then done
    void SlimeResetToast(SlimeResetKind kind, float seconds, bool finished)
    {
        _toasts.RemoveAll(t => t.Source == "slime");
        var name = SlimeResetName(kind);
        if (finished)
        {
            AddToast(new Toast(0, name, "Выполнен", ToastLevel.Info, DateTime.Now.AddSeconds(2.5)) { Icon = "info", Source = "slime" });
            return;
        }
        if (seconds < 0.5f) return;
        var pose = kind switch
        {
            SlimeResetKind.Mounting => "Поза лыжника: ноги согнуты, корпус вперёд, руки согнуты",
            _ => "Встань прямо, смотри вперёд",
        };
        AddToast(new Toast(0, $"{name} через {MathF.Ceiling(seconds):0} с", pose, ToastLevel.Info, DateTime.Now.AddSeconds(seconds + 0.5)) { Icon = "info", Source = "slime" });
    }

    public void SlimeReset(SlimeResetKind kind) => _slime.Reset(kind);

    public void SetSlimeSending(bool on) => _slime.SetSending(on);

    public void SetSlimePaused(bool paused) => _slime.SetPaused(paused);

    readonly Dictionary<int, int> _slimeWarned = new();
    long _slimeBatteryAt;

    // low battery per tracker
    void CheckSlimeBatteries(SlimeStatus slime, MonitorSettings m)
    {
        var now = Environment.TickCount64;
        if (now < _slimeBatteryAt) return;
        _slimeBatteryAt = now + 2000;
        if (!m.BatteryToasts || !m.TrackerBatteryToasts || !slime.Connected) return;
        foreach (var t in slime.Trackers)
        {
            if (!t.Online || float.IsNaN(t.Battery)) continue;
            var pct = (int)MathF.Round(t.Battery * 100);
            var level = pct <= m.BatteryCriticalPct ? 2 : pct <= m.BatteryWarnPct ? 1 : 0;
            if (t.Charging || level == 0)
            {
                // re-arm after charging
                if (pct > m.BatteryWarnPct + 5 || t.Charging) _slimeWarned.Remove(t.DeviceId);
                continue;
            }
            if (level <= _slimeWarned.GetValueOrDefault(t.DeviceId)) continue;
            _slimeWarned[t.DeviceId] = level;
            AddToast(new Toast(0, $"{t.Name}: {pct}%", level == 2 ? "Трекер почти разряжен" : "Низкий заряд трекера",
                level == 2 ? ToastLevel.Bad : ToastLevel.Warn, DateTime.Now.AddSeconds(6)) { Icon = "battery", Source = "monitor" });
        }
    }

    IEnumerable<(string id, OverlaySettings s)> AllOverlaySettings()
    {
        foreach (var (k, v) in _settings.Value.Monitors) yield return (OverlayManager.MonitorOverlayId(k), v);
        foreach (var (k, v) in _settings.Value.Windows) yield return (OverlayManager.WindowOverlayId(k), v);
    }

    OverlaySettings? Find(string overlayId)
    {
        if (overlayId.StartsWith("mon:")) return _settings.Value.Monitors.GetValueOrDefault(overlayId[4..]);
        if (overlayId.StartsWith("win:")) return _settings.Value.Windows.GetValueOrDefault(overlayId[4..]);
        return null;
    }

    void Changed(string overlayId)
    {
        _overlays?.MarkDirty(overlayId);
        _settings.MarkDirty();
    }

    void EnableMonitor(string monitorId, bool enabled)
    {
        var s = _settings.Value;
        if (!s.Monitors.TryGetValue(monitorId, out var os))
        {
            os = new OverlaySettings();
            var mon = _monitors.FirstOrDefault(m => m.Info.Id == monitorId)?.Info;
            var primary = _monitors.FirstOrDefault(m => m.Info.Primary)?.Info ?? mon;
            if (mon != null && primary != null)
            {
                var (t, w) = Placement.ForMonitor(mon, primary, 2f);
                os.Transform = t;
                os.Width = w;
            }
            else os.Transform = Matrix4x4.CreateTranslation(Placement.Front);
            s.Monitors[monitorId] = os;
        }
        if (enabled && !os.Enabled) os.Order = NextOrder();
        os.Enabled = enabled;
        _settings.MarkDirty();
    }

    public void SetMonitorEnabled(string monitorId, bool enabled) => Post(() => EnableMonitor(monitorId, enabled));

    public void AddWindow(string windowId) => Post(() =>
    {
        RefreshSources(true);
        var win = _windows.FirstOrDefault(w => w.Info.Id == windowId);
        if (win == null)
        {
            Log.Warn($"AddWindow: {windowId} not found");
            return;
        }
        var existing = _bound.FirstOrDefault(b => b.Value.Handle == win.Handle).Key;
        if (existing != null)
        {
            _settings.Value.Windows[existing].Enabled = true;
            _settings.Value.Windows[existing].Order = NextOrder();
            Changed(OverlayManager.WindowOverlayId(existing));
            return;
        }
        var key = Guid.NewGuid().ToString("N")[..8];
        var aspect = win.Info.Height > 0 ? win.Info.Width / (float)win.Info.Height : 1.6f;
        var ws = new WindowOverlaySettings
        {
            Enabled = true,
            Order = NextOrder(),
            Process = win.Info.Process,
            ClassName = win.ClassName,
            Title = win.Info.Title,
            Width = Math.Clamp(0.5f * MathF.Max(1f, aspect), 0.4f, 1.2f),
            Transform = Placement.InFront(_devices, Placement.SpawnDistance),
        };
        _settings.Value.Windows[key] = ws;
        _bound[key] = win;
        _settings.MarkDirty();
        Log.Info($"Window added {key}: {win.Info.Process} \"{win.Info.Title}\"");
    });

    // dev: process window to wrist
    public void DevAttachWindow(string process, bool right) => Post(() =>
    {
        RefreshSources(true);
        var win = _windows.FirstOrDefault(w => w.Info.Process.Equals(process, StringComparison.OrdinalIgnoreCase));
        if (win == null)
        {
            Log.Warn($"dev-window: no window for {process}");
            return;
        }
        AddWindow(win.Info.Id);
        Post(() =>
        {
            var key = _bound.FirstOrDefault(b => b.Value.Handle == win.Handle).Key;
            if (key != null) UpdateOverlay(new OverlayPatch(OverlayManager.WindowOverlayId(key), Anchor: right ? AnchorKind.RightHand : AnchorKind.LeftHand));
        });
    });

    public void RemoveOverlay(string overlayId) => Post(() => RemoveOverlayNow(overlayId));

    public void SetOverlayListOrder(IReadOnlyList<string> overlayIds) => Post(() =>
    {
        for (var i = 0; i < overlayIds.Count; i++)
            if (Find(overlayIds[i]) is { } os) os.MenuOrder = i + 1;
        _settings.MarkDirty();
    });

    void RemoveOverlayNow(string overlayId)
    {
        if (overlayId.StartsWith("win:"))
        {
            var key = overlayId[4..];
            _settings.Value.Windows.Remove(key);
            _bound.Remove(key);
        }
        else if (overlayId.StartsWith("mon:") && _settings.Value.Monitors.TryGetValue(overlayId[4..], out var m))
            m.Enabled = false;
        if (_selected == overlayId) _selected = null;
        _settings.MarkDirty();
    }

    long NextOrder() => AllOverlaySettings().Select(x => x.s.Order).DefaultIfEmpty(0).Max() + 1;

    OverlaySettings? FindSelected() => _selected == null ? null : Find(_selected);

    void EditSelected(Action<OverlaySettings> edit)
    {
        var s = FindSelected();
        if (s == null || _selected == null) return;
        edit(s);
        Changed(_selected);
    }

    void ResetKeyboardNow(bool show)
    {
        if (_keyboard == null) return;
        (Matrix4x4, float)? watch = null;
        if (_watch is { Visible: true } && _watch.TryWorld(_devices, out var ww)) watch = (ww, _watch.ShownHeight);
        _keyboard.ResetPlace(_devices, watch, WindowInView(), show);
        if (show) _autoShown = false;
    }

    // default layout, undo for 10 s
    void ResetAll(bool keepHand)
    {
        var snap = new Dictionary<string, (Matrix4x4, float, AnchorKind)>();
        var primary = _monitors.FirstOrDefault(m => m.Info.Primary)?.Info;
        var front = Placement.InFront(_devices, 2f, 0f);
        var origin = Matrix4x4.CreateTranslation(-Placement.Front) * front;
        int wi = 0;
        foreach (var (id, s) in AllOverlaySettings().ToList())
        {
            if (keepHand && s.Anchor is AnchorKind.LeftHand or AnchorKind.RightHand) continue;
            snap[id] = (s.Transform, s.Width, s.Anchor);
            s.Anchor = AnchorKind.World;
            if (id.StartsWith("mon:") && primary != null && _monitors.FirstOrDefault(m => m.Info.Id == id[4..]) is { } mon)
            {
                var (t, w) = Placement.ForMonitor(mon.Info, primary, 2f);
                s.Transform = t * origin;
                s.Width = w;
            }
            else
            {
                s.Transform = Matrix4x4.CreateTranslation(-0.6f + 0.6f * (wi % 3), 0.45f - 0.4f * (wi / 3), 0.8f) * front;
                wi++;
            }
            _overlays?.MarkDirty(id);
        }
        ResetKeyboardNow(false);
        if (!keepHand)
        {
            _resetSnapshot = snap;
            _resetUndoUntil = Environment.TickCount64 + 10000;
        }
        _settings.MarkDirty();
        Log.Info($"Reset all: {snap.Count} overlays, keep hand {keepHand}");
    }

    // keyboard follows hide all
    void ToggleHideAll()
    {
        var hide = _settings.Value.AllHidden = !_settings.Value.AllHidden;
        _settings.MarkDirty();
        if (_keyboard == null) return;
        if (hide)
        {
            _kbHiddenByAll = _keyboard.Visible;
            _keyboard.Hide();
        }
        else if (_kbHiddenByAll)
        {
            _keyboard.Show(_devices, WindowInView());
            _kbHiddenByAll = false;
        }
    }

    // grid in front, not on hands
    void ArrangeAll()
    {
        const float Gap = 0.06f, KbGap = 0.1f;
        var items = new List<(string id, OverlaySettings s, float w, float h)>();
        foreach (var (id, s) in AllOverlaySettings().OrderBy(x => x.s.Order).ToList())
        {
            if (s.Hidden || s.Anchor is not (AnchorKind.World or AnchorKind.Head) || _overlays?.Get(id) is not { } o) continue;
            var c = s.Crop;
            var cw = o.Texture.Width * (c.U1 - c.U0);
            var aspect = cw > 0 ? o.Texture.Height * (c.V1 - c.V0) / cw : 9f / 16f;
            items.Add((id, s, s.Width, s.Width * aspect));
        }
        var n = items.Count;
        var cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(n)));
        var rows = Math.Max(1, (n + cols - 1) / cols);
        var colW = new float[cols];
        var rowH = new float[rows];
        for (int i = 0; i < n; i++)
        {
            colW[i % cols] = MathF.Max(colW[i % cols], items[i].w);
            rowH[i / cols] = MathF.Max(rowH[i / cols], items[i].h);
        }
        var gridW = n > 0 ? colW.Sum() + Gap * (cols - 1) : 0;
        var gridH = n > 0 ? rowH.Sum() + Gap * (rows - 1) : 0;
        var kb = _keyboard;
        var kbH = kb != null ? kb.Height : 0;
        var totalW = MathF.Max(gridW, kb?.Width ?? 0);
        var totalH = gridH + (kb != null ? (n > 0 ? KbGap : 0) + kbH : 0);
        // fit about 70 by 56 degrees
        var dist = MathF.Max(1.2f, MathF.Max(totalW / 2f / MathF.Tan(35f * MathF.PI / 180f), totalH / 2f / MathF.Tan(28f * MathF.PI / 180f)));
        var front = Placement.InFront(_devices, dist, 0.1f);
        var top = totalH / 2f;
        for (int i = 0; i < n; i++)
        {
            int col = i % cols, row = i / cols;
            var x = -gridW / 2f + colW.Take(col).Sum() + Gap * col + colW[col] / 2f;
            var y = top - rowH.Take(row).Sum() - Gap * row - rowH[row] / 2f;
            var (id, s, _, _) = items[i];
            s.Anchor = AnchorKind.World;
            s.Transform = Matrix4x4.CreateTranslation(x, y, 0) * front;
            _overlays?.MarkDirty(id);
        }
        if (kb != null)
        {
            kb.PlaceAt(Matrix4x4.CreateTranslation(0, top - totalH + kbH / 2f, 0) * front);
            _autoShown = false;
        }
        _settings.MarkDirty();
        Log.Info($"Arrange: {n} windows, {cols}x{rows}, {dist:0.00} m");
    }

    void UndoReset()
    {
        if (_resetSnapshot == null || Environment.TickCount64 > _resetUndoUntil) return;
        foreach (var (id, (t, w, a)) in _resetSnapshot)
        {
            var s = Find(id);
            if (s == null) continue;
            s.Transform = t;
            s.Width = w;
            s.Anchor = a;
            _overlays?.MarkDirty(id);
        }
        _resetSnapshot = null;
        _settings.MarkDirty();
    }

    public void UpdateOverlay(OverlayPatch p) => Post(() =>
    {
        var s = Find(p.Id);
        if (s == null) return;
        if (p.Enabled is { } e) s.Enabled = e;
        if (p.WidthMeters is { } w) s.Width = Math.Clamp(w, Limits.WidthMin, Limits.WidthMax);
        if (p.Alpha is { } a) s.Alpha = Math.Clamp(a, Limits.AlphaMin, Limits.AlphaMax);
        if (p.Curvature is { } c) s.Curvature = Math.Clamp(c, Limits.CurvatureMin, Limits.CurvatureMax);
        if (p.Crop is { } cr) s.Crop = SanitizeCrop(cr);
        if (p.Cursor is { } cu) s.Cursor = cu;
        if (p.Locked is { } l) s.Locked = l;
        if (p.ClickThrough is { } ct) s.ClickThrough = ct;
        if (p.Hidden is { } hd) s.Hidden = hd;
        if (p.GazeFade is { } gf) s.GazeFade = gf;
        if (p.GazeFadeMin is { } gm) s.GazeFadeMin = Math.Clamp(gm, 0f, 0.9f);
        if (p.WristTurnOnly is { } wt) s.WristTurnOnly = wt;
        if (p.WristAngleDeg is { } wa) s.WristAngle = Math.Clamp(wa, Limits.WristAngleMin, Limits.WristAngleMax);
        if (p.Anchor is { } an && an != s.Anchor) SetAnchor(s, an);
        if (p.Preset is { } pr) ApplyPreset(s, pr);
        if (p.Position != null || p.RotationDeg != null)
        {
            Matrix4x4.Decompose(s.Transform, out _, out var q, out var pos);
            var newPos = p.Position ?? pos;
            var max = s.Anchor switch
            {
                AnchorKind.World => Limits.WorldOffsetMax,
                AnchorKind.Head => Limits.HeadOffsetMax,
                _ => Limits.HandOffsetMax,
            };
            newPos = Vector3.Clamp(newPos, new Vector3(-max), new Vector3(max));
            s.Transform = VrMath.Pose(newPos, p.RotationDeg is { } r ? VrMath.FromEulerDeg(r) : q);
            if (s.Anchor is AnchorKind.LeftHand or AnchorKind.RightHand) s.Preset = HandPreset.Custom;
        }
        Changed(p.Id);
    });

    void SetAnchor(OverlaySettings s, AnchorKind anchor)
    {
        switch (anchor)
        {
            case AnchorKind.World:
                s.Transform = OverlayManager.TryWorldPose(s, _devices, out var world) ? world : Placement.InFront(_devices, 1f);
                s.Anchor = anchor;
                break;
            case AnchorKind.Head:
                s.Anchor = anchor;
                s.Transform = Matrix4x4.CreateTranslation(0, -0.1f, -1.2f);
                break;
            default:
                s.Anchor = anchor;
                ApplyPreset(s, s.Preset == HandPreset.Custom ? HandPreset.Watch : s.Preset);
                break;
        }
    }

    static void ApplyPreset(OverlaySettings s, HandPreset preset)
    {
        s.Preset = preset;
        if (s.Anchor is not (AnchorKind.LeftHand or AnchorKind.RightHand) || preset == HandPreset.Custom) return;
        var (t, w) = HandPresets.For(preset, s.Anchor);
        s.Transform = t;
        s.Width = w;
    }

    public void SwapHand(string overlayId) => Post(() =>
    {
        var s = Find(overlayId);
        if (s == null || s.Anchor is not (AnchorKind.LeftHand or AnchorKind.RightHand)) return;
        s.Anchor = s.Anchor == AnchorKind.LeftHand ? AnchorKind.RightHand : AnchorKind.LeftHand;
        s.Transform = VrMath.MirrorX(s.Transform);
        Changed(overlayId);
    });

    public void DetachToWorld(string overlayId) => Post(() =>
    {
        var s = Find(overlayId);
        if (s == null || s.Anchor == AnchorKind.World) return;
        SetAnchor(s, AnchorKind.World);
        Changed(overlayId);
    });

    public void ResetPosition(string overlayId) => Post(() => ResetPositionNow(overlayId));

    void ResetPositionNow(string overlayId)
    {
        var s = Find(overlayId);
        if (s == null) return;
        s.Anchor = AnchorKind.World;
        s.Transform = Placement.InFront(_devices, Placement.SpawnDistance);
        Changed(overlayId);
    }

    public void SetWatch(WatchSettings watch) => Post(() =>
    {
        var old = _settings.Value.Watch;
        if ((watch.Cols != old.Cols || watch.Rows != old.Rows) && watch.Offset == old.Offset && watch.Hand == old.Hand)
        {
            // same cell size, fixed top-left
            if (watch.Cols != old.Cols && Math.Abs(watch.WidthMeters - old.WidthMeters) < 1e-5f && old.Cols > 0)
                watch = watch with { WidthMeters = Math.Clamp(old.WidthMeters * watch.Cols / old.Cols, 0.06f, 0.4f) };
            watch = Vr.WatchOverlay.KeepTopLeft(old, watch);
        }
        _settings.Value.Watch = watch with
        {
            Clickable = true,
            WidthMeters = Math.Clamp(watch.WidthMeters, 0.06f, 0.4f),
            Alpha = Math.Clamp(watch.Alpha, Limits.AlphaMin, 1f),
            Cols = Math.Clamp(watch.Cols, 1, 8),
            Rows = Math.Clamp(watch.Rows, 1, 8),
            Hand = watch.Hand == AnchorKind.RightHand ? AnchorKind.RightHand : AnchorKind.LeftHand,
        };
        _watchPage = Math.Clamp(_watchPage, 0, Math.Max(0, watch.Pages.Count - 1));
        var w = _settings.Value.Watch;
        Log.Info($"Watch saved: locked={w.Locked} offset={w.Offset} rot={w.RotationDeg} width={w.WidthMeters:0.###}");
        _settings.MarkDirty();
    });

    public void SaveWatchPreset(string name) => Post(() =>
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var list = _settings.Value.WatchPresets;
        list.RemoveAll(p => p.Name == name);
        list.Add(new NamedWatchPreset(name, _settings.Value.Watch with { PresetId = "user:" + name }));
        _settings.MarkDirty();
    });

    public void DeleteWatchPreset(string name) => Post(() =>
    {
        _settings.Value.WatchPresets.RemoveAll(p => p.Name == name);
        _settings.MarkDirty();
    });

    public void SetWatchPage(int page) => Post(() =>
        _watchPage = Math.Clamp(page, 0, Math.Max(0, _settings.Value.Watch.Pages.Count - 1)));

    public void FaceMe(string overlayId) => Post(() => FaceMeNow(overlayId));

    void FaceMeNow(string overlayId)
    {
        var s = Find(overlayId);
        if (s == null || !_devices.TryHmd(out var hmd) || !OverlayManager.TryWorldPose(s, _devices, out var world)) return;
        var pos = world.Translation;
        var z = hmd.Translation - pos;
        if (z.LengthSquared() < 1e-6f) return;
        z = Vector3.Normalize(z);
        var x = MathF.Abs(z.Y) > 0.98f ? Vector3.UnitX : Vector3.Normalize(Vector3.Cross(Vector3.UnitY, z));
        var y = Vector3.Cross(z, x);
        var faced = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, pos.X, pos.Y, pos.Z, 1);
        if (s.Anchor == AnchorKind.World) s.Transform = faced;
        else if (_devices.TryPose(_devices.IndexFor(s.Anchor), out var dev)) s.Transform = faced * VrMath.Invert(dev);
        Changed(overlayId);
    }

    // only game, excludes only windows
    void SetAllClickThrough(bool on)
    {
        var s = _settings.Value;
        s.AllClickThrough = on;
        var o = s.Input;
        if (on && o.BlockGameWhenPointing)
        {
            s.Input = o with { BlockGameWhenPointing = false };
            s.BlockRestore = true;
        }
        else if (!on && s.BlockRestore)
        {
            s.Input = o with { BlockGameWhenPointing = true };
            s.BlockRestore = false;
        }
        if (_interaction != null) _interaction.Options = s.Input;
        Log.Info($"Input only to game {on}, only to windows {s.Input.BlockGameWhenPointing}");
        _settings.MarkDirty();
    }

    public void SetInputOptions(InputOptions options) => Post(() =>
    {
        if (options.BlockGameWhenPointing != _settings.Value.Input.BlockGameWhenPointing)
        {
            if (options.BlockGameWhenPointing) _settings.Value.AllClickThrough = false;
            _settings.Value.BlockRestore = false;
            Log.Info($"Input only to windows {options.BlockGameWhenPointing}");
        }
        _settings.Value.Input = options;
        if (_interaction != null) _interaction.Options = options;
        _settings.MarkDirty();
    });

    string? _laserTheme;
    int _laserThemeVersion = -1;

    static uint Rgb(System.Numerics.Vector4 c) =>
        ((uint)(Math.Clamp(c.X, 0, 1) * 255) << 16) | ((uint)(Math.Clamp(c.Y, 0, 1) * 255) << 8) | (uint)(Math.Clamp(c.Z, 0, 1) * 255);

    // laser and cursor follow the theme
    void ApplyLaserTheme()
    {
        var store = Theme.ThemeStore.Shared;
        if (_interaction == null || (_laserTheme == _settings.Value.Theme && _laserThemeVersion == store.Version)) return;
        _laserTheme = _settings.Value.Theme;
        _laserThemeVersion = store.Version;
        var t = store.Get(_laserTheme);
        _interaction.SetLaserColors(Rgb(t.Laser), Rgb(t.Cursor));
    }

    void UpdateInteraction(float dt)
    {
        ApplyLaserTheme();
        if (_interaction == null || _overlays == null) return;
        var live = _overlays.Overlays;
        foreach (var dead in _targets.Keys.Where(k => !live.Contains(k)).ToList()) _targets.Remove(dead);
        var targets = new List<ILaserTarget>();
        if (_keyboard is { Visible: true }) targets.Add(_keyboard);
        if (_watch != null) targets.Add(_watch);
        foreach (var o in live)
        {
            if (!_targets.TryGetValue(o, out var t)) _targets[o] = t = new DesktopTarget(o, () => _settings.Value.Input);
            targets.Add(t);
        }
        _interaction.Update(dt, _devices, targets, _settings.Value, o =>
        {
            Changed(o.Id);
            _overlays.ApplyNow(o.Id, _devices);
        });
        if (_vrInput != null)
            foreach (var id in _vrInput.HotkeysPressed)
            {
                Log.Info($"Hotkey {id}");
                Actions.Invoke(id);
            }
        _perf.Mark("laser", _clock.Elapsed.TotalMilliseconds);
        if (_interaction.LastHoveredDesktop is DesktopTarget dtg && _overlays.Get(dtg.Id) != null) _selected = dtg.Id;
        if (_watch != null)
        {
            _watch.Hovered = _interaction.HoveredId == _watch.Id;
            if (_interaction.MovingId != _watch.Id) _watch.Configure(_settings.Value.Watch, _watchPage);
            _watch.Update(dt, _devices, this);
            _perf.Mark("watch", _clock.Elapsed.TotalMilliseconds);
        }
        UpdateKeyboard(dt);
    }

    long _elevatedHintAt;

    void OnElevatedBlocked() => Post(() =>
    {
        if (Environment.TickCount64 - _elevatedHintAt < 30000) return;
        _elevatedHintAt = Environment.TickCount64;
        AddToast(new Toast(0, "Окно администратора", "Клик не отправлен. Включи «Режим администратора» на странице Активные", ToastLevel.Warn,
            DateTime.Now.AddSeconds(6)) { Icon = "info", Source = "input" });
    });

    long _adminBounceAt;

    void OnAdminBounced(string back)
    {
        if (Environment.TickCount64 - _adminBounceAt < 3000) return;
        _adminBounceAt = Environment.TickCount64;
        var text = back.Length > 0 ? $"Ты не в режиме администратора, вернул на «{back}»" : "Ты не в режиме администратора, окно свёрнуто";
        AddToast(new Toast(0, "Окно администратора", text + ". Режим включается на странице Активные", ToastLevel.Warn,
            DateTime.Now.AddSeconds(6)) { Icon = "info", Source = "input" });
    }

    void AddToast(Toast t)
    {
        var toast = t with { Id = ++_toastId };
        _toasts.Add(toast);
        if (_toasts.Count > 4) _toasts.RemoveAt(0);
        Log.Info($"Toast: {toast.Title} {toast.Text}");
    }

    public void ShowToast(Toast toast) => Post(() => AddToast(toast));

    public void DismissToast(long id) => Post(() => _toasts.RemoveAll(t => t.Id == id));

    public void SetMonitor(MonitorSettings monitor) => Post(() =>
    {
        _settings.Value.Monitor = monitor with
        {
            BatteryWarnPct = Math.Clamp(monitor.BatteryWarnPct, 5, 50),
            BatteryCriticalPct = Math.Clamp(monitor.BatteryCriticalPct, 1, 40),
        };
        _settings.MarkDirty();
    });

    string? _elevatedResult;

    // off the VR thread: UAC blocks
    public void StartElevatedHelper()
    {
        if (Input.ElevatedBridge.Pending || Input.ElevatedBridge.Connected) return;
        Task.Run(() => { _elevatedResult = Input.ElevatedBridge.Start(); });
    }

    public void SetQuality(QualitySettings quality) => Post(() =>
    {
        _settings.Value.Quality = quality with { CaptureFps = Math.Clamp(quality.CaptureFps, 0, 240) };
        _settings.MarkDirty();
    });

    public void SetTheme(string themeId) => Post(() =>
    {
        _settings.Value.Theme = themeId;
        _settings.MarkDirty();
    });

    static CropRect SanitizeCrop(CropRect c)
    {
        float u0 = Math.Clamp(c.U0, 0, 0.95f), v0 = Math.Clamp(c.V0, 0, 0.95f);
        float u1 = Math.Clamp(c.U1, u0 + 0.05f, 1), v1 = Math.Clamp(c.V1, v0 + 0.05f, 1);
        return new CropRect(u0, v0, u1, v1);
    }

    // temporary grid, not saved
    void ToggleGrid()
    {
        if (_overlays == null) return;
        _grid = !_grid;
        var list = _overlays.Overlays.Where(o => o.S.Enabled && o.S.Anchor is AnchorKind.World or AnchorKind.Head).ToList();
        if (_grid)
        {
            var cells = Placement.Grid(_devices, list.Select(o => o.Texture.Height > 0 ? o.Texture.Width / (float)o.Texture.Height : 1.6f).ToList());
            for (int i = 0; i < list.Count; i++) (list[i].Grid, list[i].GridWidth) = cells[i];
        }
        else foreach (var o in _overlays.Overlays) o.Grid = null;
        _overlays.MarkAllDirty();
    }

    // move world space in front of the user
    void Recenter()
    {
        if (!_devices.TryHmdYawFrame(out var next, out _)) return;
        var s = _settings.Value;
        var prev = s.SpaceOrigin is { Length: 3 } o
            ? Matrix4x4.CreateRotationY(o[0]) * Matrix4x4.CreateTranslation(o[1], 0, o[2])
            : Matrix4x4.Identity;
        var delta = VrMath.Invert(prev) * next;
        foreach (var (id, os) in AllOverlaySettings())
        {
            if (os.Anchor != AnchorKind.World) continue;
            os.Transform = os.Transform * delta;
            _overlays?.MarkDirty(id);
        }
        Matrix4x4.Decompose(next, out _, out var q, out var p);
        s.SpaceOrigin = new[] { VrMath.ToEulerDeg(q).Y * MathF.PI / 180f, p.X, p.Z };
        _settings.MarkDirty();
    }

    void Publish()
    {
        var now = Stopwatch.GetTimestamp();
        var s = _settings.Value;
        var views = new List<OverlayView>();
        foreach (var (monId, os) in s.Monitors)
        {
            if (!os.Enabled) continue;
            var mon = _monitors.FirstOrDefault(m => m.Info.Id == monId)?.Info;
            views.Add(View(OverlayManager.MonitorOverlayId(monId), mon?.Name ?? monId, SourceKind.Monitor, monId, os,
                mon?.Width ?? 0, mon?.Height ?? 0, mon != null, now));
        }
        foreach (var (key, ws) in s.Windows)
        {
            var bound = _bound.GetValueOrDefault(key);
            views.Add(View(OverlayManager.WindowOverlayId(key), bound?.Info.Title ?? ws.Title, SourceKind.Window,
                bound?.Info.Id ?? "", ws, bound?.Info.Width ?? 0, bound?.Info.Height ?? 0, bound != null, now));
        }
        // menu order, unset last
        views = views.Select((v, i) => (v, i))
            .OrderBy(x => MenuOrderOf(s, x.v.Id) is var m && m > 0 ? m : long.MaxValue).ThenBy(x => x.i)
            .Select(x => x.v).ToList();
        var slime = _slime.Status;
        if (_vr.Running) CheckSlimeBatteries(slime, s.Monitor);
        var vr = _vr.Running
            ? new VrStatus(VrConnection.Connected, null, _vr.HmdPresent, _vr.DisplayHz)
            : new VrStatus(VrConnection.Connecting, _vr.LastError, false, 0);
        _state = new AppState(views, _monitors.Select(m => m.Info).ToList(), vr, s.AllLocked, s.AllClickThrough, s.Theme)
        {
            Windows = _windows.Select(w => w.Info).ToList(),
            Controllers = _vr.Running ? _devices.Controllers : new ControllerStatus(false, false),
            GridView = _grid,
            Watch = s.Watch,
            WatchUserPresets = s.WatchPresets.ToList(),
            Keyboard = s.Keyboard,
            Quality = s.Quality,
            Layouts = LayoutInfos(),
            Media = _media.Current,
            Elevated = new ElevatedStatus(Input.ElevatedBridge.Connected, _elevatedResult) { Pending = Input.ElevatedBridge.Pending },
            Notify = _udp == null ? NotifyStatus.Off : new NotifyStatus(_udp.Listening, Notify.XsoCompatUdpServer.Port, _udp.Error),
            ActiveLayout = s.ActiveLayout,
            CurrentApp = _currentApp,
            KeyboardStatus = KeyboardStatusNow(),
            WatchStatus = new WatchStatus(_watch?.Visible ?? false, _watch?.Hovered ?? false, _watchPage),
            Stats = _vr.Running ? _stats.Current : VrStats.Empty,
            Adb = _pc?.Adb ?? AdbState.Off,
            Slime = slime,
            Batteries = _vr.Running ? (_pc?.MergeBatteries(_batteries.Current, s.Monitor, slime.Connected) ?? _batteries.Current) : Array.Empty<BatteryInfo>(),
            Pc = _pc?.Stats ?? PcStats.Empty,
            History = _pc?.History ?? StatsHistory.Empty,
            Monitor = s.Monitor,
            Toasts = _toasts.ToList(),
            SelectedOverlayId = _selected,
            AllHidden = s.AllHidden,
            Room = s.Room,
            RoomStatus = _room?.Status ?? RoomStatus.Empty,
            ResetUndoAvailable = _resetSnapshot != null && Environment.TickCount64 < _resetUndoUntil,
            Input = new InputStatus(s.InteractMode, _interaction?.HoveredId, _interaction?.GrabbedId, _interaction?.Blocking ?? false, s.Input),
        };
    }

    static long MenuOrderOf(Settings s, string id) =>
        id.StartsWith("win:") ? s.Windows.GetValueOrDefault(id[4..])?.MenuOrder ?? 0
        : id.StartsWith("mon:") ? s.Monitors.GetValueOrDefault(id[4..])?.MenuOrder ?? 0 : 0;

    OverlayView View(string id,string title, SourceKind kind, string sourceId, OverlaySettings os, int srcW, int srcH, bool available, long now)
    {
        var live = _overlays?.Get(id);
        float fps = 0;
        if (live != null)
        {
            var (frames, ticks, f) = _fps.GetValueOrDefault(id);
            if (ticks == 0) { ticks = now; frames = live.Frames; }
            var dt = (now - ticks) / (double)Stopwatch.Frequency;
            if (dt >= 1)
            {
                f = (float)((live.Frames - frames) / dt);
                frames = live.Frames;
                ticks = now;
            }
            _fps[id] = (frames, ticks, f);
            fps = f;
        }
        Matrix4x4.Decompose(os.Transform, out _, out var q, out var pos);
        return new OverlayView(id, title, kind, sourceId, os.Anchor, os.Enabled, live?.AppliedVisible ?? false,
            os.Width, os.Alpha, os.Curvature, os.Crop, os.Locked, os.ClickThrough,
            live?.Texture.Width is > 0 ? live.Texture.Width : srcW, live?.Texture.Height is > 0 ? live.Texture.Height : srcH, fps, os.Cursor)
        {
            Placement = new OverlayPlacement(os.Preset, pos, VrMath.ToEulerDeg(q), os.WristTurnOnly, os.WristAngle),
            Hidden = os.Hidden,
            GazeFade = os.GazeFade,
            GazeFadeMin = os.GazeFadeMin,
            SourceAvailable = available,
        };
    }
}
