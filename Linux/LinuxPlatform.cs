using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Win32.SafeHandles;
using Tmds.DBus.Protocol;

namespace CodeTime;

/// Sleep, lock, idle time, shortcuts, reminders and autostart on Linux desktops.
internal sealed class LinuxPlatform(string config) : IPlatform
{
    public static readonly bool Wayland = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 };
    private const string Login = "org.freedesktop.login1", LoginPath = "/org/freedesktop/login1", LoginManager = Login + ".Manager";
    private const string Notes = "org.freedesktop.Notifications", NotesPath = "/org/freedesktop/Notifications";
    private const string Mutter = "org.gnome.Mutter.IdleMonitor", Watcher = "org.kde.StatusNotifierWatcher";

    public event Action? Sleeping, Woke, ScreenLocked, ScreenUnlocked, Ending, HotKeyPressed;
    public event Action<Answer>? Answered;

    private Bus? session, system;
    private X11? x11;
    private WaylandIdle? wayland;
    private Portal? portal;
    private bool mutter, locked, disposed;
    private SafeFileHandle? inhibitor;
    private uint reminder;

    public Machine Machine { get; } = Machine.From(Environment.MachineName, new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" }.Where(File.Exists).Select(f => File.ReadAllText(f).Trim()).FirstOrDefault(t => t.Length > 0) ?? Environment.MachineName);
    public bool TrayVisible { get; private set; }
    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    /// The buses are local and answer in milliseconds, and the first screen depends on what they say.
    public void Connect()
    {
        Task.Run(async () =>
        {
            var both = await Task.WhenAll(Bus.Open(DBusAddress.Session), Bus.Open(DBusAddress.System)).ConfigureAwait(false);
            (session, system) = (both[0], both[1]);
            if (session is not null)
            {
                mutter = await session.Owned(Mutter).ConfigureAwait(false);
                TrayVisible = await session.Owned(Watcher).ConfigureAwait(false);
            }
        }).Wait(TimeSpan.FromSeconds(5));
        x11 = X11.Open(() => HotKeyPressed?.Invoke());
        if (Wayland && !mutter) wayland = WaylandIdle.Open();
        if (session is not null) _ = Task.Run(() => Watch(session));
        if (system is not null) _ = Task.Run(() => Watch2(system));
        Repair();
    }

    private async Task Watch(Bus bus)
    {
        await bus.Listen(new() { Interface = "org.freedesktop.DBus", Member = "NameOwnerChanged", Arg0 = Watcher }, r => { r.ReadString(); r.ReadString(); return r.ReadString(); }, owner => TrayVisible = owner.Length > 0);
        await bus.Listen(new() { Interface = Notes, Member = "ActionInvoked", Path = NotesPath }, r => (r.ReadUInt32(), r.ReadString()), action =>
        {
            if (reminder == 0 || action.Item1 != reminder) return;
            reminder = 0;
            Answered?.Invoke(action.Item2 switch { "resume" => Answer.Resume, "count" => Answer.Count, _ => Answer.Open });
        });
        foreach (var name in new[] { "org.gnome.ScreenSaver", "org.freedesktop.ScreenSaver", "org.cinnamon.ScreenSaver", "org.mate.ScreenSaver", "org.xfce.ScreenSaver" })
            await bus.Listen(new() { Interface = name, Member = "ActiveChanged" }, r => r.ReadBool(), Lock);
    }

    private async Task Watch2(Bus bus)
    {
        // The handler finishes before the inhibitor is released, so the pause is saved before the computer sleeps.
        await bus.Listen(new() { Interface = LoginManager, Member = "PrepareForSleep", Path = LoginPath }, r => r.ReadBool(), sleeping =>
        {
            if (sleeping)
            {
                Dispatcher.UIThread.Invoke(() => Sleeping?.Invoke());
                Interlocked.Exchange(ref inhibitor, null)?.Dispose();
            }
            else
            {
                Dispatcher.UIThread.Post(() => Woke?.Invoke());
                _ = Inhibit(bus);
            }
        }, true);
        await bus.Listen(new() { Interface = LoginManager, Member = "PrepareForShutdown", Path = LoginPath }, r => r.ReadBool(), ending => { if (ending) Ending?.Invoke(); });
        await Inhibit(bus);
        var id = Environment.GetEnvironmentVariable("XDG_SESSION_ID");
        if (string.IsNullOrEmpty(id)) return;
        var path = await bus.Call(Login, LoginPath, LoginManager, "GetSession", "s", (ref MessageWriter w) => w.WriteString(id), r => r.ReadObjectPathAsString(), "");
        if (path.Length == 0) return;
        foreach (var (member, state) in new[] { ("Lock", true), ("Unlock", false) }) await bus.Listen(new() { Interface = Login + ".Session", Member = member, Path = path }, _ => state, Lock);
    }

    private async Task Inhibit(Bus bus)
    {
        var handle = await bus.Call(Login, LoginPath, LoginManager, "Inhibit", "ssss", (ref MessageWriter w) =>
        {
            foreach (var text in new[] { "sleep", "CodeTime", "Save the running session", "delay" }) w.WriteString(text);
        }, r => r.ReadHandle<SafeFileHandle>(), null);
        if (disposed) handle?.Dispose(); else Interlocked.Exchange(ref inhibitor, handle)?.Dispose();
    }

    /// Several services report the same lock.
    private void Lock(bool value)
    {
        if (locked == value) return;
        locked = value;
        (value ? ScreenLocked : ScreenUnlocked)?.Invoke();
    }

    // MARK: idle time

    public bool ReportsIdle => mutter || (Wayland ? wayland is { Works: true } : x11 is { ReportsIdle: true });

    public double? Idle
    {
        get
        {
            if (!mutter) return Wayland ? wayland?.Idle : x11?.Idle;
            var call = Task.Run(() => session!.Call(Mutter, "/org/gnome/Mutter/IdleMonitor/Core", Mutter, "GetIdletime", null, null, r => (double?)(r.ReadUInt64() / 1000.0), null));
            return call.Wait(1000) ? call.Result : null;
        }
    }

    // MARK: shortcut

    public bool SystemHotKey => portal is { Works: true };
    public string ToggleCommand => Quoted(Program) + " --toggle";

    public HotKeyState SetHotKey(HotKey? key)
    {
        // Under Wayland an X11 grab only works while an X11 window is in front.
        if (!Wayland) return x11?.Grab(key) ?? HotKeyState.Unavailable;
        if (key is null)
        {
            portal?.Dispose();
            portal = null;
            return HotKeyState.Ready;
        }
        if (session is null) return HotKeyState.Unavailable;
        portal ??= Portal.Open(session, key, () => HotKeyPressed?.Invoke());
        return portal.Works ? HotKeyState.Ready : HotKeyState.Unavailable;
    }

    // MARK: reminder

    public void Remind(string title, string body, string resume, string count)
    {
        if (session is not { } bus) return;
        var replaced = reminder;
        _ = Task.Run(async () =>
        {
            var id = await bus.Call(Notes, NotesPath, Notes, "Notify", "susssasa{sv}i", (ref MessageWriter w) =>
            {
                w.WriteString("CodeTime");
                w.WriteUInt32(replaced);
                w.WriteString("codetime");
                w.WriteString(title);
                w.WriteString(body);
                w.WriteArray(new[] { "default", "CodeTime", "resume", resume, "count", count });
                w.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = "codetime" });
                w.WriteInt32(-1);
            }, r => r.ReadUInt32(), 0u);
            Post(() => reminder = id);
        });
    }

    public void ClearReminder()
    {
        if (reminder == 0 || session is null) return;
        var id = reminder;
        reminder = 0;
        _ = session.Call(Notes, NotesPath, Notes, "CloseNotification", "u", (ref MessageWriter w) => w.WriteUInt32(id));
    }

    public void KeepBelow(Window window)
    {
        if (window.TryGetPlatformHandle() is { HandleDescriptor: "XID" } handle) x11?.KeepBelow((uint)handle.Handle);
    }

    // MARK: autostart

    // An AppImage runs from a temporary mount, only APPIMAGE names the real file.
    private static string Program => Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : Environment.ProcessPath ?? "codetime";
    private static string Quoted(string path) => "\"" + string.Concat(path.Select(c => "\"`$\\".Contains(c) ? "\\" + c : c.ToString())) + "\"";
    private string Entry => Path.Combine(config, "autostart", "codetime.desktop");

    // Desktop entries escape twice: once for the string, once for the command line. A percent sign starts a field code.
    private static string Desktop => $"""
        [Desktop Entry]
        Type=Application
        Name=CodeTime
        Icon=codetime
        Exec={Quoted(Program).Replace("\\", "\\\\").Replace("%", "%%")} --login
        Terminal=false

        """;

    public bool OpensAtLogin
    {
        get
        {
            try { return File.Exists(Entry) && !File.ReadLines(Entry).Any(l => l.Trim() is "Hidden=true" or "X-GNOME-Autostart-enabled=false"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public void OpenAtLogin(bool enable)
    {
        if (!enable) { File.Delete(Entry); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(Entry)!);
        File.WriteAllText(Entry, Desktop);
    }

    /// The file still points to the old place after the AppImage was moved or renamed.
    private void Repair()
    {
        try { if (OpensAtLogin && File.ReadAllText(Entry) != Desktop) File.WriteAllText(Entry, Desktop); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        disposed = true;
        portal?.Dispose();
        wayland?.Dispose();
        x11?.Dispose();
        Interlocked.Exchange(ref inhibitor, null)?.Dispose();
        session?.Dispose();
        system?.Dispose();
    }
}
