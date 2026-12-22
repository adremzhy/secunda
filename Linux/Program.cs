using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Threading;
using CodeTime;

string[] commands = ["", "--toggle", "--start", "--stop", "--settings", "--quit", "--login"];
var command = args.Length > 0 ? args[0] : "";
if (command == "--version") { Console.WriteLine("CodeTime " + Links.Version); return 0; }
if (args.Length > 1 || !commands.Contains(command))
{
    Console.WriteLine("""
        CodeTime, a coding timer.

          codetime             open the window
          codetime --toggle    start or stop the timer
          codetime --start     start the timer
          codetime --stop      stop the timer
          codetime --settings  open the settings
          codetime --quit      quit
          codetime --version   print the version

        A command goes to the running copy if there is one.
        """);
    return command == "--help" ? 0 : 2;
}
if (Environment.GetEnvironmentVariable("DISPLAY") is not { Length: > 0 })
{
    Console.Error.WriteLine("CodeTime needs a graphical session: DISPLAY is not set. On Wayland, Xwayland must be available.");
    return 1;
}

var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
// The XDG rules ignore relative paths.
string Base(string name, string standard) => Environment.GetEnvironmentVariable(name) is ['/', ..] path ? path : Path.Combine(home, standard);
var data = Path.Combine(Base("XDG_DATA_HOME", ".local/share"), "CodeTime");
var config = Base("XDG_CONFIG_HOME", ".config");
var runtime = Base("XDG_RUNTIME_DIR", ".local/share/CodeTime");
var languages = new[] { "LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG" }.Select(n => Environment.GetEnvironmentVariable(n) ?? "").SelectMany(v => v.Split(':')).Where(v => v.Length > 0);

Instance? single;
try { single = Instance.Take(data, Path.Combine(runtime, "codetime-" + Machine.From("", data).Id), command); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException)
{
    Console.Error.WriteLine($"CodeTime cannot use {data}: {e.Message}");
    return 1;
}
if (single is null) return 0;
// Nothing is running, so there is nothing to stop.
if (command is "--stop" or "--quit") { single.Dispose(); return 0; }

Shell? shell = null;
var app = AppBuilder.Configure(() => new App((application, lifetime) =>
    {
        shell = new Shell(application, lifetime, new LinuxPlatform(config), new(data, Path.Combine(config, "CodeTime", "settings.json"), Path.Combine(home, "CodeTime Backups"), Lang.Preferred(languages), !LinuxPlatform.Wayland));
        single.Listen(shell.Run);
        Dispatcher.UIThread.Post(() => shell.Run(command));
        return shell;
    }))
    .UsePlatformDetect().WithInterFont().With(new X11PlatformOptions { WmClass = "codetime" });
// A logout, kill or Ctrl+C in the terminal saves the session first.
var signals = new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGINT }.Select(s => PosixSignalRegistration.Create(s, context =>
{
    context.Cancel = true;
    Dispatcher.UIThread.Post(() => shell?.Quit("quit"));
})).ToArray();
var code = app.StartWithClassicDesktopLifetime([]);
shell?.End("quit");
foreach (var signal in signals) signal.Dispose();
single.Dispose();
return code;
