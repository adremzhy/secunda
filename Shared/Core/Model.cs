namespace CodeTime;

/// What the timer needs to know about the system it runs on.
public interface ISystem
{
    /// Seconds since the last key press or mouse move, or null when the system does not say.
    double? Idle { get; }
    bool OpensAtLogin { get; }
    void OpenAtLogin(bool enable);
    Machine Machine { get; }
    /// Runs an action on the main thread.
    void Post(Action action);
}

public enum Trigger { Login, Wake, Unlock }

/// The state of the app: history, timer, undo, backups and preferences. Used from the main thread only.
public sealed class Model : IDisposable
{
    private abstract record Change
    {
        public sealed record Deleted(List<Session> Rows) : Change;
        public sealed record Edited(List<Session> Rows) : Change;
        public sealed record TagEdited(SessionTag Tag) : Change;
        public sealed record TagDeleted(SessionTag Tag, List<Session> Rows, bool Automatic) : Change;
    }

    private readonly ISystem system;
    private readonly string directory;
    private readonly Preferences factory;
    private readonly BackupQueue queue = new();
    private readonly List<Change> changes = [];
    private Store? store;
    private Lang language;
    private Preferences preferences;
    private string? warning;
    private Instant lastSave = Instant.Past;
    private DateOnly today;
    private Zone zone = Zone.Local;
    private History? closed;
    private (object Key, Report Report)? lastReport;
    private bool saving;

    public Settings Settings { get; }
    public string Database => Path.Combine(directory, "CodeTime.sqlite");
    public List<SessionTag> Tags { get; private set; } = [];
    public List<Session> Sessions { get; private set; } = [];
    public Session? Recovery { get; private set; }
    public BackupCopy? Offer { get; private set; }
    public bool Choosing { get; set; }
    /// Set while the screen is locked. Typing a password does not count as coming back.
    public bool Locked { get; set; }
    /// True between an automatic pause and the first activity after it.
    public bool AwaitsReturn { get; private set; }

    /// Anything visible may be different.
    public event Action? Changed;
    /// The window should come to the front, because the timer needs an answer.
    public event Action? Reveal;
    public event Action? Choose;
    /// Someone is back after an automatic pause.
    public event Action<Session>? Returned;

    public Model(string directory, string settings, Preferences factory, ISystem system, Lang? preferred = null)
    {
        this.directory = directory;
        this.system = system;
        this.factory = preferences = factory;
        Settings = new(settings);
        language = Lang.Find(Settings.Get("language", "")) ?? preferred ?? Lang.En;
        preferences = Preferences.Read(Settings.Section("preferences"), factory);
        today = zone.Today;
        var fresh = !File.Exists(Database);
        try
        {
            store = new(Database);
            store.Check();
            Reload();
            Recover();
        }
        catch (Problem e)
        {
            store?.Dispose();
            store = null;
            warning = e.Message;
        }
        if (fresh) Settings.Set("offerRestore", true);
    }

    public void Dispose()
    {
        Flush();
        store?.Dispose();
        store = null;
    }

    public Lang Language
    {
        get => language;
        set
        {
            if (language == value) return;
            language = value;
            Settings.Set("language", value.Code);
            Changed?.Invoke();
        }
    }

    public Preferences Preferences
    {
        get => preferences;
        set
        {
            if (preferences == value) return;
            var old = preferences;
            preferences = value;
            Settings.Set("preferences", value.Write());
            if ((old.Folder != value.Folder || !old.Backup) && value.Backup) Backup();
            Changed?.Invoke();
        }
    }

    /// A message for the user, as a translation key.
    public string? Warning
    {
        get => warning;
        set { warning = value; Changed?.Invoke(); }
    }

    public Zone Zone => zone;
    public DateOnly Today => today;
    public Session? Live => Sessions.Count > 0 && Sessions[0].End is null ? Sessions[0] : null;
    public bool Paused => Live is null && Sessions.Count > 0 && Sessions[0].Reason is "idle" or "sleep";
    public SessionTag? LastProject => Sessions.Select(s => s.Project).FirstOrDefault(p => p is not null);
    public bool CanContinue => Live is null && Recovery is null;

    private void Reload()
    {
        if (store is null) throw new Problem("База недоступна. Восстанови её из копии в настройках.");
        Tags = store.Catalog();
        Sessions = store.Read();
        closed = null;
        lastReport = null;
        if (Sessions.Count == 0) return;
        Offer = null;
        if (Settings.Get("offerRestore", false)) Settings.Remove("offerRestore");
    }

    private void Recover()
    {
        if (Live is { } s)
        {
            if (s.Checkpoint - s.Start < 1) store!.DiscardRunning(s.Id);
            else
            {
                Recovery = s.Finish(s.Checkpoint, "recovered");
                store!.Save(Recovery);
            }
            Reload();
        }
        else if (Sessions.Count > 0 && Sessions[0].Reason == "recovered") Recovery = Sessions[0];
    }

    // MARK: totals

    // Only completed sessions are reusable. Never cache a partial day after a clock rollback.
    private History Closed(Instant now)
    {
        var skip = Live is null ? 0 : 1;
        var complete = Sessions.Count <= skip || Sessions[skip].End <= now;
        if (complete && closed is { } ready && ready.Zone == zone && ready.Today == zone.Day(now)) return ready;
        var history = new History(Sessions.Skip(skip), now, zone);
        if (complete) closed = history;
        return history;
    }

    public History History(Instant now) => Live is { } live ? Closed(now).With(live.Start, now) : Closed(now);

    public double TodaySeconds(Instant now)
    {
        var h = Closed(now);
        return h[h.Today] + (Live is { } live ? Math.Max(0, now - Instant.Max(live.Start, zone.Start(h.Today))) : 0);
    }

    public Report Report(TagFilter filter, ReportPeriod period, Instant now, DateOnly from, DateOnly to)
    {
        var key = (filter, period, from, to, zone, zone.Day(now), Live is null ? 0 : (long)(now.Seconds / 60));
        if (lastReport is { } last && last.Key.Equals(key)) return last.Report;
        var report = new Report(Sessions, filter, period, now, from, to, zone);
        lastReport = (key, report);
        return report;
    }

    public void ClearReport() => lastReport = null;

    /// Call when the day, the clock or the time zone may have changed.
    public void RefreshDay(Instant? at = null)
    {
        if (Zone.Refresh() || zone != Zone.Local)
        {
            zone = Zone.Local;
            closed = null;
            lastReport = null;
        }
        var day = zone.Day(at ?? Instant.Now);
        if (day != today)
        {
            today = day;
            if (Sessions.Count > 0) Backup();
        }
        Changed?.Invoke();
    }

    // MARK: timer

    private void Commit(Action<Store> operation, bool copy = true)
    {
        try
        {
            if (store is null) throw new Problem("База недоступна. Открой настройки для восстановления.");
            operation(store);
            Reload();
            if (Live is not null || Sessions.Count == 0) AwaitsReturn = false;
            Changed?.Invoke();
            if (copy) Backup();
        }
        catch (Problem e) { Warning = e.Message; }
    }

    public void Start(Instant? at = null)
    {
        if (Live is not null) return;
        // The interrupted session needs an answer first. Never ignore the button silently.
        if (Recovery is not null) { Reveal?.Invoke(); return; }
        if (preferences.Mode == StartMode.Ask)
        {
            if (Choosing) { Reveal?.Invoke(); return; }
            Choosing = true;
            Choose?.Invoke();
            return;
        }
        Begin(at, preferences.Mode == StartMode.Last ? LastProject : null);
    }

    public void Automatic(Trigger trigger, Instant? at = null)
    {
        var enabled = trigger switch { Trigger.Login => preferences.OnLogin, Trigger.Wake => preferences.OnWake, _ => preferences.OnUnlock };
        if (!enabled || Choosing || Recovery is not null || Live is not null) return;
        Begin(at, preferences.AutomaticProject == "last" ? LastProject : Tags.FirstOrDefault(t => t.Id == preferences.AutomaticProject));
    }

    /// The answer of the project picker, for a new session or the running one.
    public void Pick(SessionTag? project, bool creating)
    {
        if (Live is not { } current) { Begin(null, project, creating); return; }
        Commit(s => s.Save(current with { Tags = project is null ? [] : [project] }, creating && project is not null ? [.. Tags, project] : null), false);
        Choosing = false;
    }

    public void Begin(Instant? at, SessionTag? project, bool creating = false) => Begin(at ?? Instant.Now, project is null ? [] : [project], creating);

    /// A new session with the same project and tags. Title and notes stay with the original.
    public void Resume(Session? session = null, Instant? at = null)
    {
        if (Live is not null) return;
        if (Recovery is not null) { Reveal?.Invoke(); return; }
        Begin(at ?? Instant.Now, (session ?? Sessions.FirstOrDefault())?.Tags ?? [], false);
    }

    private void Begin(Instant now, IReadOnlyList<SessionTag> tags, bool creating)
    {
        if (Live is not null || Recovery is not null) return;
        lastSave = now;
        Commit(s => s.Save(new Session(now) { Tags = tags }, creating ? [.. Tags, .. tags] : null), false);
        if (Live is not null) Choosing = false;
    }

    public void Stop(Instant? at = null, string reason = "manual")
    {
        if (Live is not { } live) return;
        var s = live.Finish(at ?? Instant.Now, reason);
        // Under a second is a stray click or an automatic start nobody worked in.
        if (s.End!.Value - s.Start < 1) Commit(d => d.DiscardRunning(s.Id), false);
        else Commit(d => d.Save(s));
    }

    /// The most recent automatic pause, while its idle time can still be counted.
    public Session? PausedSession(Instant? at = null)
    {
        var now = at ?? Instant.Now;
        return Paused && Recovery is null && Sessions[0] is { End: { } end } s && now >= end && now - end < 12 * 3600 ? s : null;
    }

    /// Reopens the paused session, so the time away belongs to it and the timer goes on.
    public void CountPause(Instant? at = null)
    {
        var now = at ?? Instant.Now;
        if (PausedSession(now) is not { } s) return;
        lastSave = now;
        Commit(d => d.Save(s with { End = null, Checkpoint = now, Reason = "manual" }), false);
    }

    /// Runs every few seconds after an automatic pause.
    public void CheckReturn(double? idle = null, Instant? at = null)
    {
        if (!AwaitsReturn) return;
        if (PausedSession(at) is not { } s) { AwaitsReturn = false; return; }
        if (Locked || (idle ?? system.Idle ?? 0) >= 6) return;
        AwaitsReturn = false;
        Returned?.Invoke(s);
    }

    /// Runs every 15 seconds while the timer is on, and when the computer sleeps or locks.
    public void Check(Instant? at = null, bool sleeping = false, bool locking = false, double? idle = null)
    {
        if (Live is not { } s) return;
        var now = at ?? Instant.Now;
        double? limit = preferences.Idle ? preferences.IdleMinutes * 60 : null;
        if (s.PauseAt(now, idle ?? system.Idle ?? 0, limit, sleeping && preferences.Sleep || locking && preferences.Lock) is { } pause)
        {
            // Stored as "sleep" so that every version can open the history.
            Stop(pause, sleeping || locking ? "sleep" : "idle");
            AwaitsReturn = preferences.Notify && Paused;
            return;
        }
        if (sleeping || locking || now - lastSave >= 29)
            try
            {
                store?.Checkpoint(now);
                lastSave = now;
            }
            catch (Problem e) { Warning = e.Message; }
        if (zone.Day(now) != today) RefreshDay(now);
    }

    // MARK: editing

    private void Remember(Change change)
    {
        changes.Add(change);
        if (changes.Count > 30) changes.RemoveAt(0);
    }

    public bool CanUndo => changes.Count > 0 && Recovery is null;
    /// The tag window hides everything else, so it only offers to undo its own changes.
    public bool CanUndoTag => CanUndo && changes[^1] is Change.TagEdited or Change.TagDeleted;

    public void SaveEdit(Session row, IReadOnlyCollection<SessionTag>? catalog = null)
    {
        if (row.End is not { } end || row.Start >= end || end > Instant.Now || row.Start.Seconds < 0) throw new Problem("Конец должен быть позже начала и не в будущем.");
        if (store is null) throw new Problem("База недоступна");
        var s = row with { Title = string.IsNullOrWhiteSpace(row.Title) ? null : row.Title.Trim(), Notes = string.IsNullOrEmpty(row.Notes) ? null : row.Notes };
        var prior = Sessions.FirstOrDefault(o => o.Id == s.Id);
        if (prior is null || prior.Start != s.Start || prior.End != end || s.Reason == "recovered") s = s.Finish(end, "manual");
        store.Save(s, catalog);
        Reload();
        if (prior is not null && prior.Reason != "recovered" && (prior.Start != s.Start || prior.End != s.End || prior.Title != s.Title
            || prior.Notes != s.Notes || !prior.Tags.Select(t => t.Id).SequenceEqual(s.Tags.Select(t => t.Id)))) Remember(new Change.Edited([prior]));
        if (Recovery?.Id == s.Id) Recovery = null;
        Changed?.Invoke();
        Backup();
    }

    private List<Session> Completed(IReadOnlySet<string> ids)
    {
        var rows = Sessions.Where(s => s.End is not null && ids.Contains(s.Id)).ToList();
        return rows.Count == ids.Count ? rows : [];
    }

    public void Delete(IReadOnlySet<string> ids)
    {
        var rows = Completed(ids);
        if (rows.Count == 0) return;
        Commit(s =>
        {
            s.Batch(rows, deleting: true);
            Remember(new Change.Deleted(rows));
            if (Recovery is not null && ids.Contains(Recovery.Id)) Recovery = null;
        });
    }

    public void Delete(string id) => Delete(new HashSet<string> { id });

    public void Apply(SessionPatch patch, IReadOnlySet<string> ids, IReadOnlyCollection<SessionTag> catalog)
    {
        var rows = Completed(ids);
        if (rows.Count == 0 || store is null) throw new Problem("Проверь время сессии");
        store.Batch(rows.Select(patch.Apply), catalog: catalog);
        Reload();
        Remember(new Change.Edited(rows));
        Changed?.Invoke();
        Backup();
    }

    /// One click in the session menu. Other tags stay. Null removes the current project.
    public void Assign(SessionTag? project, IReadOnlySet<string> ids)
    {
        var patch = new SessionPatch { Project = project, ClearProject = project is null };
        if (Live is { } live && ids.Count == 1 && ids.Contains(live.Id)) { Commit(s => s.Save(patch.Apply(live)), false); return; }
        try { Apply(patch, ids, Tags); } catch (Problem e) { Warning = e.Message; }
    }

    public void Undo()
    {
        if (!CanUndo) return;
        var change = changes[^1];
        string? automatic = null;
        Commit(s =>
        {
            switch (change)
            {
                case Change.Deleted(var rows):
                    s.Batch(rows, inserting: true);
                    if (rows.FirstOrDefault(r => r.Reason == "recovered") is { } pending) Recovery = pending;
                    break;
                case Change.Edited(var rows): s.Batch(rows); break;
                case Change.TagEdited(var tag): s.SaveTags([.. Tags.Select(t => t.Id == tag.Id ? tag : t)]); break;
                case Change.TagDeleted(var tag, var rows, var wasAutomatic):
                    // Skip sessions that were given other tags in the meantime.
                    var current = Sessions.ToDictionary(r => r.Id, r => r.Tags.Select(t => t.Id));
                    s.RestoreTag(tag, rows.Where(r => current.TryGetValue(r.Id, out var ids) && ids.SequenceEqual(r.Tags.Select(t => t.Id).Where(id => id != tag.Id))).ToList());
                    if (wasAutomatic) automatic = tag.Id;
                    break;
            }
            changes.RemoveAt(changes.Count - 1);
        });
        if (automatic is not null) Preferences = preferences with { AutomaticProject = automatic };
    }

    /// Creates the tag or changes it in every session.
    public void SaveTag(SessionTag tag)
    {
        if (store is null) throw new Problem("База недоступна");
        tag = tag with { Name = tag.Name.Trim() };
        var prior = Tags.FirstOrDefault(t => t.Id == tag.Id);
        if (prior == tag) return;
        store.SaveTags([.. Tags.Where(t => t.Id != tag.Id), tag]);
        Reload();
        if (prior is not null) Remember(new Change.TagEdited(prior));
        Changed?.Invoke();
        Backup();
    }

    public void DeleteTag(string id)
    {
        if (Tags.FirstOrDefault(t => t.Id == id) is not { } tag) return;
        var rows = Sessions.Where(s => s.Has(id)).ToList();
        var automatic = preferences.AutomaticProject == id;
        Commit(s =>
        {
            s.DeleteTag(id);
            Remember(new Change.TagDeleted(tag, rows, automatic));
        });
        if (automatic && Tags.All(t => t.Id != id)) Preferences = preferences with { AutomaticProject = "none" };
    }

    // MARK: resets, backups and transfer

    /// Deletes the whole history. A running session ends first, so the copy contains it.
    public void ResetSessions(bool tags)
    {
        try
        {
            if (store is null) throw new Problem("База недоступна. Восстанови её из копии в настройках.");
            Stop();
            Flush();
            if (Sessions.Count > 0 || Tags.Count > 0) SaveBeforeReset(store);
            store.Clear(tags);
            changes.Clear();
            Recovery = null;
            AwaitsReturn = false;
            if (tags && preferences.AutomaticProject is not ("last" or "none")) Preferences = preferences with { AutomaticProject = "none" };
            Reload();
            Changed?.Invoke();
            Backup();
        }
        catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException) { Warning = e.Message; }
    }

    // Next to the other copies, where "Restore" opens. An unplugged drive must not block the reset.
    private void SaveBeforeReset(Store source)
    {
        var name = $"BeforeReset-{Archive.Stamp(DateTime.Now)}.sqlite";
        try
        {
            Directory.CreateDirectory(BackupFolder);
            source.CopyTo(Path.Combine(BackupFolder, name));
        }
        catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException) { source.CopyTo(Path.Combine(directory, name)); }
    }

    /// Back to the first launch. History, tags and existing copies stay.
    public void ResetSettings(Lang preferred)
    {
        Settings.Remove("sidebarWidth", "chartHeight", "summaryPeriod", "reportPeriod");
        Preferences = factory;
        Language = preferred;
        Changed?.Invoke();
    }

    public string BackupFolder => Archive.Folder(preferences.Folder, system.Machine.Name, system.Machine.Id);

    public string BackupStatus
    {
        get
        {
            if (saving) return language["Сохраняю…"];
            if (Settings.Get("backupError", "") is { Length: > 0 } problem) return $"{language["Ошибка копирования"]} — {language[problem]}";
            if (Settings.Get("lastBackup", 0.0) is not (> 0 and var last)) return language["Копий пока нет"];
            return language["Сохранено"] + " " + language.Date(new Instant(last), language.Pick("dd.MM.yyyy 'в' HH:mm:ss", "d MMM yyyy 'at' HH:mm:ss", "d MMM yyyy HH:mm:ss"));
        }
    }

    public void Backup(bool manual = false)
    {
        if (!preferences.Backup && !manual || store is null || Recovery is not null) return;
        saving = true;
        string source = Database, root = preferences.Folder;
        var machine = system.Machine;
        queue.Run(() =>
        {
            string? failure = null;
            try
            {
                var folder = Archive.Folder(root, machine.Name, machine.Id);
                Archive.Update(source, folder);
                if (manual)
                {
                    using var copy = new Store(source, true);
                    copy.CopyTo(Path.Combine(folder, $"Manual-{Archive.Stamp(DateTime.Now)}.sqlite"));
                }
            }
            catch (Exception e) { failure = e.Message; }
            var done = Instant.Now.Seconds;
            system.Post(() =>
            {
                saving = false;
                if (failure is null)
                {
                    Settings.Remove("backupError");
                    Settings.Set("lastBackup", done);
                }
                else Settings.Set("backupError", failure);
                Changed?.Invoke();
            });
        });
    }

    public void Flush() => queue.Flush();

    /// A new database next to existing copies usually means a reinstall or a new computer.
    public void FindBackup()
    {
        if (Sessions.Count > 0 || store is null || !Settings.Get("offerRestore", false)) return;
        string root = preferences.Folder, own = BackupFolder;
        queue.Run(() =>
        {
            var copy = Archive.Newest(root, own);
            system.Post(() =>
            {
                if (Sessions.Count > 0 || copy is null) return;
                Offer = copy;
                Changed?.Invoke();
            });
        });
    }

    public void AnswerOffer(bool restore)
    {
        if (Offer is not { } copy) return;
        if (restore)
            try { Restore(copy.Path); }
            catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException) { Warning = e.Message; return; }
        Settings.Remove("offerRestore");
        Offer = null;
        Changed?.Invoke();
    }

    public void Restore(string source)
    {
        if (Live is not null) throw new Problem("Сначала останови таймер.");
        if (Path.GetFullPath(source) == Path.GetFullPath(Database)) throw new Problem("Выбери резервную копию.");
        Flush();
        using (var copy = new Store(source, true)) copy.Check();
        var safety = Path.Combine(directory, $"BeforeRestore-{Guid.NewGuid()}.sqlite");
        if (store is not null)
        {
            store.CopyTo(safety);
            store.Restore(source);
        }
        else
        {
            var candidate = Path.Combine(directory, $"Validated-{Guid.NewGuid()}.sqlite");
            using (var fresh = new Store(candidate)) fresh.Restore(source);
            foreach (var suffix in new[] { "", "-journal", "-wal", "-shm" })
                if (File.Exists(Database + suffix)) File.Move(Database + suffix, safety + suffix);
            File.Move(candidate, Database);
            store = new(Database);
        }
        changes.Clear();
        Recovery = null;
        AwaitsReturn = false;
        Reload();
        if (preferences.AutomaticProject is not ("last" or "none") && Tags.All(t => t.Id != preferences.AutomaticProject))
            Preferences = preferences with { AutomaticProject = "none" };
        Recover();
        Changed?.Invoke();
    }

    /// A single file for another computer.
    public void Transfer(string destination)
    {
        if (Live is not null || Recovery is not null) throw new Problem("Сначала останови таймер.");
        if (store is null) throw new Problem("База недоступна");
        Flush();
        store.CopyTo(destination);
    }
}
