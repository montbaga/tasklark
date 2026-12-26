using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"What time is it?" needs no look at the screen and no model: the PC knows.</summary>
public static partial class Clock
{
    /// <summary>The answer to a question about the time or the day; null for everything else.</summary>
    public static string? Answer(string request, DateTime now)
    {
        var asked = request.Trim().TrimEnd('?', '.', '!', '\u0964', ' ').Replace('\u2019', '\'');
        if (Time().IsMatch(asked)) return $"It is {now.ToString("t", CultureInfo.CurrentCulture)}.";
        if (Day().IsMatch(asked)) return $"It is {now.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture)}.";
        if (HindiTime().IsMatch(asked)) return $"अभी {now.ToString("t", CultureInfo.CurrentCulture)} बजे हैं।";
        if (HindiDay().IsMatch(asked)) return $"आज {now.ToString("dddd, d MMMM yyyy", CultureInfo.GetCultureInfo("hi-IN"))} है।";
        return null;
    }

    private const string Now = "( (it|now|right now|today|please|here))*$";

    [GeneratedRegex("^(please )?((can|could) you )?((tell|show|give) me )?(what time is it|what time it is|(what is |what's |whats )?the (current |exact )?time|(what is |what's |whats )(the )?(current )?time)( is it| it is)?" + Now, RegexOptions.IgnoreCase)]
    private static partial Regex Time();

    [GeneratedRegex("^(please )?((can|could) you )?((tell|show|give) me )?((what is |what's |whats )?(the |today's |todays )(current )?(date|day)|what (day|date) (is it|it is|is today|today is|is)|(what is |what's |whats )today)( is it| it is)?" + Now, RegexOptions.IgnoreCase)]
    private static partial Regex Day();

    [GeneratedRegex("^(अभी |इस समय |अब )?((कितने|कितना) (बजे|बज रहे|बज गए|बजा)( हैं| है| रहे हैं| गए)?|(टाइम|समय|वक्त|वक़्त) (क्या|कितना)( हुआ| हो रहा| हो गया)?( है)?|क्या (टाइम|समय|वक्त|वक़्त)( हुआ| हो रहा| हो गया)?( है)?)( अभी)?( बताओ)?$")]
    private static partial Regex HindiTime();

    [GeneratedRegex("^(आज )?((कौन ?सा|कौन ?सी|क्या) (दिन|तारीख|तारीख़|डेट|वार)|(दिन|तारीख|तारीख़|डेट) (क्या|कौन ?सी|कौन ?सा))( है)?( आज)?( बताओ)?$")]
    private static partial Regex HindiDay();
}
