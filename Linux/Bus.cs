using Avalonia.Threading;
using Tmds.DBus.Protocol;

namespace CodeTime;

/// A thin layer over D-Bus. Every service is optional: a missing one returns the fallback.
internal sealed class Bus : IDisposable
{
    public delegate void Body(ref MessageWriter writer);
    private readonly DBusConnection connection;
    private Bus(DBusConnection connection) => this.connection = connection;
    public string Name => connection.UniqueName ?? "";
    public void Dispose() => connection.Dispose();

    public static async Task<Bus?> Open(string? address)
    {
        if (string.IsNullOrEmpty(address)) return null;
        var connection = new DBusConnection(address);
        try
        {
            await connection.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            return new(connection);
        }
        catch (Exception)
        {
            connection.Dispose();
            return null;
        }
    }

    private MessageBuffer Message(string service, string path, string type, string member, string? signature, Body? body)
    {
        var writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(service, path, type, member, signature);
            body?.Invoke(ref writer);
            return writer.CreateMessage();
        }
        finally { writer.Dispose(); }
    }

    public async Task<T> Call<T>(string service, string path, string type, string member, string? signature, Body? body, Func<Reader, T> read, T fallback)
    {
        try
        {
            return await connection.CallMethodAsync(Message(service, path, type, member, signature, body), (Message m, object? _) => read(m.GetBodyReader()), null).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (Exception) { return fallback; }
    }

    public Task<bool> Call(string service, string path, string type, string member, string? signature = null, Body? body = null) => Call(service, path, type, member, signature, body, _ => true, false);

    public Task<bool> Owned(string name) => Call("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s", (ref MessageWriter w) => w.WriteString(name), r => r.ReadBool(), false);

    /// Runs the action on the main thread, or right where the signal arrives.
    public async Task Listen<T>(MatchRule rule, Func<Reader, T> read, Action<T> act, bool direct = false)
    {
        rule.Type = MessageType.Signal;
        try
        {
            await connection.AddMatchAsync(rule, (Message m, object? _) => read(m.GetBodyReader()), (Notification<T> n) =>
            {
                if (!n.HasValue) return;
                var value = n.Value;
                if (direct) act(value); else Dispatcher.UIThread.Post(() => act(value));
            }, false, ObserverFlags.None, null).ConfigureAwait(false);
        }
        catch (Exception) { }
    }
}
