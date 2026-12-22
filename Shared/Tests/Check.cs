using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeTime;

// Mirrors macOS/Tests/Check.swift. Arguments: an optional history file to migrate, or
// "--dump <history> <zone> <now>" to print every total for a comparison with the macOS code.
if (args is ["--dump", var file, var zoneName, var moment]) { Dump.Print(file, zoneName, double.Parse(moment)); return 0; }
var root = Path.Combine(Path.GetTempPath(), "CodeTimeTest-" + Guid.NewGuid());
try
{
    var check = new Check(root);
    check.Texts();
    check.Timer();
    check.Calendar();
    check.Projects();
    check.Groups();
    check.ClockChanges();
    check.Pauses();
    check.PreferencesFile();
    check.Backups();
    check.Rules();
    check.TagChanges();
    check.Resets();
    check.Bars();
    if (args.Length > 0) check.Legacy(args[0]);
    Console.WriteLine($"{check.Count} checks passed");
    return 0;
}
catch (Exception e)
{
    Console.WriteLine(e);
    return 1;
}
finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

sealed class FakeSystem : ISystem
{
    public double? Idle { get; set; } = 0;
    public bool OpensAtLogin { get; private set; }
    public void OpenAtLogin(bool enable) => OpensAtLogin = enable;
    public Machine Machine { get; } = Machine.From("Test", "machine");
    private readonly List<Action> posted = [];
    public void Post(Action action) { lock (posted) posted.Add(action); }
    public void Run() { lock (posted) { foreach (var a in posted) a(); posted.Clear(); } }
}

sealed class Check(string root)
{
    public int Count { get; private set; }

    private void Verify(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        Count++;
        Console.WriteLine("PASS " + label);
    }

    private static bool Fails(Action action)
    {
        try { action(); return false; } catch (Problem) { return true; }
    }

    private string New(string name) => Path.Combine(root, name + "-" + Guid.NewGuid());
    private static Preferences Defaults(string path) => new() { Folder = Path.Combine(path, "Backups") };
    private static Model Open(string path, bool backup = false, FakeSystem? system = null)
    {
        var m = new Model(path, Path.Combine(path, "settings.json"), Defaults(path), system ?? new FakeSystem(), Lang.Ru);
        if (!backup) m.Preferences = m.Preferences with { Backup = false };
        return m;
    }

    private static HashSet<string> Set(params string[] ids) => [.. ids];
    private static readonly Zone zone = Zone.Local;
    private static readonly Zone prague = new(TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague"));
    // Ten in the morning two days ago.
    private static readonly DateOnly day = zone.Today.AddDays(-2);
    private static readonly Instant t = zone.Start(day) + 36000;

    public void Texts()
    {
        var december = new DateOnly(2026, 12, 20);
        Verify(Lang.Ru.Date(december, "EEE") == "Вс" && Lang.En.Date(december, "EEE") == "Sun" && Lang.Es.Date(december, "EEE") == "dom", "weekdays by language");
        Verify(Lang.Ru.Date(december, "d MMMM yyyy") == "20 декабря 2026" && Lang.Capital(Lang.Ru.Date(december, "LLLL yyyy")) == "Декабрь 2026", "Russian month cases");
        Verify(Lang.En.Date(new DateTime(2026, 3, 5, 7, 8, 9), "d MMM yyyy 'at' HH:mm:ss") == "5 Mar 2026 at 07:08:09", "quoted text and padded time");
        Verify(Lang.En.Summary(24, 31, 172800) == "24 of 31 · 48 h" && Lang.En.Units(3720) == "1 h 2 min" && Lang.Ru.Units(30) == "< 1 мин" && Lang.Ru.Units(0) == "0 ч", "time summaries");
        Verify(Lang.Ru.Streak(21) == "21 день подряд" && Lang.Ru.Streak(12) == "12 дней подряд" && Lang.Ru.Streak(3) == "3 дня подряд" && Lang.En.Streak(21) == "21-day streak" && Lang.Es.Streak(3) == "3 días seguidos", "streak plurals");
        Verify(Lang.Preferred(["fr", "es-MX"]) == Lang.Es && Lang.Preferred(["C"]) == Lang.En && Lang.Preferred([]) == Lang.En, "preferred language");
        Verify(Clock.Newer("v1.10", "1.3") && !Clock.Newer("1.3.0", "1.3") && !Clock.Newer("1.1", "1.3") && !Clock.Newer("1.x", "1.3"), "release version comparison");
        Verify(Clock.Duration(3725, true) == "01:02:05" && Clock.Duration(360000) == "100:00", "durations");
    }

    public void Timer()
    {
        var path = New("timer");
        var system = new FakeSystem();
        var m = Open(path, system: system);
        Verify(m.Sessions.Count == 0 && m.Warning is null && m.Language == Lang.Ru, "empty database");
        m.Start(t);
        var id = m.Live?.Id;
        m.Language = Lang.En;
        Verify(m.Live?.Id == id && !m.Preferences.Backup, "switch language during a session");
        m.Start(t + 300);
        Verify(m.Sessions.Count == 1 && m.Live?.Start == t, "double start");
        m.Stop(t + 3600);
        using (var again = Open(path)) Verify(again.Language == Lang.En && again.Sessions.SequenceEqual(m.Sessions) && !again.Preferences.Backup, "settings and history persist");
        m.Stop();
        m.Start(t + 7200);
        m.Stop(t + 8100);
        Verify(new History(m.Sessions, t + 86400, zone)[day] == 4500, "start, stop and resume");
        m.Start(t + 9000);
        m.Check(t + 10000, idle: 899);
        Verify(m.Live is not null, "before the idle threshold");
        m.Check(t + 10015, idle: 914);
        Verify(m.Sessions[0].End == t + 9101 && m.Paused, "idle time deducted");
        m.Start(t + 11000);
        m.Check(t + 11123, sleeping: true, idle: 1);
        Verify(m.Live is null && m.Sessions[0].Reason == "sleep", "sleep");
        m.Preferences = m.Preferences with { Idle = false, Sleep = false };
        m.Start(t + 12000);
        m.Check(t + 13200, sleeping: true, idle: 1000);
        Verify(m.Live is not null, "automatic pause disabled");
        m.Dispose();

        var reopened = Open(path);
        Verify(reopened.Recovery?.End == t + 13200 && reopened.Live is null, "an open session recovers from its checkpoint");
        reopened.SaveEdit(reopened.Recovery!);
        var midnight = zone.Start(day.AddDays(1));
        var cross = new Session(midnight - 1800, midnight + 3600);
        reopened.SaveEdit(cross);
        var h = new History([cross], Instant.Now, zone);
        Verify(h[day] == 1800 && h[day.AddDays(1)] == 3600, "midnight split");
        var active = new History([new Session(midnight - 1800)], midnight, zone);
        Verify(active[day.AddDays(1)] == 0 && active[day] == 1800, "running at midnight");
        Verify(Fails(() => reopened.SaveEdit(new Session(t, t + 2))), "overlap rejected");
        Verify(Fails(() => reopened.SaveEdit(new Session(Instant.Now, Instant.Now + 100))), "future rejected");
        var noted = cross with { Title = "Изучал Си", Notes = "Строки, \"указатели\"\nПроверить malloc 🧪" };
        reopened.SaveEdit(noted);
        using (var updated = Open(path)) Verify(updated.Sessions[0].Equals(noted), "session details persist");
        Verify(Encoding.UTF8.GetString(Archive.Csv([noted])).Contains("\"Изучал Си\",\"Строки, \"\"указатели\"\"\nПроверить malloc 🧪\""), "CSV quoting and multiline notes");
        Verify(JsonNode.Parse(Archive.Json([noted]))![0]!["notes"]!.GetValue<string>() == noted.Notes, "JSON preserves notes");
        var rows = reopened.Sessions;
        Verify(Encoding.UTF8.GetString(Archive.Csv(rows)).Split("\r\n").Length == rows.Count + 2 && JsonNode.Parse(Archive.Json(rows))!.AsArray().Count == rows.Count, "every session is exported");

        reopened.Backup(true);
        reopened.Flush();
        var folder = reopened.BackupFolder;
        var latest = Path.Combine(folder, "Latest.sqlite");
        using (var copy = new Store(latest, true)) Verify(copy.Read().SequenceEqual(rows), "SQLite snapshot");
        reopened.Delete(cross.Id);
        Verify(reopened.Sessions.Count == rows.Count - 1, "delete");
        reopened.Restore(latest);
        Verify(reopened.Sessions.SequenceEqual(rows), "restore after deletion");
        var bad = Path.Combine(root, "corrupt.sqlite");
        File.WriteAllText(bad, "invalid");
        Verify(Fails(() => reopened.Restore(bad)) && reopened.Sessions.SequenceEqual(rows), "an invalid copy leaves the history alone");
        for (var i = 0; i < 40; i++) Archive.Update(reopened.Database, folder, DateTime.Now.AddDays(-i * 32));
        var names = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).ToArray();
        Verify(names.Count(n => n.StartsWith("CodeTime-")) == 42 && names.Any(n => n.StartsWith("Manual-")) && names.All(n => n[0] != '.'), "retention 30 + 12 and manual");
        using (var clean = Open(New("reinstall")))
        {
            clean.Restore(latest);
            Verify(clean.Sessions.SequenceEqual(rows), "restore in a fresh install");
        }
        var broken = New("broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "CodeTime.sqlite"), "corrupt");
        using var damaged = Open(broken);
        Verify(damaged.Warning is not null && damaged.Sessions.Count == 0, "a damaged database is reported");
        damaged.Restore(latest);
        Verify(damaged.Sessions.SequenceEqual(rows) && Directory.GetFiles(broken, "BeforeRestore-*").Length == 1, "a damaged database is set aside and replaced");
        reopened.Dispose();
    }

    public void Calendar()
    {
        foreach (var (month, d, hours) in new[] { (3, 29, 23), (10, 25, 25) })
        {
            var date = new DateOnly(2026, month, d);
            Instant start = prague.Start(date), end = prague.Start(date.AddDays(1));
            Verify(new History([new Session(start, end)], end, prague)[date] == hours * 3600, $"day of {hours} hours");
        }
        var example = Enumerable.Range(0, 24).Select(i => new Session(zone.Start(day.AddDays(-i)), zone.Start(day.AddDays(-i)) + 7200)).ToArray();
        var summary = new History(example, t, zone);
        var days = summary.Recent(31);
        Verify(days.Length == 31 && days.Count(d => summary[d] > 0) == 24 && summary.Streak == 24 && Lang.Ru.Units(days.Sum(d => summary[d])) == "48 ч", "24 of 31 days, 48 hours");

        DateOnly january = new(2024, 1, 1), previous = new(2023, 12, 1);
        var midnight = prague.Start(january);
        var spanning = new History([new Session(midnight - 1800, midnight + 3600)], midnight + 7200, prague);
        foreach (var (period, count) in new[] { (SummaryPeriod.Week, 7), (SummaryPeriod.Month, 30), (SummaryPeriod.HalfYear, 6), (SummaryPeriod.Year, 12) })
        {
            var bars = spanning.Bars(period);
            Verify(bars.Length == count && bars[^1].Seconds == 3600 && bars[^2].Seconds == 1800 && bars.Sum(b => b.Seconds) == 5400, $"split, total and bucket count {period}");
        }
        var leap = new CodeTime.Span(true, january, spanning);
        Verify(leap.Days.Length == 366 && leap.Active == 1 && leap.Total == 3600, "leap year");
        var feb = new CodeTime.Span(false, new(2024, 2, 15), spanning);
        Verify(feb.Days.Length == 29 && feb.Offset == 3, "Monday-based February grid");
        var jan = new CodeTime.Span(false, january, spanning);
        Verify(jan.Adjacent(-1, spanning) == previous && jan.Adjacent(1, spanning) is null && leap.Adjacent(1, spanning) is null, "calendar pages back across January, never into the future");
        var old = new CodeTime.Span(true, previous, spanning);
        Verify(old.Adjacent(1, spanning) == january && leap.Adjacent(-1, spanning) == old.First && old.Total == 1800, "calendar year navigation");
        var december = spanning.Bars(SummaryPeriod.Month, previous);
        Verify(december.Length == 31 && december[0].Day == previous && december[^1].Seconds == 1800, "a selected month excludes time after midnight");
        Verify(spanning.Sessions(january) == 1 && spanning.Sessions(new(2023, 12, 31)) == 1, "session counts across midnight");

        double[] widths = [880, 535, 430, 535, 880];
        var levels = widths.Select(w => CalendarFit.For(w, 500)).ToArray();
        Verify(levels.SequenceEqual([CalendarFit.Numbered, CalendarFit.ThreeMonths, CalendarFit.Dots, CalendarFit.ThreeMonths, CalendarFit.Numbered])
            && levels.Select(l => l.Display(CalendarMode.Year, false)).SequenceEqual([CalendarMode.Year, CalendarMode.Three, CalendarMode.Year, CalendarMode.Three, CalendarMode.Year]), "year to three months to dots and back");
        Verify(levels.All(l => l.Display(CalendarMode.Month, false) == CalendarMode.Month && l.Display(CalendarMode.Three, false) == CalendarMode.Three && l.Display(CalendarMode.Year, true) == CalendarMode.Year), "explicit calendar choices");
        Verify(CalendarFit.For(879, 275).Display(CalendarMode.Year, false) == CalendarMode.Three, "wide short windows prefer three months");
        Verify(widths.Select(w => new CalendarGrid(w, 216, months: 3)).All(l => l.Numbered && l.Cell(2, 41).Bottom <= 216 && l.CellWidth >= 18 && l.Heading(1).Bottom < l.Cell(1, 0).Y), "three month titles and all six weeks fit");
        CalendarGrid small = new(430, 240), large = new(1140, 620), tall = new(530, 770);
        Verify(!small.Numbered && small.Columns == 4 && large.Numbered && large.Columns == 4 && tall.Numbered && tall.Columns == 3, "adaptive annual layouts");
        var layouts = Enumerable.Range(0, 44).SelectMany(i => Enumerable.Range(0, 69).Select(j => new CalendarGrid(425 + i * 25, 215 + j * 10))).ToArray();
        Verify(layouts.All(l => l.CellWidth * 7 <= l.BlockWidth && l.CellHeight * 6 + l.Header <= l.BlockHeight && (!l.Numbered || Math.Min(l.CellWidth, l.CellHeight) >= 18)), "no clipped sixth weeks or crowded numbers while dragging");
        Verify(layouts.All(l => l.Heading(11).Bottom <= l.Cell(11, 0).Y && l.Cell(11, 41).Right <= l.BlockWidth * l.Columns + 1e-6 && l.Cell(11, 41).Bottom <= l.BlockHeight * (12 / l.Columns) + 1e-6), "year headings and dates stay inside their blocks");
        var grid = new CalendarGrid(700, 430, weeks: 5);
        Verify(grid.Cell(0, feb.Offset).X + 50 == 350 && grid.Cell(0, feb.Offset + 28).Y + 40 == 390, "monthly hit areas align with leap dates");
    }

    public void Projects()
    {
        var path = New("projects");
        var m = Open(path);
        SessionTag c = new("Си", 0x00aa98), lib = new("libft", 0x9154ec), push = new("push-swap", 0xef5150);
        var january = new DateOnly(2024, 1, 1);
        var midnight = prague.Start(january);
        Session At(int a, int b, params SessionTag[] tags) => new(midnight + a * 60, midnight + b * 60) { Tags = tags };
        var first = At(-30, 60, lib, c);
        m.SaveEdit(first, [c, lib, push]);
        m.SaveEdit(At(90, 120, lib, c));
        m.SaveEdit(At(180, 240, push, c, lib));
        m.SaveEdit(At(250, 260));
        var rows = m.Sessions;
        var now = prague.Start(january.AddDays(2));
        Report Of(TagFilter filter, ReportPeriod period = ReportPeriod.All) => new(rows, filter, period, now, january, january, prague);
        var all = Of(TagFilter.All);
        Verify(all.Total == 190 * 60 && all.Projects.Sum(p => p.Seconds) == all.Total, "primary totals never double count");
        Verify(all.Projects.Select(p => p.Seconds).SequenceEqual([7200.0, 3600, 600]), "project order and untagged");
        var detail = Of(TagFilter.Project(lib.Id));
        Verify(detail.Rows.Count == 2 && detail.ActiveDays == 2 && detail.Average == 3600 && detail.Days.Select(d => d.Seconds).SequenceEqual([1800.0, 5400]), "project drill-down across midnight");
        Verify(Of(TagFilter.Tag(lib.Id)).Total == 10800 && Of(TagFilter.Tag(c.Id)).Total == 10800, "secondary tag search");
        Verify(Of(TagFilter.Project(null)).Total == 600, "untagged filter");
        Verify(Of(TagFilter.Project(lib.Id), ReportPeriod.Custom).Total == 5400, "custom interval clips overnight sessions");
        Verify(Of(TagFilter.Tag("missing")) is { Average: 0, Days.Length: 0, Bars.Count: 0 }, "empty selection");
        Verify(Of(TagFilter.All, ReportPeriod.Week).Days.Length == 7 && Of(TagFilter.All, ReportPeriod.Month).Days.Length == 30, "day chart includes gaps");
        Verify(Encoding.UTF8.GetString(Archive.Csv(rows)).Contains("\"libft\",\"libft; Си\""), "CSV primary and secondary tags");
        Verify(Encoding.UTF8.GetString(Archive.Json(rows)).Contains("push-swap"), "JSON includes projects");
        Verify(Fails(() => m.SaveEdit(first, [c, lib, push, new SessionTag(" LIBFT ", 0)])) && m.Sessions.SequenceEqual(rows), "duplicate name rejected");
        var renamed = lib with { Name = "Libft updated", Rgb = 0xffac20 };
        var refused = Fails(() => m.SaveEdit(At(10, 20, renamed), [renamed, c, push]));
        using (var disk = new Store(m.Database, true)) Verify(refused && disk.Read().SequenceEqual(rows), "an overlap rolls back tag changes");
        m.SaveEdit(first, [renamed, c, push]);
        using var updated = Open(path);
        Verify(updated.Sessions.Count(s => s.Tags.Contains(renamed)) == 3, "rename and color updated everywhere");
        updated.SaveEdit(first with { Tags = [c, renamed] });
        Verify(updated.Sessions[^1].Project == c, "switch the primary project");
        updated.Backup(true);
        updated.Flush();
        using var copy = Open(New("restored"));
        copy.Restore(Path.Combine(updated.BackupFolder, "Latest.sqlite"));
        Verify(copy.Tags.SequenceEqual(updated.Tags) && copy.Sessions.SequenceEqual(updated.Sessions), "restore tags, colors and order");
        copy.Delete(first.Id);
        Verify(copy.Sessions.Count == 3 && copy.Tags.Count == 3, "deletion keeps reusable tags");
        var running = new Report([new Session(midnight)], TagFilter.All, ReportPeriod.All, midnight + 30, january, january, prague);
        Verify(running.Total == 30 && running.ActiveDays == 1, "live time in a report");
        m.Dispose();
    }

    public void Groups()
    {
        var path = New("group");
        var m = Open(path);
        SessionTag a = new("libft", 0x5447cc), b = new("42", 0xff0022), c = new("push-swap", 0x26ac88);
        for (var i = 0; i < 4; i++) m.SaveEdit(new Session(t + i * 600, t + i * 600 + 300) { Tags = [a, b], Title = "item" + i, Notes = "private" }, [a, b, c]);
        var later = t + 3600;
        double Total() => m.Report(TagFilter.All, ReportPeriod.All, later, day, day).Total;
        Verify(Total() == 1200 && m.TodaySeconds(later) == 1200, "warm history and report");
        var original = m.Sessions;
        var order = original.Select(s => s.Id).ToArray();
        var selection = new RowSelection();
        selection.Select(order[1], order, false, false);
        selection.Select(order[3], order, true, false);
        Verify(selection.Ids.SetEquals(order[1..4]), "shift selection includes both ends");
        selection.Select(order[2], order, false, true);
        Verify(selection.Ids.SetEquals([order[1], order[3]]), "toggle an individual row");
        Verify(new SessionPatch().Apply(original[0]).Equals(original[0]), "the default edit changes nothing");
        m.Apply(new() { Project = c, NotesAction = FieldAction.Append, Notes = "next" }, selection.Ids, m.Tags);
        Verify(m.Sessions[0].Equals(original[0]) && m.Sessions[2].Equals(original[2]), "unselected sessions untouched");
        var updated = m.Sessions[1];
        Verify(updated.Tags.SequenceEqual([c, a, b]) && updated.Notes == "private\nnext" && updated.Title == original[1].Title, "group project and append");
        Verify(updated.Start == original[1].Start && updated.End == original[1].End && updated.Checkpoint == original[1].Checkpoint, "times unchanged");
        Verify(new SessionPatch { TagAction = TagAction.Remove, Tags = [a] }.Apply(updated).Tags.SequenceEqual([c, b]), "remove a tag");
        Verify(new SessionPatch { TagAction = TagAction.Add, Tags = [a] }.Apply(updated).Tags.SequenceEqual([c, a, b]), "adding avoids duplicates");
        var replaced = new SessionPatch { TagAction = TagAction.Replace, Tags = [a], TitleAction = FieldAction.Clear }.Apply(updated);
        Verify(replaced.Tags.SequenceEqual([a]) && replaced.Title is null, "replace tags and clear the title");
        using (var store = new Store(m.Database))
        {
            Session one = m.Sessions[0] with { Title = "Only first", Notes = null }, two = m.Sessions[1] with { Title = null, Notes = "Only second" };
            store.Batch([one, two]);
            var stored = store.Read();
            Verify(stored[0].Equals(one) && stored[1].Equals(two), "empty fields do not leak between rows");
            Verify(Fails(() => store.Batch([m.Sessions[0], two with { End = one.Start + 10 }])) && store.Read().SequenceEqual(stored), "a group with an overlap changes nothing");
            store.Batch(m.Sessions.Take(2));
        }
        var expected = m.Sessions;
        m.Delete(selection.Ids);
        Verify(Total() == 600 && m.TodaySeconds(later) == 600, "deletion refreshes reports at once");
        Verify(m.Sessions.Count == 2 && m.CanUndo, "group deletion");
        m.Undo();
        Verify(m.Sessions.SequenceEqual(expected) && m.CanUndo, "one undo restores the group");
        m.Undo();
        Verify(m.Sessions.SequenceEqual(original) && !m.CanUndo, "the second undo reverts the group edit");
        m.SaveEdit(original[2] with { Title = "Renamed" });
        m.Undo();
        Verify(m.Sessions.SequenceEqual(original) && !m.CanUndo, "undo a single edit");
        m.Delete(order[0]);
        var conflict = original[0] with { Id = SessionTag.NewId() };
        m.SaveEdit(conflict);
        m.Undo();
        Verify(m.CanUndo && m.Warning is not null && m.Sessions[0].Id == conflict.Id, "undo cannot overwrite a new session");
        var portable = Path.Combine(path, "transfer.sqlite");
        m.Transfer(portable);
        using (var copy = Open(New("other")))
        {
            copy.Restore(portable);
            Verify(copy.Sessions.SequenceEqual(m.Sessions) && copy.Tags.SequenceEqual(m.Tags), "a transfer file includes tags and notes");
        }
        var tick = t + 5000;
        m.Automatic(Trigger.Login, tick);
        Verify(m.Live is null, "automatic start is opt-in");
        var asked = 0;
        m.Choose += () => asked++;
        m.Preferences = m.Preferences with { Mode = StartMode.Ask };
        m.Start(tick);
        Verify(m.Choosing && m.Live is null && asked == 1, "ask before starting");
        m.Choosing = false;
        m.Preferences = m.Preferences with { OnLogin = true, OnWake = true, OnUnlock = true, AutomaticProject = c.Id };
        m.Automatic(Trigger.Login, tick);
        Verify(m.TodaySeconds(tick + 15) == 1215 && m.History(tick + 30).Same(new History(m.Sessions, tick + 30, zone)), "running time is added once");
        Verify(m.Live?.Project == c, "login project");
        var id = m.Live?.Id;
        m.Automatic(Trigger.Wake, tick);
        Verify(m.Live?.Id == id, "ignore a duplicate wake");
        m.Stop(tick + 30);
        m.Automatic(Trigger.Unlock, tick + 60);
        Verify(m.TodaySeconds(tick + 75) == 1245 && m.Live?.Project == c, "unlock starts a new session");
        m.Stop(tick + 90);
        m.Automatic(Trigger.Wake, tick + 120);
        Verify(m.Live is not null, "wake starts a session");
        m.Stop(tick + 150);
        m.Preferences = m.Preferences with { Mode = StartMode.Last };
        m.Start(tick + 180);
        Verify(m.TodaySeconds(tick + 195) == 1305 && m.Live?.Project == c, "manual start with the last project");
        m.Stop(tick + 210);
        using var again = Open(path);
        Verify(again.Preferences == m.Preferences, "preferences persist");
        m.Dispose();
    }

    // Midnight does not exist on these days. The clocks jump from 00:00 to 01:00.
    public void ClockChanges()
    {
        foreach (var (name, month, d) in new[] { ("America/Santiago", 9, 6), ("Africa/Cairo", 4, 24), ("America/Havana", 3, 8), ("Asia/Beirut", 3, 29) })
        {
            var z = new Zone(TimeZoneInfo.FindSystemTimeZoneById(name));
            var date = new DateOnly(2026, month, d);
            Verify(z.Wall(z.Start(date)).Hour == 1 && z.Day(z.Start(date) - 1) == date.AddDays(-1), $"{name} skips midnight");
            foreach (var offset in new[] { 0, 3 })
            {
                var now = z.At(date.AddDays(offset).ToDateTime(new(14, 0)));
                var rows = Enumerable.Range(0, 7).Select(i => z.At(date.AddDays(offset - i).ToDateTime(new(12, 0)))).Select(s => new Session(s, s + 3600)).ToArray();
                var h = new History(rows, now, z);
                Verify(h.Recent(7).Sum(x => h[x]) == 7 * 3600 && h.Streak == 7, $"{name} week and streak {offset} days after the change");
                var report = new Report(rows, TagFilter.All, ReportPeriod.Week, now, date, date, z);
                Verify(report.Days.Length == 7 && report.Days[^1].Day == h.Today && report.Days.All(x => x.Seconds == 3600), $"{name} weekly report {offset} days after the change");
            }
        }
        var havana = new Zone(TimeZoneInfo.FindSystemTimeZoneById("America/Havana"));
        var twice = new DateOnly(2025, 11, 2);
        Verify(havana.Start(twice.AddDays(1)) - havana.Start(twice) == 25 * 3600 && havana.Day(havana.Start(twice) - 1) == twice.AddDays(-1), "a repeated midnight belongs to one day");
    }

    public void Pauses()
    {
        var path = New("pause");
        var system = new FakeSystem();
        var m = Open(path, system: system);
        SessionTag a = new("libft", 0x5447cc), b = new("42", 0xff0022);
        m.Preferences = m.Preferences with { OnWake = true };
        m.Automatic(Trigger.Wake, t);
        m.Check(t + 900, idle: 8000);
        Verify(m.Sessions.Count == 0 && m.Live is null && m.Warning is null, "an automatic start nobody used leaves no session");
        var first = new Session(t + 1000, t + 1600) { Tags = [a, b], Title = "Title", Notes = "Notes" };
        m.SaveEdit(first, [a, b]);
        m.Resume(first, t + 2000);
        Verify(m.Live is { Title: null, Notes: null } live && live.Tags.SequenceEqual([a, b]), "continue copies tags only");
        var reminders = 0;
        m.Returned += _ => reminders++;
        m.Check(t + 4000, idle: 1000);
        Verify(m.Sessions[0].End == t + 3000 && m.PausedSession(t + 4000) is not null && m.AwaitsReturn, "an idle pause can be counted");
        m.CheckReturn(700, t + 4100);
        m.Locked = true;
        m.CheckReturn(1, t + 4100);
        Verify(reminders == 0, "no reminder while away or locked");
        m.Locked = false;
        m.CheckReturn(1, t + 4200);
        m.CheckReturn(1, t + 4210);
        Verify(reminders == 1 && !m.AwaitsReturn, "one reminder on return");
        m.CountPause(t + 4200);
        Verify(m.Live?.Start == t + 2000 && m.Live.Tags.SequenceEqual([a, b]) && m.Sessions.Count == 2, "counting the time away reopens the session");
        m.Check(t + 4300, locking: true, idle: 1);
        Verify(m.Live is not null, "pause on lock is opt-in");
        m.Preferences = m.Preferences with { Lock = true };
        m.Check(t + 4400, locking: true, idle: 1);
        Verify(m.Live is null && m.Sessions[0].End == t + 4400 && m.Sessions[0].Reason == "sleep", "pause on lock");
        Verify(m.PausedSession(t + 4400 + 13 * 3600) is null, "old pauses are not offered");
        m.Begin(t + 5000, null);
        system.Idle = null;
        m.Check(t + 5100);
        Verify(m.Live is not null, "unknown idle time never pauses");
        m.Dispose();
        var crashed = Open(path);
        var shown = 0;
        crashed.Reveal += () => shown++;
        crashed.Start(t + 6000);
        crashed.Resume(null, t + 6000);
        Verify(crashed.Recovery is not null && crashed.Live is null && shown == 2, "start after a crash opens the window");
        crashed.SaveEdit(crashed.Recovery!);
        Verify(!crashed.CanUndo && crashed.Recovery is null, "accepting a recovery is final");
        crashed.Begin(t + 7000, null);
        crashed.Dispose();
        using var empty = Open(path);
        Verify(empty.Recovery is null && empty.Live is null && empty.Sessions.Count == 3, "a crash right after start leaves nothing to confirm");
    }

    public void PreferencesFile()
    {
        var defaults = Defaults(root);
        foreach (var theme in Enum.GetValues<Scheme>()) Verify(Preferences.Read((defaults with { Theme = theme }).Write(), defaults).Theme == theme, $"appearance round trip {theme}");
        var json = (defaults with { IdleMinutes = 40, Goal = true, GoalMinutes = 90, HotKey = new(Keys.Ctrl | Keys.Super, "F5") }).Write();
        json.Remove("streak");
        json["tray"] = "unexpected";
        json["mode"] = "future";
        json["theme"] = 77;
        json["automaticProject"] = null;
        var read = Preferences.Read(json, defaults);
        Verify(read is { IdleMinutes: 40, Goal: true, GoalMinutes: 90, Mode: StartMode.None, Tray: true, Streak: true, Theme: Scheme.System, AutomaticProject: "last" } && read.HotKey.Label == "Ctrl+Super+F5", "settings survive missing and unknown values");
        Verify(HotKey.Default.Label == "Ctrl+Alt+Shift+T" && HotKey.Parse("T") is null && HotKey.Parse("Ctrl+") is null && HotKey.Parse("What+T") is null, "shortcut labels");
        var file = New("settings") + ".json";
        Directory.CreateDirectory(root);
        File.WriteAllText(file, "{ broken");
        var settings = new Settings(file);
        settings.Set("sidebarWidth", 320.5);
        Verify(new Settings(file).Get("sidebarWidth", 0.0) == 320.5 && new Settings(file).Get("missing", "x") == "x", "a damaged settings file is replaced");
        settings.Set("whole", 300);
        Verify(new Settings(file).Get("whole", 0.0) == 300, "whole numbers read as sizes");
    }

    public void Backups()
    {
        var shared = New("shared");
        var now = DateTime.Now;
        string Make(int count)
        {
            var url = Path.Combine(root, $"source-{Guid.NewGuid()}.sqlite");
            var start = Instant.Now - 900000;
            using var store = new Store(url);
            store.Batch(Enumerable.Range(0, count).Select(i => new Session(start + i * 1000, start + i * 1000 + 500)), inserting: true);
            return url;
        }
        var one = Archive.Folder(shared, "PC: one/two", "aaaa");
        string full = Make(50), nearly = Make(40), empty = Make(0);
        Archive.Update(full, one, now);
        Verify(Path.GetFileName(one) == "PC  one two-aaaa" && Archive.Folder(shared, "Renamed", "aaaa") == one, "the folder survives a renamed computer");
        var two = Archive.Folder(shared, "Other", "bbbb");
        Archive.Update(nearly, two, now);
        static int Size(string file) { using var s = new Store(file, true); return s.Count(); }
        static int Latest(string folder) => Size(Path.Combine(folder, "Latest.sqlite"));
        Verify(Latest(one) == 50 && Latest(two) == 40, "two computers keep separate copies");
        Archive.Update(nearly, one, now);
        string[] Kept() => Directory.GetFiles(one, "Kept-*");
        Verify(Kept().Length == 0 && Latest(one) == 40, "ordinary deletions rotate normally");
        Archive.Update(empty, one, now);
        Archive.Update(empty, one, now.AddMinutes(1));
        Verify(Kept().Length == 1 && Size(Kept()[0]) == 40 && Latest(one) == 0, "a sudden drop keeps the previous copy");
        Verify(Archive.Newest(shared, one)?.Count == 40 && Archive.Newest(shared, Path.Combine(shared, "New-cccc"))?.Count == 40, "offer the newest copy that has sessions");
        Verify(Archive.Newest(Path.Combine(root, "missing"), Path.Combine(root, "missing", "x")) is null, "nothing to offer");

        var system = new FakeSystem();
        var path = New("offer");
        var folder = Path.Combine(path, "Backups");
        Archive.Update(nearly, Archive.Folder(folder, "Old", "dddd"));
        using var m = Open(path, true, system);
        m.FindBackup();
        m.Flush();
        system.Run();
        Verify(m.Offer?.Count == 40, "a new installation offers the old copy");
        m.AnswerOffer(true);
        Verify(m.Sessions.Count == 40 && m.Offer is null && m.Warning is null, "accepting the offer restores it");
        m.Backup(true);
        Verify(m.BackupStatus == "Сохраняю…", "backup status while saving");
        m.Flush();
        system.Run();
        Verify(m.BackupStatus.StartsWith("Сохранено "), "backup status when done");
        m.Preferences = m.Preferences with { Folder = "/dev/null/unplugged" };
        m.Flush();
        system.Run();
        Verify(m.BackupStatus.StartsWith("Ошибка копирования"), "backup status after a failure");
    }

    public void Rules()
    {
        var random = new Random(42);
        using (var store = new Store(Path.Combine(root, "rules.sqlite")))
        {
            var rows = new List<Session>();
            int accepted = 0, rejected = 0;
            var same = true;
            for (var i = 0; i < 1500; i++)
            {
                var start = new Instant(1_700_000_000 + random.Next(400));
                var candidate = new Session(start, start + random.Next(6));
                if (rows.Count > 0 && random.Next(3) == 0) candidate = candidate with { Id = rows[random.Next(rows.Count)].Id };
                var others = rows.Where(r => r.Id != candidate.Id).ToList();
                var clash = others.Any(o => o.End > candidate.Start && o.Start < candidate.End);
                var failed = Fails(() => store.Save(candidate));
                same &= failed == clash;
                if (failed) { rejected++; continue; }
                accepted++;
                rows = [.. others, candidate];
            }
            Verify(same && store.Read().Count == rows.Count && accepted > 100 && rejected > 100, "overlap rule matches a full scan on 1500 random edits");
            var end = rows.Max(r => r.End!.Value);
            var blocked = Fails(() => store.Save(new Session(end - 1)));
            store.Save(new Session(end));
            Verify(blocked && Fails(() => store.Save(new Session(end + 5, end + 9))), "a running session follows the same rule");
        }
        var future = Path.Combine(root, "future.sqlite");
        new Store(future).Dispose();
        var bytes = File.ReadAllBytes(future);
        bytes[63] = 9; // user_version in the SQLite header
        File.WriteAllBytes(future, bytes);
        Verify(Fails(() => new Store(future, true).Dispose()) && Fails(() => new Store(future).Dispose()) && File.ReadAllBytes(future).SequenceEqual(bytes), "a newer database is left untouched");
        var tag = new SessionTag("tag", 1);
        var many = Enumerable.Range(0, 10000).Select(i => new Session(new(1_600_000_000 + i * 1000.0), new(1_600_000_500 + i * 1000.0)) { Tags = [tag] }).ToList();
        using var large = new Store(Path.Combine(root, "large.sqlite"));
        large.Batch(many, inserting: true, catalog: [tag]);
        using var target = new Store(Path.Combine(root, "target.sqlite"));
        var clock = Stopwatch.StartNew();
        target.Restore(large.Path);
        Console.WriteLine($"     restore of 10000 sessions {clock.Elapsed.TotalSeconds:0.00} s");
        Verify(target.Read().SequenceEqual(Enumerable.Reverse(many)) && clock.Elapsed.TotalSeconds < 5, "a large history restores in full");
    }

    public void TagChanges()
    {
        var m = Open(New("tags"));
        SessionTag a = new("A", 1), b = new("B", 2), c = new("C", 3), d = new("D", 4);
        var start = Instant.Now - 90000;
        SessionTag[][] sets = [[a, b, c, d], [b], [c, a], [b, c], []];
        for (var i = 0; i < 5; i++) m.SaveEdit(new Session(start + i * 1000, start + i * 1000 + 600) { Tags = sets[i] }, [a, b, c, d]);
        m.Begin(start + 6000, b);
        m.Preferences = m.Preferences with { AutomaticProject = b.Id };
        var before = m.Sessions;
        string[] Names() => m.Sessions.Select(s => string.Concat(s.Tags.Select(x => x.Name))).ToArray();
        Verify(Names().SequenceEqual(["B", "", "BC", "CA", "B", "ABCD"]), "tags before");
        m.DeleteTag(b.Id);
        Verify(Names().SequenceEqual(["", "", "C", "CA", "", "ACD"]) && m.Tags.Select(x => x.Name).SequenceEqual(["A", "C", "D"]) && m.Warning is null, "deleting a tag closes the gaps");
        Verify(m.Sessions.Select(s => (s.Start, s.End)).SequenceEqual(before.Select(s => (s.Start, s.End))), "deleting a tag keeps sessions and time");
        Verify(m.Preferences.AutomaticProject == "none" && m.CanUndoTag, "automatic start forgets a deleted project");
        using (var store = new Store(m.Database, true)) store.Check();
        m.Undo();
        Verify(m.Sessions.SequenceEqual(before) && m.Tags.SequenceEqual([a, b, c, d]) && m.Preferences.AutomaticProject == b.Id, "undo restores the tag everywhere");
        m.DeleteTag(b.Id);
        m.Assign(d, Set(m.Live!.Id));
        m.Undo();
        Verify(m.Live!.Tags.SequenceEqual([d]) && m.Sessions[2].Tags.SequenceEqual([b, c]), "undo keeps newer choices");
        m.SaveTag(a with { Name = "  Renamed ", Rgb = 9 });
        Verify(m.Sessions.Count(s => s.Tags.Any(x => x is { Name: "Renamed", Rgb: 9 })) == 2, "rename applies everywhere");
        Verify(Fails(() => m.SaveTag(a with { Name = "c" })) && Fails(() => m.SaveTag(a with { Name = "  " })) && m.Tags.Any(x => x.Name == "Renamed"), "duplicate and empty names refused");
        m.Undo();
        Verify(m.Tags.SequenceEqual([a, b, c, d]), "undo a rename");
        m.SaveTag(new SessionTag("New", 5));
        Verify(m.Tags.Count == 5 && !m.CanUndoTag, "a new tag without a session");
        var last = m.Sessions[^1].Id;
        m.Assign(c, Set(last));
        Verify(m.Sessions[^1].Tags.SequenceEqual([c, a, b, d]), "a project from the menu moves to the front");
        m.Assign(null, Set(last));
        Verify(m.Sessions[^1].Tags.SequenceEqual([a, b, d]), "the menu removes the project only");
        SessionTag local = new("Local", 7), copy = new("Copy", 2);
        var merged = new[] { a, b, c with { Name = "Edited here" }, d, local }.Merging([a, b, c, d], [a, c, d with { Name = "Changed there" }, copy], true);
        Verify(merged.Select(x => x.Name).SequenceEqual(["A", "Edited here", "Changed there", "Local", "Copy"]), "an open editor follows tag changes");
        Verify(new[] { b }.Merging([a, b], [a], false).Count == 0, "a deleted tag leaves the open editor");
        m.Dispose();
    }

    public void Resets()
    {
        var m = Open(New("reset"), true);
        var tag = new SessionTag("Tag", 1);
        var start = Instant.Now - 90000;
        for (var i = 0; i < 3; i++) m.SaveEdit(new Session(start + i * 1000, start + i * 1000 + 600) { Tags = [tag] }, [tag]);
        m.Delete(m.Sessions[0].Id);
        m.Begin(Instant.Now - 60, tag);
        m.Preferences = m.Preferences with { IdleMinutes = 40, Theme = Scheme.Olive, Goal = true };
        m.ResetSettings(Lang.Es);
        Verify(m.Preferences is { IdleMinutes: 15, Theme: Scheme.System, Goal: false } && m.Preferences.HotKey == HotKey.Default && m.Language == Lang.Es, "settings reset");
        Verify(m.Sessions.Count == 3 && m.Live is not null && m.Tags.SequenceEqual([tag]), "a settings reset keeps the history and the timer");
        m.ResetSessions(false);
        m.Flush();
        Verify(m.Sessions.Count == 0 && m.Live is null && m.Tags.SequenceEqual([tag]) && !m.CanUndo && m.Warning is null, "a session reset keeps tags");
        var copies = Directory.GetFiles(m.BackupFolder, "BeforeReset-*");
        Verify(copies.Length == 1, "a reset saves a copy next to the backups");
        using var again = Open(New("after"));
        again.Restore(copies[0]);
        Verify(again.Sessions.Count == 3 && again.Recovery is null && again.Live is null, "the copy includes the session that was running");
        again.Preferences = again.Preferences with { Folder = "/dev/null/unplugged", AutomaticProject = tag.Id };
        again.ResetSessions(true);
        Verify(again.Sessions.Count == 0 && again.Tags.Count == 0 && again.Warning is null && again.Preferences.AutomaticProject == "none", "a full reset works without the backup drive");
        again.Begin(null, null);
        Verify(again.Live is not null, "the timer works after a reset");
        m.Dispose();
    }

    public void Bars()
    {
        var today = new DateOnly(2026, 12, 22);
        var now = prague.At(new(2026, 12, 22, 20, 0, 0));
        var rows = Enumerable.Range(0, 800).Select(i => prague.Start(today.AddDays(-i)) + 36000).Select(s => new Session(s, s + 3600)).ToArray();
        foreach (var (period, unit, count) in new[] { (ReportPeriod.Week, BarUnit.Day, 7), (ReportPeriod.Month, BarUnit.Day, 30), (ReportPeriod.HalfYear, BarUnit.Week, 26), (ReportPeriod.Year, BarUnit.Month, 12), (ReportPeriod.All, BarUnit.Month, 27), (ReportPeriod.Custom, BarUnit.Day, 1) })
        {
            var r = new Report(rows, TagFilter.All, period, now, today, today, prague);
            Verify(r.Unit == unit && r.Bars.Count == count, $"bars {period} {r.Bars.Count}");
            Verify(r.Bars.Zip(r.Bars.Skip(1)).All(p => p.First.Last.AddDays(1) == p.Second.First) && r.Bars[0].First == r.Days[0].Day && r.Bars[^1].Last == r.Days[^1].Day && r.Bars.Sum(b => b.Seconds) == r.Total, $"bars cover the period {period}");
        }
        SessionTag first = new("1", 1), second = new("2", 2);
        var split = new Report([rows[0] with { Tags = [first, second] }, rows[1] with { Tags = [second] }, rows[2] with { Tags = [first] }], TagFilter.Tag(second.Id), ReportPeriod.Week, now, today, today, prague);
        Verify(split.Projects.Count == 2 && split.Projects.Sum(p => p.Seconds) == split.Total && split.Total == 7200, "projects follow the tag filter");
        var many = Enumerable.Range(0, 10000).Select(i => new Session(now - i * 9000.0 - 4000, now - i * 9000.0) { Tags = [i % 2 == 0 ? first : second] }).ToArray();
        var time = Enumerable.Range(0, 5).Min(run =>
        {
            var clock = Stopwatch.StartNew();
            _ = new Report(many, TagFilter.All, ReportPeriod.All, now, today, today, prague);
            return clock.Elapsed.TotalMilliseconds;
        });
        Console.WriteLine($"     summary of 10000 sessions {time:0} ms");
        Verify(time < 1000, "summary of a large history");
    }

    public void Legacy(string file)
    {
        List<Session> rows;
        using (var source = new Store(file, true)) rows = source.Read();
        var target = Path.Combine(root, "prior.sqlite");
        File.Copy(file, target);
        using var migrated = new Store(target);
        migrated.Check();
        Verify(rows.Count > 0 && migrated.Read().SequenceEqual(rows), $"all {rows.Count} original records preserved");
        var edited = migrated.Read()[0] with { Title = "Проверка", Notes = "one\ntwo" };
        migrated.Save(edited);
        Verify(migrated.Read()[0].Equals(edited), "an old record is editable");
        migrated.Restore(file);
        Verify(migrated.Read().SequenceEqual(rows), "an old copy restores");
    }
}

static class Dump
{
    public static void Print(string file, string zoneName, double moment)
    {
        var zone = new Zone(TimeZoneInfo.FindSystemTimeZoneById(zoneName));
        var now = new Instant(moment);
        using var store = new Store(file, true);
        var rows = store.Read();
        static string D(DateOnly d) => Lang.En.Date(d, "yyyy-MM-dd");
        var h = new History(rows, now, zone);
        Console.WriteLine($"streak {h.Streak} days {h.Totals.Count}");
        foreach (var d in h.Totals.Keys.Order()) Console.WriteLine($"day {D(d)} {Math.Round(h[d], 3):0.000} {h.Sessions(d)}");
        foreach (var p in Enum.GetValues<SummaryPeriod>()) Console.WriteLine($"summary {(int)p} " + string.Join(" ", h.Bars(p).Select(b => $"{D(b.Day)}={b.Seconds:0.000}")));
        var from = h.Today.AddDays(-50);
        var to = h.Today.AddDays(-10);
        foreach (var filter in store.Catalog().OrderBy(x => x.Id, StringComparer.Ordinal).SelectMany(x => new[] { TagFilter.Tag(x.Id), TagFilter.Project(x.Id) }).Prepend(TagFilter.Project(null)).Prepend(TagFilter.All))
            foreach (var p in Enum.GetValues<ReportPeriod>())
            {
                var r = new Report(rows, filter, p, now, from, to, zone);
                Console.WriteLine($"report {filter.Kind} {filter.Id} {(int)p} rows={r.Rows.Count} total={r.Total:0.000} active={r.ActiveDays} days={r.Days.Length} unit={r.Unit} avg={r.Average:0.000}");
                Console.WriteLine(" projects " + string.Join(" ", r.Projects.Select(x => $"{x.Tag?.Name ?? "-"}={x.Seconds:0.000}")));
                Console.WriteLine(" bars " + string.Join(" ", r.Bars.Select(b => $"{D(b.First)}..{D(b.Last)}={b.Seconds:0.000}")));
            }
        foreach (var lang in Lang.All)
            foreach (var s in rows.Take(40))
                Console.WriteLine($"text {lang.Code} " + string.Join("|", new[] { "d MMMM, EEE", "d MMM yy", "LLLL yyyy", "LLL yy", "d MMM HH:mm", "dd.MM.yyyy 'в' HH:mm:ss" }.Select(f => lang.Date(zone.Wall(s.Start), f))) + "|" + lang.Units(s.End!.Value - s.Start));
        Console.WriteLine("csv " + Convert.ToBase64String(Archive.Csv(rows)));
        Console.WriteLine("json " + Convert.ToBase64String(Archive.Json(rows)));
    }
}
