using System.Numerics;
using DesktopVRMirror.Contracts;
using DesktopVRMirror.Keyboard;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// keyboard format, languages, behaviour, preview
public sealed class KeyboardSettingsPage
{
    static readonly string[] AutoShowNames = { "Всегда", "После клика", "Никогда" };
    static readonly string[] ModeNames = { "Unicode", "Сканкоды" };

    static readonly string[] OutputNames = { "В активное окно", "В чат VRChat" };
    static readonly string[] VoiceLangNames = { "Авто", "Русский", "English" };

    readonly KeyboardRenderer _preview = new();
    readonly KeyboardFormatEditor _editor = new();
    bool _envApplied;

    public void Draw(UiContext c)
    {
        if (!_envApplied)
        {
            // screenshots: DVRM_UI_KB_FORMAT, DVRM_UI_KB_LANG, DVRM_UI_KB_OUTPUT=chat, DVRM_UI_KB_EDITOR=1
            _envApplied = true;
            var k0 = c.State.Keyboard;
            var fmt = Environment.GetEnvironmentVariable("DVRM_UI_KB_FORMAT");
            var lang = Environment.GetEnvironmentVariable("DVRM_UI_KB_LANG");
            if (!string.IsNullOrEmpty(fmt) || !string.IsNullOrEmpty(lang))
                Set(c, k0 with { FormatId = fmt ?? k0.FormatId, Language = lang ?? k0.Language });
            if (Environment.GetEnvironmentVariable("DVRM_UI_KB_OUTPUT") == "chat")
                Set(c, c.State.Keyboard with { Output = KeyboardOutput.VrcChatbox });
            if (Environment.GetEnvironmentVariable("DVRM_UI_KB_EDITOR") == "1" && KeyboardData.Formats.Get(c.State.Keyboard.FormatId) is { } ef)
                _editor.Start(ef, false);
        }
        if (_editor.Open)
        {
            _editor.Draw(c);
            return;
        }
        var k = c.State.Keyboard;
        Widgets.Heading(c, "Клавиатура");
        Widgets.Space(c, 0.5f);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = MathF.Round(avail.X * 0.46f);
        var rightW = avail.X - leftW - c.M.Gap;

        Widgets.BeginColumn(c, "##kleft", leftW, avail.Y);
        DrawSettings(c, k);
        Widgets.EndColumn();

        ImGui.SameLine(0, c.M.Gap);

        Widgets.BeginColumn(c, "##kright", rightW, avail.Y);
        DrawPreview(c, k);
        Widgets.Space(c);
        DrawErrors(c);
        Widgets.EndColumn();
    }

    static void Set(UiContext c, KeyboardSettings k) => c.Backend.SetKeyboard(k);

    static void SmallWrapped(UiContext c, string text)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        Widgets.MutedWrapped(c, text);
        ImGui.PopFont();
    }

    // path on its own line
    static void SmallPath(UiContext c, string label, string path)
    {
        ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(c.M.ItemSpacing.X, c.M.ItemSpacing.Y * 0.3f));
        Widgets.Muted(c, label);
        var maxW = ImGui.GetContentRegionAvail().X;
        var parts = path.Split('\\').ToList();
        var shown = path;
        // drop middle folders
        while (ImGui.CalcTextSize(shown).X > maxW && parts.Count > 3)
        {
            parts.RemoveAt(parts.Count / 2);
            shown = string.Join('\\', parts.Take(parts.Count / 2)) + "\\...\\" + string.Join('\\', parts.Skip(parts.Count / 2));
        }
        Widgets.Muted(c, Widgets.Ellipsis(shown, maxW));
        ImGui.PopStyleVar();
        ImGui.PopFont();
    }

    void DrawSettings(UiContext c, KeyboardSettings k)
    {
        var formats = KeyboardData.Formats.All;
        var langs = KeyboardData.Languages.All;

        if (Widgets.BeginPanel(c, "##kformat"))
        {
            Widgets.SectionLabel(c, "ФОРМАТ");
            if (formats.Count == 0) Widgets.Note(c, c.T.Warn, "Форматы не загружены");
            else
            {
                var chatbox = k.Output == KeyboardOutput.VrcChatbox;
                var names = formats.Select(f => f.Name).ToArray();
                var idx = formats.ToList().FindIndex(f => f.Id == k.FormatId);
                var pick = Widgets.Segmented(c, "format", names, idx, 0, 5);
                if (pick >= 0) Set(c, k with { FormatId = formats[pick].Id, AspectHW = KeyboardRenderer.AspectHW(formats[pick], chatbox) });
                SmallWrapped(c, "Формат одинаков для всех языков.");
                DrawUserFormats(c, k, formats);
            }
            Widgets.Space(c, 0.5f);
            if (Widgets.BigButton(c, k.Language != null && c.State.KeyboardStatus.Visible ? "Скрыть клавиатуру" : "Показать клавиатуру", c.IsDashboard ? 260 : 210, accent: true))
                c.Backend.ShowKeyboard(!c.State.KeyboardStatus.Visible);
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##koutput"))
        {
            Widgets.SectionLabel(c, "ВЫВОД");
            var outPick = Widgets.Segmented(c, "output", OutputNames, (int)k.Output);
            if (outPick >= 0)
            {
                var output = (KeyboardOutput)outPick;
                var fmt = KeyboardData.Formats.Get(k.FormatId);
                Set(c, k with { Output = output, AspectHW = fmt == null ? k.AspectHW : KeyboardRenderer.AspectHW(fmt, output == KeyboardOutput.VrcChatbox) });
            }
            SmallWrapped(c, k.Output == KeyboardOutput.VrcChatbox
                ? "Текст копится в строке над клавишами, Enter отправляет его в чат VRChat, Esc очищает. В VRChat должен быть включён OSC: Action Menu, Options, OSC, Enabled."
                : "Печать в окно под фокусом. Переключить на чат VRChat можно и на самой клавиатуре, кнопка Чат.");
            var snd = k.ChatboxSound;
            if (Widgets.ToggleRow(c, "##csound", "Звук уведомления в чате", ref snd, "Звук VRChat при отправке сообщения", k.Output == KeyboardOutput.VrcChatbox, 0, c.M.RowH * 0.85f))
                Set(c, k with { ChatboxSound = snd });
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##kvoice"))
        {
            Widgets.SectionLabel(c, "ГОЛОСОВОЙ ВВОД");
            Widgets.Small(c, "Язык речи");
            var vl = Widgets.Segmented(c, "voicelang", VoiceLangNames, (int)k.VoiceLanguage);
            if (vl >= 0) Set(c, k with { VoiceLanguage = (VoiceLanguage)vl });
            SmallWrapped(c, k.VoiceLanguage == VoiceLanguage.Auto
                ? "Язык определяется по каждой фразе, распознавание примерно вдвое дольше."
                : "Фразы на другом языке распознаются плохо.");
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##klangs"))
        {
            Widgets.SectionLabel(c, "ЯЗЫКИ");
            SmallWrapped(c, "Включённые участвуют в переключении кнопкой Lang, порядок как здесь");
            Widgets.Space(c, 0.25f);
            var order = k.Languages.Where(id => langs.Any(l => l.Id == id)).ToList();
            var ordered = order.Select(id => langs.First(l => l.Id == id)).Concat(langs.Where(l => !order.Contains(l.Id))).ToList();
            var rowH = c.M.RowH * 0.85f;
            var btn = c.M.RowH * 0.7f;
            var indent = c.M.Gap * 2;
            foreach (var lang in ordered)
            {
                ImGui.PushID(lang.Id);
                var enabled = order.Contains(lang.Id);
                var isDefault = k.Language == lang.Id;
                var pos = order.IndexOf(lang.Id);
                var x0 = ImGui.GetCursorPosX();
                var avail = ImGui.GetContentRegionAvail().X;

                var on = enabled;
                var sub = isDefault ? "Язык по умолчанию" : lang.BuiltIn ? null : "Свой файл";
                if (Widgets.ToggleRow(c, "##on", $"{lang.Label}  {lang.Name}", ref on, sub, true, 0, rowH))
                {
                    var list = order.ToList();
                    if (on) list.Add(lang.Id);
                    else if (list.Count > 1) list.Remove(lang.Id);
                    var def = k.Language is { } cur && list.Contains(cur) ? cur : list[0];
                    Set(c, k with { Languages = list, Language = def });
                }

                // order + default
                ImGui.SetCursorPosX(x0 + indent);
                if (Widgets.BigButton(c, "↑", btn, enabled: enabled && pos > 0))
                {
                    var list = order.ToList();
                    (list[pos - 1], list[pos]) = (list[pos], list[pos - 1]);
                    Set(c, k with { Languages = list });
                }
                ImGui.SameLine(0, c.M.Gap * 0.5f);
                if (Widgets.BigButton(c, "↓", btn, enabled: enabled && pos >= 0 && pos < order.Count - 1))
                {
                    var list = order.ToList();
                    (list[pos + 1], list[pos]) = (list[pos], list[pos + 1]);
                    Set(c, k with { Languages = list });
                }
                ImGui.SameLine(0, c.M.Gap);
                if (Widgets.BigButton(c, isDefault ? "По умолчанию" : "Сделать по умолчанию", 0, accent: isDefault, enabled: enabled && !isDefault))
                    Set(c, k with { Language = lang.Id });

                // per-language text mode
                var modeIdx = KeyboardPrefs.ModeOf(lang) == TextMode.Scancode ? 1 : 0;
                var labelW = c.IsDashboard ? 115f : 90f;
                var segH = c.M.RowH * 0.8f;
                var y = ImGui.GetCursorPosY();
                ImGui.SetCursorPos(new Vector2(x0 + indent, y + (segH - c.M.SmallSize) / 2f));
                Widgets.Small(c, "Ввод букв");
                ImGui.SetCursorPos(new Vector2(x0 + indent + labelW, y));
                var pickMode = Widgets.Segmented(c, "mode", ModeNames, modeIdx, avail - indent - labelW);
                if (pickMode >= 0) KeyboardPrefs.SetMode(lang.Id, pickMode == 1 ? TextMode.Scancode : TextMode.Unicode);
                Widgets.Space(c, 0.5f);
                ImGui.PopID();
            }
            SmallWrapped(c, "Сканкоды: для игр и программ без Unicode-ввода, нужна синхронизация раскладки Windows.");
            SmallWrapped(c, "Ctrl+Shift или Alt+Shift с клавиатуры уходят в Windows как обычно; подпись языка при этом переключается на следующий включённый (предположение, Windows не сообщает свою раскладку).");
            SmallPath(c, "Свои языки (образец example-de.json):", Path.Combine(KeyboardData.UserDir, "languages"));
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (Widgets.BeginPanel(c, "##kbehaviour"))
        {
            Widgets.SectionLabel(c, "ПОВЕДЕНИЕ");
            var rowH = c.M.RowH * 0.85f;
            var sync = k.SyncWindowsLayout;
            if (Widgets.ToggleRow(c, "##sync", "Переключать раскладку Windows", ref sync, "Вместе с языком клавиатуры", true, 0, rowH))
                Set(c, k with { SyncWindowsLayout = sync });

            Widgets.Small(c, "Автопоказ при фокусе в поле ввода (после клика: только после клика контроллером)");
            var auto = Widgets.Segmented(c, "autoshow", AutoShowNames, (int)k.AutoShow);
            if (auto >= 0) Set(c, k with { AutoShow = (KeyboardAutoShow)auto });
            var autoHide = k.AutoHide;
            if (Widgets.ToggleRow(c, "##autohide", "Прятать самой", ref autoHide, "Когда фокус ушёл с поля ввода или открыто другое окно", true, 0, rowH))
                Set(c, k with { AutoHide = autoHide });

            Widgets.Space(c, 0.5f);
            var labelW = c.IsDashboard ? 170f : 130f;
            var cm = k.WidthMeters * 100f;
            if (Widgets.StepSliderRow(c, "##width", "Ширина", ref cm, 20f, 200f, 1f, "%.0f см", labelW))
                Set(c, k with { WidthMeters = cm / 100f });
            var alpha = k.Alpha * 100f;
            if (Widgets.SliderRow(c, "##alpha", "Непрозрачность", ref alpha, Limits.AlphaMin * 100f, 100f, "%.0f %%", labelW))
                Set(c, k with { Alpha = alpha / 100f });

            var face = k.FaceUser;
            if (Widgets.ToggleRow(c, "##face", "Поворачиваться к пользователю", ref face, "При перетаскивании клавиатура смотрит на вас", true, 0, rowH))
                Set(c, k with { FaceUser = face });
            var remember = k.RememberPosition;
            if (Widgets.ToggleRow(c, "##remember", "Запоминать место", ref remember, null, true, 0, rowH))
                Set(c, k with { RememberPosition = remember });
            SmallWrapped(c, "Клавиатура появляется там, куда её перетащили последний раз. Выключено: каждый показ перед собой.");
            if (Widgets.BigButton(c, "Сбросить место", c.IsDashboard ? 200 : 160, enabled: k.PositionSaved))
                Set(c, k with { PositionSaved = false });
            Widgets.Space(c, 0.25f);
            var haptics = k.Haptics;
            if (Widgets.ToggleRow(c, "##haptics", "Вибрация при нажатии", ref haptics, null, true, 0, rowH))
                Set(c, k with { Haptics = haptics });
            var sound = k.Sound;
            if (Widgets.ToggleRow(c, "##sound", "Звук нажатия", ref sound, "Появится позже", false, 0, rowH))
                Set(c, k with { Sound = sound });
        }
        Widgets.EndPanel();
    }

    // user format list + editor entry
    void DrawUserFormats(UiContext c, KeyboardSettings k, IReadOnlyList<KeyboardFormat> formats)
    {
        var user = formats.Where(f => !f.BuiltIn).ToList();
        var current = KeyboardData.Formats.Get(k.FormatId) ?? formats.FirstOrDefault();
        if (user.Count > 0)
        {
            Widgets.Space(c, 0.25f);
            Widgets.Small(c, "Свои форматы");
            var btnW = c.IsDashboard ? 130f : 100f;
            var rowH = c.M.RowH * 0.85f;
            foreach (var f in user)
            {
                ImGui.PushID(f.Id);
                var avail = ImGui.GetContentRegionAvail().X;
                var y = ImGui.GetCursorPosY();
                var x = ImGui.GetCursorPosX();
                ImGui.SetCursorPosY(y + (rowH - c.M.FontSize) / 2f);
                var nameW = avail - (btnW + c.M.Gap * 0.5f) * 2 - c.M.Gap;
                ImGui.TextUnformatted(Widgets.Ellipsis(f.Name + (f.Id == k.FormatId ? "  (выбран)" : ""), nameW));
                ImGui.SetCursorPos(new Vector2(x + avail - btnW * 2 - c.M.Gap * 0.5f, y));
                if (Widgets.BigButton(c, "Изменить", btnW)) _editor.Start(f, true);
                ImGui.SameLine(0, c.M.Gap * 0.5f);
                if (Widgets.BigButton(c, "Удалить", btnW, danger: true))
                {
                    KeyboardFormatEditor.Delete(f);
                    if (k.FormatId == f.Id && KeyboardData.Formats.All.FirstOrDefault() is { } first)
                        Set(c, k with { FormatId = first.Id, AspectHW = KeyboardRenderer.AspectHW(first, k.Output == KeyboardOutput.VrcChatbox) });
                }
                ImGui.PopID();
            }
        }
        Widgets.Space(c, 0.25f);
        if (Widgets.BigButton(c, "Редактор форматов", c.IsDashboard ? 260 : 210, enabled: current != null))
            _editor.Start(current!, false);
        SmallWrapped(c, "Откроет копию текущего формата: клавиши, ширины, подписи, ряды. Сохраняется как свой формат.");
    }

    void DrawPreview(UiContext c, KeyboardSettings k)
    {
        var format = KeyboardData.Formats.Get(k.FormatId) ?? KeyboardData.Formats.All.FirstOrDefault();
        var langs = KeyboardData.Languages.All;
        var lang = KeyboardData.Languages.Get(k.Language) ?? langs.FirstOrDefault();
        if (!Widgets.BeginPanel(c, "##kpreview"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "ПРЕДПРОСМОТР");
        if (format == null) Widgets.MutedWrapped(c, "Нет формата.");
        else
        {
            var chatbox = KeyboardRenderer.IsChatbox(c.State);
            Widgets.Small(c, $"{format.Name}, {lang?.Name ?? "нет языка"}, {format.WidthU:0.##}u x {KeyboardRenderer.TotalHeightU(format, chatbox):0.##}u");
            Widgets.Space(c, 0.25f);
            var availW = ImGui.GetContentRegionAvail().X;
            var unit = MathF.Floor(availW / format.WidthU);
            var origin = ImGui.GetCursorScreenPos();
            var frame = new KeyboardRenderer.Frame
            {
                Backend = c.Backend,
                State = c.State,
                T = c.T,
                Fonts = c.Fonts,
                Format = format,
                Lang = lang,
                Langs = langs,
                Origin = origin,
                Unit = unit,
                Interactive = false,
                Time = c.Frame.Time,
            };
            _preview.Draw(frame);
            Widgets.EndOverlap(origin + new Vector2(0, KeyboardRenderer.TotalHeightU(format, chatbox) * unit + c.M.Gap * 0.5f));
        }
        Widgets.EndPanel();
    }

    static void DrawErrors(UiContext c)
    {
        var errors = KeyboardData.AllErrors;
        if (!Widgets.BeginPanel(c, "##kerrors"))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "ФАЙЛЫ");
        if (errors.Count == 0) SmallWrapped(c, "Ошибок нет. Файлы перечитываются при изменении, при ошибке остаётся прошлая рабочая версия.");
        else
            foreach (var e in errors)
            {
                var where = e.Line > 0 ? $"{Path.GetFileName(e.File)}, строка {e.Line}" : Path.GetFileName(e.File);
                Widgets.Note(c, c.T.Bad, $"{where}: {e.Message}");
            }
        Widgets.EndPanel();
    }
}
