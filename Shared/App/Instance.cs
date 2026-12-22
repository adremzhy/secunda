using System.IO.Pipes;
using Avalonia.Threading;

namespace CodeTime;

/// One running copy per history. A second start passes its command on and leaves.
public sealed class Instance : IDisposable
{
    private readonly FileStream guard;
    private readonly string pipe;
    private readonly CancellationTokenSource stop = new();

    private Instance(FileStream guard, string pipe) => (this.guard, this.pipe) = (guard, pipe);

    /// Null when another copy took the command.
    public static Instance? Take(string data, string pipe, string command)
    {
        Directory.CreateDirectory(data);
        for (var attempt = 0; ; attempt++)
        {
            try { return new(new FileStream(Path.Combine(data, "CodeTime.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None), pipe); }
            catch (IOException) when (attempt < 8) { }
            try
            {
                using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(1500);
                using var writer = new StreamWriter(client);
                writer.WriteLine(command);
                return null;
            }
            // The other copy is still starting or just quitting.
            catch (Exception e) when (e is TimeoutException or IOException) { Thread.Sleep(200); }
        }
    }

    public void Listen(Action<string> run) => _ = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
            try
            {
                await using var server = new NamedPipeServerStream(pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(stop.Token);
                using var reader = new StreamReader(server);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                limit.CancelAfter(2000);
                var command = await reader.ReadLineAsync(limit.Token) ?? "";
                Dispatcher.UIThread.Post(() => run(command));
            }
            catch (IOException) { await Task.Delay(500); }
            catch (OperationCanceledException) { }
    });

    public void Dispose()
    {
        stop.Cancel();
        guard.Dispose();
    }
}
