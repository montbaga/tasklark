using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Dentist on 8 January at 3 pm": the day and the time have fields of their own in a calendar.</summary>
public static class WhenWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Months = "(?:january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept?|oct|nov|dec)";
    private const string Days = "(?:mon|tues|wednes|thurs|fri|satur|sun)day";
    private const string Nth = @"\d{1,2}(?:st|nd|rd|th)?";
    private const string Date = $@"(?:(?:(?:this|next|coming)\s+)?{Days}(?:,?\s+(?:the\s+)?(?:{Nth}(?:\s+of)?\s+{Months}|{Months}\s+{Nth}))?|today|tomorrow|(?:the\s+)?{Nth}(?:\s+of)?\s+{Months}(?:,?\s+\d{{4}})?|{Months}\s+(?:the\s+)?{Nth}(?:,?\s+\d{{4}})?|\d{{1,2}}[./]\d{{1,2}}(?:[./]\d{{2,4}})?)";
    private const string Hour = @"(?:\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm|a\.m\.|p\.m\.|o'clock)|\d{1,2}[:.]\d{2}|noon|midnight)";

    private static readonly Regex AtTime = new($@"[\s,]+(?:at\s+|from\s+)?(?<time>{Hour}|\d{{1,2}}(?=\s+(?:to|until|till)\b))(?:\s*(?:to|until|till|-)\s*(?<end>{Hour}))?$|[\s,]+at\s+(?<time>\d{{1,2}})$", Plain);
    private static readonly Regex OnDate = new($@"[\s,]+(?:on\s+|for\s+)?(?<date>{Date})$", Plain);

    /// <summary>The words without the day and the time at their end, and these by the names their fields have: "date", "time", "end".</summary>
    public static (string Left, IReadOnlyList<FieldEntry> When) Parted(string text)
    {
        var (rest, when) = (" " + InDigits(text.Trim().TrimEnd('.', '!')), new List<FieldEntry>());
        for (var again = true; again;)
        {
            again = false;
            if (!when.Any(w => w.Field == "time") && AtTime.Match(rest) is { Success: true } time)
            {
                when.Add(new(Halved(time.Groups["time"].Value, time.Groups["end"].Value), "time"));
                if (time.Groups["end"].Success) when.Add(new(time.Groups["end"].Value, "end"));
                (rest, again) = (rest[..time.Index], true);
            }
            if (!when.Any(w => w.Field == "date") && OnDate.Match(rest) is { Success: true } date)
            {
                when.Add(new(Regex.Replace(date.Groups["date"].Value, @"^the\s+", "", Plain), "date"));
                (rest, again) = (rest[..date.Index], true);
            }
        }
        return (rest.Trim().TrimEnd(','), when);
    }

    private const string Clock = "one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve";
    private static readonly Regex Past = new($@"\b(?<part>half past|(?:a )?quarter past|(?:a )?quarter to) (?<h>{Clock}|\d{{1,2}})\b", Plain);
    private static readonly Regex Spelled = new($@"(?<=\b(?:at|from|to|until|till) )(?<h>{Clock})(?=\s*(?:am|pm|a\.m\.|p\.m\.|o'clock)\b|\s+(?:to|until|till) |$)", Plain);

    /// <summary>"Half past three" as 3:30, and "at one" as at 1.</summary>
    private static string InDigits(string text)
    {
        text = Past.Replace(text, m => Number(m.Groups["h"].Value) is var hour && m.Groups["part"].Value.EndsWith("to", StringComparison.OrdinalIgnoreCase) ? $"{(hour + 10) % 12 + 1}:45" : $"{hour}:{(m.Groups["part"].Value.StartsWith("half", StringComparison.OrdinalIgnoreCase) ? "30" : "15")}");
        return Spelled.Replace(text, m => $"{Number(m.Groups["h"].Value)}");

        static int Number(string word) => int.TryParse(word, out var n) ? n : Array.IndexOf(Clock.Split('|'), word.ToLowerInvariant()) + 1;
    }

    /// <summary>"From 6 to 7 pm" begins at 6 pm, and "at 3" is in the afternoon: nobody meets at three in the night.</summary>
    private static string Halved(string time, string end)
    {
        if (Regex.Match(time, @"^(?<h>\d{1,2})(?<m>[:.]\d{2})?$") is not { Success: true } bare || int.Parse(bare.Groups["h"].Value, CultureInfo.InvariantCulture) is not (>= 1 and <= 12 and var hour) || bare.Groups["h"].Value[0] == '0') return time;
        if (Regex.Match(end, @"^(?<h>\d{1,2})\D.*?(?<half>[ap])\.?m", Plain) is { Success: true } till)
        {
            var isSame = hour % 12 < int.Parse(till.Groups["h"].Value, CultureInfo.InvariantCulture) % 12;
            return $"{time} {(till.Groups["half"].Value.Equals("p", StringComparison.OrdinalIgnoreCase) == isSame ? "pm" : "am")}";
        }
        return hour <= 7 ? time + " pm" : time;
    }

    /// <summary>The field of a form for this: "Start date" for the date, and not "End date".</summary>
    public static Element? FieldFor(FieldEntry when, IEnumerable<Element> elements)
    {
        string[] names = when.Field == "date" ? ["date", "day", "when"] : when.Field == "time" ? ["time", "hour", "from"] : ["time", "until", "to"];
        var fits = elements.Where(e => e is { Enabled: true, IsField: true } && !Safety.IsSearchOrAddress(e) && Text.Words(e.Label) is var label && names.Any(label.Contains) && label.Contains("end") == (when.Field == "end" && !label.Contains("until") && !label.Contains("to"))).ToList();
        return fits.FirstOrDefault(f => Text.Words(f.Label).Contains("start")) ?? fits.FirstOrDefault();
    }

    /// <summary>What goes into the field: as the one that stands there is written, and as it was said when there is none.</summary>
    public static string Written(FieldEntry when, Element field, DateTime now)
    {
        var culture = CultureInfo.CurrentCulture;
        if (string.IsNullOrWhiteSpace(field.Value)) return when.Text;
        if (when.Field == "date") return DateTime.TryParse(field.Value, culture, out _) && DateOf(when.Text, now) is { } day ? day.ToString("d", culture) : when.Text;
        return DateTime.TryParse(field.Value, culture, out _) && TimeOf(when.Text) is { } time ? time.ToString("t", culture) : when.Text;
    }

    /// <summary>The next day of that name: "8 January", said in December, is in the year after.</summary>
    public static DateTime? DateOf(string said, DateTime now)
    {
        var text = Regex.Replace(Text.Normalized(said), @"(?<=\d)(?:st|nd|rd|th)\b", "");
        if (text == "today") return now.Date;
        if (text == "tomorrow") return now.Date.AddDays(1);
        if (Regex.Match(text, $@"(?<day>\d{{1,2}})(?: of)? (?<month>{Months})(?: (?<year>\d{{4}}))?|(?<month>{Months})(?: the)? (?<day>\d{{1,2}})(?: (?<year>\d{{4}}))?", Plain) is { Success: true } dated)
        {
            var month = Array.FindIndex(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames, m => m.Length > 0 && m.StartsWith(dated.Groups["month"].Value[..3], StringComparison.OrdinalIgnoreCase)) + 1;
            var (day, year) = (int.Parse(dated.Groups["day"].Value, CultureInfo.InvariantCulture), dated.Groups["year"].Success ? int.Parse(dated.Groups["year"].Value, CultureInfo.InvariantCulture) : now.Year);
            if (day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
            var date = new DateTime(year, month, day);
            return !dated.Groups["year"].Success && date < now.Date ? date.AddYears(1) : date;
        }
        if (Regex.Match(text, $"^(?<next>next )?(?:this |coming )?(?<day>{Days})$", Plain) is not { Success: true } named) return null;
        var ahead = ((int)Enum.Parse<DayOfWeek>(named.Groups["day"].Value, true) - (int)now.DayOfWeek + 7) % 7;
        return now.Date.AddDays(ahead == 0 ? 7 : ahead);
    }

    private static TimeOnly? TimeOf(string said)
    {
        var text = said.ToLowerInvariant().Replace(".", ":").Replace("a:m:", "am").Replace("p:m:", "pm").Replace("o'clock", "").Trim();
        if (text is "noon") return new(12, 0);
        if (text is "midnight") return new(0, 0);
        if (Regex.Match(text, @"^(?<h>\d{1,2})(?::(?<m>\d{2}))?\s*(?<half>am|pm)?$") is not { Success: true } match) return null;
        var (hour, minute) = (int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture), match.Groups["m"].Success ? int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) : 0);
        if (match.Groups["half"].Success) hour = hour % 12 + (match.Groups["half"].Value == "pm" ? 12 : 0);
        return hour < 24 && minute < 60 ? new(hour, minute) : null;
    }
}
