using System.Globalization;
using System.Numerics;
using DesktopVRMirror.Contracts;
using Hexa.NET.ImGui;

namespace DesktopVRMirror.Ui;

// saved window layouts and per-app auto load
public sealed class LayoutsPage
{
    static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    readonly byte[] _nameBuf = new byte[96];

    string NameText()
    {
        var n = Array.IndexOf(_nameBuf, (byte)0);
        return System.Text.Encoding.UTF8.GetString(_nameBuf, 0, n < 0 ? _nameBuf.Length : n).Trim();
    }

    public unsafe void Draw(UiContext c)
    {
        var s = c.State;
        Widgets.Heading(c, "Пресеты");
        Widgets.Space(c, 0.5f);

        if (Widgets.BeginPanel(c, "##lsave"))
        {
            var app = s.CurrentApp;
            Widgets.Dot(c, app != null ? c.T.Good : c.T.TextMuted);
            if (app != null) ImGui.TextUnformatted("Сейчас запущено: " + app.Name);
            else Widgets.Muted(c, "Игра не запущена");
            Widgets.Space(c, 0.5f);

            var btnW = c.IsDashboard ? 260f : 200f;
            var avail = ImGui.GetContentRegionAvail().X;
            ImGui.SetNextItemWidth(avail - btnW - c.M.Gap);
            Widgets.PushFieldHeight(c);
            fixed (byte* p = _nameBuf)
                ImGui.InputTextWithHint("##lname", "Название раскладки", p, (nuint)_nameBuf.Length, ImGuiInputTextFlags.None);
            ImGui.PopStyleVar();
            ImGui.SameLine(0, c.M.Gap);
            var name = NameText();
            if (Widgets.BigButton(c, "Сохранить текущую", btnW, accent: true, enabled: name.Length > 0))
            {
                c.Backend.SaveLayout(name);
                Array.Clear(_nameBuf);
            }
            ImGui.PushFont(c.Fonts.Regular, c.M.SmallSize);
            Widgets.MutedWrapped(c, "Сохраняются включённые мониторы, добавленные окна и их положение. Имя, которое уже есть, перезаписывается.");
            ImGui.PopFont();
        }
        Widgets.EndPanel();

        Widgets.Space(c);
        if (!Widgets.BeginPanel(c, "##llist", 0, ImGui.GetContentRegionAvail().Y))
        {
            Widgets.EndPanel();
            return;
        }
        Widgets.SectionLabel(c, "СОХРАНЁННЫЕ");
        if (s.Layouts.Count == 0) Widgets.MutedWrapped(c, "Пока нет раскладок. Расставьте окна и сохраните их под именем.");
        foreach (var l in s.Layouts) DrawLayout(c, l);
        Widgets.EndPanel();
    }

    static string Plural(int n, string one, string few, string many)
    {
        var m10 = n % 10;
        var m100 = n % 100;
        if (m10 == 1 && m100 != 11) return $"{n} {one}";
        if (m10 is >= 2 and <= 4 && m100 is < 12 or > 14) return $"{n} {few}";
        return $"{n} {many}";
    }

    void DrawLayout(UiContext c, LayoutInfo l)
    {
        var s = c.State;
        ImGui.PushID(l.Name);
        var active = s.ActiveLayout == l.Name;
        var avail = ImGui.GetContentRegionAvail().X;

        Widgets.Bold(c, Widgets.Ellipsis(l.Name, avail - (active ? c.M.Gap * 8 : 0)));
        if (active)
        {
            ImGui.SameLine(0, c.M.Gap * 0.75f);
            Widgets.Badge(c, "активна", c.T.Accent);
        }
        var when = l.SavedAt.ToString("d MMM HH:mm", Ru).Replace(".", "");
        Widgets.Small(c, $"{Plural(l.Monitors, "монитор", "монитора", "мониторов")}, {Plural(l.Windows, "окно", "окна", "окон")}, сохранено {when}");

        var bw = (avail - c.M.Gap * 2) / 3f;
        if (Widgets.BigButton(c, "Загрузить", bw, accent: !active)) c.Backend.LoadLayout(l.Name);
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Сохранить", bw)) c.Backend.SaveLayout(l.Name);
        ImGui.SameLine(0, c.M.Gap);
        if (Widgets.BigButton(c, "Удалить", bw, danger: true)) c.Backend.DeleteLayout(l.Name);

        var app = s.CurrentApp;
        if (app != null)
        {
            var on = l.AutoForApps.Contains(app.AppKey);
            if (Widgets.ToggleRow(c, "##auto", "Загружать при запуске " + app.Name, ref on, null, true, 0, c.M.RowH * 0.8f))
                c.Backend.SetAutoLayout(app.AppKey, on ? l.Name : null);
        }
        if (l.AutoForApps.Count > 0)
            Widgets.Small(c, "Автозагрузка: " + string.Join(", ", l.AutoForApps.Select(k => k == app?.AppKey ? app.Name : k)));
        Widgets.Space(c, 0.6f);
        ImGui.PopID();
    }
}
