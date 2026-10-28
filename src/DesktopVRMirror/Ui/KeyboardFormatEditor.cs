using System.Numerics;
using System.Text;
using System.Text.Json;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Keyboard;
using DesktopVRMirror.Theme;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// visual editor for keyboard formats, laser friendly
public sealed class KeyboardFormatEditor
{
    sealed class EKey
    {
        public string? Code;
        public float W = 1f;
        public float H = 1f;
        public string? Label;
        public bool IsGap => Code == null;
    }

    sealed class ERow
    {
        public List<EKey> Keys = new();
        public float GapAfter;
    }

    static readonly float[] WidthPresets = { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f, 2.75f, 6.25f };
    static readonly string[] WidthPresetNames = WidthPresets.Select(v => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    static readonly float[] HeightPresets = { 1f, 1.5f, 2f };
    static readonly string[] HeightPresetNames = { "1", "1.5", "2" };
    static readonly string[] GroupNames = { "Буквы", "Цифры", "F-клавиши", "Навигация", "Модификаторы", "Символы", "Numpad", "Медиа" };

    readonly KeyboardRenderer _preview = new();
    readonly byte[] _nameBuf = new byte[64];
    readonly byte[] _labelBuf = new byte[32];
    List<ERow> _rows = new();
    Dictionary<string, FnTarget> _fn = new();
    string _baseName = "";
    string? _fileId;
    int _selRow = -1, _selKey = -1;
    (int, int) _labelSel = (-2, -2);
    bool _pickerOpen;
    int _pickerGroup;
    bool _focusName;
    string? _note;
    Vector4 _noteCol;
    double _noteUntil;

    public bool Open { get; private set; }

    static string Text(byte[] buf)
    {
        var n = Array.IndexOf(buf, (byte)0);
        return Encoding.UTF8.GetString(buf, 0, n < 0 ? buf.Length : n).Trim();
    }

    static void SetText(byte[] buf, string s)
    {
        Array.Clear(buf);
        var bytes = Encoding.UTF8.GetBytes(s);
        Array.Copy(bytes, buf, Math.Min(bytes.Length, buf.Length - 1));
    }

    // copy of a format, or the user file itself
    public void Start(KeyboardFormat f, bool editExisting)
    {
        _rows = f.Rows.Select(r => new ERow
        {
            GapAfter = r.GapAfter,
            Keys = r.Items.Select(i => new EKey { Code = i.Code, W = i.W, H = i.H, Label = i.Label }).ToList(),
        }).ToList();
        _fn = f.Fn.ToDictionary(p => p.Key, p => p.Value);
        _baseName = f.Name;
        _fileId = editExisting && !f.BuiltIn ? f.Id : null;
        SetText(_nameBuf, editExisting && !f.BuiltIn ? f.Name : f.Name + " (свой)");
        _selRow = _selKey = -1;
        _labelSel = (-2, -2);
        _pickerOpen = false;
        _note = null;
        Open = true;
        // screenshots: DVRM_UI_KB_EDITOR_SEL=row,key, DVRM_UI_KB_PICKER=1, DVRM_UI_KB_NAME_EDIT=1
        var sel = Environment.GetEnvironmentVariable("DVRM_UI_KB_EDITOR_SEL")?.Split(',');
        if (sel?.Length == 2 && int.TryParse(sel[0], out var r) && int.TryParse(sel[1], out var k))
        {
            _selRow = r;
            _selKey = k;
        }
        if (Environment.GetEnvironmentVariable("DVRM_UI_KB_PICKER") == "1" && Selected is { IsGap: false } key)
        {
            _pickerOpen = true;
            _pickerGroup = GroupOf(key.Code!);
        }
        _focusName = Environment.GetEnvironmentVariable("DVRM_UI_KB_NAME_EDIT") == "1";
    }

    public void Close() => Open = false;

    void Note(UiContext c, string text, Vector4 col)
    {
        _note = text;
        _noteCol = col;
        _noteUntil = c.Frame.Time + 5;
    }

    KeyboardFormat Build(string id, string name) =>
        new(id, name, false,
            _rows.Select(r => new KeyRow(r.Keys.Select(k => new KeyItem(k.Code, k.W, k.H, k.Label)).ToList(), r.GapAfter)).ToList(),
            _fn);

    EKey? Selected => _selRow >= 0 && _selRow < _rows.Count && _selKey >= 0 && _selKey < _rows[_selRow].Keys.Count ? _rows[_selRow].Keys[_selKey] : null;

    static string UserPath(string id) => Path.Combine(Config.Paths.UserKeyboardFormatsDir, id + ".json");

    public static void Delete(KeyboardFormat f)
    {
        if (f.BuiltIn) return;
        try
        {
            File.Delete(UserPath(f.Id));
            Log.Info($"Keyboard format deleted: {f.Id}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Keyboard format delete {f.Id}: {ex.Message}");
        }
        KeyboardData.Formats.Refresh(true);
    }

    string SaveId(string name)
    {
        if (_fileId != null) return _fileId;
        var id = ThemeEditor.IdFor(name);
        var existing = KeyboardData.Formats.Get(id);
        if (existing != null && existing.BuiltIn) id += "-custom";
        return id;
    }

    // same schema as keyboard/formats
    void Save(UiContext c)
    {
        var name = Text(_nameBuf);
        if (name.Length == 0)
        {
            Note(c, "Введите название формата", c.T.Bad);
            return;
        }
        if (_rows.Count == 0 || _rows.All(r => r.Keys.All(k => k.IsGap)))
        {
            Note(c, "В формате нет ни одной клавиши", c.T.Bad);
            return;
        }
        var id = SaveId(name);
        try
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                w.WriteString("id", id);
                w.WriteString("name", name);
                w.WriteStartArray("rows");
                foreach (var r in _rows)
                {
                    w.WriteStartObject();
                    if (r.GapAfter > 0) w.WriteNumber("gapAfter", r.GapAfter);
                    w.WriteStartArray("keys");
                    foreach (var k in r.Keys)
                    {
                        w.WriteStartObject();
                        if (k.IsGap) w.WriteNumber("gap", k.W);
                        else
                        {
                            w.WriteString("code", k.Code);
                            if (MathF.Abs(k.W - 1f) > 0.001f) w.WriteNumber("w", k.W);
                            if (MathF.Abs(k.H - 1f) > 0.001f) w.WriteNumber("h", k.H);
                            if (!string.IsNullOrEmpty(k.Label)) w.WriteString("label", k.Label);
                        }
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (_fn.Count > 0)
                {
                    w.WriteStartObject("fn");
                    foreach (var (key, t) in _fn)
                    {
                        if (t.Label == null && t.With.Count == 0) w.WriteString(key, t.Code);
                        else
                        {
                            w.WriteStartObject(key);
                            w.WriteString("code", t.Code);
                            if (t.Label != null) w.WriteString("label", t.Label);
                            if (t.With.Count > 0)
                            {
                                w.WriteStartArray("with");
                                foreach (var m in t.With) w.WriteStringValue(m);
                                w.WriteEndArray();
                            }
                            w.WriteEndObject();
                        }
                    }
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            var path = UserPath(id);
            File.WriteAllBytes(path, ms.ToArray());
            Log.Info($"Keyboard format saved: {path}");
        }
        catch (Exception ex)
        {
            Note(c, "Не удалось сохранить: " + ex.Message, c.T.Bad);
            return;
        }
        KeyboardData.Formats.Refresh(true);
        _fileId = id;
        _baseName = name;
        var saved = KeyboardData.Formats.Get(id);
        if (saved != null)
        {
            var k = c.State.Keyboard;
            c.Backend.SetKeyboard(k with { FormatId = id, AspectHW = KeyboardRenderer.AspectHW(saved, KeyboardRenderer.IsChatbox(c.State)) });
        }
        Note(c, $"Сохранено: {id}.json, формат выбран", c.T.Good);
    }

    // key groups for the picker

    static int GroupOf(string code)
    {
        if (code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4) return 0;
        if (code.StartsWith("Digit", StringComparison.Ordinal)) return 1;
        if (code.Length is 2 or 3 && code[0] == 'F' && int.TryParse(code[1..], out _)) return 2;
        if (KeyCodes.IsModifier(code) || code is KeyCodes.Fn or KeyCodes.Lang) return 4;
        if (code.StartsWith("Numpad", StringComparison.Ordinal) || code == "NumLock") return 6;
        if (code.StartsWith("Media", StringComparison.Ordinal) || code.StartsWith("AudioVolume", StringComparison.Ordinal)) return 7;
        if (KeyCodes.IsCharacterKey(code)) return 5;
        return 3;
    }

    static readonly IReadOnlyList<IReadOnlyList<string>> Groups = Enumerable.Range(0, GroupNames.Length)
        .Select(g => (IReadOnlyList<string>)KeyCodes.All.Where(k => GroupOf(k) == g).ToList()).ToList();

    public unsafe void Draw(UiContext c)
    {
        Widgets.Heading(c, "Редактор формата");
        Widgets.Small(c, _fileId != null ? $"Свой формат: {_fileId}.json" : "Новый формат на основе: " + _baseName);
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        Widgets.BeginColumn(c, "##fedit", avail.X, avail.Y);
        DrawTop(c);
        Widgets.Space(c);
        var picker = _pickerOpen && Selected is { IsGap: false };
        if (!picker) _pickerOpen = false;
        if (c.IsDashboard && picker)
        {
            // dashboard picker takes the whole space
            if (Widgets.BeginPanel(c, "##fpick")) DrawPicker(c);
            Widgets.EndPanel();
        }
        else if (c.IsDashboard)
        {
            // dashboard: preview | row, then key panel full width
            var w = ImGui.GetContentRegionAvail().X;
            var prevW = MathF.Floor(w * 0.56f);
            var rowW = w - prevW - c.M.Gap;
            var y0 = ImGui.GetCursorPosY();
            DrawPreview(c, prevW);
            var y1 = ImGui.GetCursorPosY();
            ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + prevW + c.M.Gap, y0));
            if (Widgets.BeginPanel(c, "##frow", rowW)) DrawRowPanel(c);
            Widgets.EndPanel();
            ImGui.SetCursorPosY(MathF.Max(y1, ImGui.GetCursorPosY()));
            Widgets.Space(c);
            if (Widgets.BeginPanel(c, "##fkey")) DrawKeyPanel(c, 8);
            Widgets.EndPanel();
        }
        else
        {
            DrawPreview(c, 0);
            Widgets.Space(c);
            if (picker)
            {
                if (Widgets.BeginPanel(c, "##fpick")) DrawPicker(c);
                Widgets.EndPanel();
            }
            else
            {
                var w = ImGui.GetContentRegionAvail().X;
                var half = MathF.Floor((w - c.M.Gap) / 2f);
                var y0 = ImGui.GetCursorPosY();
                if (Widgets.BeginPanel(c, "##fkey", half)) DrawKeyPanel(c, 4);
                Widgets.EndPanel();
                var y1 = ImGui.GetCursorPosY();
                ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + half + c.M.Gap, y0));
                if (Widgets.BeginPanel(c, "##frow", half)) DrawRowPanel(c);
                Widgets.EndPanel();
                ImGui.SetCursorPosY(MathF.Max(y1, ImGui.GetCursorPosY()));
            }
        }
        Widgets.Space(c, 0.5f);
        Widgets.EndColumn();
    }

    unsafe void DrawTop(UiContext c)
    {
        if (!Widgets.BeginPanel(c, "##ftop"))
        {
            Widgets.EndPanel();
            return;
        }
        var btnW = c.IsDashboard ? 200f : 150f;
        var avail = ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemWidth(avail - (btnW + c.M.Gap) * 2);
        if (_focusName)
        {
            _focusName = false;
            ImGui.SetKeyboardFocusHere();
        }
        Widgets.PushFieldHeight(c);
        fixed (byte* p = _nameBuf)
            ImGui.InputTextWithHint("##fname", "Название формата", p, (nuint)_nameBuf.Length, ImGuiInputTextFlags.None);
        ImGui.PopStyleVar();
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Сохранить", btnW, accent: true)) Save(c);
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Закрыть", btnW)) Close();
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        var name = Text(_nameBuf);
        var id = name.Length == 0 ? "..." : SaveId(name);
        Widgets.Muted(c, Widgets.Ellipsis($"Файл: {id}.json в {Config.Paths.UserKeyboardFormatsDir}", ImGui.GetContentRegionAvail().X));
        if (_note != null && c.Frame.Time < _noteUntil) Widgets.Colored(_noteCol, _note);
        else if (!c.IsDashboard) Widgets.Muted(c, "Fn-слой берётся из исходного формата. Файл перечитывается клавиатурой сразу после сохранения.");
        ImGui.PopFont();
        Widgets.EndPanel();
    }

    void DrawPreview(UiContext c, float width)
    {
        if (!Widgets.BeginPanel(c, "##fprev", width))
        {
            Widgets.EndPanel();
            return;
        }
        var fmt = Build("edit", Text(_nameBuf));
        var langs = KeyboardData.Languages.All;
        var lang = KeyboardData.Languages.Get(c.State.Keyboard.Language) ?? langs.FirstOrDefault();
        Widgets.SectionLabel(c, "ПРЕДПРОСМОТР");
        var chatbox = KeyboardRenderer.IsChatbox(c.State);
        var availW = ImGui.GetContentRegionAvail().X;
        var maxUnit = c.IsDashboard ? 27f : 56f;
        var unit = MathF.Min(maxUnit, MathF.Floor(availW / MathF.Max(1f, fmt.WidthU)));
        var origin = ImGui.GetCursorScreenPos();
        var frame = new KeyboardRenderer.Frame
        {
            Backend = c.Backend,
            State = c.State,
            T = c.T,
            Fonts = c.Fonts,
            Format = fmt,
            Lang = lang,
            Langs = langs,
            Origin = origin,
            Unit = unit,
            Interactive = false,
            Time = c.Frame.Time,
        };
        _preview.Draw(frame);

        // click selects a key or gap
        var dl = ImGui.GetWindowDrawList();
        var pad = unit * KeyboardRenderer.KeyPadU;
        var y = KeyboardRenderer.KeysTopU(chatbox);
        for (var r = 0; r < _rows.Count; r++)
        {
            var x = 0f;
            var row = _rows[r];
            for (var k = 0; k < row.Keys.Count; k++)
            {
                var item = row.Keys[k];
                var min = origin + new Vector2(x * unit + pad, y * unit + pad);
                var max = origin + new Vector2((x + item.W) * unit - pad, (y + item.H) * unit - pad);
                ImGui.PushID(r * 1000 + k);
                ImGui.SetCursorScreenPos(min);
                if (ImGui.InvisibleButton("##k", max - min))
                {
                    _selRow = r;
                    _selKey = k;
                    _pickerOpen = false;
                }
                var hovered = ImGui.IsItemHovered();
                ImGui.PopID();
                var selected = r == _selRow && k == _selKey;
                if (item.IsGap && (selected || hovered))
                    dl.AddRectFilled(min, max, Widgets.U32(UiTheme.WithAlpha(c.T.Accent, selected ? 0.35f : 0.15f)), unit * 0.12f);
                if (selected) dl.AddRect(min, max, Widgets.U32(c.T.Accent), unit * 0.12f, ImDrawFlags.None, MathF.Max(2f, unit * 0.06f));
                else if (hovered) dl.AddRect(min, max, Widgets.U32(UiTheme.WithAlpha(c.T.Accent, 0.6f)), unit * 0.12f, ImDrawFlags.None, 1.5f);
                x += item.W;
            }
            y += 1f + row.GapAfter;
        }
        Widgets.EndOverlap(origin + new Vector2(0, KeyboardRenderer.TotalHeightU(fmt, chatbox) * unit + c.M.Gap * 0.5f));
        if (!c.IsDashboard) Widgets.Small(c, $"{fmt.WidthU:0.##}u x {KeyboardRenderer.TotalHeightU(fmt, chatbox):0.##}u. Клик по клавише или промежутку выбирает его.");
        Widgets.EndPanel();
    }

    static string DefaultLabel(UiContext c, string code)
    {
        var lang = KeyboardData.Languages.Get(c.State.Keyboard.Language);
        if (KeyCodes.IsCharacterKey(code) && lang?.Char(code, 0) is { } ch && ch.Length > 0)
            return ch.Length == 1 && char.IsLetter(ch[0]) ? ch.ToUpperInvariant() : ch;
        var l = KeyCodes.Label(code);
        return l.Length == 0 ? "(пусто)" : l;
    }

    static string ShortLabel(string code)
    {
        var l = KeyCodes.Label(code);
        return l.Length == 0 ? code : l;
    }

    // label + presets + fine stepper
    static bool PresetRow(UiContext c, string id, string label, ref float v, float[] presets, string[] names, float min, float max, float step, string format, float labelW, int maxCols, bool indent)
    {
        var changed = Widgets.StepSliderRow(c, id + "s", label, ref v, min, max, step, format, labelW);
        var cv = v;
        var cur = Array.FindIndex(presets, p => MathF.Abs(p - cv) < 0.001f);
        var off = indent ? labelW : 0f;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + off);
        var pick = Widgets.Segmented(c, id + "p", names, cur, ImGui.GetContentRegionAvail().X - off, maxCols);
        if (pick >= 0)
        {
            v = presets[pick];
            changed = true;
        }
        return changed;
    }

    unsafe void DrawKeyPanel(UiContext c, int presetCols)
    {
        Widgets.SectionLabel(c, "КЛАВИША");
        var key = Selected;
        if (key == null)
        {
            Widgets.MutedWrapped(c, "Выберите клавишу на предпросмотре.");
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Добавить клавишу в конец", 0, enabled: _rows.Count > 0))
            {
                _selRow = Math.Max(0, Math.Min(_selRow, _rows.Count - 1));
                _rows[_selRow].Keys.Add(new EKey { Code = "KeyA" });
                _selKey = _rows[_selRow].Keys.Count - 1;
            }
            return;
        }
        var labelW = c.IsDashboard ? 115f : 90f;
        if ((_selRow, _selKey) != _labelSel)
        {
            _labelSel = (_selRow, _selKey);
            SetText(_labelBuf, key.Label ?? "");
        }

        // wide: identity + actions left, sizes right
        var wide = presetCols >= 8;
        var colW = wide ? MathF.Floor((ImGui.GetContentRegionAvail().X - c.M.Gap) / 2f) : 0f;
        if (wide) BeginSub("##kleft", colW);
        DrawKeyIdentity(c, key, labelW);
        if (wide)
        {
            DrawKeyActions(c, key);
            EndSub();
            ImGui.SameLine(0, c.M.Gap);
            BeginSub("##kright", colW);
        }
        DrawKeySizes(c, key, labelW, 4, !wide);
        if (wide) EndSub();
        else
        {
            Widgets.Space(c, 0.25f);
            DrawKeyActions(c, key);
        }
    }

    static void BeginSub(string id, float width)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.BeginChild(id, new Vector2(width, 0), ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysAutoResize, ImGuiWindowFlags.None);
        ImGui.PopStyleVar();
    }

    static void EndSub() => ImGui.EndChild();

    unsafe void DrawKeyIdentity(UiContext c, EKey key, float labelW)
    {
        if (key.IsGap)
        {
            Widgets.Bold(c, "Промежуток");
            Widgets.Small(c, $"ряд {_selRow + 1}, позиция {_selKey + 1}");
            return;
        }
        // code picker opens below the preview
        if (Widgets.BigButton(c, $"Код: {key.Code}  ({ShortLabel(key.Code!)})", 0))
        {
            _pickerOpen = true;
            _pickerGroup = GroupOf(key.Code!);
        }
        if (!c.IsDashboard) Widgets.Small(c, "Нажмите, чтобы выбрать другую клавишу");

        var y = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
        ImGui.TextUnformatted("Подпись");
        ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + labelW, y));
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - labelW);
        bool changed;
        fixed (byte* p = _labelBuf)
            changed = ImGui.InputTextWithHint("##label", "по умолчанию: " + DefaultLabel(c, key.Code!), p, (nuint)_labelBuf.Length, ImGuiInputTextFlags.None);
        if (changed)
        {
            var t = Text(_labelBuf);
            key.Label = t.Length == 0 ? null : t;
        }
        if (!c.IsDashboard) Widgets.Small(c, "Пусто: подпись по умолчанию");
    }

    static void DrawKeySizes(UiContext c, EKey key, float labelW, int presetCols, bool indent)
    {
        var w = key.W;
        if (PresetRow(c, "##w", "Ширина", ref w, WidthPresets, WidthPresetNames, 0.25f, 8f, 0.25f, "%.2f u", labelW, presetCols, indent)) key.W = w;
        if (key.IsGap) return;
        Widgets.Space(c, 0.25f);
        var h = key.H;
        if (PresetRow(c, "##h", "Высота", ref h, HeightPresets, HeightPresetNames, 1f, 2f, 0.5f, "%.1f u", labelW, 3, indent)) key.H = h;
    }

    void DrawKeyActions(UiContext c, EKey key)
    {
        var row = _rows[_selRow];
        var third = (ImGui.GetContentRegionAvail().X - c.M.Gap * 2) / 3f;
        if (Widgets.BigButton(c, "Влево", third, enabled: _selKey > 0))
        {
            (row.Keys[_selKey - 1], row.Keys[_selKey]) = (row.Keys[_selKey], row.Keys[_selKey - 1]);
            _selKey--;
        }
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Вправо", third, enabled: _selKey < row.Keys.Count - 1))
        {
            (row.Keys[_selKey + 1], row.Keys[_selKey]) = (row.Keys[_selKey], row.Keys[_selKey + 1]);
            _selKey++;
        }
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Удалить", third, danger: true))
        {
            row.Keys.RemoveAt(_selKey);
            if (_selKey >= row.Keys.Count) _selKey = row.Keys.Count - 1;
        }
        var halfW = (ImGui.GetContentRegionAvail().X - c.M.Gap) / 2f;
        if (Widgets.BigButton(c, "Клавиша после", halfW))
        {
            var src = key.IsGap ? new EKey { Code = "KeyA" } : new EKey { Code = key.Code, W = 1f, H = key.H };
            row.Keys.Insert(_selKey + 1, src);
            _selKey++;
        }
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Промежуток после", halfW))
        {
            row.Keys.Insert(_selKey + 1, new EKey { Code = null, W = 0.25f });
            _selKey++;
        }
    }

    // big tile grid, grouped
    void DrawPicker(UiContext c)
    {
        var key = Selected!;
        var backW = c.IsDashboard ? 150f : 110f;
        var headY = ImGui.GetCursorPosY();
        Widgets.SectionLabel(c, "КОД КЛАВИШИ");
        Widgets.Small(c, $"Сейчас: {key.Code} ({ShortLabel(key.Code!)}). Нажмите на клавишу, чтобы заменить.");
        var afterHead = ImGui.GetCursorPosY();
        ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - backW, headY));
        if (Widgets.BigButton(c, "Отмена", backW)) _pickerOpen = false;
        ImGui.SetCursorPosY(MathF.Max(afterHead, ImGui.GetCursorPosY()));
        Widgets.Space(c, 0.25f);

        var g = Widgets.Segmented(c, "group", GroupNames, _pickerGroup, 0, 4);
        if (g >= 0) _pickerGroup = g;
        Widgets.Space(c, 0.5f);

        var codes = Groups[Math.Clamp(_pickerGroup, 0, Groups.Count - 1)];
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = c.M.Gap * 0.5f;
        var wantW = c.IsDashboard ? 118f : 96f;
        var cols = Math.Max(1, (int)((avail + gap) / (wantW + gap)));
        var tileW = MathF.Floor((avail - gap * (cols - 1)) / cols);
        var tileH = MathF.Round(c.M.RowH * 1.25f);
        var dl = ImGui.GetWindowDrawList();
        var r = c.T.Rounding * 0.75f;
        for (var i = 0; i < codes.Count; i++)
        {
            if (i % cols != 0) ImGui.SameLine(0, gap);
            var code = codes[i];
            ImGui.PushID(code);
            var min = ImGui.GetCursorScreenPos();
            var max = min + new Vector2(tileW, tileH);
            var clicked = ImGui.InvisibleButton("##t", max - min);
            var hovered = ImGui.IsItemHovered();
            var held = ImGui.IsItemActive();
            var current = code == key.Code;
            var fill = held || current ? c.T.Accent : UiTheme.Mix(c.T.Panel, c.T.Text, hovered ? 0.18f : 0.08f);
            dl.AddRectFilled(min, max, Widgets.U32(fill), r);
            var col = held || current ? c.T.AccentText : c.T.Text;
            var sub = UiTheme.WithAlpha(col, 0.7f);
            var big = ShortLabel(code);
            ImGui.PushFont(c.Fonts.Bold, c.M.FontSize);
            big = Widgets.Ellipsis(big, tileW - c.M.Gap);
            var bm = ImGui.CalcTextSize(big);
            dl.AddText(new Vector2(min.X + (tileW - bm.X) / 2f, min.Y + c.M.Gap * 0.5f), Widgets.U32(col), big);
            ImGui.PopFont();
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            var small = Widgets.Ellipsis(code, tileW - c.M.Gap);
            var sm = ImGui.CalcTextSize(small);
            if (small != big) dl.AddText(new Vector2(min.X + (tileW - sm.X) / 2f, max.Y - sm.Y - c.M.Gap * 0.4f), Widgets.U32(sub), small);
            ImGui.PopFont();
            ImGui.PopID();
            if (clicked)
            {
                key.Code = code;
                _pickerOpen = false;
            }
        }
        if (codes.Count == 0) Widgets.Muted(c, "В этой группе нет клавиш");
    }

    void DrawRowPanel(UiContext c)
    {
        Widgets.SectionLabel(c, "РЯД");
        if (_rows.Count == 0 || _selRow < 0 || _selRow >= _rows.Count)
        {
            Widgets.MutedWrapped(c, "Ряд выбирается вместе с клавишей.");
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, "Добавить ряд", 0))
            {
                _rows.Add(new ERow { Keys = { new EKey { Code = "KeyA" } } });
                _selRow = _rows.Count - 1;
                _selKey = 0;
            }
            return;
        }
        var row = _rows[_selRow];
        var labelW = c.IsDashboard ? 150f : 120f;
        Widgets.Bold(c, $"Ряд {_selRow + 1} из {_rows.Count}");
        Widgets.Small(c, $"ширина {row.Keys.Sum(k => k.W):0.##}u, клавиш: {row.Keys.Count(k => !k.IsGap)}");
        var gap = row.GapAfter;
        if (Widgets.StepSliderRow(c, "##gap", "Отступ снизу", ref gap, 0f, 1f, 0.25f, "%.2f u", labelW)) row.GapAfter = gap;

        Widgets.Space(c, 0.25f);
        var halfW = (ImGui.GetContentRegionAvail().X - c.M.Gap) / 2f;
        if (Widgets.BigButton(c, "Выше", halfW, enabled: _selRow > 0))
        {
            (_rows[_selRow - 1], _rows[_selRow]) = (_rows[_selRow], _rows[_selRow - 1]);
            _selRow--;
        }
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Ниже", halfW, enabled: _selRow < _rows.Count - 1))
        {
            (_rows[_selRow + 1], _rows[_selRow]) = (_rows[_selRow], _rows[_selRow + 1]);
            _selRow++;
        }
        if (Widgets.BigButton(c, "Удалить ряд", halfW, danger: true, enabled: _rows.Count > 1))
        {
            _rows.RemoveAt(_selRow);
            _selRow = Math.Min(_selRow, _rows.Count - 1);
            _selKey = Math.Min(_selKey, _rows[_selRow].Keys.Count - 1);
        }
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Ряд ниже", halfW))
        {
            _rows.Insert(_selRow + 1, new ERow { Keys = { new EKey { Code = "KeyA" } } });
            _selRow++;
            _selKey = 0;
        }
    }
}
