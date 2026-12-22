using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeTime;

public sealed record BackupCopy(string Path, int Count, Instant Date);

public static partial class Archive
{
    /// Every computer writes to its own folder, so machines sharing cloud storage keep separate copies.
    public static string Folder(string root, string name, string id)
    {
        var suffix = "-" + id;
        if (Directory.Exists(root) && Directory.EnumerateDirectories(root).FirstOrDefault(d => d.EndsWith(suffix)) is { } known) return known;
        var safe = new string([.. name.Select(c => "/:\\".Contains(c) || char.IsControl(c) ? ' ' : c)]).Trim('.', ' ');
        return Path.Combine(root, (safe.Length == 0 ? "PC" : safe) + suffix);
    }

    /// Offered when the app starts with a new database. This computer's copies come first.
    public static BackupCopy? Newest(string root, string own)
    {
        static BackupCopy? Best(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            var copies = new List<BackupCopy>();
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.sqlite").Where(f => f.Name[0] != '.'))
                try
                {
                    using var store = new Store(file.FullName, true);
                    if (store.Count() is > 0 and var count) copies.Add(new(file.FullName, count, Instant.Of(file.LastWriteTimeUtc)));
                }
                catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException) { }
            return copies.MaxBy(c => c.Date);
        }
        if ((Best(own) ?? Best(root)) is { } copy) return copy;
        return !Directory.Exists(root) ? null : Directory.EnumerateDirectories(root)
            .Where(d => Path.GetFileName(d) != Path.GetFileName(own)).Select(Best).OfType<BackupCopy>().MaxBy(c => c.Date);
    }

    /// Rotation would replace a full history with a nearly empty one within minutes.
    /// Set the previous copy aside first. Rotation never touches Kept files.
    public static bool Shrank(int from, int to) => from >= 5 && to * 2 < from;

    public static string Stamp(DateTime wall) => Lang.En.Date(wall, "yyyyMMdd-HHmmss");

    public static void Update(string source, string folder, DateTime? now = null)
    {
        var date = now ?? DateTime.Now;
        Directory.CreateDirectory(folder);
        using var store = new Store(source, true);
        var latest = Path.Combine(folder, "Latest.sqlite");
        if (File.Exists(latest))
        {
            var prior = 0;
            try { using var old = new Store(latest, true); prior = old.Count(); } catch (Problem) { }
            var kept = Path.Combine(folder, $"Kept-{Stamp(date)}.sqlite");
            if (Shrank(prior, store.Count()) && !File.Exists(kept)) File.Copy(latest, kept);
        }
        store.CopyTo(latest);
        var files = Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)).ToArray();
        // Keep the most recent validated state for each day and month.
        foreach (var (format, count, pattern) in new[] { ("yyyy-MM-dd", 30, Daily()), ("yyyy-MM", 12, Monthly()) })
        {
            var name = $"CodeTime-{Lang.En.Date(date, format)}.sqlite";
            var temp = Path.Combine(folder, $".{Guid.NewGuid()}.sqlite");
            try
            {
                File.Copy(latest, temp);
                File.Move(temp, Path.Combine(folder, name), true);
            }
            finally { File.Delete(temp); }
            foreach (var old in files.Where(f => f != name && pattern.IsMatch(f)).OrderDescending(StringComparer.Ordinal).Skip(count - 1))
                File.Delete(Path.Combine(folder, old));
        }
    }

    [GeneratedRegex(@"^CodeTime-[0-9]{4}-[0-9]{2}-[0-9]{2}\.sqlite$")] private static partial Regex Daily();
    [GeneratedRegex(@"^CodeTime-[0-9]{4}-[0-9]{2}\.sqlite$")] private static partial Regex Monthly();

    private static string Iso(Instant t) => Lang.En.Date(t.Utc, "yyyy-MM-dd'T'HH:mm:ss'Z'");

    public static byte[] Json(IEnumerable<Session> rows)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartArray();
            foreach (var s in rows)
            {
                json.WriteStartObject();
                json.WriteString("checkpoint", Iso(s.Checkpoint));
                if (s.End is { } end) json.WriteString("end", Iso(end));
                json.WriteString("id", s.Id);
                if (s.Notes is not null) json.WriteString("notes", s.Notes);
                json.WriteString("reason", s.Reason);
                json.WriteString("start", Iso(s.Start));
                if (s.Tags.Count > 0)
                {
                    json.WriteStartArray("tags");
                    foreach (var tag in s.Tags)
                    {
                        json.WriteStartObject();
                        json.WriteString("id", tag.Id);
                        json.WriteString("name", tag.Name);
                        json.WriteNumber("rgb", tag.Rgb);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                }
                if (s.Title is not null) json.WriteString("title", s.Title);
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }
        return stream.ToArray();
    }

    public static byte[] Csv(IEnumerable<Session> rows)
    {
        static string Quoted(string? value) => $"\"{(value ?? "").Replace("\"", "\"\"")}\"";
        var csv = new StringBuilder("id,start_utc,end_utc,seconds,reason,title,notes,project,tags\r\n");
        foreach (var s in rows)
            csv.Append($"{s.Id},{Iso(s.Start)},{(s.End is { } end ? Iso(end) : "")},{(long)((s.End ?? s.Checkpoint) - s.Start)},{s.Reason},")
                .Append($"{Quoted(s.Title)},{Quoted(s.Notes)},{Quoted(s.Project?.Name)},{Quoted(string.Join("; ", s.Tags.Select(t => t.Name)))}\r\n");
        return Encoding.UTF8.GetBytes(csv.ToString());
    }
}

public sealed record Machine(string Name, string Id)
{
    /// Only a short hash of the system identifier reaches the folder name.
    public static Machine From(string name, string identifier)
    {
        var hash = 2166136261;
        foreach (var b in Encoding.UTF8.GetBytes(identifier)) hash = (hash ^ b) * 16777619;
        return new(name, hash.ToString("x8"));
    }
}

/// Copies run one at a time away from the main thread.
public sealed class BackupQueue
{
    private readonly Lock gate = new();
    private Task tail = Task.CompletedTask;

    public void Run(Action work)
    {
        lock (gate) tail = tail.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    public void Flush()
    {
        Task last;
        lock (gate) last = tail;
        try { last.Wait(); } catch (AggregateException) { }
    }
}
