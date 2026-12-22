namespace CodeTime;

public static class TagLists
{
    /// An open editor works on its own copy of the tags. Bring in what changed elsewhere
    /// and keep the edits that are not saved yet.
    public static List<SessionTag> Merging(this IEnumerable<SessionTag> list, IEnumerable<SessionTag> old, IReadOnlyCollection<SessionTag> current, bool adding)
    {
        var before = old.ToDictionary(t => t.Id);
        var after = current.ToDictionary(t => t.Id);
        var kept = new List<SessionTag>();
        foreach (var tag in list)
        {
            if (!before.TryGetValue(tag.Id, out var prior)) kept.Add(tag);
            else if (after.TryGetValue(tag.Id, out var now)) kept.Add(now == prior ? tag : now);
        }
        if (adding) kept.AddRange(current.Where(t => !before.ContainsKey(t.Id) && kept.All(k => k.Id != t.Id)).ToList());
        return kept;
    }
}

public enum FieldAction { Keep, Replace, Append, Clear }
public enum TagAction { Keep, Add, Remove, Replace }

public sealed record SessionPatch
{
    public static readonly string[] FieldNames = ["Не менять", "Заменить", "Дополнить", "Очистить"];
    public static readonly string[] TagNames = ["Не менять", "Добавить", "Убрать", "Заменить все"];
    public SessionTag? Project { get; init; }
    public bool ClearProject { get; init; }
    public TagAction TagAction { get; init; }
    public IReadOnlyList<SessionTag> Tags { get; init; } = [];
    public FieldAction TitleAction { get; init; }
    public FieldAction NotesAction { get; init; }
    public string Title { get; init; } = "";
    public string Notes { get; init; } = "";

    public Session Apply(Session row)
    {
        var assigned = row.Tags.ToList();
        if (ClearProject && assigned.Count > 0) assigned.RemoveAt(0);
        switch (TagAction)
        {
            case TagAction.Add: assigned.AddRange(Tags.Where(t => assigned.All(a => a.Id != t.Id)).ToList()); break;
            case TagAction.Remove: assigned.RemoveAll(a => Tags.Any(t => t.Id == a.Id)); break;
            case TagAction.Replace: assigned = [.. Tags]; break;
        }
        if (Project is { } project)
        {
            assigned.RemoveAll(t => t.Id == project.Id);
            assigned.Insert(0, project);
        }
        static string? Text(FieldAction action, string? old, string value, string separator) => action switch
        {
            FieldAction.Keep => old,
            FieldAction.Clear => null,
            FieldAction.Append => string.Join(separator, new[] { old, value }.Where(v => !string.IsNullOrEmpty(v))),
            _ => value.Length == 0 ? null : value
        };
        return row with { Tags = assigned, Title = Text(TitleAction, row.Title, Title, " "), Notes = Text(NotesAction, row.Notes, Notes, "\n") };
    }
}

public sealed class RowSelection
{
    public HashSet<string> Ids { get; private set; } = [];
    private string? anchor;

    public void Select(string id, IReadOnlyList<string> rows, bool range, bool additive)
    {
        int index = rows.IndexOf(id), start = anchor is null ? -1 : rows.IndexOf(anchor);
        if (index < 0) return;
        if (range && start >= 0)
        {
            var span = rows.Skip(Math.Min(index, start)).Take(Math.Abs(index - start) + 1);
            Ids = additive ? [.. Ids, .. span] : [.. span];
        }
        else
        {
            if (!Ids.Add(id)) Ids.Remove(id);
            anchor = id;
        }
    }

    public void All(IEnumerable<string> ids) => Ids = [.. ids];
    public void Keep(IEnumerable<string> visible) => Ids.IntersectWith(visible);
    public void Clear() { Ids = []; anchor = null; }
}

internal static class Lists
{
    public static int IndexOf<T>(this IReadOnlyList<T> list, T item)
    {
        for (var i = 0; i < list.Count; i++) if (EqualityComparer<T>.Default.Equals(list[i], item)) return i;
        return -1;
    }
}
