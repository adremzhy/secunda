using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace CodeTime;

/// Eight ready colors and a field for any other.
public sealed class TagColors : UserControl
{
    public int Rgb { get; private set; }

    public TagColors(Palette p, Lang lang, int rgb, Action<int> changed)
    {
        Rgb = rgb;
        var hex = new TextBox { Width = 92, MaxLength = 7 };
        hex.Tip(lang["Свой цвет"]);
        var row = Ui.Row(8);
        void Draw(bool text)
        {
            row.Children.Clear();
            foreach (var color in SessionTag.Colors)
            {
                var chosen = color == Rgb;
                row.Children.Add(Ui.Bare(new Border
                {
                    Width = 25, Height = 25, CornerRadius = new(13), BorderThickness = new(1.5), BorderBrush = chosen ? Palette.Of(color) : null, Padding = new(2),
                    Child = new Border { CornerRadius = new(10), Background = Palette.Of(color), Child = chosen ? new Glyph(Glyph.Check, 13, weight: 3) : null }
                }, () => { Rgb = color; Draw(true); changed(Rgb); }, $"#{color:X6}").With(b => b.Foreground = Brushes.White));
            }
            row.Children.Add(Ui.Dot(Palette.Of(Rgb), 14));
            row.Children.Add(hex);
            if (text) hex.Text = $"#{Rgb:X6}";
        }
        hex.TextChanged += (_, _) =>
        {
            var text = hex.Text?.TrimStart('#') ?? "";
            if (text.Length != 6 || !int.TryParse(text, System.Globalization.NumberStyles.AllowHexSpecifier, null, out var value) || value == Rgb) return;
            var caret = hex.CaretIndex;
            Rgb = value;
            Draw(false);
            hex.Focus();
            hex.CaretIndex = caret;
            changed(Rgb);
        };
        Draw(true);
        Content = row;
    }
}

/// Creates a tag or changes an existing one.
public sealed class TagForm : UserControl
{
    public TagForm(Palette p, Lang lang, SessionTag tag, IReadOnlyCollection<SessionTag> catalog, Action cancel, Action<SessionTag> save)
    {
        var existing = catalog.Any(t => t.Id == tag.Id);
        var duplicate = Ui.Text(lang["Такой тег уже есть"], 13, color: p.Danger);
        var name = new TextBox { Text = tag.Name, PlaceholderText = lang["Название тега"], MaxLength = 200 };
        AutomationProperties.SetName(name, lang["Название тега"]);
        void Save() { if (tag.Key.Length > 0 && !duplicate.IsVisible) save(tag with { Name = tag.Name.Trim() }); }
        var apply = Ui.Push(lang[existing ? "Применить" : "Создать"], Save);
        void Check()
        {
            duplicate.IsVisible = catalog.Any(t => t.Id != tag.Id && t.Key == tag.Key);
            apply.IsEnabled = tag.Key.Length > 0 && !duplicate.IsVisible;
        }
        name.TextChanged += (_, _) => { tag = tag with { Name = name.Text ?? "" }; Check(); };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Save(); else if (e.Key == Key.Escape) cancel(); else return;
            e.Handled = true;
        };
        Check();
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => name.Focus());
        Content = new Border
        {
            Background = p.Soft, CornerRadius = new(12), Padding = new(12), Child = Ui.Column(9,
                Ui.Spread(8, Ui.Row(10, Ui.Text(lang[existing ? "Изменить тег во всех сессиях" : "Новый тег"], weight: FontWeight.Bold), duplicate), Ui.Bare(new Glyph(Glyph.Close, 15), cancel).Tip(lang["Отмена"])),
                name, Ui.Spread(8, new TagColors(p, lang, tag.Rgb, rgb => tag = tag with { Rgb = rgb }), apply))
        };
    }
}

/// The tags of one session, or of a group of sessions. Changes are saved together with the window.
public sealed class TagEditor : UserControl
{
    private readonly Shell shell;
    private readonly bool batch;
    private IReadOnlyCollection<SessionTag> known;
    private SessionTag? draft;
    public List<SessionTag> Catalog { get; private set; }
    public List<SessionTag> Selected { get; private set; }
    public bool Editing => draft is not null;
    public event Action? Changed;

    public TagEditor(Shell shell, IEnumerable<SessionTag> selected, bool batch)
    {
        (this.shell, this.batch) = (shell, batch);
        known = shell.Model.Tags;
        Catalog = [.. known];
        Selected = [.. selected];
        Draw();
    }

    /// Tags changed in another window.
    public void Follow()
    {
        var now = shell.Model.Tags;
        if (known.SequenceEqual(now)) return;
        Catalog = Catalog.Merging(known, now, true);
        Selected = Selected.Merging(known, now, false);
        known = now;
        Update();
    }

    private void Update()
    {
        Draw();
        Changed?.Invoke();
    }

    private void Edit(SessionTag? tag)
    {
        draft = tag;
        Update();
    }

    private void Draw()
    {
        var (p, lang) = (shell.Palette, shell.Model.Language);
        var chips = new WrapPanel();
        foreach (var tag in Selected) chips.Children.Add(Chip(p, lang, tag));
        var add = Ui.Link(p, lang["Добавить тег"], () => { }, Glyph.Plus);
        add.IsEnabled = draft is null;
        add.Click += (_, _) =>
        {
            if (Catalog.Count == 0) { Edit(SessionTag.Blank(0)); return; }
            var menu = new MenuFlyout();
            foreach (var tag in Catalog.Where(t => Selected.All(s => s.Id != t.Id)))
            {
                var item = new MenuItem { Header = Ui.Text(tag.Name), Icon = Ui.Dot(Palette.Of(tag.Rgb), 10) };
                item.Click += (_, _) => { Selected.Add(tag); Update(); };
                menu.Items.Add(item);
            }
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var create = new MenuItem { Header = lang["Новый тег"] };
            create.Click += (_, _) => Edit(SessionTag.Blank(Catalog.Count));
            var manage = new MenuItem { Header = lang["Управление тегами…"] };
            manage.Click += (_, _) => shell.ManageTags();
            menu.Items.Add(create);
            menu.Items.Add(manage);
            menu.ShowAt(add);
        };
        chips.Children.Add(add.With(a => a.Margin = new(0, 5)));
        Content = Ui.Column(7,
            Ui.Spread(8, Ui.Text(lang["Теги"], weight: FontWeight.Medium), !batch && Selected.Count > 0 ? Ui.Row(4, new Glyph(Glyph.Star, 12, true), Ui.Text(lang["Основной проект"], 12)).With(r => r.Opacity = 0.7) : null),
            new ScrollViewer { Content = chips, MaxHeight = 110 },
            draft is null ? null : new TagForm(p, lang, draft, Catalog, () => Edit(null), tag =>
            {
                if (Catalog.FindIndex(t => t.Id == tag.Id) is >= 0 and var index)
                {
                    Catalog[index] = tag;
                    Selected = [.. Selected.Select(t => t.Id == tag.Id ? tag : t)];
                }
                else
                {
                    Catalog.Add(tag);
                    Selected.Add(tag);
                }
                Edit(null);
            }));
    }

    private Border Chip(Palette p, Lang lang, SessionTag tag)
    {
        var primary = Selected[0].Id == tag.Id;
        var name = Ui.Text(tag.Name, weight: FontWeight.Medium).With(t => t.MaxWidth = 190);
        return new Border
        {
            Background = Palette.Of(tag.Rgb, 0.18), CornerRadius = new(14), Padding = new(10, 5), Margin = new(0, 2, 6, 4), Child = Ui.Row(6,
                batch ? null : Ui.Bare(new Glyph(Glyph.Star, 14, primary), () => { Selected = [tag, .. Selected.Where(t => t.Id != tag.Id)]; Update(); }).Tip(lang[primary ? "Основной проект" : "Сделать основным"]).With(b => b.Foreground = Palette.Of(tag.Rgb)),
                batch ? name : Ui.Bare(name, () => Edit(tag)).Tip(lang["Изменить тег"]).With(b => b.IsEnabled = draft is null),
                Ui.Bare(new Glyph(Glyph.Close, 11, weight: 2.6), () => { Selected.RemoveAll(t => t.Id == tag.Id); Update(); }).Tip(lang["Убрать тег"]))
        };
    }
}

/// Every tag in one place. Changes apply at once, and Ctrl+Z takes them back.
public sealed class TagSheet(Shell shell) : Sheet(shell, 500, 470)
{
    private SessionTag? draft;
    private string message = "";
    private Vector offset;
    private ScrollViewer? scroll;

    protected override void Refresh()
    {
        offset = scroll?.Offset ?? default;
        Rebuild();
        if (scroll is not null) scroll.Offset = offset;
    }

    private void Edit(SessionTag? tag)
    {
        draft = tag;
        message = "";
        Refresh();
    }

    protected override Control Build()
    {
        var usage = new Dictionary<string, (int Count, double Seconds)>();
        foreach (var s in Model.Sessions)
            foreach (var tag in s.Tags)
            {
                var (count, seconds) = usage.GetValueOrDefault(tag.Id);
                usage[tag.Id] = (count + 1, seconds + ((s.End ?? s.Checkpoint) - s.Start));
            }
        var rows = new StackPanel();
        foreach (var tag in Model.Tags)
        {
            rows.Children.Add(draft?.Id == tag.Id ? Form(draft).With(f => f.Margin = new(0, 8)) : Row(tag, usage.GetValueOrDefault(tag.Id)));
            rows.Children.Add(Ui.Rule(P));
        }
        var fresh = draft is not null && Model.Tags.All(t => t.Id != draft.Id);
        Control body = Model.Tags.Count == 0 && draft is null
            ? Center(Ui.Column(10, new Glyph(Glyph.Label, 26), Ui.Text(L["Тегов пока нет"])).With(c => c.Opacity = 0.7))
            : scroll = new ScrollViewer { Content = rows };
        var add = Ui.Link(P, L["Новый тег"], () => Edit(SessionTag.Blank(Model.Tags.Count)), Glyph.Plus);
        add.IsEnabled = draft is null;
        return Ui.Rows("Auto,*,Auto,Auto,Auto", 12, Heading("Теги"), body, fresh ? Form(draft!) : new Panel(),
            message.Length > 0 ? Trouble(message) : new Panel(), Ui.Spread(8, add.With(a => a.HorizontalAlignment = HorizontalAlignment.Left), Model.CanUndoTag ? Ui.Push(L["Отменить"], Model.Undo).Tip("Ctrl+Z") : null));
    }

    private TagForm Form(SessionTag tag) => new(P, L, tag, Model.Tags, () => Edit(null), saved =>
    {
        try
        {
            draft = null;
            Model.SaveTag(saved);
            Edit(null);
        }
        catch (Problem e)
        {
            draft = saved;
            message = e.Message;
            Rebuild();
        }
    });

    private Control Row(SessionTag tag, (int Count, double Seconds) used) => Ui.Spread(10,
        Ui.Row(10, Ui.Dot(Palette.Of(tag.Rgb), 12), Ui.Text(tag.Name, weight: FontWeight.Medium).With(t => t.MaxWidth = 190)),
        Ui.Text(used.Count == 0 ? L["Не используется"] : $"{L["Сессий:"]} {used.Count} · {L.Units(used.Seconds)}", 13, color: P.Sub),
        Ui.Bare(new Glyph(Glyph.Pencil, 16), () => Edit(tag)).Tip(L["Изменить тег"] + " " + tag.Name),
        Ui.Bare(new Glyph(Glyph.Trash, 16), () =>
        {
            if (used.Count == 0) Model.DeleteTag(tag.Id);
            else Shell.Ask(L["Удалить тег?"] + " " + tag.Name, $"{L["Сессий с этим тегом:"]} {used.Count}. {L["Сессии и их время останутся. Отмена — Ctrl+Z."]}", ("Удалить", () => Model.DeleteTag(tag.Id), true));
        }).Tip(L["Удалить тег"] + " " + tag.Name).With(b => b.Foreground = P.Danger)).With(g => { g.Height = 42; g.IsEnabled = draft is null; });

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (draft is null && e.KeyModifiers == KeyModifiers.Control && e.Pressed(Key.Z, PhysicalKey.Z) && Model.CanUndoTag)
        {
            e.Handled = true;
            Model.Undo();
        }
        base.OnKeyDown(e);
    }
}
