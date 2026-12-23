using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Secunda;

/// A line icon on a 24 × 24 grid in the color of the surrounding text.
public sealed class Glyph : Control
{
    /// The ring of days with a second hand, as in the icon.
    public const string Mark = "M21.8 12.0h0.01M18.9 18.9h0.01M12.0 21.8h0.01M5.1 18.9h0.01M2.2 12.0h0.01M5.1 5.1h0.01M12.0 2.2h0.01M18.9 5.1h0.01M12 12L15.9 8.1";
    public const string Code = "M8 6L2.5 12L8 18M16 6L21.5 12L16 18M13.8 4L10.2 20";
    public const string Chart = "M5 20V12M12 20V4M19 20V9";
    public const string Sliders = "M3 7H12M18 7H21M3 17H6M12 17H21M15 4A3 3 0 1 0 15 10A3 3 0 1 0 15 4M9 14A3 3 0 1 0 9 20A3 3 0 1 0 9 14";
    public const string Plus = "M12 5V19M5 12H19", Left = "M15 5L8 12L15 19", Right = "M9 5L16 12L9 19", Close = "M6 6L18 18M18 6L6 18", Check = "M4.5 12.5L10 18L19.5 6.5";
    public const string Pencil = "M4 20L5 15.5L16.5 4L20 7.5L8.5 19L4 20M14 6.5L17.5 10";
    public const string Trash = "M4 6.5H20M9 6.5V4H15V6.5M6.5 6.5L7.5 20H16.5L17.5 6.5M10 10.5V16M14 10.5V16";
    public const string Clock = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3M12 7.5V12L15 14";
    public const string Label = "M4 4H12L20.5 12.5L12.5 20.5L4 12V4M8 7.2A0.8 0.8 0 1 0 8 8.8A0.8 0.8 0 1 0 8 7.2";
    public const string Star = "M12 3.5L14.7 9L20.7 9.8L16.3 14L17.4 20L12 17.1L6.6 20L7.7 14L3.3 9.8L9.3 9L12 3.5Z";
    public const string Play = "M7 4.5L19 12L7 19.5Z", Stop = "M6 6H18V18H6Z", Out = "M7 17L17 7M9 7H17V15";
    public const string Person = "M12 4A4 4 0 1 0 12 12A4 4 0 1 0 12 4M4.5 20.5C5 13.5 19 13.5 19.5 20.5";
    public const string Send = "M3.5 11L20.5 4L15 20L11 13L3.5 11M11 13L20.5 4", Folder = "M3.5 6H9.5L11.5 8.5H20.5V19H3.5V6";
    public const string Bug = "M8 9.5H16V15A4 4 0 0 1 8 15V9.5M9 9.5A3 3 0 0 1 15 9.5M4 8L8 11M20 8L16 11M4 19L8.5 16.5M20 19L15.5 16.5M3 13.5H8M16 13.5H21";
    public const string Info = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3M12 11V16.5M12 7.4V7.6";
    public const string Cup = "M4 9H17V15A5 5 0 0 1 12 20H9A5 5 0 0 1 4 15V9M17 10.5H18.5A2.5 2.5 0 0 1 18.5 15.5H17M8 3.5V6M12.5 3.5V6";

    private readonly Geometry geometry;
    private readonly bool filled;
    private readonly double weight;

    static Glyph() => AffectsRender<Glyph>(TextElement.ForegroundProperty);

    public Glyph(string data, double size = 16, bool filled = false, double weight = 1.9)
    {
        geometry = Geometry.Parse(data);
        this.filled = filled;
        this.weight = weight;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        var color = GetValue(TextElement.ForegroundProperty);
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / 24, Bounds.Height / 24)))
            context.DrawGeometry(filled ? color : null, new Pen(color, weight, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
    }
}

/// Takes the free space of a Line.
public sealed class Gap : Control;

/// One row whose Viewbox children shrink when it gets narrow, so nothing is cut off.
public sealed class Line : Panel
{
    public double Spacing { get; init; } = 6;

    private double[] Widths(double available, double height)
    {
        foreach (var child in Children) child.Measure(new(double.PositiveInfinity, height));
        var widths = Children.Select(c => c.IsVisible && c is not Gap ? c.DesiredSize.Width : 0).ToArray();
        var spacing = Spacing * Math.Max(0, Children.Count(c => c.IsVisible && c is not Gap) - 1);
        var flexible = Children.Select((c, i) => c is Viewbox ? widths[i] : 0).Sum();
        var spare = available - spacing - widths.Sum();
        if (double.IsInfinity(available)) return widths;
        for (var i = 0; i < widths.Length; i++)
        {
            if (spare < 0 && Children[i] is Viewbox) widths[i] *= Math.Max(0, 1 + spare / flexible);
            if (spare > 0 && Children[i] is Gap) widths[i] = spare / Children.Count(c => c is Gap);
        }
        return widths;
    }

    protected override Size MeasureOverride(Size size)
    {
        var widths = Widths(size.Width, size.Height);
        for (var i = 0; i < widths.Length; i++) Children[i].Measure(new(widths[i], size.Height));
        return new(Math.Min(size.Width, widths.Sum() + Spacing * Math.Max(0, Children.Count(c => c.IsVisible && c is not Gap) - 1)), Children.Count == 0 ? 0 : Children.Max(c => c.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var widths = Widths(size.Width, size.Height);
        var x = 0.0;
        for (var i = 0; i < widths.Length; i++)
        {
            Children[i].Measure(new(widths[i], size.Height));
            Children[i].Arrange(new(x, 0, widths[i], size.Height));
            if (Children[i].IsVisible) x += widths[i] + (Children[i] is Gap ? 0 : Spacing);
        }
        return size;
    }
}

public static class Ui
{
    public static TextBlock Text(string text, double size = 14, FontWeight weight = FontWeight.Normal, IBrush? color = null, bool wrap = false)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
        };
        if (color is not null) block.Foreground = color;
        return block;
    }

    /// Digits of equal width, so a running clock does not jump.
    public static TextBlock Digits(string text, double size = 14, FontWeight weight = FontWeight.Medium, IBrush? color = null)
    {
        var block = Text(text, size, weight, color);
        block.FontFeatures = [FontFeature.Parse("tnum")];
        return block;
    }

    public static Viewbox Fit(Control child, HorizontalAlignment side = HorizontalAlignment.Left) =>
        new() { Child = child, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center };

    private static T Fill<T>(T panel, IEnumerable<Control?> children) where T : Panel
    {
        foreach (var child in children) if (child is not null) panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Row(double spacing, params Control?[] children) => Fill(new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = VerticalAlignment.Center }, children);
    public static StackPanel Column(double spacing, params Control?[] children) => Fill(new StackPanel { Spacing = spacing }, children);
    public static Line Line(double spacing, params Control?[] children) => Fill(new Line { Spacing = spacing }, children);

    /// The first control takes the free width, the others keep their size on the right.
    public static Grid Spread(double spacing, Control main, params Control?[] rest)
    {
        var grid = new Grid { ColumnSpacing = spacing, ColumnDefinitions = { new(GridLength.Star) }, Children = { main } };
        foreach (var child in rest.OfType<Control>())
        {
            Grid.SetColumn(child, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new(GridLength.Auto));
            grid.Children.Add(child);
        }
        return grid;
    }

    /// Controls share the width equally.
    public static Grid Equal(double spacing, params Control?[] children)
    {
        var grid = new Grid { ColumnSpacing = spacing };
        foreach (var child in children.OfType<Control>())
        {
            Grid.SetColumn(child, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new(GridLength.Star));
            grid.Children.Add(child);
        }
        return grid;
    }

    /// Rows with the given heights: a number, "Auto" or "*".
    public static Grid Rows(string heights, double spacing, params Control[] children)
    {
        var grid = new Grid { RowDefinitions = new(heights), RowSpacing = spacing };
        for (var i = 0; i < children.Length; i++)
        {
            Grid.SetRow(children[i], i);
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    public static Border Rule(Palette p, bool vertical = false) => new() { Background = p.Line, Width = vertical ? 1 : double.NaN, Height = vertical ? double.NaN : 1 };
    public static Ellipse Dot(IBrush color, double size = 9) => new() { Fill = color, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    public static T With<T>(this T control, Action<T> change) where T : Control { change(control); return control; }
    public static T Tip<T>(this T control, string text) where T : Control
    {
        ToolTip.SetTip(control, text);
        if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, text);
        return control;
    }

    /// A button that draws nothing of its own.
    private static readonly ControlTheme bare = new(typeof(Button))
    {
        Setters =
        {
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((button, scope) => new ContentPresenter
            {
                Name = "PART_ContentPresenter",
                [!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty],
                [!ContentPresenter.ContentTemplateProperty] = button[!ContentControl.ContentTemplateProperty],
                [!ContentPresenter.BackgroundProperty] = button[!TemplatedControl.BackgroundProperty],
                [!ContentPresenter.BorderBrushProperty] = button[!TemplatedControl.BorderBrushProperty],
                [!ContentPresenter.BorderThicknessProperty] = button[!TemplatedControl.BorderThicknessProperty],
                [!ContentPresenter.CornerRadiusProperty] = button[!TemplatedControl.CornerRadiusProperty],
                [!ContentPresenter.PaddingProperty] = button[!TemplatedControl.PaddingProperty],
                [!ContentPresenter.HorizontalContentAlignmentProperty] = button[!ContentControl.HorizontalContentAlignmentProperty],
                [!ContentPresenter.VerticalContentAlignmentProperty] = button[!ContentControl.VerticalContentAlignmentProperty]
            }.RegisterInNameScope(scope))),
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Hand)),
            new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
            new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center)
        },
        Children =
        {
            new Style(x => x.Nesting().Class(":pointerover")) { Setters = { new Setter(Visual.OpacityProperty, 0.82) } },
            new Style(x => x.Nesting().Class(":pressed")) { Setters = { new Setter(Visual.OpacityProperty, 0.62) } }
        }
    };

    public static Button Bare(Control content, Action click, string? name = null)
    {
        var button = new Button { Theme = bare, Content = content };
        if (name is not null) AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    public static Button Link(Palette p, string text, Action click, string? icon = null, IBrush? color = null) =>
        Bare(Row(5, icon is null ? null : new Glyph(icon, 14), Text(text, weight: FontWeight.Medium)), click, text).With(b => b.Foreground = color ?? p.Accent);

    public static Button Round(Palette p, string icon, Action click, string name, double size = 32) =>
        Bare(new Glyph(icon, size / 2) { HorizontalAlignment = HorizontalAlignment.Center }, click).Tip(name).With(b =>
        {
            b.Width = b.Height = size;
            b.CornerRadius = new(size / 2);
            b.Background = p.Soft;
            b.Foreground = p.Ink;
        });

    public static Button Push(string text, Action click, bool primary = false, IBrush? color = null)
    {
        var button = new Button { Content = text, IsDefault = primary, MinWidth = 76, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (primary) button.Classes.Add("accent");
        if (color is not null) button.Foreground = color;
        button.Click += (_, _) => click();
        return button;
    }

    public static ComboBox Combo<T>((string Label, T Value)[] items, T current, Action<T> changed, string name)
    {
        var box = new ComboBox { ItemsSource = items.Select(i => i.Label).ToArray(), SelectedIndex = Array.FindIndex(items, i => Equals(i.Value, current)), HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 170, MaxDropDownHeight = 380 };
        AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) changed(items[box.SelectedIndex].Value); };
        return box;
    }

    public static ToggleSwitch Switch(string name, bool value, Action<bool> changed)
    {
        var toggle = new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null, MinWidth = 0, Padding = default, Margin = new(0, -4) };
        AutomationProperties.SetName(toggle, name);
        toggle.IsCheckedChanged += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    /// − value + with a held button repeating.
    public static Control Stepper(Palette p, int value, int low, int high, int step, Func<int, string> label, Action<int> changed, string name)
    {
        var text = Digits(label(value), weight: FontWeight.SemiBold);
        text.MinWidth = 86;
        text.TextAlignment = TextAlignment.Center;
        RepeatButton Side(string sign, int delta)
        {
            var button = new RepeatButton { Content = sign, Width = 30, Padding = new(0, 3), HorizontalContentAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(button, $"{name} {sign}{step}");
            button.Click += (_, _) =>
            {
                value = Math.Clamp(value + delta, low, high);
                text.Text = label(value);
                changed(value);
            };
            return button;
        }
        return Row(4, Side("−", -step), text, Side("+", step));
    }

    public static Border Segmented(Palette p, string[] labels, int current, Action<int> changed, double width = double.NaN)
    {
        var buttons = labels.Select((label, i) => (Control)Bare(Text(label, 13, i == current ? FontWeight.SemiBold : FontWeight.Normal).With(t => t.HorizontalAlignment = HorizontalAlignment.Center), () => changed(i), label).With(b =>
        {
            b.CornerRadius = new(6);
            b.Padding = new(double.IsNaN(width) ? 8 : 3, 3);
            b.Foreground = p.Ink;
            if (i == current) b.Background = p.Light ? Brushes.White : p.Tint(0.28);
        })).ToArray();
        return new() { Child = double.IsNaN(width) ? Row(0, buttons) : Equal(0, buttons), Background = p.Soft, CornerRadius = new(8), Padding = new(2), Width = width, VerticalAlignment = VerticalAlignment.Center };
    }

    /// A titled group of rows, as in system settings.
    public static Control Section(Palette p, string? title, params Control?[] rows)
    {
        var list = new StackPanel();
        foreach (var row in rows.OfType<Control>())
        {
            if (list.Children.Count > 0) list.Children.Add(Rule(p));
            list.Children.Add(new Border { Child = row, Padding = new(14, 9), MinHeight = 42 });
        }
        return Column(7, title is null ? null : Text(title, weight: FontWeight.SemiBold), new Border { Child = list, Background = p.Soft, CornerRadius = new(10) });
    }

    /// Start and stop. Only the button that changes something is active.
    public static Control Timer(Palette p, Lang lang, bool running, bool enabled, Action<bool> action, bool compact = false)
    {
        Button Side(bool play)
        {
            var active = play != running;
            return Bare(Row(5, new Glyph(play ? Glyph.Play : Glyph.Stop, compact ? 11 : 13, true), Text(lang[play ? "Старт" : "Стоп"], compact ? 13 : 15, FontWeight.SemiBold))
                .With(r => r.HorizontalAlignment = HorizontalAlignment.Center), () => action(play), lang[play ? "Старт" : "Стоп"]).With(b =>
            {
                b.CornerRadius = new(21);
                b.Height = compact ? 32 : 42;
                b.IsEnabled = active && enabled;
                b.Background = active ? play ? p.Play : p.Stop : p.ButtonOff;
                b.Foreground = active ? p.OnButton : p.Sub;
                if (!active || !enabled) b.Opacity = 0.75;
            });
        }
        return Equal(8, Side(true), Side(false));
    }

    public static Control Goal(Palette p, Lang lang, double seconds, int minutes)
    {
        var target = Math.Max(1, minutes) * 60.0;
        var share = Math.Clamp(seconds / target, 0, 1);
        var bar = new Grid { Height = 4, ColumnDefinitions = { new(share, GridUnitType.Star), new(1 - share, GridUnitType.Star) }, Children = { new Border { Background = p.Accent, CornerRadius = new(2) } } };
        return Column(4,
            Spread(8, Text(lang[share >= 1 ? "Цель выполнена" : "Цель на день"], 11, FontWeight.SemiBold), Text(lang.Units(target), 11, FontWeight.SemiBold, p.Sub), Text($"{(int)(share * 100)}%", 11, FontWeight.SemiBold, p.Accent)),
            new Border { Child = bar, Background = p.Soft, CornerRadius = new(2) });
    }

    /// True for the letter on any keyboard layout. On a Cyrillic layout Ctrl+Z arrives as Ctrl+Я.
    public static bool Pressed(this KeyEventArgs e, Key key, PhysicalKey physical) => e.Key == key || e.Key is < Key.A or > Key.Z && e.PhysicalKey == physical;
}
