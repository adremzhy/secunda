using Tmds.DBus.Protocol;

namespace CodeTime;

/// The GlobalShortcuts portal. The desktop asks the user once and owns the shortcut from then on.
internal sealed class Portal : IDisposable
{
    private const string Service = "org.freedesktop.portal.Desktop", Root = "/org/freedesktop/portal/desktop", Shortcuts = "org.freedesktop.portal.GlobalShortcuts";
    private readonly Bus bus;
    private string session = "";
    private bool disposed;
    public bool Works { get; private init; }
    private Portal(Bus bus) => this.bus = bus;

    public static Portal Open(Bus bus, HotKey key, Action pressed)
    {
        var version = Task.Run(() => bus.Call(Service, Root, "org.freedesktop.DBus.Properties", "Get", "ss", (ref MessageWriter w) =>
        {
            w.WriteString(Shortcuts);
            w.WriteString("version");
        }, r => r.ReadVariantValue().GetUInt32(), 0u)).Result;
        var portal = new Portal(bus) { Works = version > 0 };
        if (portal.Works) _ = Task.Run(() => portal.Bind(key, pressed));
        return portal;
    }

    /// The answer arrives as a signal on an object whose path is known beforehand.
    private async Task<Dictionary<string, VariantValue>?> Request(string member, string signature, Action<MessageWriterBox> write)
    {
        var token = "codetime" + Guid.NewGuid().ToString("N");
        var path = $"{Root}/request/{bus.Name.TrimStart(':').Replace('.', '_')}/{token}";
        var answer = new TaskCompletionSource<(uint, Dictionary<string, VariantValue>)>(TaskCreationOptions.RunContinuationsAsynchronously);
        await bus.Listen(new() { Interface = "org.freedesktop.portal.Request", Member = "Response", Path = path }, r => (r.ReadUInt32(), r.ReadDictionaryOfStringToVariantValue()), v => answer.TrySetResult(v), true);
        var sent = await bus.Call(Service, Root, Shortcuts, member, signature, (ref MessageWriter w) =>
        {
            var box = new MessageWriterBox(token);
            write(box);
            box.Flush(ref w);
        });
        if (!sent) return null;
        // The user may take a while to answer the dialog.
        var (code, results) = await answer.Task.WaitAsync(TimeSpan.FromMinutes(10));
        return code == 0 ? results : null;
    }

    private async Task Bind(HotKey key, Action pressed)
    {
        try
        {
            // Lets the desktop show the name of the app. Older portals do not have it.
            await bus.Call(Service, Root, "org.freedesktop.host.portal.Registry", "Register", "sa{sv}", (ref MessageWriter w) =>
            {
                w.WriteString("codetime");
                w.WriteDictionary(new Dictionary<string, VariantValue>());
            });
            await bus.Listen(new() { Interface = Shortcuts, Member = "Activated", Path = Root }, r => (r.ReadObjectPathAsString(), r.ReadString()), v => { if (!disposed && v.Item1 == session && v.Item2 == "toggle") pressed(); });
            var created = await Request("CreateSession", "a{sv}", b => b.Options = new() { ["session_handle_token"] = "codetime" });
            if (created is null || !created.TryGetValue("session_handle", out var handle)) return;
            session = handle.Type == VariantValueType.ObjectPath ? handle.GetObjectPathAsString() : handle.GetString();
            var trigger = string.Concat(key.Modifiers.ToString().Split(", ").Select(m => (m == "Super" ? "LOGO" : m.ToUpperInvariant()) + "+")) + (key.Key.Length == 1 ? key.Key.ToLowerInvariant() : key.Key == "Space" ? "space" : key.Key);
            await Request("BindShortcuts", "oa(sa{sv})sa{sv}", b => (b.Session, b.Trigger) = (session, trigger));
        }
        catch (Exception e) when (e is TimeoutException or DBusExceptionBase or InvalidOperationException) { }
    }

    /// Collects the arguments, because a writer cannot be captured by a lambda.
    private sealed class MessageWriterBox(string token)
    {
        public Dictionary<string, VariantValue> Options = [];
        public string? Session, Trigger;

        public void Flush(ref MessageWriter w)
        {
            if (Session is not null)
            {
                w.WriteObjectPath(Session);
                var list = w.WriteArrayStart(DBusType.Struct);
                w.WriteStructureStart();
                w.WriteString("toggle");
                w.WriteDictionary(new Dictionary<string, VariantValue> { ["description"] = "Start or stop the timer", ["preferred_trigger"] = Trigger! });
                w.WriteArrayEnd(list);
                w.WriteString("");
            }
            Options["handle_token"] = token;
            w.WriteDictionary(Options);
        }
    }

    public void Dispose()
    {
        disposed = true;
        if (session.Length > 0) _ = bus.Call(Service, session, "org.freedesktop.portal.Session", "Close");
    }
}
