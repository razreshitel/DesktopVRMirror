using System.Globalization;
using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Keyboard;

// draws keys from format + language, sends input
public sealed class KeyboardRenderer
{
    public sealed class Frame
    {
        public IBackend Backend = null!;
        public AppState State = null!;
        public UiTheme T = null!;
        public UiFonts Fonts = null!;
        public KeyboardFormat Format = null!;
        public KeyboardLanguage? Lang;
        public IReadOnlyList<KeyboardLanguage> Langs = Array.Empty<KeyboardLanguage>();
        public Vector2 Origin;
        public float Unit;
        public bool Interactive;
        public double Time;
    }

    public const float StripU = 0.9f;
    const float PadBelowStripU = 0.1f;
    const float PadBottomU = 0.1f;
    const double DoubleTap = 0.45;
    const double LongPress = 0.5;
    const double HoldMomentary = 0.35;

    sealed record Sent(string Code, IReadOnlyList<string> With, bool Unicode, bool TempShift, bool TempAltGr);

    // 0 off, 1 once, 2 lock (local layers)
    int _fn, _altGr;
    // screenshots only, real state comes from the backend
    bool _capsOverride;
    double _lastFnTap = -10, _lastAltGrTap = -10;
    // real modifiers held down: code -> press time
    readonly Dictionary<string, double> _latched = new();
    readonly List<string> _latchOrder = new();
    readonly HashSet<string> _locked = new();
    readonly Dictionary<string, double> _lastModTap = new();
    readonly Dictionary<string, Sent> _sent = new();
    double _langPressStart = -1;
    bool _langLongFired;

    public bool LangListOpen { get; private set; }
    public int Fn => _fn;
    public int AltGr => _altGr;
    public IReadOnlyCollection<string> Latched => _latched.Keys;

    bool ShiftDown => _latched.ContainsKey("ShiftLeft") || _latched.ContainsKey("ShiftRight");

    // Windows toggle state
    bool Caps(Frame f) => _capsOverride || f.State.KeyboardStatus.CapsLock;

    // letters: Shift xor Caps Lock
    bool UpperLetters(Frame f) => ShiftDown ^ Caps(f);

    // Ctrl, Alt or Win really down
    bool OsCombo => _latched.Keys.Any(k => !KeyCodes.IsShift(k));

    // screenshots: DVRM_UI_KB_CAPS
    public void SetCaps(bool on) => _capsOverride = on;

    // culture of the language for case mapping
    static CultureInfo CultureOf(KeyboardLanguage? lang)
    {
        if (lang != null && lang.Klid.Length >= 4 && int.TryParse(lang.Klid[^4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var lcid))
        {
            try { return CultureInfo.GetCultureInfo(lcid); }
            catch (CultureNotFoundException) { }
        }
        return CultureInfo.InvariantCulture;
    }

    // letter key: shift layer is the upper case of the base char
    static bool IsLetterKey(KeyboardLanguage lang, string code, CultureInfo culture)
    {
        var baseCh = lang.Char(code, 0);
        var shiftCh = lang.Char(code, 1);
        return baseCh is { Length: 1 } && char.IsLetter(baseCh[0]) && shiftCh != null && shiftCh == baseCh.ToUpper(culture);
    }

    // screenshots and tests, no input sent
    public void SetLayers(int fn, int shift)
    {
        _fn = fn;
        _latched.Remove("ShiftLeft");
        _latchOrder.Remove("ShiftLeft");
        _locked.Remove("ShiftLeft");
        if (shift > 0)
        {
            _latched["ShiftLeft"] = 0;
            _latchOrder.Add("ShiftLeft");
            if (shift == 2) _locked.Add("ShiftLeft");
        }
    }

    // chatbox draft row
    public const float DraftU = 0.85f;

    public static bool IsChatbox(AppState s) => s.Keyboard.Output == KeyboardOutput.VrcChatbox;
    public static float KeysTopU(bool chatbox) => StripU + PadBelowStripU + (chatbox ? DraftU : 0f);
    public const float KeyPadU = 0.05f;
    public static float TotalHeightU(KeyboardFormat f, bool chatbox = false) => StripU + PadBelowStripU + (chatbox ? DraftU : 0f) + f.HeightU + PadBottomU;
    public static float AspectHW(KeyboardFormat f, bool chatbox = false) => TotalHeightU(f, chatbox) / f.WidthU;

    // text helpers

    static uint U32(Vector4 c) => ImGuiTheme.U32(c);

    static Vector2 Measure(ImFontPtr font, float size, string s)
    {
        ImGui.PushFont(font, size);
        var v = ImGui.CalcTextSize(s);
        ImGui.PopFont();
        return v;
    }

    static void Text(ImFontPtr font, float size, Vector2 pos, Vector4 col, string s)
    {
        ImGui.PushFont(font, size);
        ImGui.GetWindowDrawList().AddText(pos, U32(col), s);
        ImGui.PopFont();
    }

    static float Fit(ImFontPtr font, float size, float maxW, string s, float minSize)
    {
        while (size > minSize && Measure(font, size, s).X > maxW) size *= 0.9f;
        return size;
    }

    static void Centered(ImFontPtr font, float size, Vector2 center, Vector4 col, string s)
    {
        var m = Measure(font, size, s);
        Text(font, size, center - m / 2f, col, s);
    }

    static string Ellipsis(ImFontPtr font, float size, string s, float maxW)
    {
        if (Measure(font, size, s).X <= maxW) return s;
        var n = s.Length;
        while (n > 1 && Measure(font, size, s[..n] + "...").X > maxW) n--;
        return s[..n].TrimEnd() + "...";
    }

    public void Draw(Frame f)
    {
        var u = f.Unit;
        var chatbox = IsChatbox(f.State);
        var plateMin = f.Origin;
        var plateMax = f.Origin + new Vector2(f.Format.WidthU * u, TotalHeightU(f.Format, chatbox) * u);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(plateMin, plateMax, U32(UiTheme.WithAlpha(f.T.Panel, f.T.PanelAlpha)), u * 0.15f);
        dl.AddRect(plateMin, plateMax, U32(f.T.PanelBorder), u * 0.15f);

        DrawStrip(f);
        if (chatbox) DrawDraft(f);
        DrawKeys(f);
        if (f.Interactive && _langPressStart >= 0 && !_langLongFired && f.Time - _langPressStart > LongPress)
        {
            _langLongFired = true;
            LangListOpen = true;
        }
        if (LangListOpen && f.Interactive) DrawLangList(f);
    }

    // dictation button
    static void DrawMic(Frame f, Vector2 min, Vector2 max)
    {
        var s = f.State.KeyboardStatus;
        var u = f.Unit;
        var dl = ImGui.GetWindowDrawList();
        var hover = false;
        if (f.Interactive)
        {
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton("##mic", max - min)) f.Backend.ToggleDictation();
            hover = ImGui.IsItemHovered();
        }
        var listening = s.Voice == VoiceState.Listening;
        var busy = s.Voice is VoiceState.Transcribing or VoiceState.Downloading;
        var fill = listening ? f.T.Bad : busy ? UiTheme.Mix(f.T.KeyModBg, f.T.Accent, 0.35f) : f.T.KeyModBg;
        if (hover) fill = UiTheme.Mix(fill, f.T.Text, 0.12f);
        dl.AddRectFilled(min, max, U32(fill), u * 0.1f);
        var c = (min + max) / 2f;
        var h = max.Y - min.Y;
        if (listening)
        {
            // level ring
            var grow = h * 0.08f * (0.3f + s.VoiceLevel);
            dl.AddRect(min - new Vector2(grow), max + new Vector2(grow), U32(UiTheme.WithAlpha(f.T.Bad, 0.7f)), u * 0.14f, ImDrawFlags.None, MathF.Max(1.5f, u * 0.04f));
        }
        else if (busy)
        {
            // spinner or progress
            var a0 = s.Voice == VoiceState.Downloading ? -MathF.PI / 2 : (float)(f.Time * 6.0 % (MathF.PI * 2));
            var a1 = s.Voice == VoiceState.Downloading ? a0 + MathF.PI * 2 * MathF.Max(0.02f, s.VoiceLevel) : a0 + MathF.PI * 1.2f;
            dl.PathArcTo(c, h * 0.44f, a0, a1, 32);
            dl.PathStroke(U32(f.T.Accent), ImDrawFlags.None, MathF.Max(1.5f, h * 0.06f));
        }
        var col = U32(listening ? f.T.AccentText : f.T.KeyText);
        var th = MathF.Max(1.2f, h * 0.06f);
        var bw = h * 0.13f;
        dl.AddRectFilled(new Vector2(c.X - bw, c.Y - h * 0.3f), new Vector2(c.X + bw, c.Y + h * 0.06f), col, bw);
        dl.PathArcTo(new Vector2(c.X, c.Y - h * 0.04f), h * 0.21f, 0, MathF.PI, 16);
        dl.PathStroke(col, ImDrawFlags.None, th);
        dl.AddLine(new Vector2(c.X, c.Y + h * 0.17f), new Vector2(c.X, c.Y + h * 0.28f), col, th);
        dl.AddLine(new Vector2(c.X - h * 0.11f, c.Y + h * 0.28f), new Vector2(c.X + h * 0.11f, c.Y + h * 0.28f), col, th);
    }

    // remove last dictation
    static void DrawUndo(Frame f, Vector2 min, Vector2 max)
    {
        var dl = ImGui.GetWindowDrawList();
        var hover = false;
        if (f.Interactive)
        {
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton("##voiceundo", max - min)) f.Backend.UndoDictation();
            hover = ImGui.IsItemHovered();
        }
        dl.AddRectFilled(min, max, U32(hover ? UiTheme.Mix(f.T.KeyModBg, f.T.Text, 0.12f) : f.T.KeyModBg), f.Unit * 0.1f);
        var c = (min + max) / 2f;
        var h = max.Y - min.Y;
        var col = U32(f.T.KeyText);
        var th = MathF.Max(1.2f, h * 0.07f);
        var tip = new Vector2(c.X - h * 0.26f, c.Y);
        dl.AddLine(tip + new Vector2(th * 0.5f, 0), new Vector2(c.X + h * 0.26f, c.Y), col, th);
        dl.AddTriangleFilled(tip, tip + new Vector2(h * 0.2f, -h * 0.17f), tip + new Vector2(h * 0.2f, h * 0.17f), col);
    }

    // target, modifiers, hide
    void DrawStrip(Frame f)
    {
        var u = f.Unit;
        var s = f.State.KeyboardStatus;
        var pad = u * 0.12f;
        var h = StripU * u;
        var fontSize = u * 0.28f;
        var y = f.Origin.Y + (h - fontSize) / 2f;
        var x = f.Origin.X + pad;
        var dl = ImGui.GetWindowDrawList();

        var hideW = u * 2.2f;
        var hideMin = new Vector2(f.Origin.X + f.Format.WidthU * u - pad - hideW, f.Origin.Y + pad * 0.6f);
        var hideMax = new Vector2(hideMin.X + hideW, f.Origin.Y + h - pad * 0.6f);
        var hideHover = false;
        if (f.Interactive)
        {
            ImGui.SetCursorScreenPos(hideMin);
            if (ImGui.InvisibleButton("##hide", hideMax - hideMin)) f.Backend.ShowKeyboard(false);
            hideHover = ImGui.IsItemHovered();
        }
        dl.AddRectFilled(hideMin, hideMax, U32(hideHover ? UiTheme.Mix(f.T.KeyModBg, f.T.Text, 0.12f) : f.T.KeyModBg), u * 0.1f);
        Centered(f.Fonts.Regular, fontSize, (hideMin + hideMax) / 2f, f.T.KeyText, "Скрыть");

        // output switch: window or chat
        var chatbox = IsChatbox(f.State);
        var modeW = u * 1.5f;
        var modeMax = new Vector2(hideMin.X - pad, hideMax.Y);
        var modeMin = new Vector2(modeMax.X - modeW * 2, hideMin.Y);
        for (var i = 0; i < 2; i++)
        {
            var bmin = new Vector2(modeMin.X + i * modeW, modeMin.Y);
            var bmax = new Vector2(bmin.X + modeW, modeMax.Y);
            var on = (i == 1) == chatbox;
            var hover = false;
            if (f.Interactive)
            {
                ImGui.SetCursorScreenPos(bmin);
                ImGui.PushID(i);
                if (ImGui.InvisibleButton("##out", bmax - bmin) && !on)
                {
                    var k = f.State.Keyboard;
                    var output = i == 1 ? KeyboardOutput.VrcChatbox : KeyboardOutput.Window;
                    f.Backend.SetKeyboard(k with { Output = output, AspectHW = AspectHW(f.Format, output == KeyboardOutput.VrcChatbox) });
                }
                ImGui.PopID();
                hover = ImGui.IsItemHovered();
            }
            var fill = on ? f.T.Accent : hover ? UiTheme.Mix(f.T.KeyModBg, f.T.Text, 0.12f) : f.T.KeyModBg;
            var corners = i == 0 ? ImDrawFlags.RoundCornersLeft : ImDrawFlags.RoundCornersRight;
            dl.AddRectFilled(bmin, bmax, U32(fill), u * 0.1f, corners);
            Centered(f.Fonts.Regular, fontSize * 0.9f, (bmin + bmax) / 2f, on ? f.T.AccentText : f.T.KeyText, i == 0 ? "Окно" : "Чат");
        }

        var micMax = new Vector2(modeMin.X - pad, modeMax.Y);
        var micMin = new Vector2(micMax.X - (micMax.Y - modeMin.Y) * 1.15f, modeMin.Y);
        DrawMic(f, micMin, micMax);
        if (s.CanUndoVoice)
        {
            var undoMax = new Vector2(micMin.X - pad * 0.6f, micMax.Y);
            micMin = new Vector2(undoMax.X - (micMax.X - micMin.X), micMin.Y);
            DrawUndo(f, micMin, undoMax);
        }

        var warn = !chatbox && (s.TargetTitle == null || s.TargetIsGame);
        var dot = u * 0.09f;
        var dotCol = chatbox ? (s.ChatboxError != null ? f.T.Bad : f.T.Good) : warn ? f.T.Warn : f.T.Good;
        var text = chatbox
            ? "Чат VRChat: Enter отправляет, Esc очищает"
            : warn
                ? "Нет окна для ввода: кликни в поле ввода"
                : "Ввод: " + s.TargetTitle + (s.FocusIsEdit ? "" : " (не поле ввода)");
        var textCol = warn ? f.T.Warn : f.T.TextMuted;
        // voice status wins
        if (s.Voice != VoiceState.Idle || s.VoiceMessage != null)
        {
            (text, textCol, dotCol) = s.Voice switch
            {
                VoiceState.Listening => ("Говори, остановится само", f.T.Text, f.T.Bad),
                VoiceState.Transcribing => ("Распознаю...", f.T.Text, f.T.Accent),
                VoiceState.Downloading => ($"Загрузка модели речи {s.VoiceLevel * 100:0}%", f.T.Text, f.T.Accent),
                _ => (s.VoiceMessage!, f.T.Warn, f.T.Warn),
            };
        }
        dl.AddCircleFilled(new Vector2(x + dot, y + fontSize * 0.55f), dot, U32(dotCol));
        x += dot * 2 + pad * 0.6f;
        var maxTextW = micMin.X - x - pad - u * 5f;
        text = Ellipsis(f.Fonts.Regular, fontSize, text, maxTextW);
        Text(f.Fonts.Regular, fontSize, new Vector2(x, y), textCol, text);

        // modifier chips, right to left
        var chips = new List<string>();
        if (Caps(f)) chips.Add("Caps");
        if (_fn == 2) chips.Add("Fn lock");
        else if (_fn == 1) chips.Add("Fn");
        if (_altGr > 0) chips.Add("AltGr");
        foreach (var m in _latchOrder) chips.Add(KeyCodes.Label(m) + (_locked.Contains(m) ? " lock" : ""));
        var cx = micMin.X - pad;
        var chipSize = u * 0.24f;
        foreach (var chip in chips)
        {
            var w = Measure(f.Fonts.Bold, chipSize, chip).X + pad;
            var cmin = new Vector2(cx - w, f.Origin.Y + pad * 0.9f);
            var cmax = new Vector2(cx, f.Origin.Y + h - pad * 0.9f);
            dl.AddRectFilled(cmin, cmax, U32(f.T.Accent), (cmax.Y - cmin.Y) / 2f);
            Centered(f.Fonts.Bold, chipSize, (cmin + cmax) / 2f, f.T.AccentText, chip);
            cx -= w + pad * 0.5f;
        }
    }

    // chatbox text not sent yet
    void DrawDraft(Frame f)
    {
        var u = f.Unit;
        var s = f.State.KeyboardStatus;
        var pad = u * 0.12f;
        var dl = ImGui.GetWindowDrawList();
        var min = f.Origin + new Vector2(pad, StripU * u);
        var max = f.Origin + new Vector2(f.Format.WidthU * u - pad, (StripU + DraftU) * u - pad * 0.5f);
        dl.AddRectFilled(min, max, U32(f.T.KeyBg), u * 0.1f);
        dl.AddRect(min, max, U32(UiTheme.Mix(f.T.KeyBg, f.T.PanelBorder, 0.6f)), u * 0.1f);

        var fontSize = u * 0.3f;
        var y = (min.Y + max.Y - fontSize) / 2f;
        var counter = $"{s.ChatboxDraft.Length}/{KeyboardStatus.ChatboxMax}";
        var counterCol = s.ChatboxDraft.Length >= KeyboardStatus.ChatboxMax ? f.T.Bad : s.ChatboxDraft.Length > KeyboardStatus.ChatboxMax - 20 ? f.T.Warn : f.T.TextMuted;
        var cm = Measure(f.Fonts.Regular, fontSize * 0.8f, counter);
        Text(f.Fonts.Regular, fontSize * 0.8f, new Vector2(max.X - pad - cm.X, (min.Y + max.Y - cm.Y) / 2f), counterCol, counter);
        var textMaxW = max.X - pad * 2 - cm.X - pad - min.X;

        var x = min.X + pad;
        if (s.ChatboxDraft.Length == 0)
        {
            var hint = s.ChatboxError != null ? "Не отправлено: " + s.ChatboxError : "Напиши сообщение, Enter отправит его в чат VRChat";
            Text(f.Fonts.Regular, fontSize, new Vector2(x, y), s.ChatboxError != null ? f.T.Bad : UiTheme.Mix(f.T.KeyText, f.T.KeyBg, 0.5f), Ellipsis(f.Fonts.Regular, fontSize, hint, textMaxW));
            return;
        }
        // tail stays visible
        var caretW = u * 0.04f;
        var shown = s.ChatboxDraft;
        while (shown.Length > 1 && Measure(f.Fonts.Regular, fontSize, shown).X > textMaxW - caretW - pad) shown = shown[1..];
        if (shown.Length < s.ChatboxDraft.Length) shown = "..." + shown[Math.Min(3, shown.Length)..];
        Text(f.Fonts.Regular, fontSize, new Vector2(x, y), f.T.KeyText, shown);
        var tw = Measure(f.Fonts.Regular, fontSize, shown).X;
        if ((int)(f.Time * 2) % 2 == 0 || !f.Interactive)
            dl.AddRectFilled(new Vector2(x + tw + caretW, y), new Vector2(x + tw + caretW * 2, y + fontSize), U32(f.T.Accent));
        if (s.ChatboxError != null)
        {
            var err = Ellipsis(f.Fonts.Regular, fontSize * 0.7f, "Не отправлено: " + s.ChatboxError, textMaxW);
            Text(f.Fonts.Regular, fontSize * 0.7f, new Vector2(x, max.Y - fontSize * 0.75f), f.T.Bad, err);
        }
    }

    void DrawKeys(Frame f)
    {
        var u = f.Unit;
        var y = StripU + PadBelowStripU + (IsChatbox(f.State) ? DraftU : 0f);
        var rowIndex = 0;
        foreach (var row in f.Format.Rows)
        {
            var x = 0f;
            ImGui.PushID(rowIndex);
            foreach (var item in row.Items)
            {
                if (!item.IsGap) DrawKey(f, item, x, y);
                x += item.W;
            }
            ImGui.PopID();
            y += 1f + row.GapAfter;
            rowIndex++;
        }
    }

    int Layer => (ShiftDown ? 1 : 0) + (_altGr > 0 ? 2 : 0);

    void DrawKey(Frame f, KeyItem item, float xU, float yU)
    {
        var u = f.Unit;
        var code = item.Code!;
        var pad = u * 0.05f;
        var min = f.Origin + new Vector2(xU * u + pad, yU * u + pad);
        var max = f.Origin + new Vector2((xU + item.W) * u - pad, (yU + item.H) * u - pad);
        var dl = ImGui.GetWindowDrawList();

        var held = false;
        var hovered = false;
        if (f.Interactive)
        {
            ImGui.SetCursorScreenPos(min);
            ImGui.InvisibleButton(code, max - min);
            if (ImGui.IsItemActivated()) OnPress(f, code);
            if (ImGui.IsItemDeactivated()) OnRelease(f, code);
            held = ImGui.IsItemActive();
            hovered = ImGui.IsItemHovered();
        }

        var isMod = KeyCodes.IsModifier(code) || code is KeyCodes.Fn or KeyCodes.Lang or "CapsLock" or "Tab" or "Enter" or "Backspace" or "Escape";
        var active = code switch
        {
            KeyCodes.Fn => _fn > 0,
            "CapsLock" => Caps(f),
            _ when KeyCodes.IsAltGr(code) => _altGr > 0 || _latched.ContainsKey(code),
            _ when KeyCodes.IsModifier(code) => _latched.ContainsKey(code),
            _ => false,
        };
        var fill = isMod ? f.T.KeyModBg : f.T.KeyBg;
        if (active) fill = UiTheme.Mix(f.T.KeyModBg, f.T.Accent, 0.65f);
        if (held) fill = f.T.KeyBgPressed;
        else if (hovered) fill = UiTheme.Mix(fill, f.T.Text, 0.1f);
        var r = u * 0.12f;
        dl.AddRectFilled(min, max, U32(fill), r);
        dl.AddRect(min, max, U32(UiTheme.Mix(fill, f.T.PanelBorder, 0.6f)), r);
        var textCol = held || active ? f.T.AccentText : f.T.KeyText;
        if (held) textCol = f.T.AccentText;

        // labels
        var innerW = max.X - min.X - u * 0.12f;
        var center = (min + max) / 2f;
        string main;
        string? secondary = null;
        var mainCol = textCol;
        var fnTarget = _fn > 0 && f.Format.Fn.TryGetValue(code, out var t) ? t : null;
        if (fnTarget != null)
        {
            main = fnTarget.Label ?? KeyCodes.Label(fnTarget.Code);
            mainCol = held ? f.T.AccentText : f.T.Accent;
        }
        else if (code == KeyCodes.Lang)
        {
            main = f.Lang?.Label ?? "--";
            mainCol = held ? f.T.AccentText : f.T.Accent;
        }
        else if (item.Label != null) main = item.Label;
        else if (KeyCodes.IsCharacterKey(code) && f.Lang != null && f.Lang.Char(code, 0) != null)
        {
            var layer = Layer;
            var ch = f.Lang.Char(code, layer) ?? "";
            var baseCh = f.Lang.Char(code, 0) ?? "";
            var shiftCh = f.Lang.Char(code, 1);
            var culture = CultureOf(f.Lang);
            // letters follow Shift xor Caps
            if (IsLetterKey(f.Lang, code, culture)) main = UpperLetters(f) ? baseCh.ToUpper(culture) : baseCh.ToLower(culture);
            else
            {
                main = ch;
                if (layer == 0 && shiftCh != null && shiftCh != baseCh) secondary = shiftCh;
            }
        }
        else main = KeyCodes.Label(code);

        var mainSize = Fit(f.Fonts.Regular, main.Length <= 2 ? u * 0.4f : u * 0.26f, innerW, main, u * 0.12f);
        if (secondary != null)
        {
            var secSize = u * 0.2f;
            Text(f.Fonts.Regular, secSize, min + new Vector2(u * 0.1f, u * 0.06f), UiTheme.Mix(textCol, fill, 0.35f), secondary);
            Centered(f.Fonts.Regular, mainSize, center + new Vector2(0, u * 0.08f), mainCol, main);
        }
        else Centered(f.Fonts.Regular, mainSize, center, mainCol, main);
    }

    // input logic

    static int Tap(int state, ref double lastTap, double now)
    {
        var next = state switch
        {
            2 => 0,
            1 => now - lastTap < DoubleTap ? 2 : 0,
            _ => 1,
        };
        lastTap = now;
        return next;
    }

    void LatchDown(IBackend b, string code, double now)
    {
        b.Key(code, true);
        _latched[code] = now;
        _latchOrder.Remove(code);
        _latchOrder.Add(code);
    }

    void LatchUp(IBackend b, string code)
    {
        if (!_latched.Remove(code)) return;
        b.Key(code, false);
        _latchOrder.Remove(code);
        _locked.Remove(code);
    }

    // release held modifiers, newest first, locked ones stay
    void ReleaseLatched(IBackend b)
    {
        foreach (var m in _latchOrder.AsEnumerable().Reverse().ToList())
            if (!_locked.Contains(m)) LatchUp(b, m);
    }

    static bool IsLayoutHotkey(IReadOnlyList<string> mods)
    {
        var shift = mods.Any(KeyCodes.IsShift);
        var ctrl = mods.Any(m => m is "ControlLeft" or "ControlRight");
        var alt = mods.Any(m => m is "AltLeft" or "AltRight");
        return mods.Count == 2 && shift && (ctrl || alt);
    }

    void OnPress(Frame f, string code)
    {
        var b = f.Backend;
        var now = f.Time;
        if (code == KeyCodes.Fn)
        {
            _fn = Tap(_fn, ref _lastFnTap, now);
            return;
        }
        if (code == KeyCodes.Lang)
        {
            _langPressStart = now;
            _langLongFired = false;
            return;
        }
        var unicodeLang = f.Lang != null && KeyboardPrefs.ModeOf(f.Lang) == TextMode.Unicode;
        if (KeyCodes.IsAltGr(code) && unicodeLang && !OsCombo && !_latched.ContainsKey(code))
        {
            // AltGr layer for Unicode languages
            _altGr = Tap(_altGr, ref _lastAltGrTap, now);
            return;
        }
        if (KeyCodes.IsModifier(code))
        {
            OnModifierPress(b, code, now, f);
            return;
        }

        var sendCode = code;
        IReadOnlyList<string> with = Array.Empty<string>();
        if (_fn > 0 && f.Format.Fn.TryGetValue(code, out var target))
        {
            sendCode = target.Code;
            with = target.With;
        }
        var fnUsed = sendCode != code || with.Count > 0;
        if (!fnUsed && !OsCombo && unicodeLang && KeyCodes.IsCharacterKey(code))
        {
            // letters: case from Shift xor Caps; others: shift layer
            var culture = CultureOf(f.Lang);
            var text = IsLetterKey(f.Lang!, code, culture)
                ? (UpperLetters(f) ? f.Lang!.Char(code, 0)!.ToUpper(culture) : f.Lang!.Char(code, 0)!.ToLower(culture))
                : f.Lang!.Char(code, Layer);
            if (_altGr > 0 && IsLetterKey(f.Lang!, code, culture)) text = f.Lang!.Char(code, Layer);
            if (!string.IsNullOrEmpty(text))
            {
                b.TypeText(text);
                _sent[code] = new Sent(code, with, true, false, false);
                return;
            }
        }
        foreach (var m in with) b.Key(m, true);
        // Caps Lock is real, Windows applies it
        var tempShift = false;
        var tempAltGr = !OsCombo && _altGr > 0 && !_latched.ContainsKey("AltRight") && KeyCodes.IsCharacterKey(code) && !fnUsed;
        if (tempShift) b.Key("ShiftLeft", true);
        if (tempAltGr) b.Key("AltRight", true);
        b.Key(sendCode, true);
        _sent[code] = new Sent(sendCode, with, false, tempShift, tempAltGr);
    }

    void OnModifierPress(IBackend b, string code, double now, Frame f)
    {
        var lastTap = _lastModTap.TryGetValue(code, out var t) ? t : -10;
        _lastModTap[code] = now;
        if (_latched.ContainsKey(code))
        {
            // second tap: lock on quick double tap, else release
            if (_locked.Contains(code)) LatchUp(b, code);
            else if (now - lastTap < DoubleTap) _locked.Add(code);
            else EndCombo(b, f);
            return;
        }
        // modifiers accumulate
        LatchDown(b, code, now);
    }

    // release the whole combo
    void EndCombo(IBackend b, Frame f)
    {
        var combo = _latchOrder.Where(m => !_locked.Contains(m)).ToList();
        ReleaseLatched(b);
        if (IsLayoutHotkey(combo)) NextLanguage(f);
    }

    void OnRelease(Frame f, string code)
    {
        var b = f.Backend;
        var now = f.Time;
        if (code == KeyCodes.Fn) return;
        if (code == KeyCodes.Lang)
        {
            if (!_langLongFired && !LangListOpen) NextLanguage(f);
            _langPressStart = -1;
            return;
        }
        if (KeyCodes.IsModifier(code))
        {
            // held long: momentary
            if (_latched.TryGetValue(code, out var since) && !_locked.Contains(code) && now - since > HoldMomentary) LatchUp(b, code);
            return;
        }
        if (!_sent.Remove(code, out var sent)) return;
        if (!sent.Unicode)
        {
            b.Key(sent.Code, false);
            if (sent.TempAltGr) b.Key("AltRight", false);
            if (sent.TempShift) b.Key("ShiftLeft", false);
            foreach (var m in sent.With.Reverse()) b.Key(m, false);
        }
        ReleaseLatched(b);
        if (_fn == 1) _fn = 0;
        if (_altGr == 1) _altGr = 0;
    }

    public void NextLanguage(Frame f)
    {
        var ids = f.State.Keyboard.Languages.Where(id => f.Langs.Any(l => l.Id == id)).ToList();
        if (ids.Count == 0) ids = f.Langs.Select(l => l.Id).ToList();
        if (ids.Count == 0) return;
        var i = ids.IndexOf(f.State.Keyboard.Language);
        SwitchLanguage(f, ids[(i + 1) % ids.Count]);
    }

    public static void SwitchLanguage(Frame f, string id)
    {
        var s = f.State.Keyboard;
        if (s.Language != id) f.Backend.SetKeyboard(s with { Language = id });
        var lang = f.Langs.FirstOrDefault(l => l.Id == id);
        if (s.SyncWindowsLayout && lang != null && !string.IsNullOrEmpty(lang.Klid)) f.Backend.SetWindowsLayout(lang.Klid);
    }

    // language picker over the keys
    void DrawLangList(Frame f)
    {
        var u = f.Unit;
        var ids = f.State.Keyboard.Languages.Where(id => f.Langs.Any(l => l.Id == id)).ToList();
        if (ids.Count == 0) ids = f.Langs.Select(l => l.Id).ToList();
        var rowH = u * 0.7f;
        var w = u * 5f;
        var h = rowH * (ids.Count + 1) + u * 0.4f;
        var min = f.Origin + new Vector2((f.Format.WidthU * u - w) / 2f, (TotalHeightU(f.Format, IsChatbox(f.State)) * u - h) / 2f);
        ImGui.SetCursorScreenPos(min);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, f.T.Panel);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, u * 0.12f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(u * 0.2f, u * 0.2f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 0));
        ImGui.PushFont(f.Fonts.Regular, u * 0.3f);
        ImGui.BeginChild("##langs", new Vector2(w, h), ImGuiChildFlags.Borders | ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoScrollbar);
        foreach (var id in ids)
        {
            var lang = f.Langs.First(l => l.Id == id);
            var current = id == f.State.Keyboard.Language;
            ImGui.PushID(id);
            if (ImGui.Selectable($"{lang.Label}   {lang.Name}", current, ImGuiSelectableFlags.None, new Vector2(0, rowH)))
            {
                SwitchLanguage(f, id);
                LangListOpen = false;
            }
            ImGui.PopID();
        }
        ImGui.PushStyleColor(ImGuiCol.Text, f.T.TextMuted);
        if (ImGui.Selectable("Отмена", false, ImGuiSelectableFlags.None, new Vector2(0, rowH))) LangListOpen = false;
        ImGui.PopStyleColor();
        ImGui.EndChild();
        ImGui.PopFont();
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor();
    }
}
