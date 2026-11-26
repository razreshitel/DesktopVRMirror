using DesktopVRMirror.Contracts;
using DesktopVRMirror.Input;
using DesktopVRMirror.Vr;
using Valve.VR;

namespace DesktopVRMirror;

// keyboard backend, runs on VR thread
sealed partial class App
{
    const long RepeatDelay = 400, RepeatEvery = 33;
    static readonly HashSet<string> NoRepeat = new()
    {
        "ShiftLeft", "ShiftRight", "ControlLeft", "ControlRight", "AltLeft", "AltRight", "MetaLeft", "MetaRight", "CapsLock",
    };

    KeyboardOverlay? _keyboard;
    FocusWatcher? _focus;
    IntPtr _kbTarget;
    string? _kbTargetTitle;
    bool _focusIsEdit, _autoShown, _targetIsGame, _kbHiddenByAll;
    IntPtr _shownFor;
    long _leftFieldAt;
    readonly Dictionary<string, long> _held = new();
    readonly VrcOsc _osc = new();
    string _draft = "";
    Voice.Dictation? _dictation;
    // last dictation, for undo
    string? _undoText;
    bool _undoChat;
    IntPtr _undoWindow;

    bool CanUndoVoice => _undoText != null && (_undoChat
        ? ChatboxMode && _draft.EndsWith(_undoText, StringComparison.Ordinal)
        : !ChatboxMode && _kbTarget == _undoWindow);

    bool ChatboxMode => _settings.Value.Keyboard.Output == KeyboardOutput.VrcChatbox;

    // chatbox draft editing
    void SetDraft(string d)
    {
        if (d.Length > KeyboardStatus.ChatboxMax) d = d[..KeyboardStatus.ChatboxMax];
        if (d.Length > 0 != _draft.Length > 0) _osc.Typing(d.Length > 0);
        _draft = d;
    }

    void ChatboxKey(string code)
    {
        switch (code)
        {
            case "Backspace":
                if (_draft.Length > 0) SetDraft(_draft[..(char.IsLowSurrogate(_draft[^1]) && _draft.Length > 1 ? ^2 : ^1)]);
                break;
            case "Escape":
                SetDraft("");
                break;
            case "Enter" or "NumpadEnter":
                if (_draft.Trim().Length == 0) break;
                _osc.Chatbox(_draft, _settings.Value.Keyboard.ChatboxSound);
                if (_osc.LastError == null) SetDraft("");
                break;
            case "Space":
                SetDraft(_draft + " ");
                break;
        }
    }

    void StartKeyboard()
    {
        _keyboard = new KeyboardOverlay(_dev!, new Keyboard.KeyboardUi()) { Committed = s => SetKeyboard(s) };
        _focus = new FocusWatcher();
        _focus.Changed += f => Post(() => OnFocus(f));
    }

    // visible window closest to the view direction
    (System.Numerics.Matrix4x4 world, float height)? WindowInView()
    {
        if (_overlays == null || !_devices.TryHmd(out var hmd)) return null;
        var fwd = -System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(hmd.M31, hmd.M32, hmd.M33));
        (System.Numerics.Matrix4x4, float)? best = null;
        var bestCos = MathF.Cos(35f * MathF.PI / 180f);
        foreach (var o in _overlays.Overlays)
        {
            if (!o.AppliedVisible || o.Texture.Width == 0 || !OverlayManager.TryWorldPose(o.S, _devices, out var w)) continue;
            var dir = w.Translation - hmd.Translation;
            if (dir.LengthSquared() < 1e-4f) continue;
            var cos = System.Numerics.Vector3.Dot(System.Numerics.Vector3.Normalize(dir), fwd);
            if (cos <= bestCos) continue;
            bestCos = cos;
            var c = o.S.Crop;
            best = (w, o.S.Width * o.Texture.Height * (c.V1 - c.V0) / (o.Texture.Width * (c.U1 - c.U0)));
        }
        return best;
    }

    void StopKeyboard()
    {
        _focus?.Dispose();
        _focus = null;
        _keyboard?.Dispose();
        _keyboard = null;
        _dictation?.Dispose();
        _dictation = null;
    }

    static uint ScenePid()
    {
        try { return OpenVR.Applications?.GetCurrentSceneProcessId() ?? 0; }
        catch { return 0; }
    }

    static bool IsGame(IntPtr hwnd)
    {
        var pid = ScenePid();
        if (pid == 0 || hwnd == IntPtr.Zero) return false;
        Capture.WindowSource.ProcessIdOf(hwnd, out var wpid);
        return wpid == pid;
    }

    void OnFocus(FocusWatcher.FocusInfo f)
    {
        var game = IsGame(f.Window);
        _focusIsEdit = f.IsEdit && !game;
        var mode = _settings.Value.Keyboard.AutoShow;
        if (_focusIsEdit && (mode == KeyboardAutoShow.Always || (mode == KeyboardAutoShow.AfterVrClick && f.FromVrClick)))
        {
            if (_keyboard is { Visible: false } && !_settings.Value.AllHidden)
            {
                _keyboard.Show(_devices, WindowInView());
                _autoShown = true;
            }
            _shownFor = f.Window;
            _leftFieldAt = 0;
            _confirmLeave = false;
        }
        else if (f.IsEdit || f.ListLike)
        {
            // field in the new window
            if (_focusIsEdit) _shownFor = f.Window;
            _leftFieldAt = 0;
            _confirmLeave = false;
        }
        // real focus is outside a field
        else if (f.Recheck && (f.Window != _shownFor || _confirmLeave))
            AutoHide((_confirmLeave ? "left the field" : "switched") + ", focus " + f.Kind + " in " + Capture.WindowSource.Describe(f.Window));
        else if (_leftFieldAt == 0)
        {
            _leftFieldAt = Environment.TickCount64;
            if (_autoShown && _keyboard is { Visible: true }) Log.Info($"Keyboard focus out: {f.Kind} in {Capture.WindowSource.Describe(f.Window)}");
        }
    }

    IntPtr _recheckFor;
    bool _confirmLeave;

    void AutoHide(string why)
    {
        if (!_autoShown || _keyboard is not { Visible: true } || !_settings.Value.Keyboard.AutoHide) return;
        Log.Info("Keyboard auto-hidden: " + why);
        _keyboard.Hide();
        _autoShown = false;
        _leftFieldAt = 0;
        _confirmLeave = false;
    }

    float _kbDt;

    void UpdateKeyboard(float dt)
    {
        _kbDt = dt;
        if (_keyboard == null) return;
        var now = Environment.TickCount64;
        foreach (var (code, next) in _held.ToList())
        {
            if (now < next) continue;
            if (EnsureTarget()) TextSender.Key(code, true);
            _held[code] = now + RepeatEvery;
        }
        // last active non-game window
        var fg = Native.GetForegroundWindow();
        // auto-shown: ask real focus on window switch or 1 s out of the field
        if (_autoShown && _keyboard.Visible && _settings.Value.Keyboard.AutoHide)
        {
            var switched = fg != IntPtr.Zero && fg != _shownFor && !IsGame(fg);
            if (!switched) _recheckFor = IntPtr.Zero;
            else if (fg != _recheckFor)
            {
                _recheckFor = fg;
                _focus?.Recheck();
            }
            if (_leftFieldAt != 0 && Environment.TickCount64 - _leftFieldAt > 1000)
            {
                _leftFieldAt = 0;
                _confirmLeave = true;
                _focus?.Recheck();
            }
        }
        if (fg != IntPtr.Zero && fg != _kbTarget && !IsGame(fg))
        {
            _kbTarget = fg;
            _kbTargetTitle = Capture.WindowSource.TitleOf(fg);
        }
        _keyboard.Hovered = _interaction?.HoveredId == _keyboard.Id;
        var moving = _interaction?.MovingId == _keyboard.Id;
        if (!moving) _keyboard.Configure(_settings.Value.Keyboard);
        _keyboard.Update(this, _devices, _kbDt, moving);
        _targetIsGame = IsGame(Native.GetForegroundWindow()) && (_kbTarget == IntPtr.Zero || !Native.IsWindow(_kbTarget));
    }

    // active window, or the last one if the game took focus
    bool EnsureTarget()
    {
        var fg = Native.GetForegroundWindow();
        if (!IsGame(fg)) return true;
        if (_kbTarget != IntPtr.Zero && Native.IsWindow(_kbTarget))
        {
            FocusGuard.Focus(_kbTarget);
            return true;
        }
        Log.Warn("Keyboard: no target window, foreground is the VR game");
        return false;
    }

    public void SetKeyboard(KeyboardSettings keyboard) => Post(() =>
    {
        _settings.Value.Keyboard = keyboard with
        {
            WidthMeters = Math.Clamp(keyboard.WidthMeters, 0.3f, 2f),
            AspectHW = Math.Clamp(keyboard.AspectHW, 0.1f, 1f),
            Alpha = Math.Clamp(keyboard.Alpha, Limits.AlphaMin, 1f),
        };
        _settings.MarkDirty();
    });

    public void ShowKeyboard(bool show) => Post(() =>
    {
        if (_keyboard == null) return;
        if (show) _keyboard.Show(_devices, WindowInView());
        else _keyboard.Hide();
        _autoShown = false;
    });

    public void ToggleDictation() => Post(() =>
    {
        if (_dictation == null)
        {
            _dictation = new Voice.Dictation();
            _dictation.Recognized += t => Post(() => Dictated(t));
        }
        _dictation.Language = _settings.Value.Keyboard.VoiceLanguage switch { VoiceLanguage.Ru => "ru", VoiceLanguage.En => "en", _ => null };
        _dictation.Toggle();
    });

    // spacing against draft
    void Dictated(string text)
    {
        _undoText = null;
        if (ChatboxMode)
        {
            var add = _draft.Length > 0 && !char.IsWhiteSpace(_draft[^1]) ? " " + text : text;
            SetDraft(_draft + add);
            (_undoText, _undoChat) = (add, true);
            return;
        }
        if (!EnsureTarget()) return;
        TextSender.Text(text);
        (_undoText, _undoChat, _undoWindow) = (text, false, _kbTarget);
    }

    public void UndoDictation() => Post(() =>
    {
        if (!CanUndoVoice) return;
        var text = _undoText!;
        _undoText = null;
        if (_undoChat)
        {
            SetDraft(_draft[..^text.Length]);
            return;
        }
        if (!EnsureTarget()) return;
        // one backspace per character
        var n = new System.Globalization.StringInfo(text).LengthInTextElements;
        for (int i = 0; i < n; i++)
        {
            TextSender.Key("Backspace", true);
            TextSender.Key("Backspace", false);
        }
    });

    public void TypeText(string text) => Post(() =>
    {
        _undoText = null;
        if (ChatboxMode) SetDraft(_draft + text);
        else if (EnsureTarget()) TextSender.Text(text);
    });

    public void Key(string code, bool down) => Post(() =>
    {
        if (!TextSender.IsKnown(code)) return;
        if (down && code != "CapsLock") _undoText = null;
        // global toggle, no target needed
        if (code == "CapsLock")
        {
            TextSender.Key(code, down);
            return;
        }
        if (ChatboxMode)
        {
            if (down) ChatboxKey(code);
            return;
        }
        if (down)
        {
            if (!EnsureTarget()) return;
            TextSender.Key(code, true);
            if (!NoRepeat.Contains(code)) _held[code] = Environment.TickCount64 + RepeatDelay;
        }
        else
        {
            _held.Remove(code);
            TextSender.Key(code, false);
        }
    });

    public void SetWindowsLayout(string klid) => Post(() =>
    {
        var target = _kbTarget != IntPtr.Zero && Native.IsWindow(_kbTarget) ? _kbTarget : Native.GetForegroundWindow();
        if (!IsGame(target)) TextSender.SetLayout(target, klid);
    });

    KeyboardStatus KeyboardStatusNow() => new(_keyboard?.Visible ?? false,
        _kbTarget != IntPtr.Zero && Native.IsWindow(_kbTarget) ? _kbTargetTitle : null, _focusIsEdit, _targetIsGame)
    {
        ChatboxDraft = _draft,
        ChatboxError = ChatboxMode ? _osc.LastError : null,
        CapsLock = (Native.GetKeyState(0x14) & 1) != 0,
        Voice = _dictation?.State ?? VoiceState.Idle,
        VoiceLevel = _dictation?.Level ?? 0,
        VoiceMessage = _dictation?.Message,
        CanUndoVoice = CanUndoVoice,
    };
}
