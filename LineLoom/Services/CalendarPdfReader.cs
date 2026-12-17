using System.Globalization;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace LineLoom.Services;

/// <summary>What a working calendar PDF holds: the dates, and the holidays it names without a date.</summary>
public record CalendarPdf(Dictionary<DateOnly, (string? Name, bool Closed)> Days, List<string> NoDate, bool Myanmar, string? Error);

/// <summary>
/// Reads the "Working Calendar" PDF: the written holiday list under the months ("January 1 Thursday International New Year")
/// and the alternative working Saturdays. The coloured month grids are not read. Every weekday and the printed
/// "Total Number of Holidays" are checked, so a list that was not read completely is refused rather than half saved.
/// </summary>
public static class CalendarPdfReader
{
    private static readonly string[] Months = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

    public static CalendarPdf Read(Stream pdf)
    {
        using var copy = new MemoryStream();
        pdf.CopyTo(copy);
        using var doc = PdfDocument.Open(copy.ToArray());
        return Parse(doc.GetPages().SelectMany(Lines).ToList());
    }

    /// <summary>The words of a page as lines of text, top to bottom.</summary>
    private static IEnumerable<string[]> Lines(Page page)
    {
        var line = new List<Word>();
        foreach (var word in page.GetWords().OrderByDescending(w => w.BoundingBox.Bottom))
        {
            if (line.Count > 0 && line[0].BoundingBox.Bottom - word.BoundingBox.Bottom > 2) { yield return Text(line); line.Clear(); }
            line.Add(word);
        }
        if (line.Count > 0) yield return Text(line);

        static string[] Text(List<Word> words) => words.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text).ToArray();
    }

    private static CalendarPdf Parse(List<string[]> lines)
    {
        var days = new Dictionary<DateOnly, (string? Name, bool Closed)>();
        var noDate = new List<string>();
        var all = lines.Select(l => string.Join(" ", l)).ToList();
        var myanmar = all.Any(l => l.Contains("MYANMAR CALENDAR", StringComparison.OrdinalIgnoreCase));
        CalendarPdf Wrong(string why) => new(days, noDate, myanmar, why);

        var year = all.Select(l => Regex.Match(l, @"CALENDAR\D{0,5}(20\d\d)", RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        if (year == null) return Wrong("The calendar title with the year was not found. Is this a Working Calendar PDF with text (not a scan)?");
        var y = int.Parse(year, CultureInfo.InvariantCulture);

        var start = all.FindIndex(l => l.Contains("Mercantile Holidays", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return Wrong("The holiday list (\"Public, Bank & Mercantile Holidays\") was not found.");

        var month = 0;
        foreach (var words in lines.Skip(start + 1))
        {
            // the list ends where the colour key begins
            if (words[0] == "Index") break;
            // "January", also written short ("Jun")
            var named = words[0].Length >= 3 ? Array.FindIndex(Months, m => m.StartsWith(words[0], StringComparison.OrdinalIgnoreCase)) : -1;
            if (named >= 0) month = named + 1;
            var variable = Array.IndexOf(words, "Variable");
            if (variable >= 0) { noDate.Add(string.Join(" ", words.Skip(variable + 1))); continue; }
            var at = Array.FindIndex(words, w => Enum.GetNames<DayOfWeek>().Contains(w, StringComparer.OrdinalIgnoreCase));
            if (at < 1 || !int.TryParse(words[at - 1], out var day)) continue;
            if (month == 0 || day < 1 || day > DateTime.DaysInMonth(y, month)) return Wrong($"A date in the holiday list is not understood: {string.Join(" ", words)}");
            var date = new DateOnly(y, month, day);
            if (!date.DayOfWeek.ToString().Equals(words[at], StringComparison.OrdinalIgnoreCase))
                return Wrong($"{date:dd-MM-yyyy} is a {date.DayOfWeek}, but the PDF says {words[at]}. Please check the file.");
            var name = Regex.Replace(string.Join(" ", words.Skip(at + 1)), @"(?<=\S)\(", " (");
            if (days.TryGetValue(date, out var had) && had.Name != name) name = $"{had.Name} / {name}";
            days[date] = (name.Length > 100 ? name[..100] : name, true);
        }
        if (days.Count == 0) return Wrong("No holidays were found in the list.");

        // "Total Number of Holidays 76" counts every Sunday and every other holiday
        var total = all.Select(l => Regex.Match(l, @"Total Number of Holidays\s+(\d+)", RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success);
        if (total != null)
        {
            var sundays = Enumerable.Range(0, DateTime.IsLeapYear(y) ? 366 : 365).Count(i => new DateOnly(y, 1, 1).AddDays(i).DayOfWeek == DayOfWeek.Sunday);
            var read = sundays + days.Keys.Count(d => d.DayOfWeek != DayOfWeek.Sunday);
            var printed = int.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture);
            if (read != printed) return Wrong($"The PDF says {printed} holidays in {y}, but {read} were read (with Sundays). Upload an Excel file instead.");
        }

        foreach (var line in all.Where(l => l.Contains("Alternative Saturday", StringComparison.OrdinalIgnoreCase)))
            foreach (Match m in Regex.Matches(line, @"\b\d{2}\.\d{2}\.20\d\d\b"))
                if (DateOnly.TryParseExact(m.Value, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    days.TryAdd(d, ("Alternative Saturday working day", false));

        return new(days, noDate, myanmar, null);
    }
}
