using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace CodeTime;

/// A dialog in the colors of the app. It follows changes of the model while it is open.
public abstract class Sheet : Window
{
    protected Shell Shell { get; }
    protected Model Model => Shell.Model;
    protected Lang L => Model.Language;
    protected Palette P => Shell.Palette;
    private (Lang, Palette) look;

    protected Sheet(Shell shell, double width, double height = double.NaN)
    {
        Shell = shell;
        Width = width;
        if (double.IsNaN(height)) SizeToContent = SizeToContent.Height; else Height = height;
        CanResize = ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Icon = shell.AppIcon;
        Opened += (_, _) => { Shell.Changed += Follow; };
        Closed += (_, _) => { Shell.Changed -= Follow; };
    }

    protected abstract Control Build();
    /// Called after every change of the model when language and theme stayed the same.
    protected virtual void Refresh() { }

    /// Creates the content again, for example after another choice changed what belongs in it.
    protected void Rebuild()
    {
        look = (L, P);
        Background = P.Surface;
        TextElement.SetForeground(this, P.Ink);
        Title = "CodeTime";
        Content = new Border { Padding = new(22), Child = Build() };
    }

    private void Follow()
    {
        if (look != (L, P)) Rebuild(); else Refresh();
    }

    public Task Present()
    {
        Rebuild();
        return Shell.Present(this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape) { e.Handled = true; Close(); }
    }

    protected Control Heading(string title, bool done = true) =>
        Ui.Spread(10, Ui.Text(L[title], 21, FontWeight.Bold), done ? Ui.Push(L["Готово"], Close, true) : null);
    protected TextBlock Note(string text) => Ui.Text(text, 12, color: P.Sub, wrap: true);
    protected TextBlock Trouble(string text) => Ui.Text(L[text], color: P.Warning, wrap: true);
    protected static StackPanel Buttons(params Control?[] buttons) => Ui.Row(8, buttons).With(r => r.HorizontalAlignment = HorizontalAlignment.Right);
    protected static Border Center(Control child) => new() { Child = child, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    protected Control Labeled(string label, Control control) => Ui.Column(6, Ui.Text(L[label], weight: FontWeight.Medium), control);
}

/// A question with one or two actions. The safe answer is the default.
public sealed class Question(Shell shell, string title, string text, params (string Label, Action Act, bool Danger)[] actions) : Sheet(shell, 430)
{
    protected override Control Build()
    {
        var buttons = actions.Select(a => (Control)Ui.Push(L[a.Label], () => { Close(); a.Act(); }, color: a.Danger ? P.Danger : null)).ToList();
        buttons.Insert(0, Ui.Push(L["Отмена"], Close, true));
        var wide = actions.Sum(a => L[a.Label].Length) > 34;
        var row = wide ? Ui.Column(8, [.. Enumerable.Reverse(buttons).Select(b => b.With(x => x.HorizontalAlignment = HorizontalAlignment.Stretch))]) : Buttons([.. buttons]);
        return Ui.Column(14, Ui.Text(title, 16, FontWeight.Bold, wrap: true), Ui.Text(text, wrap: true), row);
    }
}

public sealed class QuitQuestion(Shell shell) : Sheet(shell, 430)
{
    protected override Control Build() => Ui.Column(14, Ui.Text(L["Таймер идёт. Завершить CodeTime?"], 16, FontWeight.Bold, wrap: true),
        Ui.Text(L["При выходе сессия остановится. Можно закрыть окно, и время продолжит считаться."], wrap: true),
        Buttons(Ui.Push(L["Остановить и выйти"], () => { Close(); Shell.Quit("quit"); }, color: P.Danger), Ui.Push(L["Закрыть окно"], () => { Close(); Shell.HideMain(); }, true)));
}

public sealed class GoalSheet(Shell shell) : Sheet(shell, 380)
{
    private int minutes = shell.Model.Preferences.GoalMinutes;

    protected override Control Build()
    {
        var slider = new Slider { Minimum = 5, Maximum = 1440, Value = minutes, SmallChange = 5, LargeChange = 60 };
        slider.ValueChanged += (_, e) =>
        {
            var value = (int)Math.Round(e.NewValue / 5) * 5;
            if (value == minutes) return;
            minutes = value;
            title.Text = L.Units(minutes * 60);
        };
        title.Text = L.Units(minutes * 60);
        var presets = new[] { 30, 60, 120, 240 }.Select(m => (Control)Ui.Push(L.Units(m * 60), () => slider.Value = m).With(b => { b.MinWidth = 0; b.HorizontalAlignment = HorizontalAlignment.Stretch; })).ToArray();
        return Ui.Column(14, Ui.Spread(8, Ui.Text(L["Цель на день"], 16, FontWeight.Bold), title), Ui.Equal(6, presets), slider,
            Buttons(Ui.Push(L["Отмена"], Close), Ui.Push(L["Сохранить"], () => { Close(); Model.Preferences = Model.Preferences with { GoalMinutes = minutes }; }, true)));
    }

    private readonly TextBlock title = Ui.Digits("", 16, FontWeight.SemiBold);
}
