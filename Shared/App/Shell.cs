using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace CodeTime;

/// Where the app keeps its files. Chosen by each system.
public sealed record Places(string Data, string Settings, string Backups, Lang Preferred, bool HotKey = true);

/// Connects the model with the windows, the tray and the system.
public sealed class Shell
{
    private readonly Application app;
    private readonly IClassicDesktopStyleApplicationLifetime lifetime;
    private readonly Places places;
    private readonly List<Sheet> sheets = [];
    private readonly DispatcherTimer pulse = new(), second = new() { Interval = TimeSpan.FromSeconds(1) };
    private MainWindow? main;
    private PanelWindow? panel;
    private TrayIcon? tray;
    private bool? trayRunning;
    private Instant lastPulse = Instant.Now;
    private int minute;
    private bool quitting, following;

    public Model Model { get; }
    public IPlatform Platform { get; }
    public Palette Palette { get; private set; } = new(true, false);
    public HotKeyState HotKey { get; private set; } = HotKeyState.Ready;
    public Lang Preferred => places.Preferred;
    public Bitmap Logo { get; }
    public WindowIcon AppIcon { get; }
    /// The model or the look changed.
    public event Action? Changed;

    public Shell(Application app, IClassicDesktopStyleApplicationLifetime lifetime, IPlatform platform, Places places)
    {
        (this.app, this.lifetime, Platform, this.places) = (app, lifetime, platform, places);
        lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        lifetime.ShutdownRequested += (_, _) => End("quit");
        using (var logo = AssetLoader.Open(new("avares://CodeTime.App/Icon.png"))) Logo = new(logo);
        AppIcon = new(Logo);
        // A hidden window has no Dock icon here, so the tray is on from the start. The other defaults match the macOS app.
        Model = new(places.Data, places.Settings, new Preferences { Folder = places.Backups, HotKeyEnabled = places.HotKey, Tray = true }, platform, places.Preferred);
        Dress();
        app.ActualThemeVariantChanged += (_, _) => { if (!following) Follow(); };
        Model.Changed += Follow;
        Model.Reveal += ShowMain;
        Model.Choose += () => _ = Choose();
        Model.Returned += s =>
        {
            var l = Model.Language;
            platform.Remind(l["Таймер на паузе"], $"{l["Пауза началась в"]} {l.Date(s.End!.Value, "HH:mm")}. {l["Продолжить или засчитать это время?"]}", l["Продолжить"], l["Засчитать простой"]);
        };
        platform.Sleeping += () => Model.Check(sleeping: true);
        platform.Woke += () => { Wake(); Model.Automatic(Trigger.Wake); };
        platform.ScreenLocked += () => { Model.Locked = true; Model.Check(locking: true); };
        platform.ScreenUnlocked += () => { Model.Locked = false; Model.Automatic(Trigger.Unlock); };
        platform.Ending += () => End("quit");
        platform.HotKeyPressed += Toggle;
        platform.Answered += answer =>
        {
            if (answer == Answer.Resume) Model.Resume(); else if (answer == Answer.Count) Model.CountPause(); else ShowMain();
        };
        pulse.Tick += (_, _) => Pulse();
        second.Tick += (_, _) => Tick();
        platform.Connect();
        Follow();
        pulse.Start();
        Model.FindBackup();
    }

    /// The first start, or a command from a second one.
    public void Run(string command)
    {
        switch (command)
        {
            case "--toggle": Toggle(); break;
            case "--start": Timer(true); break;
            case "--stop": Timer(false); break;
            case "--settings": ShowSettings(); break;
            case "--quit": Quit("quit"); break;
            case "--login":
                Model.Automatic(Trigger.Login);
                if (Model.Recovery is not null || Model.Warning is not null || Model.Choosing) ShowMain();
                break;
            default: ShowMain(); break;
        }
    }

    private void Toggle() => Timer(Model.Live is null);

    private void Timer(bool start)
    {
        if (start) Model.Start(); else Model.Stop();
        if (Model.Recovery is not null || Model.Warning is not null) ShowMain();
    }

    // MARK: time

    private void Pulse()
    {
        var now = Instant.Now;
        // The clock ran on while the app did not: the computer slept without telling.
        if (now - lastPulse > pulse.Interval.TotalSeconds + 90)
        {
            if (Model.Preferences.Sleep) Model.Check(lastPulse, sleeping: true, idle: 0);
            Wake();
        }
        lastPulse = now;
        Model.Check();
        Model.CheckReturn();
        if (Model.Zone.Day(now) != Model.Today) Wake();
        else if (Model.Live is not null && (int)(now.Seconds / 60) != minute) Show();
        panel?.Remember();
        Schedule();
    }

    public void Wake()
    {
        Model.RefreshDay();
        Model.Check();
    }

    private void Schedule()
    {
        var interval = TimeSpan.FromSeconds(Model.AwaitsReturn ? 5 : Model.Live is not null ? 15 : Math.Clamp(Model.Zone.Start(Model.Today.AddDays(1)) - Instant.Now + 0.2, 1, 60));
        if (pulse.Interval != interval) pulse.Interval = interval;
    }

    private void Tick()
    {
        if (main is { IsVisible: true, WindowState: not WindowState.Minimized }) main.Tick();
        panel?.Tick();
        foreach (var report in sheets.OfType<ReportSheet>()) report.Tick();
    }

    // MARK: look

    private void Dress()
    {
        following = true;
        var theme = Model.Preferences.Theme;
        app.RequestedThemeVariant = theme switch { Scheme.System => ThemeVariant.Default, Scheme.Dark => ThemeVariant.Dark, _ => ThemeVariant.Light };
        Palette = Palette.For(theme, app.ActualThemeVariant != ThemeVariant.Dark);
        var accent = Color.FromUInt32(0xff000000 | (uint)Palette.AccentRgb);
        foreach (var name in new[] { "", "Dark1", "Dark2", "Dark3", "Light1", "Light2", "Light3" }) app.Resources["SystemAccentColor" + name] = accent;
        // White text is hard to read on the bright accent of the dark theme.
        foreach (var name in new[] { "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" }) app.Resources[name] = Palette.OnDay;
        foreach (var name in new[] { "ToolTipBackground", "MenuFlyoutPresenterBackground", "ComboBoxDropDownBackground" }) app.Resources[name] = Palette.Of(Palette.Light ? Palette.Olive ? 0xfffbef : 0xffffff : 0x232e3c);
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        var l = Model.Language;
        string[] Months(string format) => [.. Enumerable.Range(1, 12).Select(m => Lang.Capital(l.Date(new DateOnly(2026, m, 1), format))), ""];
        // 4 January 2026 is a Sunday, where .NET weeks begin.
        string[] days = [.. Enumerable.Range(4, 7).Select(d => Lang.Capital(l.Date(new DateOnly(2026, 1, d), "EEE")))];
        var format = culture.DateTimeFormat;
        (format.MonthNames, format.MonthGenitiveNames) = (Months("LLLL"), Months("LLLL"));
        (format.AbbreviatedMonthNames, format.AbbreviatedMonthGenitiveNames) = (Months("LLL"), Months("LLL"));
        (format.DayNames, format.AbbreviatedDayNames, format.ShortestDayNames, format.FirstDayOfWeek) = (days, days, days, DayOfWeek.Monday);
        format.YearMonthPattern = "MMMM yyyy";
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        following = false;
    }

    private (Lang, Scheme)? dressed;
    private (bool, HotKey)? keys;

    private void Follow()
    {
        if (quitting) return;
        var p = Model.Preferences;
        var system = Palette.For(p.Theme, app.ActualThemeVariant != ThemeVariant.Dark);
        if (dressed != (Model.Language, p.Theme) || system != Palette)
        {
            dressed = (Model.Language, p.Theme);
            Dress();
        }
        if (keys != (p.HotKeyEnabled, p.HotKey))
        {
            keys = (p.HotKeyEnabled, p.HotKey);
            HotKey = Platform.SetHotKey(p.HotKeyEnabled ? p.HotKey : null);
            if (HotKey == HotKeyState.Taken) Dispatcher.UIThread.Post(() => Model.Warning = "Сочетание клавиш уже занято другой программой. Выбери другое в настройках.");
        }
        if (Model.Live is not null) Platform.ClearReminder();
        if (p.Desktop && panel is null) (panel = new(this)).Show();
        else if (!p.Desktop && panel is not null)
        {
            panel.Remember();
            panel.Close();
            panel = null;
        }
        second.IsEnabled = Model.Live is not null;
        Tray();
        Schedule();
        Show();
        Changed?.Invoke();
    }

    /// Draws again what depends on the current minute.
    private void Show()
    {
        minute = (int)(Instant.Now.Seconds / 60);
        if (main?.IsVisible == true) main.Update();
        panel?.Update();
        if (tray is not null) tray.ToolTipText = Title();
        if (tray?.Menu?.Items[0] is NativeMenuItem item) item.Header = Title();
    }

    private string Title() => $"{(Model.Live is null ? "❚❚" : "▶")} {L["Сегодня"]} {Clock.Duration(Model.TodaySeconds(Instant.Now))}";
    private Lang L => Model.Language;

    private void Tray()
    {
        if (!Model.Preferences.Tray)
        {
            if (tray is null) return;
            TrayIcon.SetIcons(app, null);
            tray.Dispose();
            (tray, trayRunning) = (null, null);
            return;
        }
        if (tray is null)
        {
            tray = new();
            tray.Clicked += (_, _) => ShowMain();
        }
        var running = Model.Live is not null;
        if (trayRunning != running) tray.Icon = Sign(running);
        trayRunning = running;
        var menu = new NativeMenu();
        void Add(string text, Action act, bool enabled = true)
        {
            var item = new NativeMenuItem(text) { IsEnabled = enabled };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        Add(Title(), () => { }, false);
        Add(L[running ? "Стоп" : "Старт"], Toggle);
        if (Model.PausedSession() is not null) Add(L["Засчитать простой"], () => Model.CountPause());
        menu.Items.Add(new NativeMenuItemSeparator());
        Add(L["Открыть CodeTime"], ShowMain);
        Add(L["Настройки…"], ShowSettings);
        menu.Items.Add(new NativeMenuItemSeparator());
        Add(L["Завершить CodeTime"], AskQuit);
        tray.Menu = menu;
        tray.ToolTipText = Title();
        if (TrayIcon.GetIcons(app) is null) TrayIcon.SetIcons(app, [tray]);
    }

    /// Panels are dark or light regardless of the app theme, so the sign brings its own background.
    private static WindowIcon Sign(bool running)
    {
        var picture = new RenderTargetBitmap(new(64, 64));
        using (var g = picture.CreateDrawingContext())
        {
            g.DrawRectangle(Palette.Of(running ? 0x1f8f78 : 0x5b6672), null, new Rect(2, 2, 60, 60), 15, 15);
            using (g.PushTransform(Matrix.CreateScale(1.9, 1.9) * Matrix.CreateTranslation(9.2, 9.2)))
                g.DrawGeometry(running ? Brushes.White : null, new Pen(Brushes.White, running ? 1 : 3.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(running ? Glyph.Play : "M8.5 6V18M15.5 6V18"));
        }
        var stream = new MemoryStream();
        picture.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        return new(stream);
    }

    // MARK: windows

    public void ShowMain()
    {
        if (quitting) return;
        Uncover();
        (sheets.Count > 0 ? sheets[^1] : (Window)main!).Activate();
    }

    private void Uncover()
    {
        main ??= new(this);
        if (!main.IsVisible)
        {
            main.Show();
            main.Update();
        }
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
    }

    /// The timer goes on without a window. Quit only when nothing would be left running.
    public void CloseMain()
    {
        var p = Model.Preferences;
        var useful = Model.Live is not null || Model.AwaitsReturn || p.Desktop || p.OnWake || p.OnUnlock || p.Tray && Platform.TrayVisible;
        if (useful) HideMain(); else Quit("quit");
    }

    public void HideMain()
    {
        foreach (var sheet in Enumerable.Reverse(sheets).ToList()) sheet.Close();
        main?.Remember();
        main?.Hide();
    }

    public async Task Present(Sheet sheet)
    {
        // Activating the owner here would take the keyboard back from the new window.
        Uncover();
        Window owner = sheets.Count > 0 ? sheets[^1] : main!;
        sheets.Add(sheet);
        sheet.Opened += (_, _) => sheet.Activate();
        try { await sheet.ShowDialog(owner); }
        finally { sheets.Remove(sheet); }
    }

    private void Once<T>(Func<T> make) where T : Sheet
    {
        if (sheets.OfType<T>().FirstOrDefault() is { } open) { ShowMain(); open.Activate(); }
        else _ = make().Present();
    }

    private async Task Choose()
    {
        try { await new ProjectSheet(this).Present(); }
        finally { Model.Choosing = false; }
    }

    public void ShowSettings() => Once(() => new SettingsSheet(this));
    public void ShowReport() => Once(() => new ReportSheet(this));
    public void ShowAbout() => Once(() => new AboutSheet(this));
    public void ManageTags() => Once(() => new TagSheet(this));
    public void Edit(Session session) => Once(() => new EditSheet(this, session));
    public void Ask(string title, string text, params (string Label, Action Act, bool Danger)[] actions) => _ = new Question(this, title, text, actions).Present();

    public Button SupportButton() => Ui.Push("", () => OpenLink(Links.Support)).With(b => b.Content = Ui.Row(7, new Glyph(Glyph.Cup, 17), Ui.Text(L["Угостить чаем"]))).Tip("ko-fi.com/adremzhy");

    public void OpenLink(string address) => _ = TopLevel.GetTopLevel(main)?.Launcher.LaunchUriAsync(new(address));

    public void OpenFolder(string path)
    {
        try { _ = TopLevel.GetTopLevel(main)?.Launcher.LaunchDirectoryInfoAsync(Directory.CreateDirectory(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Model.Warning = e.Message; }
    }

    public void OpenAtLogin(bool enable)
    {
        try { Platform.OpenAtLogin(enable); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Model.Warning = e.Message; }
        Follow();
    }

    // MARK: quitting

    // Quitting ends the session, and Ctrl+Q is easy to press instead of Ctrl+W.
    public void AskQuit()
    {
        if (Model.Live is null) Quit("quit"); else Once(() => new QuitQuestion(this));
    }

    public void Quit(string reason)
    {
        End(reason);
        lifetime.Shutdown();
    }

    /// Saves everything. Also runs when the session of the user ends.
    public void End(string reason)
    {
        if (quitting) return;
        main?.Remember();
        panel?.Remember();
        Model.Check();
        Model.Stop(reason: reason);
        quitting = true;
        pulse.Stop();
        second.Stop();
        if (tray is not null) { TrayIcon.SetIcons(app, null); tray.Dispose(); }
        Model.Dispose();
        Platform.Dispose();
    }
}

public sealed class App(Func<Application, IClassicDesktopStyleApplicationLifetime, Shell> start) : Application
{
    public Shell? Shell { get; private set; }

    public override void Initialize()
    {
        Name = "CodeTime";
        Styles.Add(new FluentTheme());
        Styles.Add(new Style(x => x.OfType<Button>()) { Setters = { new Setter(Avalonia.Controls.Primitives.TemplatedControl.CornerRadiusProperty, new CornerRadius(7)) } });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) Shell = start(this, desktop);
        base.OnFrameworkInitializationCompleted();
    }
}
