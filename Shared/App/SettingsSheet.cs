using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace CodeTime;

public static class Links
{
    public const string GitHub = "https://github.com/adremzhy", Repository = GitHub + "/CodeTime", LinkedIn = "https://www.linkedin.com/in/aider-dremzhy-7403a1239", Telegram = "https://t.me/buildtestdeploy";
    public const string Release = "https://api.github.com/repos/adremzhy/CodeTime/releases/latest";
    /// Payment happens on this page in the browser, the app handles no card data.
    public const string Support = "https://ko-fi.com/adremzhy";
    public static string Version => typeof(Links).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
}

public sealed class SettingsSheet(Shell shell) : Sheet(shell, 580, 660)
{
    private ScrollViewer? scroll;
    private readonly ContentControl updates = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private string? seen;
    private readonly TextBlock status = Ui.Text("", 13, wrap: true);

    protected override void Refresh()
    {
        status.Text = Model.BackupStatus;
        // Typing or clicking a switch must not rebuild the list under the pointer unless something else depends on it.
        if (Shape() == seen) return;
        var offset = scroll?.Offset ?? default;
        Rebuild();
        if (scroll is not null) Avalonia.Threading.Dispatcher.UIThread.Post(() => scroll.Offset = offset, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private string Shape()
    {
        var p = Model.Preferences;
        return string.Join('|', p.HotKeyEnabled, p.HotKey.Label, p.Goal, p.Idle, p.Folder, p.OnLogin, Shell.Platform.OpensAtLogin, Model.Live is null, Model.Recovery is null, Model.Sessions.Count == 0, Model.Tags.Count,
            string.Join(',', Model.Tags.Select(t => t.Id + t.Name)), Model.Warning, p.AutomaticProject, Shell.HotKey, p.Backup, p.Tray, p.Desktop);
    }

    private Grid Switch(string label, bool value, Func<Preferences, bool, Preferences> change, bool enabled = true)
    {
        var toggle = Ui.Switch(L[label], value, on => Model.Preferences = change(Model.Preferences, on));
        toggle.IsEnabled = enabled;
        return Ui.Spread(12, Ui.Text(L[label], wrap: true), toggle);
    }

    private Grid Row(string label, params Control[] controls) => Ui.Spread(8, Ui.Text(L[label], wrap: true), controls);

    protected override Control Build()
    {
        seen = Shape();
        var p = Model.Preferences;
        Model.Language.ToString();
        status.Text = Model.BackupStatus;
        status.Foreground = P.Sub;
        if (updates.Parent is Panel old) old.Children.Remove(updates); else if (updates.Parent is Border frame) frame.Child = null;
        if (status.Parent is Border holder) holder.Child = null;
        updates.Content = new UpdateCheck(Shell);
        var themes = new[] { ("Как в системе", Scheme.System), ("Светлое", Scheme.Light), ("Оливковое", Scheme.Olive), ("Тёмное", Scheme.Dark) };
        var modes = new[] { ("Спрашивать каждый раз", StartMode.Ask), ("Последний проект", StartMode.Last), ("Без проекта", StartMode.None) };
        var automatic = new[] { (L["Последний проект"], "last"), (L["Без проекта"], "none") }.Concat(Model.Tags.Select(t => (t.Name, t.Id))).ToArray();
        var idle = Ui.Stepper(P, p.IdleMinutes, 1, 120, 1, m => L.Pick($"{m} мин", $"{m} min", $"{m} min"), m => Model.Preferences = Model.Preferences with { IdleMinutes = m }, L["Вычитать простой и ставить на паузу"]);
        idle.IsEnabled = p.Idle && Shell.Platform.ReportsIdle;
        var stopped = Model.Live is null;
        scroll = new ScrollViewer
        {
            Content = Ui.Column(18,
                Model.Warning is { } warning ? Trouble(warning) : null,
                Ui.Section(P, L["Основные"],
                    Row("Язык", Ui.Combo(Lang.All.Select(l => (l.Name, l)).ToArray(), L, l => Model.Language = l, L["Язык"])),
                    Row("Оформление", Ui.Combo(themes.Select(t => (L[t.Item1], t.Item2)).ToArray(), p.Theme, t => Model.Preferences = Model.Preferences with { Theme = t }, L["Оформление"])),
                    Ui.Spread(12, Ui.Text(L["Запускать при входе в систему"], wrap: true), Ui.Switch(L["Запускать при входе в систему"], Shell.Platform.OpensAtLogin, Shell.OpenAtLogin)),
                    Switch("Показывать таймер в трее", p.Tray, (x, on) => x with { Tray = on }),
                    Switch("Дополнительная панель на рабочем столе", p.Desktop, (x, on) => x with { Desktop = on }),
                    Switch("Показывать серию дней", p.Streak, (x, on) => x with { Streak = on }),
                    Switch("Старт и стоп с клавиатуры в любой программе", p.HotKeyEnabled, (x, on) => x with { HotKeyEnabled = on }),
                    p.HotKeyEnabled ? Shortcut() : null),
                Ui.Section(P, L["Таймер"],
                    Row("При старте", Ui.Combo(modes.Select(m => (L[m.Item1], m.Item2)).ToArray(), p.Mode, m => Model.Preferences = Model.Preferences with { Mode = m }, L["При старте"])),
                    Switch("Цель на день", p.Goal, (x, on) => x with { Goal = on }),
                    p.Goal ? Row("Цель на день", Ui.Stepper(P, p.GoalMinutes, 5, 1440, 5, m => L.Units(m * 60), m => Model.Preferences = Model.Preferences with { GoalMinutes = m }, L["Цель на день"])) : null),
                Ui.Section(P, L["Теги"], Ui.Spread(8, Ui.Text($"{L["Тегов:"]} {Model.Tags.Count}"), Ui.Push(L["Управление тегами…"], Shell.ManageTags))),
                Ui.Section(P, L["Автоматический запуск таймера"],
                    Ui.Spread(12, Ui.Text(L["При входе в систему"]), Ui.Switch(L["При входе в систему"], p.OnLogin && Shell.Platform.OpensAtLogin, on =>
                    {
                        if (on && !Shell.Platform.OpensAtLogin) Shell.OpenAtLogin(true);
                        Model.Preferences = Model.Preferences with { OnLogin = on && Shell.Platform.OpensAtLogin };
                    })),
                    Switch("После пробуждения", p.OnWake, (x, on) => x with { OnWake = on }),
                    Switch("После разблокировки", p.OnUnlock, (x, on) => x with { OnUnlock = on }),
                    Row("Проект для автозапуска", Ui.Combo(automatic, p.AutomaticProject, id => Model.Preferences = Model.Preferences with { AutomaticProject = id }, L["Проект для автозапуска"]))),
                Ui.Section(P, L["Защита от забытого таймера"],
                    Switch("Вычитать простой и ставить на паузу", p.Idle, (x, on) => x with { Idle = on }, Shell.Platform.ReportsIdle),
                    Ui.Spread(8, Ui.Text(L.Pick("Без действий в течение", "After inactivity of", "Tras un tiempo sin actividad de"), wrap: true), idle),
                    Shell.Platform.ReportsIdle ? null : Trouble("Система не сообщает о бездействии, поэтому автопауза недоступна."),
                    Switch("Пауза при переходе в сон", p.Sleep, (x, on) => x with { Sleep = on }),
                    Switch("Пауза при блокировке экрана", p.Lock, (x, on) => x with { Lock = on }),
                    Switch("Напоминать о паузе, когда я вернусь", p.Notify, (x, on) => x with { Notify = on })),
                Ui.Section(P, L["Данные и резервные копии"],
                    Ui.Column(8, Path(Model.Database), Ui.Row(8, Ui.Push(L["Показать базу"], () => Shell.OpenFolder(System.IO.Path.GetDirectoryName(Model.Database)!)), Ui.Push(L["Экспорт CSV"], () => Export(false)), Ui.Push(L["Экспорт JSON"], () => Export(true)))),
                    Ui.Column(8, Ui.Push(L["Сохранить историю для переноса…"], Transfer).With(b => b.IsEnabled = stopped && Model.Recovery is null), Note(L["Останови таймер и сохрани файл SQLite. На другом компьютере выбери «Восстановить…»."])),
                    Switch("Автоматические копии", p.Backup, (x, on) => x with { Backup = on }),
                    Ui.Column(8, Path(p.Folder), Ui.Row(8, Ui.Push(L["Выбрать папку…"], ChooseFolder), Ui.Push(L["Открыть папку"], () => Shell.OpenFolder(p.Folder))),
                        Ui.Row(8, Ui.Push(L["Создать копию"], () => Model.Backup(true)).With(b => b.IsEnabled = Model.Recovery is null), Ui.Push(L["Восстановить…"], Restore).With(b => b.IsEnabled = stopped))),
                    status, Note(L["После сессии обновляется Latest.sqlite. Хранятся до 30 дневных и 12 месячных копий. У каждого компьютера своя папка. Если история резко уменьшилась, прежняя копия остаётся в файле Kept. Для защиты от поломки диска выбери облачную папку или внешний диск."])),
                Ui.Section(P, L["Сброс"],
                    Row("Вся история сессий", Ui.Push(L["Удалить все сессии…"], ResetSessions, color: P.Danger).With(b => b.IsEnabled = Model.Sessions.Count + Model.Tags.Count > 0)),
                    Row("Настройки приложения", Ui.Push(L["Сбросить настройки…"], ResetSettings, color: P.Danger))),
                Ui.Section(P, null, Ui.Link(P, L["О разработчике"], Shell.ShowAbout, Glyph.Info).With(b => b.HorizontalAlignment = HorizontalAlignment.Left), updates, Shell.SupportButton())
            ).With(c => c.Margin = new(0, 4, 16, 4))
        };
        return Ui.Rows("Auto,*", 12, Heading("Настройки"), scroll);
    }

    private SelectableTextBlock Path(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = P.Sub };

    private Control Shortcut()
    {
        if (Shell.Platform.SystemHotKey) return Note(L["Сочетание задаётся в настройках системы."]);
        if (Shell.HotKey == HotKeyState.Unavailable) return Ui.Column(4, Note(L["Система не разрешает назначать сочетание. Добавь в её настройках команду:"]), Path(Shell.Platform.ToggleCommand));
        return Row("Сочетание клавиш", new HotKeyField(L, Model.Preferences.HotKey, key => Model.Preferences = Model.Preferences with { HotKey = key }));
    }

    private void ResetSessions() => Shell.Ask($"{L["Удалить все сессии?"]} ({Model.Sessions.Count})", L["Таймер остановится. Сначала сохранится копия BeforeReset, её можно вернуть через «Восстановить…». Отменить через Ctrl+Z нельзя."],
        [("Удалить сессии", () => Model.ResetSessions(false), true), .. Model.Tags.Count == 0 ? Array.Empty<(string, Action, bool)>() : [("Удалить сессии и теги", () => Model.ResetSessions(true), true)]]);

    private void ResetSettings() => Shell.Ask(L["Сбросить настройки?"], L["Язык, оформление, таймер, сочетание клавиш и папка копий станут как при первом запуске. Сессии, теги и готовые копии останутся."], ("Сбросить настройки", () => Model.ResetSettings(Shell.Preferred), true));

    // MARK: files

    private async Task Files(Func<Task> work)
    {
        try { await work(); }
        catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException) { Model.Warning = e.Message; }
    }

    private async Task<string?> Destination(string name, string extension)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = name, DefaultExtension = extension, ShowOverwritePrompt = true, FileTypeChoices = [new(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }] });
        return file?.TryGetLocalPath();
    }

    private async void Export(bool json) => await Files(async () =>
    {
        if (await Destination(json ? "CodeTime.json" : "CodeTime.csv", json ? "json" : "csv") is not { } path) return;
        var temp = path + ".new";
        await File.WriteAllBytesAsync(temp, json ? Archive.Json(Model.Sessions) : Archive.Csv(Model.Sessions));
        File.Move(temp, path, true);
    });

    private async void Transfer() => await Files(async () =>
    {
        if (await Destination($"CodeTime-{Archive.Stamp(DateTime.Now)}.sqlite", "sqlite") is { } path) Model.Transfer(path);
    });

    private async void ChooseFolder() => await Files(async () =>
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new());
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) Model.Preferences = Model.Preferences with { Folder = System.IO.Path.Combine(path, "CodeTime Backups") };
    });

    private async void Restore() => await Files(async () =>
    {
        var nearest = new[] { Model.BackupFolder, Model.Preferences.Folder }.FirstOrDefault(Directory.Exists);
        var start = nearest is null ? null : await StorageProvider.TryGetFolderFromPathAsync(nearest);
        var files = await StorageProvider.OpenFilePickerAsync(new() { SuggestedStartLocation = start, FileTypeFilter = [new("SQLite") { Patterns = ["*.sqlite", "*.db"] }, FilePickerFileTypes.All] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        int count;
        using (var copy = new Store(path, true)) count = copy.Count();
        Shell.Ask(L["Заменить текущую историю?"], L.Pick($"Сессий в копии — {count}. Старая база сохранится в папке приложения.", $"This backup contains {count} {(count == 1 ? "session" : "sessions")}. The current database will be saved in the app’s data folder.", $"Sesiones en la copia: {count}. Se guardará la base actual en la carpeta de la aplicación."),
            ("Восстановить", () => _ = Files(() => { Model.Restore(path); return Task.CompletedTask; }), false));
    });
}

/// Click, then press the new combination. Escape keeps the old one.
public sealed class HotKeyField : UserControl
{
    private bool listening;

    public HotKeyField(Lang lang, HotKey value, Action<HotKey> changed)
    {
        var button = new Button { Content = value.Label, MinWidth = 160, HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(button, lang["Сочетание клавиш"] + " " + value.Label);
        void Listen(bool on)
        {
            listening = on;
            button.Content = on ? lang["Нажми сочетание…"] : value.Label;
        }
        button.Click += (_, _) => Listen(!listening);
        button.LostFocus += (_, _) => Listen(false);
        button.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!listening) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { Listen(false); return; }
            var keys = Keys.None;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) keys |= Keys.Ctrl;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) keys |= Keys.Alt;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) keys |= Keys.Shift;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Meta)) keys |= Keys.Super;
            // Shift or Alt alone would swallow ordinary typing in every app.
            if (!keys.HasFlag(Keys.Ctrl) && !keys.HasFlag(Keys.Super) || KeyName(e) is not { } name) return;
            value = new(keys, name);
            Listen(false);
            changed(value);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Content = button;
    }

    private static string? KeyName(KeyEventArgs e)
    {
        if (e.Key is >= Key.A and <= Key.Z or >= Key.F1 and <= Key.F12) return e.Key.ToString();
        var name = e.PhysicalKey.ToString();
        if (e.PhysicalKey is >= PhysicalKey.A and <= PhysicalKey.Z) return name;
        if (e.PhysicalKey is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9) return name[5..];
        return e.Key is Key.Space or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.Insert ? e.Key.ToString() : null;
    }
}

/// Runs only after a click. Nothing is sent except the request itself.
public sealed class UpdateCheck : UserControl
{
    public UpdateCheck(Shell shell)
    {
        var (lang, p) = (shell.Model.Language, shell.Palette);
        var result = Ui.Column(6);
        var button = Ui.Push(lang["Проверить обновления"], () => { });
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            button.Content = lang["Проверяю…"];
            result.Children.Clear();
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("CodeTime");
                using var response = await client.GetAsync(Links.Release);
                shell.Model.Settings.Set("hasPublicRelease", response.IsSuccessStatusCode);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { result.Children.Add(Ui.Text(lang["Публичных релизов пока нет"], color: p.Sub)); return; }
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var tag = json.RootElement.GetProperty("tag_name").GetString() ?? "";
                if (!Clock.Newer(tag, Links.Version)) { result.Children.Add(Ui.Text(lang["Установлена последняя версия"], color: p.Sub)); return; }
                var notes = json.RootElement.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
                result.Children.Add(Ui.Text(lang["Доступно обновление"], color: p.Sub));
                result.Children.Add(Ui.Link(p, "CodeTime " + tag, () => shell.OpenLink(Links.Repository + "/releases/latest"), Glyph.Out).With(b => b.HorizontalAlignment = HorizontalAlignment.Left));
                result.Children.Add(new ScrollViewer { MaxHeight = 90, Content = new SelectableTextBlock { Text = notes.Length > 5000 ? notes[..5000] : notes, TextWrapping = TextWrapping.Wrap, FontSize = 12 } });
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { result.Children.Add(Ui.Text(lang["Не удалось проверить обновления"], color: p.Sub)); }
            finally
            {
                button.IsEnabled = true;
                button.Content = lang["Проверить обновления"];
            }
        };
        Content = Ui.Column(6, button, result);
    }
}

public sealed class AboutSheet(Shell shell) : Sheet(shell, 460)
{
    protected override Control Build()
    {
        var released = Model.Settings.Get("hasPublicRelease", false);
        Button Contact(string title, string icon, string handle, string url) => Ui.Bare(Ui.Spread(8, Ui.Row(9, new Glyph(icon, 17), Ui.Text(title)), Ui.Text(handle), new Glyph(Glyph.Out, 12)), () => Shell.OpenLink(url), $"{title} {handle}").With(b => b.Foreground = P.Accent);
        return Ui.Column(13, Heading("О разработчике"),
            new Image { Source = Shell.Logo, Width = 68, Height = 68 }, Center(Ui.Text("CodeTime", 24, FontWeight.Bold)), Center(Ui.Text($"{L["Версия"]} {Links.Version}", color: P.Sub)),
            Ui.Section(P, null, Ui.Spread(8, Ui.Row(9, new Glyph(Glyph.Person, 17), Ui.Text(L["Разработчик"])), Ui.Text("Aider Dremzhy")),
                Contact("GitHub", Glyph.Code, "@adremzhy", Links.GitHub), Contact("LinkedIn", Glyph.Person, "Aider Dremzhy", Links.LinkedIn), Contact("Telegram", Glyph.Send, "@buildtestdeploy", Links.Telegram),
                Contact(L["Сообщить об ошибке"], Glyph.Bug, released ? "GitHub" : "Telegram", released ? Links.Repository + "/issues/new/choose" : Links.Telegram),
                released ? Contact(L["Проект на GitHub"], Glyph.Folder, "CodeTime", Links.Repository) : null),
            new UpdateCheck(Shell) { HorizontalAlignment = HorizontalAlignment.Center }, Shell.SupportButton().With(b => b.HorizontalAlignment = HorizontalAlignment.Center));
    }
}
