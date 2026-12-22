using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace CodeTime;

/// Sessions of one day or of a report, with selection and a context menu.
/// Only visible rows exist, so ten thousand sessions scroll like ten.
public sealed class SessionList : UserControl
{
    private readonly Shell shell;
    private readonly ListBox list;
    private readonly StackPanel bar = new() { Spacing = 6, Margin = new(0, 8, 0, 0) };
    private readonly RowSelection selection = new();
    private IReadOnlyList<ReportRow> rows = [];
    private List<string> available = [];
    private DateOnly? day;
    private IBrush? accent;
    private bool selecting;
    private object? drawn;
    private (TextBlock Text, ReportRow Row)? live;

    private Model Model => shell.Model;
    private Lang L => shell.Model.Language;
    private Palette P => shell.Palette;

    private static readonly ControlTheme container = new(typeof(ListBoxItem))
    {
        Setters =
        {
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ListBoxItem>((item, scope) => new ContentPresenter
            {
                Name = "PART_ContentPresenter", Background = Brushes.Transparent,
                [!ContentPresenter.ContentProperty] = item[!ContentControl.ContentProperty],
                [!ContentPresenter.ContentTemplateProperty] = item[!ContentControl.ContentTemplateProperty]
            }.RegisterInNameScope(scope)))
        }
    };

    public SessionList(Shell shell)
    {
        this.shell = shell;
        list = new ListBox
        {
            Background = Brushes.Transparent, BorderThickness = default, Padding = default, ItemContainerTheme = container,
            ItemTemplate = new FuncDataTemplate<ReportRow>((row, _) => row is null ? null : Row(row))
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space) || list.SelectedItem is not ReportRow row) return;
            e.Handled = true;
            Click(row.Session, e.KeyModifiers);
        };
        Content = Ui.Rows("*,Auto", 0, list, bar);
        bar.IsVisible = false;
    }

    public void Show(IReadOnlyList<ReportRow> rows, DateOnly? day, IBrush? accent)
    {
        if (this.day != day) Finish();
        (this.rows, this.day, this.accent) = (rows, day, accent);
        available = rows.Where(r => r.Session.End is not null).Select(r => r.Session.Id).ToList();
        selection.Keep(available);
        if (available.Count == 0) selecting = false;
        Draw();
    }

    private HashSet<string> Ids => selection.Ids;
    private double Seconds => rows.Where(r => Ids.Contains(r.Session.Id)).Sum(r => r.Session.End!.Value - r.Session.Start);
    // A menu on a selected row acts on the whole selection, on any other row only on that row.
    private HashSet<string> Targets(string id) => Ids.Contains(id) ? [.. Ids] : [id];

    private void Finish()
    {
        selecting = false;
        selection.Clear();
    }

    public bool All()
    {
        if (available.Count == 0) return false;
        selection.All(available);
        selecting = true;
        Draw();
        return true;
    }

    /// Escape leaves the selection first.
    public bool Cancel()
    {
        if (!selecting) return false;
        Finish();
        Draw();
        return true;
    }

    private void Draw()
    {
        // The minute update must not rebuild rows that look the same.
        var look = (string.Join('\n', rows.Select(r => HashCode.Combine(r.Session, r.Session.Title, r.Start, r.Session.End is null ? 0 : r.Seconds, r.Session.Tags.Count > 0 ? r.Session.Tags[0] : null))), string.Join('\n', Ids.Order()), selecting, day, accent, L, P);
        if (!look.Equals(drawn))
        {
            drawn = look;
            live = null;
            var offset = list.Scroll?.Offset ?? default;
            var cursor = list.SelectedIndex;
            list.ItemsSource = rows;
            if (cursor >= 0 && cursor < rows.Count && list.IsKeyboardFocusWithin) list.SelectedIndex = cursor;
            if (list.Scroll is { } scroll) scroll.Offset = offset;
        }
        else if (live is { } current && rows.FirstOrDefault(r => r.Session.End is null) is { } running) live = (current.Text, running);
        Tick();
        bar.IsVisible = selecting;
        bar.Children.Clear();
        if (!selecting) return;
        var delete = Ui.Push(L["Удалить"], () => Delete([.. Ids]), color: P.Danger);
        var edit = Ui.Push(L["Изменить"], Edit);
        delete.IsEnabled = edit.IsEnabled = Ids.Count > 0;
        bar.Children.Add(Ui.Line(8, Ui.Text($"{L["Выбрано"]} {Ids.Count}", weight: FontWeight.SemiBold), Ui.Text(L.Units(Seconds), color: P.Accent), new Gap(), Ui.Link(P, L["Готово"], () => Cancel())));
        bar.Children.Add(Ui.Line(8, delete, new Gap(), edit));
    }

    /// Runs every second while the timer is on.
    public void Tick()
    {
        if (live is { } l) l.Text.Text = Clock.Duration(l.Row.Seconds + Math.Max(0, Instant.Now - (l.Row.Start + l.Row.Seconds)), true);
    }

    private void Edit() => _ = new BatchSheet(shell, [.. Ids], Seconds, () => Cancel()).Present();

    private void Delete(HashSet<string> ids) => shell.Ask(L[ids.Count == 1 ? "Удалить сессию?" : "Удалить выбранные сессии?"] + (ids.Count == 1 ? "" : $" ({ids.Count})"),
        L["Удаляется вся сессия, включая время за пределами выбранного периода. Отмена — Ctrl+Z."], ("Удалить", () => { if (ids.SetEquals(Ids)) Finish(); Model.Delete(ids); }, true));

    private void Click(Session s, KeyModifiers keys)
    {
        if (s.End is null) return;
        bool range = keys.HasFlag(KeyModifiers.Shift), additive = keys.HasFlag(KeyModifiers.Control);
        if (selecting || range || additive)
        {
            selecting = true;
            selection.Select(s.Id, available, range, additive);
            Draw();
        }
        else shell.Edit(s);
    }

    private Control Row(ReportRow row)
    {
        var s = row.Session;
        var active = s.End is null && (day is null || day == Model.Today);
        var end = row.Start + row.Seconds;
        var color = accent ?? (s.Project is { } project ? Palette.Of(project.Rgb) : P.Inactive);
        var title = s.Title ?? s.Project?.Name ?? "";
        var until = active ? L["сейчас"] : day is { } d && Model.Zone.Start(d.AddDays(1)) == end ? "24:00" : L.Date(end, "HH:mm");
        var size = day is null ? 13 : 14;
        var interval = Ui.Digits(L.Date(row.Start, "HH:mm") + " – " + until, size);
        var time = Ui.Digits(L.Units(row.Seconds), size, color: active ? P.Accent : P.Sub);
        if (active)
        {
            live = (time, row);
            Tick();
        }
        var check = selecting ? new Border
        {
            Width = 16, Height = 16, CornerRadius = new(4), BorderThickness = new(1.4), BorderBrush = Ids.Contains(s.Id) ? P.Accent : P.Sub, Background = Ids.Contains(s.Id) ? P.Accent : null,
            Child = Ids.Contains(s.Id) ? new Glyph(Glyph.Check, 11, weight: 3).With(i => Avalonia.Controls.Documents.TextElement.SetForeground(i, P.OnDay)) : null
        } : null;
        Grid content;
        if (day is not null && selecting)
            content = Ui.Spread(8, Ui.Column(3, interval, Ui.Row(5, Ui.Dot(color, 7), Ui.Text(title.Length == 0 ? L["Без тега"] : title, 12, color: P.Sub))), time);
        else
        {
            if (day is null) interval.MinWidth = 98;
            var name = Ui.Text(title, size, FontWeight.Medium);
            content = new Grid { ColumnSpacing = 8, ColumnDefinitions = new("Auto,Auto,Auto,*,Auto,Auto") };
            Control?[] cells = [Ui.Dot(active ? P.Accent : color, day is null ? 9 : 8), day is null ? Ui.Text(L.Date(row.Start, "d MMM yy"), size, FontWeight.Medium, P.Sub).With(t => t.Width = 92) : null, interval, name, time, day is null ? new Glyph(Glyph.Right, 13) { Opacity = 0.6 } : null];
            for (var i = 0; i < cells.Length; i++)
                if (cells[i] is { } cell)
                {
                    Grid.SetColumn(cell, i);
                    content.Children.Add(cell);
                }
        }
        content.VerticalAlignment = VerticalAlignment.Center;
        var box = new Border
        {
            Height = day is null ? 37 : 52, Padding = new(selecting ? 6 : 0, 0, 4, 0), BorderThickness = new(0, 0, 0, 1), BorderBrush = P.Line,
            Background = Ids.Contains(s.Id) ? P.Tint(0.15) : Brushes.Transparent, Child = check is null ? content : new DockPanel { Children = { check.With(c => { c.Margin = new(0, 0, 9, 0); c.VerticalAlignment = VerticalAlignment.Center; }), content } }
        };
        if (s.End is not null) box.Cursor = new(StandardCursorType.Hand);
        AutomationProperties.SetName(box, $"{L.Date(row.Start, "d MMMM")} {interval.Text} {title} {L.Units(row.Seconds)}");
        ToolTip.SetTip(box, s.End is null ? L["Сначала останови таймер"] : s.Title ?? L["Изменить сессию"]);
        box.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && new Rect(box.Bounds.Size).Contains(e.GetPosition(box))) Click(s, e.KeyModifiers);
        };
        box.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            Menu(s).ShowAt(box, true);
        };
        return box;
    }

    private MenuFlyout Menu(Session s)
    {
        var targets = Targets(s.Id);
        var menu = new MenuFlyout();
        MenuItem Item(string text, Action act)
        {
            var item = new MenuItem { Header = L[text] };
            item.Click += (_, _) => act();
            return item;
        }
        if (s.End is not null)
        {
            if (targets.Count > 1) menu.Items.Add(Item("Изменить выбранные", Edit));
            else
            {
                if (Model.CanContinue) menu.Items.Add(Item("Продолжить", () => Model.Resume(s)));
                menu.Items.Add(Item("Изменить сессию", () => shell.Edit(s)));
            }
        }
        var projects = new MenuItem { Header = L["Назначить проект"] };
        foreach (var tag in Model.Tags)
        {
            var item = new MenuItem { Header = Ui.Text(tag.Name), Icon = targets.Count == 1 && s.Project?.Id == tag.Id ? new Glyph(Glyph.Check, 14) : Ui.Dot(Palette.Of(tag.Rgb), 10) };
            item.Click += (_, _) => Model.Assign(tag, targets);
            projects.Items.Add(item);
        }
        if (Model.Tags.Count > 0) projects.Items.Add(new Separator());
        if (targets.Count > 1 || s.Project is not null) projects.Items.Add(Item("Убрать основной", () => Model.Assign(null, targets)));
        projects.Items.Add(Item("Управление тегами…", shell.ManageTags));
        menu.Items.Add(projects);
        if (s.End is null) return menu;
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Ids.Contains(s.Id) ? "Снять выделение" : "Выделить", () =>
        {
            selecting = true;
            selection.Select(s.Id, available, false, true);
            Draw();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(targets.Count > 1 ? "Удалить выбранные" : "Удалить", () => Delete(targets)).With(i => i.Foreground = P.Danger));
        return menu;
    }
}
