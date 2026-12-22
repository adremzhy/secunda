using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace CodeTime;

/// A connection of its own, so that nothing here disturbs the windows.
/// XCB reports a taken shortcut as a result. Xlib would need a global error handler.
internal sealed unsafe partial class X11 : IDisposable
{
    private readonly nint connection, display;
    private readonly uint root;
    private readonly Action pressed;
    private ulong idleCounter;
    private (byte Code, ushort Modifiers)? grabbed;
    private uint released;
    private volatile bool closing;

    private X11(nint connection, nint display, Action pressed)
    {
        (this.connection, this.display, this.pressed) = (connection, display, pressed);
        root = *(uint*)xcb_setup_roots_iterator(xcb_get_setup(connection)).Data;
        if (display != 0) idleCounter = FindIdleCounter(display);
        new Thread(Listen) { IsBackground = true, Name = "X11 shortcut" }.Start();
    }

    public static X11? Open(Action pressed)
    {
        try
        {
            var connection = xcb_connect(0, 0);
            if (xcb_connection_has_error(connection) == 0) return new(connection, XOpenDisplay(0), pressed);
            xcb_disconnect(connection);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return null;
    }

    // MARK: idle time

    /// The X server counts milliseconds since the last input in the system counter IDLETIME.
    private static ulong FindIdleCounter(nint display)
    {
        if (XSyncQueryExtension(display, out _, out _) == 0 || XSyncInitialize(display, out _, out _) == 0) return 0;
        var list = XSyncListSystemCounters(display, out var count);
        if (list == null) return 0;
        ulong found = 0;
        for (var i = 0; i < count; i++) if (Marshal.PtrToStringUTF8(list[i].Name) == "IDLETIME") found = list[i].Counter;
        XSyncFreeSystemCounterList(list);
        return found;
    }

    public bool ReportsIdle => idleCounter != 0;
    public double? Idle => idleCounter != 0 && XSyncQueryCounter(display, idleCounter, out var value) != 0 ? (((long)value.High << 32) | value.Low) / 1000.0 : null;

    // MARK: shortcut

    private static readonly ushort[] locks = [0, 2, 16, 18]; // with and without Caps Lock and Num Lock

    public HotKeyState Grab(HotKey? key)
    {
        if (grabbed is { } old)
            foreach (var extra in locks) xcb_ungrab_key(connection, old.Code, root, (ushort)(old.Modifiers | extra));
        grabbed = null;
        xcb_flush(connection);
        if (key is null) return HotKeyState.Ready;
        var code = KeyCode(Keysym(key.Key));
        if (code == 0) return HotKeyState.Unavailable;
        var modifiers = (ushort)((key.Modifiers.HasFlag(Keys.Shift) ? 1 : 0) | (key.Modifiers.HasFlag(Keys.Ctrl) ? 4 : 0) | (key.Modifiers.HasFlag(Keys.Alt) ? 8 : 0) | (key.Modifiers.HasFlag(Keys.Super) ? 64 : 0));
        grabbed = (code, modifiers);
        var taken = false;
        foreach (var extra in locks)
        {
            var error = xcb_request_check(connection, xcb_grab_key_checked(connection, 0, root, (ushort)(modifiers | extra), code, 1, 1));
            if (error == 0) continue;
            taken = true;
            NativeMemory.Free((void*)error);
        }
        if (!taken) return HotKeyState.Ready;
        Grab(null);
        return HotKeyState.Taken;
    }

    public static uint Keysym(string key) => key switch
    {
        [>= 'A' and <= 'Z' and var c] => char.ToLowerInvariant(c),
        [>= '0' and <= '9' and var c] => c,
        ['F', ..] when int.TryParse(key[1..], out var n) => (uint)(0xffbd + n),
        "Space" => 0x20, "Left" => 0xff51, "Up" => 0xff52, "Right" => 0xff53, "Down" => 0xff54, "Home" => 0xff50, "End" => 0xff57, "Insert" => 0xff63,
        _ => 0
    };

    private byte KeyCode(uint keysym)
    {
        if (keysym == 0) return 0;
        var setup = (byte*)xcb_get_setup(connection);
        var (low, high) = (setup[34], setup[35]);
        var reply = (byte*)xcb_get_keyboard_mapping_reply(connection, xcb_get_keyboard_mapping(connection, low, (byte)(high - low + 1)), 0);
        if (reply == null) return 0;
        var width = reply[1];
        var symbols = (uint*)(reply + 32);
        byte found = 0;
        // Look at the first level of every layout before the shifted ones.
        for (var column = 0; column < width && found == 0; column++)
            for (var i = 0; i <= high - low && found == 0; i++)
                if (symbols[i * width + column] == keysym) found = (byte)(low + i);
        NativeMemory.Free(reply);
        return found;
    }

    private void Listen()
    {
        while (!closing)
        {
            var e = (byte*)xcb_wait_for_event(connection);
            if (e == null) return;
            var (type, time) = (e[0] & 0x7f, *(uint*)(e + 4));
            NativeMemory.Free(e);
            // A held key repeats as a release and a press at the same moment.
            if (type == 3) released = time;
            else if (type == 2 && time != released) Dispatcher.UIThread.Post(pressed);
        }
    }

    // MARK: desktop panel

    private uint Atom(string name)
    {
        var reply = (byte*)xcb_intern_atom_reply(connection, xcb_intern_atom(connection, 0, (ushort)name.Length, name), 0);
        if (reply == null) return 0;
        var atom = *(uint*)(reply + 8);
        NativeMemory.Free(reply);
        return atom;
    }

    public void KeepBelow(uint window)
    {
        var state = Atom("_NET_WM_STATE");
        var message = stackalloc uint[8];
        foreach (var (first, second) in new[] { ("_NET_WM_STATE_BELOW", "_NET_WM_STATE_STICKY"), ("_NET_WM_STATE_SKIP_TASKBAR", "_NET_WM_STATE_SKIP_PAGER") })
        {
            message[0] = 33 | 32 << 8;
            (message[1], message[2], message[3], message[4], message[5], message[6]) = (window, state, 1, Atom(first), Atom(second), 1);
            xcb_send_event(connection, 0, root, 0x180000, (byte*)message);
        }
        xcb_flush(connection);
    }

    public void Dispose()
    {
        if (closing) return;
        closing = true;
        Grab(null);
        // The process ends right after. Closing the connection under the waiting thread would crash.
        if (display != 0) XCloseDisplay(display);
        idleCounter = 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Roots { public nint Data; public int Rest, Index; }
    [StructLayout(LayoutKind.Sequential)] private struct SyncValue { public int High; public uint Low; }
    [StructLayout(LayoutKind.Sequential)] private struct SystemCounter { public nint Name; public ulong Counter; public SyncValue Resolution; }

    private const string Xcb = "libxcb.so.1", X = "libX11.so.6", Ext = "libXext.so.6";
    [LibraryImport(Xcb)] private static partial nint xcb_connect(nint name, nint screen);
    [LibraryImport(Xcb)] private static partial int xcb_connection_has_error(nint c);
    [LibraryImport(Xcb)] private static partial void xcb_disconnect(nint c);
    [LibraryImport(Xcb)] private static partial nint xcb_get_setup(nint c);
    [LibraryImport(Xcb)] private static partial Roots xcb_setup_roots_iterator(nint setup);
    [LibraryImport(Xcb)] private static partial int xcb_flush(nint c);
    [LibraryImport(Xcb)] private static partial nint xcb_wait_for_event(nint c);
    [LibraryImport(Xcb)] private static partial uint xcb_grab_key_checked(nint c, byte owner, uint window, ushort modifiers, byte key, byte pointerMode, byte keyboardMode);
    [LibraryImport(Xcb)] private static partial uint xcb_ungrab_key(nint c, byte key, uint window, ushort modifiers);
    [LibraryImport(Xcb)] private static partial nint xcb_request_check(nint c, uint cookie);
    [LibraryImport(Xcb)] private static partial uint xcb_get_keyboard_mapping(nint c, byte first, byte count);
    [LibraryImport(Xcb)] private static partial nint xcb_get_keyboard_mapping_reply(nint c, uint cookie, nint error);
    [LibraryImport(Xcb, StringMarshalling = StringMarshalling.Utf8)] private static partial uint xcb_intern_atom(nint c, byte existing, ushort length, string name);
    [LibraryImport(Xcb)] private static partial nint xcb_intern_atom_reply(nint c, uint cookie, nint error);
    [LibraryImport(Xcb)] private static partial uint xcb_send_event(nint c, byte propagate, uint window, uint mask, byte* data);
    [LibraryImport(X)] private static partial nint XOpenDisplay(nint name);
    [LibraryImport(X)] private static partial int XCloseDisplay(nint display);
    [LibraryImport(Ext)] private static partial int XSyncQueryExtension(nint display, out int events, out int errors);
    [LibraryImport(Ext)] private static partial int XSyncInitialize(nint display, out int major, out int minor);
    [LibraryImport(Ext)] private static partial SystemCounter* XSyncListSystemCounters(nint display, out int count);
    [LibraryImport(Ext)] private static partial void XSyncFreeSystemCounterList(SystemCounter* list);
    [LibraryImport(Ext)] private static partial int XSyncQueryCounter(nint display, ulong counter, out SyncValue value);
}
