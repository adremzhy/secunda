using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Secunda;

public sealed class MainWindow : Window
{
    private readonly Shell shell;
    private Model Model => shell.Model;
    private Lang L => shell.Model.Language;
    private Palette P => shell.Palette;

    private DateOnly? selected;
    private DateOnly month;
    private DateOnly today;
    private SummaryPeriod period;
    private bool linkedMonth, forceYear, narrow;
    private CalendarMode choice = CalendarMode.Month;
    private CalendarFit fit = CalendarFit.Numbered;
    private CalendarMode Mode => fit.Display(choice, forceYear);
    private (Lang, Palette)? look;

    private readonly StackPanel banners = new();
    private readonly TextBlock clock = Ui.Digits("", 66);
    private readonly ContentControl head = new(), status = new(), goal = new(), buttons = new(), listHead = new(), empty = new(), chartHead = new(), calendarHead = new();
    private readonly SessionList list;
    private readonly BarChart chart = new();
    private readonly CalendarSurface calendar = new();
    private Grid body = new();
    private Grid right = new();
    private double todaySeconds;
    private Instant measured;

    public MainWindow(Shell shell)
    {
        this.shell = shell;
        list = new(shell);
        Title = "Secunda";
        Icon = shell.AppIcon;
        (MinWidth, MinHeight) = (832, 610);
        (Width, Height) = (Math.Max(832, Model.Settings.Get("windowWidth", 960.0)), Math.Max(610, Model.Settings.Get("windowHeight", 680.0)));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        period = Enum.TryParse<SummaryPeriod>(Model.Settings.Get("summaryPeriod", ""), out var stored) && Enum.IsDefined(stored) ? stored : SummaryPeriod.Week;
        today = month = Model.Today;
        head.HorizontalContentAlignment = status.HorizontalContentAlignment = goal.HorizontalContentAlignment = buttons.HorizontalContentAlignment = listHead.HorizontalContentAlignment
            = chartHead.HorizontalContentAlignment = calendarHead.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        clock.LetterSpacing = -2;
        calendar.SizeChanged += (_, e) =>
        {
            var value = CalendarFit.For(e.NewSize.Width, e.NewSize.Height);
            if (fit == value && narrow == e.NewSize.Width < 510) return;
            (fit, narrow) = (value, e.NewSize.Width < 510);
            forceYear = false;
            Update();
        };
        SizeChanged += (_, _) => Limit();
        Closing += (_, e) =>
        {
            if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            e.Cancel = true;
            shell.CloseMain();
        };
        Activated += (_, _) => shell.Wake();
        Update();
    }

    public void Remember()
    {
        if (WindowState != WindowState.Normal || Bounds.Width < 1) return;
        Model.Settings.Set("windowWidth", Math.Round(Width));
        Model.Settings.Set("windowHeight", Math.Round(Height));
    }

    // MARK: layout

    private void Build()
    {
        look = (L, P);
        Background = P.Surface;
        TextElement.SetForeground(this, P.Ink);
        foreach (var part in new Control[] { banners, clock, head, status, goal, buttons, listHead, empty, list, chartHead, chart, calendarHead, calendar })
            if (part.Parent is Panel panel) panel.Children.Remove(part); else if (part.Parent is Viewbox box) box.Child = null;
        var title = new Grid
        {
            Height = 52, Children =
            {
                Ui.Row(8, new Glyph(Glyph.Mark, 19, weight: 3.1).With(i => TextElement.SetForeground(i, P.Accent)), Ui.Text("Secunda", 16, FontWeight.SemiBold)).With(r => r.HorizontalAlignment = HorizontalAlignment.Center),
                Ui.Row(8, Ui.Round(P, Glyph.Chart, () => shell.ShowReport(), L["Сводка"]), Ui.Round(P, Glyph.Sliders, shell.ShowSettings, L["Настройки"])).With(r => { r.HorizontalAlignment = HorizontalAlignment.Right; r.Margin = new(0, 0, 18, 0); })
            }
        };
        var timer = Ui.Rows("Auto,*,Auto,*,Auto,*,Auto", 0, head, new Panel(), Ui.Column(0, Ui.Fit(clock), status), new Panel(), goal, new Panel(), buttons);
        (timer.Height, timer.Margin) = (250, new(0, Model.Preferences.Goal ? 12 : 24, 0, 0));
        timer.Height -= Model.Preferences.Goal ? 24 : 48;
        var sidebar = new Border { Background = P.Sidebar, Padding = new(28, 0, 28, 14), Child = Ui.Rows("Auto,Auto,Auto,*", 0, timer, Ui.Rule(P).With(r => r.Margin = new(0, Model.Preferences.Goal ? 12 : 24, 0, 0)), listHead, new Grid { Children = { list, empty } }) };
        right = Ui.Rows("250,1,*", 0, Ui.Rows("26,*", 12, chartHead, chart).With(g => g.Margin = new(0, 18, 0, 4)), Ui.Rule(P), Ui.Rows("27,*", 10, calendarHead, calendar).With(g => g.Margin = new(0, 18, 0, 12)));
        body = new Grid { ColumnDefinitions = new("340,1,*") };
        foreach (var (part, column) in new (Control, int)[] { (sidebar, 0), (Ui.Rule(P, true), 1), (right, 2) })
        {
            Grid.SetColumn(part, column);
            body.Children.Add(part);
        }
        Handle(body, true);
        Handle(right, false);
        Content = Ui.Rows("Auto,Auto,Auto,*", 0, title, Ui.Rule(P), banners, body);
        Limit();
    }

    private double? drag;

    /// A divider that can be dragged. A double click restores the default size.
    private void Handle(Grid grid, bool vertical)
    {
        var mark = new Border { Background = P.Tint(0.65), Opacity = 0, Width = vertical ? 2 : double.NaN, Height = vertical ? double.NaN : 2 };
        var handle = new Border { Background = Brushes.Transparent, Child = mark, Cursor = new(vertical ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth), ZIndex = 1 };
        handle.Tip(L[vertical ? "Ширина панели · Двойной щелчок для сброса" : "Высота графика · Двойной щелчок для сброса"]);
        if (vertical) (handle.Width, handle.Margin) = (11, new(-5, 0)); else (handle.Height, handle.Margin) = (11, new(0, -5));
        if (vertical) Grid.SetColumn(handle, 1); else Grid.SetRow(handle, 1);
        var key = vertical ? "sidebarWidth" : "chartHeight";
        double offset = 0;
        double At(PointerEventArgs e) => vertical ? e.GetPosition(grid).X : e.GetPosition(grid).Y;
        handle.PointerEntered += (_, _) => mark.Opacity = 1;
        handle.PointerExited += (_, _) => mark.Opacity = drag is null ? 0 : 1;
        handle.PointerPressed += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                Model.Settings.Remove(key);
                Limit();
                return;
            }
            drag = vertical ? body.ColumnDefinitions[0].Width.Value : right.RowDefinitions[0].Height.Value;
            offset = At(e) - drag.Value;
            e.Pointer.Capture(handle);
        };
        handle.PointerMoved += (_, e) =>
        {
            if (drag is null) return;
            drag = At(e) - offset;
            Limit(vertical ? drag : null, vertical ? null : drag);
        };
        handle.PointerReleased += (_, _) =>
        {
            if (drag is null) return;
            drag = null;
            mark.Opacity = handle.IsPointerOver ? 1 : 0;
            Model.Settings.Set(key, vertical ? body.ColumnDefinitions[0].Width.Value : right.RowDefinitions[0].Height.Value);
        };
        grid.Children.Add(handle);
    }

    private void Limit(double? sidebar = null, double? height = null)
    {
        if (body.ColumnDefinitions.Count == 0) return;
        var size = ClientSize;
        var limits = new DashboardLimits(size.Width, size.Height - 53);
        var width = limits.Sidebar(sidebar ?? Model.Settings.Get("sidebarWidth", DashboardLimits.InitialSidebar));
        body.ColumnDefinitions[0].Width = new(width);
        right.RowDefinitions[0].Height = new(limits.Chart(height ?? Model.Settings.Get("chartHeight", DashboardLimits.InitialChart)));
        right.Margin = new(Math.Clamp((size.Width - width - 432) / 2, 14, 30), 0);
    }

    // MARK: content

    public void Update()
    {
        if (today != Model.Today)
        {
            if (month == today) month = Model.Today;
            if (selected > Model.Today) selected = null;
            today = Model.Today;
        }
        if (look != (L, P) || goalShown != Model.Preferences.Goal)
        {
            goalShown = Model.Preferences.Goal;
            Build();
        }
        var now = Instant.Now;
        var h = Model.History(now);
        Banners();
        Sidebar(h, now);
        Chart(h);
        Calendar(h);
        Limit();
        Tick();
    }

    private bool goalShown;

    /// Runs every second while the timer is on.
    public void Tick()
    {
        clock.Text = Clock.Duration(todaySeconds + (Model.Live is null ? 0 : Math.Max(0, Instant.Now - measured)), true);
        list.Tick();
    }

    private void Banners()
    {
        banners.Children.Clear();
        void Add(string text, IBrush? color, params Control[] actions) => banners.Children.Add(new Border { Padding = new(18, 8), BorderThickness = new(0, 0, 0, 1), BorderBrush = P.Line, Background = P.Soft, Child = Ui.Spread(8, Ui.Text(text, color: color, wrap: true), actions) });
        if (Model.Warning is { } warning) Add(L[warning], P.Warning, Ui.Push(L["Настройки"], shell.ShowSettings), Ui.Push(L["Закрыть"], () => Model.Warning = null));
        if (Model.Offer is { } copy)
        {
            var stamp = L.Date(copy.Date, "d MMM HH:mm");
            Add(L.Pick($"Найдена резервная копия от {stamp}. Сессий — {copy.Count}.", $"Found a backup from {stamp}. Sessions: {copy.Count}.", $"Hay una copia del {stamp}. Sesiones: {copy.Count}."), null,
                Ui.Push(L["Восстановить"], () => Model.AnswerOffer(true)).Tip(copy.Path), Ui.Push(L["Не сейчас"], () => Model.AnswerOffer(false)));
        }
        if (Model.Recovery is { } s)
        {
            var stamp = L.Date(s.Checkpoint, "d MMM HH:mm:ss");
            Add(L.Pick($"Сессия прервалась. Последняя отметка — {stamp}.", $"Session interrupted. Last checkpoint — {stamp}.", $"Sesión interrumpida. Último registro — {stamp}."), null,
                Ui.Push(L["Исправить"], () => shell.Edit(s)), Ui.Push(L["Принять"], () =>
                {
                    if (s.Start == s.End) { Model.Delete(s.Id); return; }
                    try { Model.SaveEdit(s); } catch (Problem e) { Model.Warning = e.Message; }
                }));
        }
    }

    private void Sidebar(History h, Instant now)
    {
        (todaySeconds, measured) = (h[h.Today], now);
        var live = Model.Live is not null;
        head.Content = Ui.Spread(8, Ui.Text(L["Сегодня"], 23, FontWeight.SemiBold), Ui.Text(L.Date(h.Today, "d MMMM, EEE"), 14, color: P.Sub));
        Control? side = Model.PausedSession() is not null
            ? Ui.Link(P, L["Засчитать простой"], () => Model.CountPause()).Tip(L["Вернуть время с начала паузы и продолжить сессию"])
            : Model.Preferences.Streak && h.Streak > 0 ? Ui.Text(L.Streak(h.Streak), 13, FontWeight.Medium, P.Sub) : null;
        status.Content = Ui.Line(7, Ui.Dot(live ? P.Accent : P.Sub, 8), Ui.Fit(Ui.Text(L[live ? "Таймер запущен" : Model.Paused ? "Автопауза" : "На паузе"], 13, FontWeight.Medium, P.Accent)), new Gap(), side is null ? null : Ui.Fit(side, HorizontalAlignment.Right));
        goal.Content = Model.Preferences.Goal
            ? Ui.Bare(Ui.Goal(P, L, h[h.Today], Model.Preferences.GoalMinutes), () => _ = new GoalSheet(shell).Present()).Tip(L["Изменить цель"]).With(b => { b.Foreground = P.Ink; b.Padding = new(0, 4); }) : null;
        buttons.Content = Ui.Timer(P, L, live, Model.Recovery is null, play => { if (play) Model.Start(); else Model.Stop(); });

        var day = selected ?? h.Today;
        var (from, to) = (Model.Zone.Start(day), Model.Zone.Start(day.AddDays(1)));
        var rows = Model.Sessions.TakeWhile(s => (s.End ?? now) > from).Where(s => s.Start < to).Select(s =>
        {
            var start = Instant.Max(from, s.Start);
            return new ReportRow(s, start, Instant.Min(s.End ?? now, to) - start);
        }).ToList();
        listHead.Content = Ui.Column(4, Ui.Line(8,
            Ui.Fit(Ui.Text(selected is null ? L["Сессии"] : L.Date(day, "d MMMM yyyy"), 20, FontWeight.SemiBold)), new Gap(),
            selected is null ? null : Ui.Link(P, L["Сегодня"], () => Choose(h.Today)),
            Ui.Round(P, Glyph.Plus, () => Add(day), L["Добавить сессию"], 28)),
            selected is null ? null : Ui.Text(L.Units(h[day]), color: P.Accent)).With(c => c.Margin = new(0, 18, 0, 8));
        list.Show(rows, day, null);
        list.IsVisible = rows.Count > 0;
        empty.IsVisible = rows.Count == 0;
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Content = rows.Count > 0 ? null : Ui.Column(9, new Glyph(Glyph.Clock, 28), Ui.Text(L["Нет сессий за этот день"]), selected is null ? Ui.Text(L["Нажми «Старт», чтобы начать."], 13) : null)
            .With(c => { TextElement.SetForeground(c, P.Sub); foreach (var child in c.Children) child.HorizontalAlignment = HorizontalAlignment.Center; });
    }

    private void Add(DateOnly day)
    {
        var from = Model.Zone.Start(day);
        var end = new Instant(Math.Floor(Instant.Min(Instant.Now, from + 13 * 3600).Seconds / 60) * 60);
        shell.Edit(new Session(Instant.Max(from, end - 3600), Instant.Max(from, end)));
    }

    private void Choose(DateOnly day)
    {
        selected = day == Model.Today ? null : day;
        OpenMonth(day);
    }

    private void OpenMonth(DateOnly day)
    {
        month = day;
        if (Mode != CalendarMode.Month) Zoom(CalendarMode.Month); else Update();
    }

    private void FocusMonth(DateOnly day)
    {
        linkedMonth = true;
        OpenMonth(day);
    }

    private void Zoom(CalendarMode mode)
    {
        if (mode != Mode)
        {
            linkedMonth = mode == CalendarMode.Month;
            forceYear = mode == CalendarMode.Year && fit is CalendarFit.ThreeMonths or CalendarFit.ShortWide;
            forceYear &= mode == CalendarMode.Year;
            choice = mode;
        }
        Update();
    }

    private void Chart(History h)
    {
        DateOnly? focus = linkedMonth ? month : null;
        var shown = focus is null ? period : SummaryPeriod.Month;
        var bars = h.Bars(shown, focus);
        chartHead.Content = Ui.Line(6,
            Ui.Fit(Ui.Text(focus is { } f ? Lang.Capital(L.Date(f, "LLLL yyyy")) : L[period.Name()], 19, FontWeight.SemiBold)),
            focus is null ? null : Ui.Bare(new Glyph(Glyph.Close, 13, weight: 2.6), () => { linkedMonth = false; Update(); }).Tip(L["Вернуться к сводке"]).With(b => { b.Foreground = P.Sub; b.Padding = new(4); }),
            new Gap(), Ui.Segmented(P, [.. Enum.GetValues<SummaryPeriod>().Select(x => L[x.Label()])], (int)shown, i =>
            {
                period = (SummaryPeriod)i;
                linkedMonth = false;
                Model.Settings.Set("summaryPeriod", period.ToString());
                Update();
            }, 168), new Gap(), Ui.Fit(Ui.Text(L.Units(bars.Sum(b => b.Seconds)), 17, FontWeight.SemiBold, P.Accent), HorizontalAlignment.Right));
        bool dense = shown == SummaryPeriod.Month, small = shown == SummaryPeriod.Year;
        var format = shown.Monthly() ? "LLL" : dense ? "d" : "EEE";
        var peak = Math.Max(3600, bars.Max(b => b.Seconds));
        chart.Show(P, bars.Select((b, i) =>
        {
            var current = focus is not null ? b.Day == (selected ?? h.Today) : i == bars.Length - 1;
            var label = !dense || i % 5 == 0 && i < bars.Length - 2 || i == bars.Length - 1 ? Lang.Capital(L.Date(b.Day, format).Replace(".", "")) : "";
            var hint = Lang.Capital(L.Date(b.Day, shown.Monthly() ? "LLLL yyyy" : "d MMMM yyyy")) + " · " + L.Units(b.Seconds);
            return new Bar(b.Seconds, label, dense ? "" : Clock.Duration(b.Seconds), hint, current ? P.Accent : b.Seconds == 0 ? P.Inactive : P.Bar, current ? P.Accent : P.Ink,
                b.Day > h.Today ? null : () => { if (shown.Monthly()) FocusMonth(b.Day); else Choose(b.Day); });
        }).ToArray(), peak, dense ? 9 : small ? 21 : 34, dense ? 10 : small ? 11 : 13);
        AutomationProperties.SetName(chart, L["График"]);
    }

    private void Calendar(History h)
    {
        var mode = Mode;
        var yearly = mode == CalendarMode.Year;
        var range = new Span(yearly, month, h);
        var first = mode.FirstMonth(range.First);
        var spans = mode == CalendarMode.Three ? Enumerable.Range(0, 3).Select(i => new Span(false, first.AddMonths(i), h)).ToArray() : [range];
        var title = mode switch
        {
            CalendarMode.Month => Lang.Capital(L.Date(range.First, "LLLL yyyy")),
            CalendarMode.Year => L.Date(range.First, "yyyy"),
            _ => Lang.Capital(L.Date(first, "LLL") + " – " + L.Date(range.First, "LLL yyyy"))
        };
        Button Page(int step)
        {
            var target = range.Adjacent(step, h);
            if (target?.Year < 1970) target = null;
            var button = Ui.Bare(new Glyph(step > 0 ? Glyph.Right : Glyph.Left, 14, weight: 2.4), () =>
            {
                month = yearly ? new[] { h.Today, target!.Value.AddMonths(11) }.Min() : target!.Value;
                Update();
            }).Tip(L[(step > 0 ? "Следующий " : "Предыдущий ") + (yearly ? "год" : "месяц")]);
            (button.IsEnabled, button.Padding, button.Foreground) = (target is not null, new(8, 6), P.Ink);
            if (target is null) button.Opacity = 0.35;
            return button;
        }
        calendarHead.Content = Ui.Line(6, Ui.Fit(Ui.Text(title, 19, FontWeight.SemiBold)), new Border { Background = P.Soft, CornerRadius = new(14), Child = Ui.Row(0, Page(-1), Page(1)) }, new Gap(),
            Ui.Segmented(P, [L["Месяц"], L["3 мес."], L["Год"]], (int)mode, i => Zoom((CalendarMode)i), narrow ? double.NaN : 192), new Gap(),
            Ui.Fit(Ui.Text(L.Summary(spans.Sum(s => s.Active), spans.Sum(s => s.Days.Length), spans.Sum(s => s.Total)), color: P.Sub), HorizontalAlignment.Right));
        calendar.Show(P, L, mode, first, h, selected, FocusMonth, day =>
        {
            selected = day == h.Today ? null : day;
            if (mode != CalendarMode.Three) month = day;
            Update();
        });
        AutomationProperties.SetName(calendar, L["Календарь"] + " " + title);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.KeyModifiers == KeyModifiers.Control)
        {
            if (e.Pressed(Key.Z, PhysicalKey.Z)) { if (Model.CanUndo) Model.Undo(); }
            else if (e.Pressed(Key.A, PhysicalKey.A)) list.All();
            else if (e.Key == Key.OemComma || e.PhysicalKey == PhysicalKey.Comma) shell.ShowSettings();
            else if (e.Pressed(Key.Q, PhysicalKey.Q)) shell.AskQuit();
            else if (e.Pressed(Key.W, PhysicalKey.W)) shell.CloseMain();
            else return;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape) e.Handled = list.Cancel();
    }
}
