using System.Net.Sockets;
using System.Text;

namespace CodeTime;

/// Idle time from ext-idle-notify-v1, which KDE, Sway, Hyprland and others support.
/// The protocol needs four messages, so it is spoken directly instead of through a library.
internal sealed class WaylandIdle : IDisposable
{
    private const uint Display = 1, Registry = 2, Done = 3, Notice = 6;
    private const double Delay = 5;
    private readonly Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly ManualResetEventSlim ready = new();
    private readonly Lock gate = new();
    private Instant? since;
    public bool Works { get; private set; }

    public double? Idle
    {
        get
        {
            if (!Works) return null;
            lock (gate) return since is { } start ? Math.Max(0, Instant.Now - start) : 0;
        }
    }

    public static WaylandIdle? Open()
    {
        var name = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")!;
        var path = Path.IsPathRooted(name) ? name : Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "", name);
        var idle = new WaylandIdle();
        try
        {
            idle.socket.Connect(new UnixDomainSocketEndPoint(path));
            new Thread(idle.Listen) { IsBackground = true, Name = "Wayland idle" }.Start();
            idle.ready.Wait(1500);
            if (idle.Works) return idle;
        }
        catch (Exception e) when (e is SocketException or ArgumentException) { }
        idle.Dispose();
        return null;
    }

    private void Send(uint target, ushort code, params object[] values)
    {
        var body = new MemoryStream();
        void Number(uint n)
        {
            Span<byte> four = stackalloc byte[4];
            BitConverter.TryWriteBytes(four, n);
            body.Write(four);
        }
        Number(target);
        Number(0);
        foreach (var value in values)
            if (value is string text)
            {
                var bytes = Encoding.UTF8.GetBytes(text + "\0");
                Number((uint)bytes.Length);
                body.Write(bytes);
                body.Write(new byte[(4 - bytes.Length % 4) % 4]);
            }
            else Number((uint)value);
        var message = body.ToArray();
        BitConverter.TryWriteBytes(message.AsSpan(4), (uint)message.Length << 16 | code);
        socket.Send(message);
    }

    private void Listen()
    {
        try
        {
            using var stream = new NetworkStream(socket);
            var head = new byte[8];
            var version = 0u;
            // Object numbers must be used in order, and the desktop chooses which service it names first.
            uint next = 4, seat = 0, notifier = 0;
            Send(Display, 1, Registry);
            Send(Display, 0, Done);
            while (true)
            {
                stream.ReadExactly(head);
                var (target, word) = (BitConverter.ToUInt32(head), BitConverter.ToUInt32(head, 4));
                var body = new byte[(word >> 16) - 8];
                stream.ReadExactly(body);
                switch (target, word & 0xffff)
                {
                    case (Display, 0): return;
                    case (Registry, 0):
                        var length = BitConverter.ToInt32(body, 4);
                        var type = Encoding.UTF8.GetString(body, 8, length - 1);
                        var number = BitConverter.ToUInt32(body);
                        if (type == "wl_seat" && seat == 0)
                        {
                            seat = next++;
                            Send(Registry, 0, number, type, 1u, seat);
                        }
                        else if (type == "ext_idle_notifier_v1" && version == 0)
                        {
                            version = Math.Min(2, BitConverter.ToUInt32(body, 8 + (length + 3) / 4 * 4));
                            notifier = next++;
                            Send(Registry, 0, number, type, version, notifier);
                        }
                        break;
                    case (Done, 0):
                        if (seat == 0 || notifier == 0) return;
                        // Version 2 counts input only. Version 1 also waits for a playing video.
                        Send(notifier, (ushort)(version == 2 ? 2 : 1), Notice, (uint)(Delay * 1000), seat);
                        Works = true;
                        ready.Set();
                        break;
                    case (Notice, 0): lock (gate) since = Instant.Now - Delay; break;
                    case (Notice, 1): lock (gate) since = null; break;
                }
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or EndOfStreamException) { }
        finally
        {
            Works = false;
            ready.Set();
        }
    }

    public void Dispose() => socket.Dispose();
}
