using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Secunda;

/// The small panel on the desktop, 404 × 188 like the macOS one.
public sealed class PanelWindow : Window
{
    private readonly Shell shell;
    private readonly TextBlock clock = Ui.Digits("", 40);
    private double seconds;
    private Instant measured;

    public PanelWindow(Shell shell)
    {
        this.shell = shell;
        Title = "Secunda";
        (Width, Height) = (404, 188);
        WindowDecorations = WindowDecorations.None;
        CanResize = ShowInTaskbar = ShowActivated = false;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        clock.LetterSpacing = -1.3;
        Place();
        Opened += (_, _) =>
        {
            // Some window managers choose the place of a new window themselves and accept it only afterwards.
            DispatcherTimer.RunOnce(() => { Position += new PixelVector(1, 0); Place(); }, TimeSpan.FromMilliseconds(150));
            shell.Platform.KeepBelow(this);
            Update();
        };
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) { shell.ShowMain(); return; }
            moved = true;
            BeginMoveDrag(e);
        };
        
        Closing += (_, e) => { if (e.CloseReason == WindowCloseReason.WindowClosing && !e.IsProgrammatic) { e.Cancel = true; } };
    }

    private bool moved;

    private void Place()
    {
        var settings = shell.Model.Settings;
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var area = screen.WorkingArea;
        var spot = new PixelPoint(settings.Get("panelX", area.X + 24), settings.Get("panelY", area.Y + 24));
        // A monitor may be gone since the last start.
        if (!Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint(spot.X + 40, spot.Y + 40)))) spot = new(area.X + 24, area.Y + 24);
        Position = spot;
        moved = false;
    }

    public void Remember()
    {
        if (!moved) return;
        moved = false;
        shell.Model.Settings.Set("panelX", Position.X);
        shell.Model.Settings.Set("panelY", Position.Y);
    }

    public void Tick() => clock.Text = Clock.Duration(seconds + (shell.Model.Live is null ? 0 : Math.Max(0, Instant.Now - measured)), true);

    public void Update()
    {
        var (model, p, lang) = (shell.Model, shell.Palette, shell.Model.Language);
        measured = Instant.Now;
        var h = model.History(measured);
        seconds = h[h.Today];
        var live = model.Live is not null;
        var days = h.Recent(31);
        if (clock.Parent is Viewbox box) box.Child = null;
        TextElement.SetForeground(this, p.Ink);
        var dots = new DayDots { Height = 40 };
        dots.Show(p, lang, h);
        var week = Ui.Equal(0, [.. days[^7..].Select(d => (Control)Ui.Column(1, Ui.Text(Lang.Capital(lang.Date(d, "EEE")), 12, FontWeight.Medium), Ui.Digits(Clock.Duration(h[d]), 14, FontWeight.SemiBold)).With(c =>
        {
            TextElement.SetForeground(c, d == h.Today ? p.Accent : h[d] > 0 ? p.Ink : p.Sub);
            foreach (var child in c.Children) child.HorizontalAlignment = HorizontalAlignment.Center;
        }))]);
        // Without a compositor the corners would be black.
        var round = ActualTransparencyLevel != WindowTransparencyLevel.None;
        Content = new Border
        {
            Background = p.Surface, CornerRadius = new(round ? 22 : 0), BorderThickness = new(1), BorderBrush = p.Line, Padding = new(19, 7), Child = Ui.Rows("20,43,9,36,*,20", 0,
                Ui.Line(7, new Glyph(Glyph.Mark, 17, weight: 3.1).With(i => TextElement.SetForeground(i, p.Accent)), Ui.Text(lang["Сегодня"], 15, FontWeight.SemiBold), Ui.Dot(live ? p.Accent : p.Sub, 6),
                    Ui.Text(lang[live ? "Идёт" : model.Paused ? "Автопауза" : "Пауза"], 12, color: p.Sub), new Gap(), model.Preferences.Streak && h.Streak > 0 ? Ui.Fit(Ui.Text(lang.Streak(h.Streak), 13, FontWeight.SemiBold, p.Sub), HorizontalAlignment.Right) : null),
                Ui.Spread(10, Ui.Fit(clock), Ui.Timer(p, lang, live, model.Recovery is null, play => { if (play) model.Start(); else model.Stop(); }, true).With(t => t.Width = 180)),
                Ui.Rule(p).With(r => r.VerticalAlignment = VerticalAlignment.Center), week, dots,
                Ui.Spread(8, Ui.Text(lang["31 день"], color: p.Sub), Ui.Text(lang.Summary(days.Count(d => h[d] > 0), 31, days.Sum(d => h[d])), weight: FontWeight.SemiBold)))
        };
        Tick();
    }
}
