namespace CodeTime;

public enum ReportPeriod { All, Week, Month, HalfYear, Year, Custom }

public static class ReportPeriods
{
    public static readonly string[] Names = ["За всё время", "Последние 7 дней", "Последние 30 дней", "Последние 6 месяцев", "Последние 12 месяцев", "Выбрать даты…"];

    public static (Instant Start, Instant End) Bounds(this ReportPeriod period, Instant now, DateOnly from, DateOnly to, Zone zone)
    {
        var today = zone.Day(now);
        var month = today.AddDays(1 - today.Day);
        var start = period switch
        {
            ReportPeriod.All => Instant.Past,
            ReportPeriod.Week => zone.Start(today.AddDays(-6)),
            ReportPeriod.Month => zone.Start(today.AddDays(-29)),
            ReportPeriod.HalfYear => zone.Start(month.AddMonths(-5)),
            ReportPeriod.Year => zone.Start(month.AddMonths(-11)),
            _ => zone.Start(from < to ? from : to)
        };
        var end = period == ReportPeriod.Custom ? Instant.Min(now, zone.Start((from > to ? from : to).AddDays(1))) : now;
        return (Instant.Min(start, end), end);
    }
}

/// Everything, sessions with a tag, or sessions whose project is the tag. A project without an id means untagged.
public readonly record struct TagFilter(TagFilter.Scope Kind, string? Id)
{
    public enum Scope { All, Tag, Project }
    public static readonly TagFilter All = new(Scope.All, null);
    public static TagFilter Tag(string id) => new(Scope.Tag, id);
    public static TagFilter Project(string? id) => new(Scope.Project, id);

    public bool Includes(Session s) => Kind switch
    {
        Scope.All => true,
        Scope.Tag => s.Has(Id!),
        _ => s.Project?.Id == Id
    };
}

public sealed record ProjectTotal(SessionTag? Tag, double Seconds);
/// One bar of the summary chart: a day, a week or a month, cut to the selected period.
public sealed record ReportBar(DateOnly First, DateOnly Last, double Seconds);
public sealed record ReportRow(Session Session, Instant Start, double Seconds);
public enum BarUnit { Day, Week, Month }

public sealed class Report
{
    public List<ReportRow> Rows { get; } = [];
    public List<ProjectTotal> Projects { get; }
    public DayTotal[] Days { get; } = [];
    public List<ReportBar> Bars { get; } = [];
    public BarUnit Unit { get; }
    public double Total { get; }
    public int ActiveDays { get; }
    public double Average => ActiveDays > 0 ? Total / ActiveDays : 0;

    public Report(IEnumerable<Session> sessions, TagFilter filter, ReportPeriod period, Instant now, DateOnly from, DateOnly to, Zone zone)
    {
        var (lower, upper) = period.Bounds(now, from, to, zone);
        var groups = new Dictionary<string, ProjectTotal>();
        var history = new History([], now, zone);
        foreach (var session in sessions)
        {
            Instant start = Instant.Max(lower, session.Start), end = Instant.Min(upper, session.End ?? now);
            if (end <= start || !filter.Includes(session)) continue;
            var duration = end - start;
            // Every session counts once, so the projects always add up to the total.
            var tag = session.Project;
            var key = tag?.Id ?? "";
            groups[key] = new(tag, (groups.TryGetValue(key, out var group) ? group.Seconds : 0) + duration);
            Rows.Add(new(session, start, duration));
            Total += duration;
            history.Add(start, end);
        }
        Projects = [.. groups.Values.OrderByDescending(p => p.Seconds).ThenBy(p => p.Tag?.Name ?? "", StringComparer.Ordinal)];
        ActiveDays = history.Totals.Count;
        if (ActiveDays == 0) return;
        var first = period == ReportPeriod.All ? history.Totals.Keys.Min() : zone.Day(lower);
        var last = period switch
        {
            ReportPeriod.All => history.Totals.Keys.Max(),
            ReportPeriod.Custom => new[] { history.Today, from > to ? from : to }.Min(),
            _ => history.Today
        };
        Days = Enumerable.Range(0, Math.Max(0, last.DayNumber - first.DayNumber) + 1).Select(first.AddDays)
            .Select(d => new DayTotal(d, history[d])).ToArray();
        // Keep the whole period in view: up to a month by day, up to half a year by week.
        Unit = Days.Length <= 31 ? BarUnit.Day : Days.Length <= 186 ? BarUnit.Week : BarUnit.Month;
        var next = DateOnly.MinValue;
        foreach (var (day, seconds) in Days)
        {
            if (Bars.Count == 0 || day >= next)
            {
                Bars.Add(new(day, day, seconds));
                next = Unit switch
                {
                    BarUnit.Day => day.AddDays(1),
                    BarUnit.Week => day.AddDays(7 - ((int)day.DayOfWeek + 6) % 7),
                    _ => day.AddDays(1 - day.Day).AddMonths(1)
                };
            }
            else Bars[^1] = Bars[^1] with { Last = day, Seconds = Bars[^1].Seconds + seconds };
        }
    }
}
