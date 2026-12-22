namespace CodeTime;

public enum CalendarMode { Month, Three, Year }

public static class CalendarModes
{
    public static int Months(this CalendarMode mode) => mode switch { CalendarMode.Year => 12, CalendarMode.Three => 3, _ => 1 };
    public static DateOnly FirstMonth(this CalendarMode mode, DateOnly page) => mode == CalendarMode.Three ? page.AddMonths(-2) : page;
}

/// How much of a year fits. The year falls back to three months before it turns into dots.
public enum CalendarFit { Numbered, ShortWide, ThreeMonths, Dots }

public static class CalendarFits
{
    extension(CalendarFit)
    {
        public static CalendarFit For(double width, double height) =>
            width < 492 || height < 155 ? CalendarFit.Dots : width < 600 ? CalendarFit.ThreeMonths : new CalendarGrid(width, height).Numbered ? CalendarFit.Numbered : CalendarFit.ShortWide;
    }

    public static CalendarMode Display(this CalendarFit fit, CalendarMode choice, bool forceYear) =>
        choice == CalendarMode.Year && !forceYear && fit is CalendarFit.ThreeMonths or CalendarFit.ShortWide ? CalendarMode.Three : choice;
}

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// Positions of one, three or twelve months. The same boxes are used for drawing and for clicks.
public sealed class CalendarGrid
{
    public int Columns { get; }
    public double BlockWidth { get; }
    public double BlockHeight { get; }
    public bool Numbered { get; }
    public double CellWidth { get; }
    public double CellHeight { get; }
    public double Header { get; }

    public CalendarGrid(double width, double height, int? weeks = null, int months = 12)
    {
        if (weeks is { } rows)
        {
            (Columns, BlockWidth, BlockHeight, Numbered, Header) = (1, width, height, true, 30);
            (CellWidth, CellHeight) = (width / 7, Math.Max(1, (height - Header) / rows));
            return;
        }
        if (months == 3)
        {
            (Columns, BlockWidth, BlockHeight, Numbered) = (3, width / 3, height, true);
            Header = Math.Min(58, Math.Max(36, height * 0.18));
            (CellWidth, CellHeight) = (Math.Max(1, (BlockWidth - 10) / 7), Math.Max(1, (height - Header - 3) / 6));
            return;
        }
        // Always reserve six weeks so a long month never displaces the next row.
        double Capacity(int count) => Math.Min((width / count - 12) / 7, (height / (12 / count) - 35) / 6);
        Columns = Capacity(3) > Capacity(4) && Capacity(3) >= 18 ? 3 : 4;
        (BlockWidth, BlockHeight) = (width / Columns, height / (12 / Columns));
        Numbered = width >= 492 && Capacity(Columns) >= 18;
        Header = Numbered ? Math.Min(40, BlockHeight - 111) : Math.Min(22, BlockHeight * 0.24);
        CellHeight = Math.Max(1, (BlockHeight - Header - (Numbered ? 3 : 2)) / 6);
        CellWidth = Math.Min(Math.Max(1, (BlockWidth - 10) / 7), CellHeight * (Numbered ? 1.55 : 1.28));
    }

    private (double X, double Y) Origin(int month) => (month % Columns * BlockWidth, month / Columns * BlockHeight);

    public Box Heading(int month)
    {
        var (x, y) = Origin(month);
        return new(x, y, BlockWidth, Header - (Numbered ? 14 : 0));
    }

    /// Slots start on Monday and include the empty cells before the first day.
    public Box Cell(int month, int slot)
    {
        var (x, y) = Origin(month);
        return new(x + (BlockWidth - 7 * CellWidth) / 2 + slot % 7 * CellWidth, y + Header + slot / 7 * CellHeight, CellWidth, CellHeight);
    }
}

/// Limits for the two draggable dividers of the main window.
public readonly record struct DashboardLimits(double Width, double Height)
{
    public const double InitialSidebar = 340, InitialChart = 250;
    public double Sidebar(double value) => Math.Clamp(value, 304, Math.Max(304, Width - 461));
    public double Chart(double value) => Math.Clamp(value, 146, Math.Max(146, Height - 285));
}
