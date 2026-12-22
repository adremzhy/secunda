using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace CodeTime;

/// A date with a calendar and a time as HH:mm. Untouched values keep their seconds.
public sealed class MomentField : UserControl
{
    private readonly Instant original;
    private readonly CalendarDatePicker date;
    private readonly TextBox time;
    private readonly string shown;

    public MomentField(Lang lang, Instant value, string name)
    {
        original = value;
        var wall = Zone.Local.Wall(value);
        shown = wall.ToString("HH:mm");
        date = new CalendarDatePicker { SelectedDate = wall.Date, SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", FirstDayOfWeek = DayOfWeek.Monday, Width = 150 };
        time = new TextBox { Text = shown, Width = 72, MaxLength = 5, TextAlignment = TextAlignment.Center };
        AutomationProperties.SetName(date, lang[name]);
        AutomationProperties.SetName(time, lang[name] + " HH:mm");
        time.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down) || Value is not { } now) return;
            e.Handled = true;
            var moved = Zone.Local.Wall(now).AddMinutes(e.Key == Key.Up ? 1 : -1);
            (time.Text, date.SelectedDate) = (moved.ToString("HH:mm"), moved.Date);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Content = Ui.Row(8, date, time);
    }

    public Instant? Value
    {
        get
        {
            var day = date.SelectedDate?.Date;
            if (day == Zone.Local.Wall(original).Date && time.Text == shown) return original;
            var parts = (time.Text ?? "").Split(':', '.');
            return day is { } d && parts.Length == 2 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m) && h is >= 0 and < 24 && m is >= 0 and < 60
                ? Zone.Local.At(d.AddHours(h).AddMinutes(m)) : null;
        }
    }
}

public sealed class EditSheet(Shell shell, Session row) : Sheet(shell, 580)
{
    private MomentField? start, end;
    private TextBox? title, notes;
    private TagEditor? tags;
    private readonly TextBlock message = Ui.Text("", wrap: true);

    protected override void Refresh() => tags?.Follow();

    protected override Control Build()
    {
        start = new(L, row.Start, "Начало");
        end = new(L, row.End ?? row.Start, "Конец");
        title = new TextBox { Text = title?.Text ?? row.Title };
        notes = new TextBox { Text = notes?.Text ?? row.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 140 };
        AutomationProperties.SetName(title, L["Название"]);
        AutomationProperties.SetName(notes, L["Заметки"]);
        tags = new(Shell, tags?.Selected ?? row.Tags, false);
        var save = Ui.Push(L["Сохранить"], Save, true);
        tags.Changed += () =>
        {
            save.IsEnabled = !tags.Editing;
            notes.Height = tags.Editing ? 84 : 140;
        };
        message.IsVisible = false;
        message.Foreground = P.Warning;
        var stored = Model.Sessions.Any(s => s.Id == row.Id);
        return Ui.Column(16, Ui.Text(L["Сессия"], 21, FontWeight.Bold), Ui.Equal(18, Labeled("Начало", start), Labeled("Конец", end)), Labeled("Название", title), tags, Labeled("Заметки", notes), message,
            Ui.Line(8, stored ? Ui.Push(L["Удалить"], () => Shell.Ask(L["Удалить сессию?"], "", ("Удалить", () => { Close(); Model.Delete(row.Id); }, true)), color: P.Danger) : null, new Gap(), Ui.Push(L["Отмена"], Close), save));
    }

    private void Save()
    {
        try
        {
            if (start!.Value is not { } from || end!.Value is not { } to) throw new Problem("Проверь время сессии");
            Model.SaveEdit(row with { Start = from, End = to, Title = title!.Text, Notes = notes!.Text, Tags = [.. tags!.Selected] }, tags.Catalog);
            Close();
        }
        catch (Problem e)
        {
            message.Text = L[e.Message];
            message.IsVisible = true;
        }
    }
}

public sealed class BatchSheet(Shell shell, HashSet<string> ids, double seconds, Action done) : Sheet(shell, 560, 440)
{
    private SessionPatch patch = new();
    private TagEditor? tags;
    private string project = "";
    private string message = "";

    protected override void Refresh() => tags?.Follow();

    protected override Control Build()
    {
        var kept = tags;
        tags = new(Shell, kept?.Selected ?? [], true);
        var projects = new[] { (L["Не менять"], ""), (L["Убрать основной"], "remove") }.Concat(tags.Catalog.Select(t => (t.Name, t.Id))).ToArray();
        if (projects.All(x => x.Item2 != project)) project = "";
        var apply = Ui.Push(L["Применить"], Apply, true);
        void Check() => apply.IsEnabled = !tags.Editing && (patch.TagAction == TagAction.Keep || tags.Selected.Count > 0) && Filled(patch.TitleAction, patch.Title) && Filled(patch.NotesAction, patch.Notes);
        tags.Changed += Check;
        Control Field(string label, FieldAction action, string text, bool many, Action<FieldAction> choose, Action<string> write)
        {
            var box = new TextBox { Text = text, AcceptsReturn = many, TextWrapping = many ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = many ? 70 : 0, MaxHeight = 120 };
            AutomationProperties.SetName(box, L[label]);
            box.TextChanged += (_, _) => { write(box.Text ?? ""); Check(); };
            return Ui.Column(7, Pick(label, Ui.Combo(SessionPatch.FieldNames.Select((n, i) => (L[n], (FieldAction)i)).ToArray(), action, a => { choose(a); Rebuild(); }, L[label])), action is FieldAction.Replace or FieldAction.Append ? box : null);
        }
        var body = Ui.Column(14,
            Pick("Основной проект", Ui.Combo(projects, project, id => project = id, L["Основной проект"])),
            Note(L["Первый оставшийся тег становится основным. Выбранный проект имеет приоритет."]), Ui.Rule(P),
            Pick("Теги", Ui.Combo(SessionPatch.TagNames.Select((n, i) => (L[n], (TagAction)i)).ToArray(), patch.TagAction, a => { patch = patch with { TagAction = a }; Rebuild(); }, L["Теги"])),
            patch.TagAction == TagAction.Keep ? null : tags, Ui.Rule(P),
            Field("Название", patch.TitleAction, patch.Title, false, a => patch = patch with { TitleAction = a }, t => patch = patch with { Title = t }),
            Field("Заметки", patch.NotesAction, patch.Notes, true, a => patch = patch with { NotesAction = a }, t => patch = patch with { Notes = t }),
            Ui.Row(6, new Glyph(Glyph.Info, 15), Ui.Text(L["Время сессий сохранится"])).With(r => r.Opacity = 0.7));
        Height = patch is { TagAction: TagAction.Keep, TitleAction: FieldAction.Keep, NotesAction: FieldAction.Keep } ? 440 : 580;
        Check();
        return Ui.Rows("Auto,Auto,*,Auto,Auto", 10, Ui.Text(L["Изменить сессии"], 21, FontWeight.Bold), Ui.Text($"{L["Выбрано"]} {ids.Count} · {L.Units(seconds)}", color: P.Sub),
            new ScrollViewer { Content = body.With(b => b.Margin = new(0, 6, 14, 6)) }, message.Length > 0 ? Trouble(message) : new Panel(), Buttons(Ui.Push(L["Отмена"], Close), apply));
    }

    private static bool Filled(FieldAction action, string text) => action is FieldAction.Keep or FieldAction.Clear || !string.IsNullOrWhiteSpace(text);
    private Grid Pick(string label, Control box) => Ui.Spread(12, Ui.Text(L[label], weight: FontWeight.Medium), box.With(b => b.Width = 230));

    private void Apply()
    {
        try
        {
            Model.Apply(patch with { Tags = [.. tags!.Selected], Project = tags.Catalog.FirstOrDefault(t => t.Id == project), ClearProject = project == "remove" }, ids, tags.Catalog);
            Close();
            done();
        }
        catch (Problem e)
        {
            message = e.Message;
            Rebuild();
        }
    }
}

/// Chooses the project for a new session or for the running one.
public sealed class ProjectSheet(Shell shell) : Sheet(shell, 430, 450)
{
    private readonly bool changing = shell.Model.Live is not null;
    private string chosen = (shell.Model.Live?.Project ?? shell.Model.LastProject)?.Id ?? "";
    private string query = "";
    private int rgb = SessionTag.Colors[4];
    private bool creating;

    protected override void Refresh() { if (changing && Model.Live is null) Close(); }

    protected override Control Build()
    {
        var name = new TextBox { Text = query, PlaceholderText = L[creating ? "Название тега" : "Найти проект"], MaxLength = 200 };
        AutomationProperties.SetName(name, name.PlaceholderText!);
        var list = new StackPanel { Spacing = 3 };
        var duplicate = Ui.Text(L["Такой тег уже есть"], color: P.Danger);
        var start = Ui.Push(L[changing ? "Применить" : "Старт"], () => { Model.Pick(creating ? new SessionTag(query.Trim(), rgb) : Model.Tags.FirstOrDefault(t => t.Id == chosen), creating); if (!Model.Choosing) Close(); }, true);
        void Update()
        {
            duplicate.IsVisible = Model.Tags.Any(t => t.Key == query.Trim().ToLowerInvariant());
            start.IsEnabled = !creating || query.Trim().Length > 0 && !duplicate.IsVisible;
            list.Children.Clear();
            foreach (var tag in Choices()) list.Children.Add(Option(tag, Update));
            list.Children.Add(Option(null, Update));
        }
        name.TextChanged += (_, _) =>
        {
            query = name.Text ?? "";
            if (!creating) chosen = Choices().FirstOrDefault()?.Id ?? "";
            Update();
        };
        Update();
        Dispatcher.UIThread.Post(() => name.Focus());
        Control body = creating ? Ui.Column(12, new TagColors(P, L, rgb, value => rgb = value), duplicate) : new ScrollViewer { Content = list };
        return Ui.Rows("Auto,Auto,*,Auto,Auto", 14, Ui.Text(L[changing ? "Назначить проект" : "Начать сессию"], 21, FontWeight.Bold), name, body,
            Ui.Link(P, L[creating ? "Отмена" : "Новый проект"], () => { creating = !creating; Rebuild(); }, creating ? Glyph.Left : Glyph.Plus).With(b => b.HorizontalAlignment = HorizontalAlignment.Left),
            Buttons(Ui.Push(L["Отмена"], Close), start));
    }

    private IEnumerable<SessionTag> Choices()
    {
        var last = Model.LastProject;
        return Model.Tags.OrderBy(t => t.Id != last?.Id).Where(t => t.Name.Contains(query.Trim(), StringComparison.InvariantCultureIgnoreCase));
    }

    private Button Option(SessionTag? tag, Action update)
    {
        var active = (tag?.Id ?? "") == chosen;
        return Ui.Bare(Ui.Spread(8, Ui.Row(10, Ui.Dot(tag is null ? P.Inactive : Palette.Of(tag.Rgb), 12), Ui.Text(tag?.Name ?? L["Без проекта"]).With(t => t.MaxWidth = 230)),
            tag is not null && tag.Id == Model.LastProject?.Id ? Ui.Text(L["Последний"], 12, color: P.Sub) : null, active ? new Glyph(Glyph.Check, 15) : null), () => { chosen = tag?.Id ?? ""; update(); }, tag?.Name ?? L["Без проекта"]).With(b =>
        {
            b.Padding = new(11, 9);
            b.CornerRadius = new(10);
            b.Foreground = P.Ink;
            if (active) b.Background = P.Tint(0.16);
        });
    }
}
