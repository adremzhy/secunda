using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace CodeTime;

/// The summary: totals, a chart that opens like a folder, and the matching sessions.
public sealed class ReportSheet : Sheet
{
    private ReportPeriod period;
    private DateOnly from = Zone.Local.Today.AddDays(-29), to = Zone.Local.Today;
    private TagFilter filter = TagFilter.All;
    private bool byProject;
    // Where a click on a bar came from.
    private readonly Stack<(ReportPeriod, DateOnly, DateOnly)> trail = new();
    private readonly SessionList list;
    private readonly BarChart chart = new();
    private readonly TextBlock caption = Ui.Text("").With(t => { t.HorizontalAlignment = HorizontalAlignment.Right; t.TextAlignment = TextAlignment.Right; });
    private readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private ScrollViewer? scroller;
    private string range = "";
    private object? place;

    public ReportSheet(Shell shell) : base(shell, 700, 720)
    {
        CanResize = true;
        (MinWidth, MinHeight) = (640, 560);
        list = new(shell);
        period = Enum.TryParse<ReportPeriod>(Model.Settings.Get("reportPeriod", ""), out var stored) && Enum.IsDefined(stored) && stored != ReportPeriod.Custom ? stored : ReportPeriod.All;
        chart.Hover += hint => { caption.Text = hint ?? range; caption.FontWeight = hint is null ? FontWeight.Normal : FontWeight.Medium; };
        body.SizeChanged += (_, e) => { if (e.WidthChanged) Refresh(); };
        Closed += (_, _) => Model.ClearReport();
    }

    public void Tick() => list.Tick();

    protected override Control Build()
    {
        if (filter.Id is { } id && Model.Tags.All(t => t.Id != id)) filter = TagFilter.All;
        Detach();
        Fill();
        return Ui.Rows("Auto,Auto,1,*", 14, Heading("Сводка"), Filters(), Ui.Rule(P), body);
    }

    private void Detach()
    {
        foreach (var part in new Control[] { list, chart, caption, body })
            if (part.Parent is Panel panel) panel.Children.Remove(part);
            else if (part.Parent is ContentControl holder) holder.Content = null;
    }

    protected override void Refresh()
    {
        if (filter.Id is { } id && Model.Tags.All(t => t.Id != id)) { Rebuild(); return; }
        Fill();
    }

    private SessionTag? Selected => Model.Tags.FirstOrDefault(t => t.Id == filter.Id);

    private void Choose(ReportPeriod value)
    {
        period = value;
        trail.Clear();
        // Picked dates belong to one visit.
        if (value != ReportPeriod.Custom) Model.Settings.Set("reportPeriod", value.ToString());
        Rebuild();
    }

    private void Pick(TagFilter value)
    {
        filter = value;
        if (value.Kind == TagFilter.Scope.Project) byProject = false;
        Rebuild();
    }

    private Control Filters()
    {
        var tags = new List<(string, TagFilter)> { (L["Все теги"], TagFilter.All), (L["Без тега"], TagFilter.Project(null)) };
        if (filter is { Kind: TagFilter.Scope.Project, Id: not null } && Selected is { } tag) tags.Add(($"{L["Проект"]} · {tag.Name}", filter));
        tags.AddRange(Model.Tags.Select(t => (t.Name, TagFilter.Tag(t.Id))));
        var periods = ReportPeriods.Names.Select((n, i) => (L[n], (ReportPeriod)i)).ToArray();
        return Ui.Column(10, Ui.Equal(18,
            Labeled("Тег", Ui.Spread(6, Ui.Combo([.. tags], filter, Pick, L["Тег"]), Selected is { } chosen ? Ui.Dot(Palette.Of(chosen.Rgb), 11) : null, Ui.Round(P, Glyph.Pencil, Shell.ManageTags, L["Управление тегами…"], 30))),
            Labeled("Период", Ui.Combo(periods, period, Choose, L["Период"]))),
            period == ReportPeriod.Custom ? Ui.Equal(18, Date("С", from, d => { from = d; if (to < d) to = d; }), Date("По", to, d => { to = d; if (from > d) from = d; })) : null);
    }

    private Control Date(string label, DateOnly value, Action<DateOnly> change)
    {
        var picker = new CalendarDatePicker { SelectedDate = value.ToDateTime(TimeOnly.MinValue), SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", FirstDayOfWeek = DayOfWeek.Monday, Width = 160, DisplayDateEnd = Model.Today.ToDateTime(TimeOnly.MinValue) };
        AutomationProperties.SetName(picker, L[label]);
        picker.SelectedDateChanged += (_, _) =>
        {
            if (picker.SelectedDate is not { } date || DateOnly.FromDateTime(date) == value) return;
            change(DateOnly.FromDateTime(date));
            trail.Clear();
            Dispatcher.UIThread.Post(Rebuild);
        };
        return Ui.Row(8, Ui.Text(L[label]), picker);
    }

    private string Span(DateOnly first, DateOnly last) => first == last ? L.Date(first, "d MMMM yyyy") : L.Date(first, "d MMM yy") + " – " + L.Date(last, "d MMM yy");

    private void Fill()
    {
        var data = Model.Report(filter, period, Instant.Now, from, to);
        body.Content = null;
        Detach2();
        Control Metric(string key, string value, string? note = null) => Ui.Column(2, Ui.Text(L[key], 13, color: P.Sub), Ui.Fit(Ui.Text(value, 24, FontWeight.Bold)).With(v => v.Height = 31), Ui.Text(note ?? "", 12, color: P.Sub));
        var metrics = Ui.Equal(16, Metric("Всего времени", L.Units(data.Total)), Metric("Дней занятий", data.ActiveDays.ToString(), $"{L["из"]} {data.Days.Length}"),
            Metric("В среднем за день", data.ActiveDays > 0 ? L.Units(data.Average) : "—", L["Только дни занятий"]),
            Metric("Сессии", data.Rows.Count.ToString(), data.Rows.Count == 0 ? null : $"{L["В среднем"]} {L.Units(data.Total / data.Rows.Count)}"));
        range = byProject ? L["По основному тегу"] : data.Days.Length > 0 ? Span(data.Days[0].Day, data.Days[^1].Day) : "";
        caption.Text = range;
        caption.FontWeight = FontWeight.Normal;
        caption.Foreground = P.Sub;
        var switcher = Ui.Row(14, Ui.Segmented(P, [L["По датам"], L["По проектам"]], byProject ? 1 : 0, i =>
        {
            // One project has nothing to compare. A tag still splits into projects.
            if (i == 1 && filter.Kind == TagFilter.Scope.Project) filter = TagFilter.All;
            byProject = i == 1;
            Rebuild();
        }), trail.Count == 0 ? null : Ui.Link(P, L["Назад"], () => { (period, from, to) = trail.Pop(); Rebuild(); }, Glyph.Left));
        var controls = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { switcher, caption } };
        Grid.SetColumn(caption, 1);
        if (data.Rows.Count == 0)
        {
            var blank = Ui.Column(10, Ui.Text(L["Нет сессий за этот период"], color: P.Sub), filter == TagFilter.All && period == ReportPeriod.All ? null
                : Ui.Link(P, L["Показать всё"], () => { filter = TagFilter.All; Choose(ReportPeriod.All); }).With(b => b.HorizontalAlignment = HorizontalAlignment.Center));
            body.Content = Ui.Rows("Auto,1,Auto,*", 14, metrics, Ui.Rule(P), controls, Center(blank));
            return;
        }
        var title = Ui.Line(8, Ui.Text(L[byProject ? "Проекты" : "Сессии"], 18, FontWeight.Bold), new Gap(), filter.Kind == TagFilter.Scope.Project ? Ui.Link(P, L["Все проекты"], () => { filter = TagFilter.All; byProject = true; Rebuild(); }) : null);
        Chart(data);
        var offset = scroller?.Offset;
        scroller = new ScrollViewer { Content = chart, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Height = 158 };
        // A new selection starts at the latest date, an update stays where it was.
        var spot = (filter, period, from, to, byProject);
        var fresh = !spot.Equals(place);
        // The first pass runs before the window has a size.
        if (body.Bounds.Width > 0) place = spot;
        var view = scroller;
        Dispatcher.UIThread.Post(() =>
        {
            view.UpdateLayout();
            view.Offset = !fresh && offset is { } o ? o : new(byProject ? 0 : Math.Max(0, view.Extent.Width - view.Viewport.Width), 0);
        }, DispatcherPriority.Loaded);
        Control rows = list;
        if (byProject) rows = new ScrollViewer { Content = Ui.Column(0, [.. data.Projects.SelectMany(p => new Control[] { Project(p, data.Total), Ui.Rule(P) })]) };
        else list.Show(data.Rows, null, Selected is { } tag ? Palette.Of(tag.Rgb) : null);
        body.Content = Ui.Rows("Auto,1,Auto,Auto,1,Auto,*", 12, metrics, Ui.Rule(P), controls, scroller, Ui.Rule(P), title, rows);
    }

    private void Detach2()
    {
        foreach (var part in new Control[] { list, chart, caption })
            if (part.Parent is Panel panel) panel.Children.Remove(part);
            else if (part.Parent is ScrollViewer view) view.Content = null;
    }

    private void Drill(ProjectTotal project)
    {
        filter = TagFilter.Project(project.Tag?.Id);
        byProject = false;
        Rebuild();
    }

    private void Chart(Report data)
    {
        var count = Math.Max(1, byProject ? data.Projects.Count : data.Bars.Count);
        var room = body.Bounds.Width > 0 ? body.Bounds.Width : Width - 44;
        var width = Math.Max(byProject ? 90 : 19, room / count);
        chart.Width = Math.Max(room, Math.Floor(width * count));
        var peak = Math.Max(1, byProject ? data.Projects[0].Seconds : data.Bars.Max(b => b.Seconds));
        var numbers = width >= (peak >= 100 * 3600 ? 52 : 34);
        // Label every bar while there is room, then every second, third and so on.
        var step = Math.Max(1, (int)Math.Ceiling(56 / width));
        var accent = Selected is { } tag ? Palette.Of(tag.Rgb) : P.Accent;
        Bar Make(double seconds, string label, string detail, IBrush color, Action? click) => new(seconds, label, numbers ? Clock.Duration(seconds) : "", detail + " · " + L.Units(seconds), seconds > 0 ? color : P.Inactive, P.Ink, click);
        string Name(ProjectTotal p) => p.Tag?.Name ?? L["Без тега"];
        chart.Show(P, byProject
            ? data.Projects.Select(p => Make(p.Seconds, Name(p).Length > 12 ? Name(p)[..11] + "…" : Name(p), Name(p), p.Tag is null ? P.Inactive : Palette.Of(p.Tag.Rgb), () => Drill(p))).ToArray()
            : data.Bars.Select((b, i) => Make(b.Seconds, step == 1 || i % step == step / 2 && i < count - 1 ? Label(b, data) : "", data.Unit == BarUnit.Month ? Lang.Capital(L.Date(b.First, "LLLL yyyy")) : Span(b.First, b.Last), accent, count == 1 ? null : () =>
            {
                trail.Push((period, from, to));
                (period, from, to) = (ReportPeriod.Custom, b.First, b.Last);
                Rebuild();
            })).ToArray(), peak, 66, 12);
        AutomationProperties.SetName(chart, L["График"]);
    }

    private string Label(ReportBar bar, Report data) => data.Unit == BarUnit.Month ? Lang.Capital(L.Date(bar.First, data.Bars.Count > 12 ? "LLL yy" : "LLL"))
        : data.Unit == BarUnit.Day && data.Bars.Count <= 7 ? Lang.Capital(L.Date(bar.First, "EEE")) : L.Date(bar.First, "d MMM");

    private Button Project(ProjectTotal project, double total)
    {
        var name = project.Tag?.Name ?? L["Без тега"];
        var share = (100 * project.Seconds / total).ToString("0.0") + "%";
        return Ui.Bare(Ui.Spread(10, Ui.Row(10, Ui.Dot(project.Tag is null ? P.Inactive : Palette.Of(project.Tag.Rgb), 10), Ui.Text(name).With(t => t.MaxWidth = 360)), Ui.Text(L.Units(project.Seconds), weight: FontWeight.Medium),
            Ui.Digits(share, color: P.Sub).With(t => { t.Width = 58; t.TextAlignment = TextAlignment.Right; }), new Glyph(Glyph.Right, 13)), () => Drill(project), $"{name} {L.Units(project.Seconds)} {share}").With(b => { b.Foreground = P.Ink; b.Height = 36; });
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Control && e.Source is not TextBox)
        {
            if (e.Pressed(Key.Z, PhysicalKey.Z) && Model.CanUndo) { Model.Undo(); e.Handled = true; }
            else if (e.Pressed(Key.A, PhysicalKey.A) && !byProject) e.Handled = list.All();
        }
        else if (e.Key == Key.Escape && list.Cancel()) e.Handled = true;
        base.OnKeyDown(e);
    }
}
