using System.Globalization;

namespace VacationRequest;

/// <summary>Pure calculation helpers: dates, subject line, balance. No I/O, easy to unit test.</summary>
public static class VacationCalculator
{
    private static readonly string[] Months =
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    public static DateOnly ParseDate(string s) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new UserException($"Invalid date: {s}");

    /// <summary>2026-11-10 -> 10/11/2026 (the format HR asked for).</summary>
    public static string ToDmy(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>Every date from start to end (inclusive) that is not a weekend day.</summary>
    public static List<DateOnly> ExpandDates(DateOnly start, DateOnly end, ISet<DayOfWeek> weekend)
    {
        var result = new List<DateOnly>();
        for (var d = start; d <= end; d = d.AddDays(1))
            if (!weekend.Contains(d.DayOfWeek)) result.Add(d);
        return result;
    }

    public static HashSet<DayOfWeek> ParseWeekend(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           .Select(x => Enum.TryParse<DayOfWeek>(x, true, out var d) ? d : throw new UserException($"Bad weekend day: {x}"))
           .ToHashSet();

    /// <summary>Working days of the fixed yearly vacation (e.g. 24/12-31/12) for one year.</summary>
    public static List<DateOnly> FixedDays(int year, SettingsDto s)
    {
        if (!s.FixedEnabled) return [];
        var (start, end) = FixedRange(year, s);
        return ExpandDates(start, end, ParseWeekend(s.Weekend));
    }

    public static (DateOnly Start, DateOnly End) FixedRange(int year, SettingsDto s)
    {
        try
        {
            var start = new DateOnly(year, s.FixedStartMonth, s.FixedStartDay);
            var end = new DateOnly(year, s.FixedEndMonth, s.FixedEndDay);
            if (end < start) throw new UserException("Fixed vacation: end date must not be before start date.");
            return (start, end);
        }
        catch (ArgumentOutOfRangeException) { throw new UserException("Fixed vacation: invalid day or month."); }
    }

    /// <summary>"Vacation Request – Ahmed Zidan – 10 Nov to 14 Nov 2026"</summary>
    public static string BuildSubject(string name, DateOnly start, DateOnly end)
    {
        static string Part(DateOnly d, bool year) => $"{d.Day} {Months[d.Month - 1]}" + (year ? $" {d.Year}" : "");
        var range = start == end ? Part(start, true)
            : $"{Part(start, start.Year != end.Year)} to {Part(end, true)}";
        var clean = string.Join(' ', name.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return $"Vacation Request – {clean} – {range}";
    }

    /// <summary>Validates rows, sets Days (Full = 1, Half = 0.5) and sorts by date.</summary>
    public static List<DayRow> NormaliseRows(IEnumerable<DayRow> rows)
    {
        var seen = new HashSet<string>();
        var result = new List<DayRow>();
        foreach (var r in rows)
        {
            var date = ParseDate(r.Date);
            if (!seen.Add(r.Date)) throw new UserException($"Duplicate date: {ToDmy(date)}");
            if (r.Type is not ("Full" or "Half")) throw new UserException("Day type must be Full or Half");
            result.Add(new DayRow(r.Date, r.Type, r.Type == "Half" ? 0.5m : 1m));
        }
        return result.OrderBy(r => r.Date, StringComparer.Ordinal).ToList();
    }

    public static Balance ComputeBalance(decimal total, decimal consumed, decimal requested)
    {
        var before = total - consumed;
        return new Balance(total, consumed, before, requested, before - requested);
    }

    /// <summary>1 -> "1", 0.5 -> "0.5" (no trailing zeros).</summary>
    public static string Num(decimal n) => n.ToString("0.##", CultureInfo.InvariantCulture);
}
