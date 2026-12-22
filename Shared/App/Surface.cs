using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;

namespace CodeTime;

/// A drawing with places that can be pointed at, clicked and reached from the keyboard.
/// One control instead of hundreds keeps resizing fast.
public abstract class Surface : Control
{
    protected readonly record struct Spot(Rect Box, string Hint, bool Enabled, Action? Click);
    private readonly List<Spot> spots = [];
    private Size laidOut;
    private int hovered = -1, pressed = -1, focus = -1;
    protected Palette P { get; private set; } = new(true, false);
    protected IReadOnlyList<Spot> Spots { get { Prepare(); return spots; } }
    public event Action<string?>? Hover;

    protected Surface()
    {
        Focusable = true;
        ClipToBounds = true;
        ToolTip.SetPlacement(this, PlacementMode.Pointer);
        ToolTip.SetShowDelay(this, 450);
    }

    protected abstract void Place(Size size, List<Spot> spots);
    protected abstract void Draw(DrawingContext g, Size size);
    /// The place where the keyboard starts.
    protected virtual int Home => 0;
    protected virtual int Vertical => 1;

    protected void Reset(Palette palette)
    {
        P = palette;
        laidOut = default;
        Point(-1);
        InvalidateVisual();
    }

    private void Prepare()
    {
        if (laidOut == Bounds.Size) return;
        laidOut = Bounds.Size;
        spots.Clear();
        Place(laidOut, spots);
        if (focus >= spots.Count) focus = -1;
    }

    protected void Write(DrawingContext g, string text, double size, IBrush color, Rect box, FontWeight weight = FontWeight.Normal)
    {
        if (text.Length == 0) return;
        var label = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this), weight: weight), size, color);
        g.DrawText(label, new(box.Center.X - label.Width / 2, box.Center.Y - label.Height / 2));
    }

    public sealed override void Render(DrawingContext g)
    {
        Prepare();
        g.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        Draw(g, Bounds.Size);
        if (focus >= 0 && IsFocused) g.DrawRectangle(null, new Pen(P.Accent, 1.5), spots[focus].Box.Deflate(1), 4, 4);
    }

    private int At(PointerEventArgs e)
    {
        Prepare();
        var point = e.GetPosition(this);
        return spots.FindIndex(s => s.Box.Contains(point));
    }

    private void Point(int index)
    {
        if (index == hovered) return;
        hovered = index;
        ToolTip.SetIsOpen(this, false);
        ToolTip.SetTip(this, index < 0 ? null : spots[index].Hint);
        Cursor = index >= 0 && spots[index] is { Enabled: true, Click: not null } ? new(StandardCursorType.Hand) : Cursor.Default;
        Hover?.Invoke(index < 0 ? null : spots[index].Hint);
    }

    protected override void OnPointerMoved(PointerEventArgs e) => Point(At(e));
    protected override void OnPointerExited(PointerEventArgs e) => Point(-1);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        focus = -1;
        pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? At(e) : -1;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var index = pressed;
        pressed = -1;
        if (index >= 0 && index == At(e)) Activate(index);
    }

    private void Activate(int index)
    {
        if (spots[index].Enabled) spots[index].Click?.Invoke();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        Prepare();
        if (e.NavigationMethod != NavigationMethod.Pointer && spots.Count > 0) focus = Math.Clamp(Home, 0, spots.Count - 1);
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        focus = -1;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Prepare();
        if (e.KeyModifiers != KeyModifiers.None || spots.Count == 0) return;
        var step = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -Vertical, Key.Down => Vertical, _ => 0 };
        if (step != 0)
        {
            var next = (focus < 0 ? Math.Clamp(Home, 0, spots.Count - 1) - step : focus) + step;
            if (next >= 0 && next < spots.Count && spots[next].Enabled) focus = next;
            if (focus >= 0) Hover?.Invoke(spots[focus].Hint);
            InvalidateVisual();
        }
        else if (e.Key is Key.Enter or Key.Space && focus >= 0) Activate(focus);
        else return;
        e.Handled = true;
    }
}

public sealed record Bar(double Seconds, string Label, string Value, string Hint, IBrush Color, IBrush Ink, Action? Click);

public sealed class BarChart : Surface
{
    private IReadOnlyList<Bar> bars = [];
    private double peak = 1, widest = 34, font = 13;

    /// Leave Value empty in dense charts.
    public void Show(Palette palette, IReadOnlyList<Bar> bars, double peak, double widest, double font)
    {
        (this.bars, this.peak, this.widest, this.font) = (bars, peak, widest, font);
        Reset(palette);
    }

    protected override int Home => bars.Count - 1;
    protected override void Place(Size size, List<Spot> spots)
    {
        var width = size.Width / Math.Max(1, bars.Count);
        for (var i = 0; i < bars.Count; i++) spots.Add(new(new(i * width, 0, width, size.Height), bars[i].Hint, bars[i].Click is not null, bars[i].Click));
    }

    protected override void Draw(DrawingContext g, Size size)
    {
        const double foot = 26;
        var floor = size.Height - foot;
        var head = bars.Any(b => b.Value.Length > 0) ? 22 : 4;
        var plot = Math.Max(4, floor - head);
        for (var i = 0; i < 4; i++) g.FillRectangle(P.Line, new(0, Math.Round(head + plot * i / 3) - (i == 3 ? 1 : 0), size.Width, 1));
        for (var i = 0; i < bars.Count; i++)
        {
            var (bar, box) = (bars[i], Spots[i].Box);
            var height = Math.Max(3, plot * bar.Seconds / peak);
            var width = Math.Min(widest, box.Width * 0.68);
            var radius = Math.Min(5, Math.Min(width, height) / 3);
            g.DrawRectangle(bar.Color, null, new Rect(box.Center.X - width / 2, floor - height, width, height), radius, radius);
            Write(g, bar.Value, font, bar.Ink, new(box.X, floor - height - 21, box.Width, 18), FontWeight.Medium);
            Write(g, bar.Label, font, bar.Ink, new(box.X, floor + 5, box.Width, 18));
        }
    }
}

public sealed class CalendarSurface : Surface
{
    private sealed record Entry(int Month, int Slot, string Label, string Hint, bool Enabled, bool Today, IBrush Ink, IBrush? Fill, Action Click);
    private readonly List<Entry> entries = [];
    private CalendarMode mode;
    private int? weeks;
    private string[] weekdays = [];
    private int home;
    private CalendarGrid grid = new(1, 1);

    protected override int Home => home;
    protected override int Vertical => 7;

    public void Show(Palette p, Lang lang, CalendarMode mode, DateOnly first, History history, DateOnly? selected, Action<DateOnly> chooseMonth, Action<DateOnly> chooseDay)
    {
        this.mode = mode;
        weekdays = lang.Weekdays;
        weeks = null;
        entries.Clear();
        for (var month = 0; month < mode.Months(); month++)
        {
            var span = new Span(false, first.AddMonths(month), history);
            var start = span.First;
            if (mode == CalendarMode.Month) weeks = (span.Offset + span.Days.Length + 6) / 7;
            else
            {
                var title = Lang.Capital(lang.Date(start, mode == CalendarMode.Three ? "LLLL yyyy" : "LLLL"));
                var active = selected ?? history.Today;
                entries.Add(new(month, -1, title, title + " · " + lang.Units(span.Total), start <= history.Today, false, active.Year == start.Year && active.Month == start.Month ? p.Accent : p.Ink, null, () => chooseMonth(start)));
            }
            for (var i = 0; i < span.Days.Length; i++)
            {
                var day = span.Days[i];
                var seconds = history[day];
                var chosen = selected == day;
                if (chosen || selected is null && day == history.Today) home = entries.Count;
                var ink = day > history.Today ? p.Sub : chosen || seconds >= p.DarkDay ? p.OnDay : p.Ink;
                entries.Add(new(month, span.Offset + i, (i + 1).ToString(), $"{lang.Date(day, "d MMMM yyyy")} · {lang.Units(seconds)} · {lang["Сессии"]} {history.Sessions(day)}",
                    day <= history.Today, day == history.Today, ink, chosen ? p.Accent : seconds > 0 ? p.Intensity(seconds) : null, () => chooseDay(day)));
            }
        }
        Reset(p);
    }

    protected override void Place(Size size, List<Spot> spots)
    {
        grid = new(size.Width, size.Height, weeks, mode.Months());
        foreach (var e in entries)
        {
            var box = e.Slot < 0 ? grid.Heading(e.Month) : grid.Cell(e.Month, e.Slot);
            spots.Add(new(new(box.X, box.Y, box.Width, Math.Max(0, box.Height)), e.Hint, e.Enabled, e.Click));
        }
    }

    protected override void Draw(DrawingContext g, Size size)
    {
        var spots = Spots;
        var pitch = Math.Min(grid.CellWidth, grid.CellHeight);
        var yearly = weeks is null;
        var radius = Math.Max(1, grid.Numbered ? Math.Min(yearly ? 30 : 52, pitch - 2) : Math.Min(15, pitch * 0.68)) / 2;
        var font = Math.Min(yearly ? 14 : 20, Math.Max(11, Math.Floor(pitch / 2)));
        if (grid.Numbered)
            for (var month = 0; month < mode.Months(); month++)
                for (var i = 0; i < 7; i++)
                {
                    var cell = grid.Cell(month, i);
                    Write(g, weekdays[i], yearly ? Math.Min(10, Math.Max(8, Math.Floor(grid.CellWidth / 2))) : 14, P.Sub, yearly ? new(cell.X, cell.Y - 14, cell.Width, 14) : new(cell.X, 0, cell.Width, 20), FontWeight.Medium);
                }
        for (var i = 0; i < entries.Count; i++)
        {
            var (e, box) = (entries[i], spots[i].Box);
            if (e.Slot < 0)
            {
                Write(g, e.Label, grid.Numbered && !(mode == CalendarMode.Three && grid.BlockWidth < 174) ? 14 : 12, e.Ink, box, FontWeight.SemiBold);
                continue;
            }
            var opacity = e.Fill is not null ? 1 : grid.Numbered ? yearly || !e.Enabled ? 0 : 0.65 : e.Enabled ? 0.44 : 0.15;
            if (opacity > 0)
                using (g.PushOpacity(opacity)) g.DrawEllipse(e.Fill ?? (grid.Numbered ? P.Intensity(0) : P.Sub), null, box.Center, radius, radius);
            if (e.Today) g.DrawEllipse(null, new Pen(P.Accent, 1.3), box.Center, radius + 0.5, radius + 0.5);
            if (!grid.Numbered) continue;
            using (g.PushOpacity(e.Enabled ? 1 : 0.55)) Write(g, e.Label, font, e.Ink, box, e.Fill is not null || e.Today ? FontWeight.SemiBold : FontWeight.Normal);
        }
    }
}

/// The last 31 days as dots, for the desktop panel.
public sealed class DayDots : Surface
{
    private (DateOnly Day, double Seconds, string Hint)[] days = [];
    public DayDots() => Focusable = false;

    public void Show(Palette p, Lang lang, History history)
    {
        days = history.Recent(31).Select(d => (d, history[d], lang.Date(d, "d MMMM") + " " + lang.Units(history[d]))).ToArray();
        Reset(p);
    }

    protected override void Place(Size size, List<Spot> spots)
    {
        for (var i = 0; i < days.Length; i++) spots.Add(new(new(i % 16 * size.Width / 16, i / 16 * size.Height / 2, size.Width / 16, size.Height / 2), days[i].Hint, false, null));
    }

    protected override void Draw(DrawingContext g, Size size)
    {
        for (var i = 0; i < days.Length; i++)
        {
            var center = Spots[i].Box.Center;
            g.DrawEllipse(P.Intensity(days[i].Seconds), null, center, 5.5, 5.5);
            if (i == days.Length - 1) g.DrawEllipse(null, new Pen(P.Accent, 1.6), center, 8, 8);
        }
    }
}
