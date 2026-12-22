using System.Collections.Concurrent;

namespace CodeTime;

/// A moment in Unix seconds, exactly as SQLite stores it. DateTime would round the
/// values written by the macOS app, so conversions happen only for display.
public readonly record struct Instant(double Seconds) : IComparable<Instant>
{
    public static readonly Instant Past = new(double.NegativeInfinity);
    // Year 4001. Anything later is damage, not a date.
    public static readonly Instant Limit = new(64092211200);
    public static Instant Now => new((DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds);
    public static Instant Of(DateTime utc) => new((utc - DateTime.UnixEpoch).TotalSeconds);
    public DateTime Utc => DateTime.UnixEpoch.AddTicks((long)Math.Floor(Seconds * TimeSpan.TicksPerSecond));

    public static Instant operator +(Instant a, double seconds) => new(a.Seconds + seconds);
    public static Instant operator -(Instant a, double seconds) => new(a.Seconds - seconds);
    public static double operator -(Instant a, Instant b) => a.Seconds - b.Seconds;
    public static bool operator <(Instant a, Instant b) => a.Seconds < b.Seconds;
    public static bool operator >(Instant a, Instant b) => a.Seconds > b.Seconds;
    public static bool operator <=(Instant a, Instant b) => a.Seconds <= b.Seconds;
    public static bool operator >=(Instant a, Instant b) => a.Seconds >= b.Seconds;
    public static Instant Min(Instant a, Instant b) => a < b ? a : b;
    public static Instant Max(Instant a, Instant b) => a > b ? a : b;
    public int CompareTo(Instant other) => Seconds.CompareTo(other.Seconds);
}

/// Local calendar days of one time zone.
public sealed class Zone(TimeZoneInfo info)
{
    private static volatile Zone local = new(TimeZoneInfo.Local);
    public static Zone Local => local;
    private readonly ConcurrentDictionary<DateOnly, Instant> starts = new();
    public TimeZoneInfo Info => info;

    /// Picks up a changed system time zone. Returns true when it differs.
    public static bool Refresh()
    {
        TimeZoneInfo.ClearCachedData();
        var current = TimeZoneInfo.Local;
        if (current.Id == local.Info.Id && current.HasSameRules(local.Info)) return false;
        local = new Zone(current);
        return true;
    }

    public DateTime Wall(Instant t)
    {
        var utc = t.Utc;
        return DateTime.SpecifyKind(utc + info.GetUtcOffset(utc), DateTimeKind.Unspecified);
    }

    public DateOnly Day(Instant t) => DateOnly.FromDateTime(Wall(t));
    public DateOnly Today => Day(Instant.Now);

    /// The first moment of a day. Some zones skip midnight when the clocks change.
    public Instant Start(DateOnly day) => starts.GetOrAdd(day, d => First(d.ToDateTime(TimeOnly.MinValue)));

    public Instant At(DateTime wall) => First(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified));

    // The earliest moment whose local clock shows the given time or later.
    private Instant First(DateTime wall)
    {
        if (info.IsAmbiguousTime(wall)) return Instant.Of(wall - info.GetAmbiguousTimeOffsets(wall).Max());
        if (!info.IsInvalidTime(wall)) return Instant.Of(wall - info.GetUtcOffset(wall));
        long low = (wall - TimeSpan.FromHours(27)).Ticks / TimeSpan.TicksPerSecond;
        long high = (wall + TimeSpan.FromHours(27)).Ticks / TimeSpan.TicksPerSecond;
        while (low < high)
        {
            var middle = (low + high) / 2;
            var utc = new DateTime(middle * TimeSpan.TicksPerSecond, DateTimeKind.Utc);
            if (DateTime.SpecifyKind(utc + info.GetUtcOffset(utc), DateTimeKind.Unspecified) >= wall) high = middle; else low = middle + 1;
        }
        return Instant.Of(new DateTime(low * TimeSpan.TicksPerSecond, DateTimeKind.Utc));
    }
}

public sealed record SessionTag(string Id, string Name, int Rgb)
{
    public SessionTag(string name, int rgb) : this(NewId(), name, rgb) { }
    public string Key => Name.Trim().ToLowerInvariant();
    // The macOS app writes identifiers in capitals.
    public static string NewId() => Guid.NewGuid().ToString("D").ToUpperInvariant();
    public static bool ValidId(string id) => Guid.TryParseExact(id, "D", out _);
    public static readonly int[] Colors = [0xef5150, 0xff9200, 0xf5c100, 0x55bc38, 0x00aa98, 0x368aff, 0x9154ec, 0xf158a4];
    public static SessionTag Blank(int count) => new("", Colors[count % Colors.Length]);
}

public sealed record Session
{
    public string Id { get; init; } = SessionTag.NewId();
    public Instant Start { get; init; }
    public Instant? End { get; init; }
    public Instant Checkpoint { get; init; }
    public string Reason { get; init; } = "manual";
    public string? Title { get; init; }
    public string? Notes { get; init; }
    /// Order matters. The first tag owns the time in the project breakdown.
    public IReadOnlyList<SessionTag> Tags { get; init; } = [];
    public SessionTag? Project => Tags.Count > 0 ? Tags[0] : null;

    public Session(Instant start, Instant? end = null)
    {
        Start = start;
        End = end;
        Checkpoint = end ?? start;
    }

    public Session Finish(Instant at, string reason)
    {
        var end = Instant.Max(Start, at);
        return this with { End = end, Checkpoint = end, Reason = reason };
    }

    public Instant? PauseAt(Instant now, double idle, double? limit, bool sleeping)
    {
        var inactive = Math.Min(Math.Max(0, idle), Math.Max(0, now - Start));
        if (limit is { } l && inactive >= l) return now - inactive;
        return sleeping ? now : null;
    }

    public bool Has(string tag) => Tags.Any(t => t.Id == tag);
    public bool Equals(Session? o) => o is not null && Id == o.Id && Start == o.Start && End == o.End && Checkpoint == o.Checkpoint
        && Reason == o.Reason && Title == o.Title && Notes == o.Notes && Tags.SequenceEqual(o.Tags);
    public override int GetHashCode() => HashCode.Combine(Id, Start, End);
}

public static class Clock
{
    public static bool Newer(string tag, string local)
    {
        static int[] Parts(string v) => v.Split('.').Select(p => int.TryParse(p, out var n) && n >= 0 ? n : -1).ToArray();
        int[] a = Parts(tag.StartsWith('v') ? tag[1..] : tag), b = Parts(local);
        if (a.Contains(-1) || b.Contains(-1)) return false;
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int left = i < a.Length ? a[i] : 0, right = i < b.Length ? b[i] : 0;
            if (left != right) return left > right;
        }
        return false;
    }

    public static string Duration(double time, bool seconds = false)
    {
        var t = (long)Math.Max(0, time);
        return seconds ? $"{t / 3600:00}:{t / 60 % 60:00}:{t % 60:00}" : $"{t / 3600}:{t / 60 % 60:00}";
    }
}

public sealed class History
{
    private readonly Dictionary<DateOnly, double> totals = [];
    private readonly Dictionary<DateOnly, int> counts = [];
    public IReadOnlyDictionary<DateOnly, double> Totals => totals;
    public Zone Zone { get; }
    public DateOnly Today { get; }

    public History(IEnumerable<Session> sessions, Instant now, Zone zone)
    {
        Zone = zone;
        Today = zone.Day(now);
        foreach (var s in sessions) Add(s.Start, Instant.Min(s.End ?? now, now));
    }

    private History(History other)
    {
        Zone = other.Zone;
        Today = other.Today;
        totals = new(other.totals);
        counts = new(other.counts);
    }

    public History With(Instant start, Instant end)
    {
        var copy = new History(this);
        copy.Add(start, end);
        return copy;
    }

    public void Add(Instant start, Instant end)
    {
        var cursor = start;
        while (cursor < end)
        {
            var day = Zone.Day(cursor);
            var stop = Instant.Min(Zone.Start(day.AddDays(1)), end);
            if (stop <= cursor) break;
            counts[day] = counts.GetValueOrDefault(day) + 1;
            totals[day] = totals.GetValueOrDefault(day) + (stop - cursor);
            cursor = stop;
        }
    }

    public double this[DateOnly day] => totals.GetValueOrDefault(day);
    public int Sessions(DateOnly day) => counts.GetValueOrDefault(day);
    public DateOnly[] Recent(int count) => Enumerable.Range(1 - count, count).Select(Today.AddDays).ToArray();

    public int Streak
    {
        get
        {
            var n = 0;
            for (var day = this[Today] > 0 ? Today : Today.AddDays(-1); this[day] > 0; day = day.AddDays(-1)) n++;
            return n;
        }
    }

    public bool Same(History o) => Today == o.Today && totals.Count == o.totals.Count && counts.Count == o.counts.Count
        && totals.All(t => o.totals.TryGetValue(t.Key, out var v) && v == t.Value)
        && counts.All(c => o.counts.TryGetValue(c.Key, out var v) && v == c.Value);

    public DayTotal[] Bars(SummaryPeriod period, DateOnly? month = null)
    {
        if (period == SummaryPeriod.Month && month is { } m)
            return new Span(false, m, this).Days.Select(d => new DayTotal(d, this[d])).ToArray();
        if (!period.Monthly()) return Recent(period == SummaryPeriod.Week ? 7 : 30).Select(d => new DayTotal(d, this[d])).ToArray();
        var first = Today.AddDays(1 - Today.Day);
        var count = period == SummaryPeriod.Year ? 12 : 6;
        return Enumerable.Range(1 - count, count).Select(step => first.AddMonths(step))
            .Select(d => new DayTotal(d, new Span(false, d, this).Total)).ToArray();
    }
}

public readonly record struct DayTotal(DateOnly Day, double Seconds);

public enum SummaryPeriod { Week, Month, HalfYear, Year }

public static class SummaryPeriods
{
    public static bool Monthly(this SummaryPeriod p) => p is SummaryPeriod.HalfYear or SummaryPeriod.Year;
    public static string Name(this SummaryPeriod p) => p switch
    {
        SummaryPeriod.Week => "Последние 7 дней",
        SummaryPeriod.Month => "Последние 30 дней",
        SummaryPeriod.HalfYear => "Последние 6 месяцев",
        _ => "Последние 12 месяцев"
    };
    public static string Label(this SummaryPeriod p) => p switch
    {
        SummaryPeriod.Week => "7Д", SummaryPeriod.Month => "1М", SummaryPeriod.HalfYear => "6М", _ => "1Г"
    };
}

/// One calendar month or year with its totals.
public sealed class Span
{
    public bool Yearly { get; }
    public DateOnly First { get; }
    public DateOnly[] Days { get; }
    /// Empty cells before the first day in a grid that starts on Monday.
    public int Offset { get; }
    public int Active { get; }
    public double Total { get; }

    public Span(bool yearly, DateOnly containing, History history)
    {
        Yearly = yearly;
        First = yearly ? new(containing.Year, 1, 1) : new(containing.Year, containing.Month, 1);
        Offset = ((int)First.DayOfWeek + 6) % 7;
        var next = yearly ? First.AddYears(1) : First.AddMonths(1);
        Days = Enumerable.Range(0, next.DayNumber - First.DayNumber).Select(First.AddDays).ToArray();
        foreach (var day in Days)
        {
            var seconds = history[day];
            if (seconds > 0) Active++;
            Total += seconds;
        }
    }

    public DateOnly? Adjacent(int step, History history)
    {
        var target = Yearly ? First.AddYears(step) : First.AddMonths(step);
        return step < 0 || target <= history.Today ? target : null;
    }
}
