using System.Text.Json;
using System.Text.Json.Nodes;

namespace CodeTime;

// The numbers match the macOS app.
public enum Scheme { System = 0, Olive = 1, Dark = 2, Light = 3 }
public enum StartMode { None, Last, Ask }

[Flags] public enum Keys { None = 0, Ctrl = 1, Alt = 2, Shift = 4, Super = 8 }

public sealed record HotKey(Keys Modifiers, string Key)
{
    public static readonly HotKey Default = new(Keys.Ctrl | Keys.Alt | Keys.Shift, "T");
    public string Label => string.Join("+", new[] { Keys.Ctrl, Keys.Alt, Keys.Shift, Keys.Super }.Where(k => Modifiers.HasFlag(k)).Select(k => k.ToString()).Append(Key));
    public static HotKey? Parse(string? text)
    {
        var parts = text?.Split('+') ?? [];
        var modifiers = Keys.None;
        foreach (var part in parts.SkipLast(1))
            if (Enum.TryParse<Keys>(part, out var key) && Enum.IsDefined(key)) modifiers |= key; else return null;
        return parts.Length > 1 && parts[^1].Length > 0 && modifiers != Keys.None ? new(modifiers, parts[^1]) : null;
    }
}

public sealed record Preferences
{
    public Scheme Theme { get; init; } = Scheme.System;
    public bool Tray { get; init; } = true;
    public bool Desktop { get; init; }
    public bool Streak { get; init; } = true;
    public bool HotKeyEnabled { get; init; } = true;
    public HotKey HotKey { get; init; } = HotKey.Default;
    public StartMode Mode { get; init; } = StartMode.None;
    public bool Goal { get; init; }
    public int GoalMinutes { get; init; } = 180;
    public bool OnLogin { get; init; }
    public bool OnWake { get; init; }
    public bool OnUnlock { get; init; }
    /// "last", "none" or a tag identifier.
    public string AutomaticProject { get; init; } = "last";
    public bool Idle { get; init; } = true;
    public int IdleMinutes { get; init; } = 15;
    public bool Sleep { get; init; } = true;
    public bool Lock { get; init; }
    public bool Notify { get; init; } = true;
    public bool Backup { get; init; } = true;
    public string Folder { get; init; } = "";

    /// Reads every setting on its own. A missing or unknown value keeps its default without resetting the rest.
    public static Preferences Read(JsonObject? json, Preferences d)
    {
        bool Flag(string key, bool value) => Settings.Get(json, key, value);
        int Number(string key, int value, int low, int high) => Settings.Get(json, key, value) is var n && n >= low && n <= high ? n : value;
        string Text(string key, string value) => Settings.Get(json, key, value);
        T Choice<T>(string key, T value) where T : struct, Enum => Enum.TryParse<T>(Text(key, ""), true, out var v) && Enum.IsDefined(v) ? v : value;
        return new()
        {
            Theme = Choice("theme", d.Theme), Tray = Flag("tray", d.Tray), Desktop = Flag("desktop", d.Desktop), Streak = Flag("streak", d.Streak),
            HotKeyEnabled = Flag("hotKeyEnabled", d.HotKeyEnabled), HotKey = HotKey.Parse(Text("hotKey", "")) ?? d.HotKey,
            Mode = Choice("mode", d.Mode), Goal = Flag("goal", d.Goal), GoalMinutes = Number("goalMinutes", d.GoalMinutes, 5, 1440),
            OnLogin = Flag("onLogin", d.OnLogin), OnWake = Flag("onWake", d.OnWake), OnUnlock = Flag("onUnlock", d.OnUnlock),
            AutomaticProject = Text("automaticProject", d.AutomaticProject),
            Idle = Flag("idle", d.Idle), IdleMinutes = Number("idleMinutes", d.IdleMinutes, 1, 120), Sleep = Flag("sleep", d.Sleep),
            Lock = Flag("lock", d.Lock), Notify = Flag("notify", d.Notify), Backup = Flag("backup", d.Backup), Folder = Text("folder", d.Folder)
        };
    }

    public JsonObject Write() => new()
    {
        ["theme"] = Theme.ToString(), ["tray"] = Tray, ["desktop"] = Desktop, ["streak"] = Streak, ["hotKeyEnabled"] = HotKeyEnabled, ["hotKey"] = HotKey.Label,
        ["mode"] = Mode.ToString(), ["goal"] = Goal, ["goalMinutes"] = GoalMinutes, ["onLogin"] = OnLogin, ["onWake"] = OnWake, ["onUnlock"] = OnUnlock,
        ["automaticProject"] = AutomaticProject, ["idle"] = Idle, ["idleMinutes"] = IdleMinutes, ["sleep"] = Sleep, ["lock"] = Lock, ["notify"] = Notify,
        ["backup"] = Backup, ["folder"] = Folder
    };
}

/// A small JSON file with everything that is not history.
public sealed class Settings
{
    private readonly string path;
    private readonly JsonObject root;

    public Settings(string path)
    {
        this.path = path;
        JsonObject? stored = null;
        try { if (File.Exists(path)) stored = JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        root = stored ?? [];
    }

    public static T Get<T>(JsonObject? json, string key, T value)
    {
        try { return json?[key] is JsonValue v && v.TryGetValue<T>(out var stored) ? stored : value; }
        catch (InvalidOperationException) { return value; }
    }

    public T Get<T>(string key, T value) => Get(root, key, value);
    public JsonObject? Section(string key) => root[key] as JsonObject;
    public bool Has(string key) => root.ContainsKey(key);

    public void Set(string key, JsonNode? value)
    {
        if (value is null) root.Remove(key); else root[key] = value;
        Save();
    }

    public void Remove(params string[] keys)
    {
        foreach (var key in keys) root.Remove(key);
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".new";
            using (var file = File.Create(temp))
            using (var json = new Utf8JsonWriter(file, new() { Indented = true })) root.WriteTo(json);
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
