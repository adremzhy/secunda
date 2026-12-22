using Avalonia.Controls;

namespace CodeTime;

public enum Answer { Resume, Count, Open }
public enum HotKeyState { Ready, Taken, Unavailable }

/// Everything the app asks from the operating system. Each system folder has its own implementation.
/// Events arrive on the main thread.
public interface IPlatform : ISystem, IDisposable
{
    /// Runs before the computer sleeps. The system waits until the handlers return.
    event Action? Sleeping;
    event Action? Woke;
    event Action? ScreenLocked;
    event Action? ScreenUnlocked;
    /// A shutdown or restart has begun.
    event Action? Ending;
    event Action? HotKeyPressed;
    event Action<Answer>? Answered;

    /// Starts listening once the main loop runs.
    void Connect();
    bool ReportsIdle { get; }
    /// False when closing the window would leave no visible way back.
    bool TrayVisible { get; }
    HotKeyState SetHotKey(HotKey? key);
    /// The system assigns the shortcut itself, so the app cannot show or change it.
    bool SystemHotKey { get; }
    /// What a system shortcut should run when the app cannot register one.
    string ToggleCommand { get; }
    void Remind(string title, string body, string resume, string count);
    void ClearReminder();
    /// Keeps the small panel on the desktop, under other windows.
    void KeepBelow(Window window);
}
