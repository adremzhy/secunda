using System.Text;
using System.Text.Json;

namespace CodeTime;

/// Texts, dates and plurals in the three languages. Keys are the Russian texts.
public sealed class Lang
{
    public static readonly Lang Ru = new("ru", "Русский",
        ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"],
        ["январь", "февраль", "март", "апрель", "май", "июнь", "июль", "август", "сентябрь", "октябрь", "ноябрь", "декабрь"],
        ["янв.", "февр.", "марта", "апр.", "мая", "июня", "июля", "авг.", "сент.", "окт.", "нояб.", "дек."],
        ["янв.", "февр.", "март", "апр.", "май", "июнь", "июль", "авг.", "сент.", "окт.", "нояб.", "дек."],
        ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"], ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"]);
    private static readonly string[] english = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    private static readonly string[] englishShort = [.. english.Select(m => m[..3])];
    private static readonly string[] englishDays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    public static readonly Lang En = new("en", "English", english, english, englishShort, englishShort, englishDays, englishDays);
    private static readonly string[] spanish = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
    private static readonly string[] spanishShort = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sept", "oct", "nov", "dic"];
    public static readonly Lang Es = new("es", "Español", spanish, spanish, spanishShort, spanishShort,
        ["lun", "mar", "mié", "jue", "vie", "sáb", "dom"], ["Lu", "Ma", "Mi", "Ju", "Vi", "Sá", "Do"]);
    public static readonly Lang[] All = [Ru, En, Es];

    public string Code { get; }
    public string Name { get; }
    /// Column headings of the calendar, from Monday.
    public string[] Weekdays { get; }
    private readonly string[] months, monthsAlone, brief, briefAlone, days;
    private readonly Dictionary<string, string> texts = [];

    private Lang(string code, string name, string[] months, string[] monthsAlone, string[] brief, string[] briefAlone, string[] days, string[] headings)
    {
        (Code, Name, Weekdays) = (code, name, headings);
        (this.months, this.monthsAlone, this.brief, this.briefAlone, this.days) = (months, monthsAlone, brief, briefAlone, days);
        using var stream = typeof(Lang).Assembly.GetManifestResourceStream("Strings.json")!;
        using var json = JsonDocument.Parse(stream);
        foreach (var entry in json.RootElement.EnumerateObject())
            if (entry.Value.TryGetProperty(code, out var text)) texts[entry.Name] = text.GetString()!;
    }

    public static Lang? Find(string? code) => All.FirstOrDefault(l => l.Code == code);
    public static Lang Preferred(IEnumerable<string> languages) =>
        languages.Select(l => Find(l.Length < 2 ? l : l[..2].ToLowerInvariant())).FirstOrDefault(l => l is not null) ?? En;

    public string this[string key] => texts.GetValueOrDefault(key, key);
    public string Pick(string ru, string en, string es) => this == Ru ? ru : this == Es ? es : en;

    /// The subset of Unicode date patterns the app uses.
    public string Date(DateTime d, string format)
    {
        var text = new StringBuilder();
        for (var i = 0; i < format.Length;)
        {
            var c = format[i];
            if (c == '\'')
            {
                var close = format.IndexOf('\'', i + 1);
                text.Append(format, i + 1, close - i - 1);
                i = close + 1;
                continue;
            }
            var n = 1;
            while (i + n < format.Length && format[i + n] == c) n++;
            text.Append((c, n) switch
            {
                ('d', 1) => d.Day.ToString(),
                ('d', _) => d.Day.ToString("00"),
                ('M', 2) => d.Month.ToString("00"),
                ('M', 3) => brief[d.Month - 1],
                ('M', 4) => months[d.Month - 1],
                ('L', 3) => briefAlone[d.Month - 1],
                ('L', 4) => monthsAlone[d.Month - 1],
                ('E', _) => days[((int)d.DayOfWeek + 6) % 7],
                ('y', 2) => (d.Year % 100).ToString("00"),
                ('y', _) => d.Year.ToString("0000"),
                ('H', _) => d.Hour.ToString("00"),
                ('m', _) => d.Minute.ToString("00"),
                ('s', _) => d.Second.ToString("00"),
                _ => format.Substring(i, n)
            });
            i += n;
        }
        return text.ToString();
    }

    public string Date(DateOnly d, string format) => Date(d.ToDateTime(TimeOnly.MinValue), format);
    public string Date(Instant t, string format) => Date(Zone.Local.Wall(t), format);

    public static string Capital(string text)
    {
        var letters = text.ToCharArray();
        for (var i = 0; i < letters.Length; i++)
            if (i == 0 || char.IsWhiteSpace(letters[i - 1])) letters[i] = char.ToUpperInvariant(letters[i]);
        return new string(letters);
    }

    public string Units(double time)
    {
        var t = (long)Math.Max(0, time);
        long h = t / 3600, m = t / 60 % 60;
        string hour = this == Ru ? "ч" : "h", minute = this == Ru ? "мин" : "min";
        if (t < 60) return time > 0 ? $"< 1 {minute}" : $"0 {hour}";
        return h == 0 ? $"{m} {minute}" : m == 0 ? $"{h} {hour}" : $"{h} {hour} {m} {minute}";
    }

    public string Streak(int n)
    {
        if (this == En) return $"{n}-day streak";
        if (this == Es) return n == 1 ? "1 día seguido" : $"{n} días seguidos";
        var word = n % 100 is >= 11 and <= 14 ? "дней" : (n % 10) switch { 1 => "день", >= 2 and <= 4 => "дня", _ => "дней" };
        return $"{n} {word} подряд";
    }

    public string Summary(int active, int count, double total) => $"{active} {Pick("из", "of", "de")} {count} · {Units(total)}";
}
