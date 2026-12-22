using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace CodeTime;

/// The colors of the macOS app.
public sealed record Palette(bool Light, bool Olive)
{
    public static Palette For(Scheme theme, bool systemLight) => new(theme == Scheme.System ? systemLight : theme != Scheme.Dark, theme == Scheme.Olive);
    private bool White => Light && !Olive;
    public static IBrush Of(int rgb, double opacity = 1) => new ImmutableSolidColorBrush(Color.FromUInt32(0xff000000 | (uint)rgb), opacity);
    private int Pick(int olive, int white, int dark) => Olive ? olive : White ? white : dark;

    public int AccentRgb => Pick(0x56662c, 0x0068da, 0x72e7c3);
    public IBrush Ink => Of(Pick(0x302d22, 0x292929, 0xf4f7fa));
    public IBrush Sub => Of(Pick(0x706957, 0x636366, 0xabb8c9));
    public IBrush Accent => Of(AccentRgb);
    public IBrush Tint(double opacity) => Of(AccentRgb, opacity);
    public IBrush Line => Light ? Of(Olive ? 0x78643e : 0x808084, 0.18) : Of(0x36414d);
    public IBrush Inactive => Light ? Of(Olive ? 0xb8ae96 : 0xbabac0) : Sub;
    public IBrush Bar => Of(Pick(0x92a363, 0x66adf5, 0x428f84));
    public IBrush Sidebar => Light ? Olive ? Of(0xf1dfb6, 0.22) : Of(0xf7f7f7) : Brushes.Transparent;
    /// Behind groups, fields and small round buttons.
    public IBrush Soft => Of(Pick(0x78643e, 0x808084, 0xabb8c9), Light ? 0.11 : 0.13);
    public IBrush Danger => Of(Light ? 0xd5322b : 0xff826f);
    public IBrush Warning => Of(Light ? 0xb85c00 : 0xffb454);
    public IBrush Surface
    {
        get
        {
            var (from, to) = Olive ? (0xfffbef, 0xf7eedb) : White ? (0xffffff, 0xffffff) : (0x232e3c, 0x151c26);
            return new ImmutableLinearGradientBrush([new(0, Color.FromUInt32(0xff000000 | (uint)from)), new(1, Color.FromUInt32(0xff000000 | (uint)to))],
                startPoint: Avalonia.RelativePoint.TopLeft, endPoint: Avalonia.RelativePoint.BottomRight);
        }
    }

    public IBrush Play => White ? Of(0x007aff) : Accent;
    public IBrush Stop => Of(Pick(0xa3412a, 0xd5322b, 0xff826f));
    public IBrush OnButton => Light ? Brushes.White : Of(0x11252c);
    public IBrush ButtonOff => Of(Pick(0xede4ce, 0xe9e9eb, 0x34404e));
    /// Text on a filled calendar day.
    public IBrush OnDay => Light ? Brushes.White : Of(0x10262b);
    public double DarkDay => Light ? 7200 : 3600;

    public IBrush Intensity(double seconds) => seconds switch
    {
        <= 0 => Of(Pick(0xebe2ce, 0xededf0, 0x485461)),
        < 3600 => Of(Pick(0xd3dfab, 0xd7eaff, 0x387c74)),
        < 7200 => Of(Pick(0xa9bd77, 0x91c7ff, 0x46b69e)),
        _ => Accent
    };
}
