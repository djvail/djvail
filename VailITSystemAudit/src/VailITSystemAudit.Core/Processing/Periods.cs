using System.Globalization;

namespace VailITSystemAudit.Processing;

public enum PeriodType { Day, Week, Month, Quarter, Year }

/// <summary>
/// Period arithmetic: where a day/week/month/quarter/year starts and ends, and its label.
/// Supports a configurable first day of the week and a fiscal year that starts in any month.
/// </summary>
public sealed class Periods
{
    public DayOfWeek WeekStartsOn { get; }
    public int FiscalYearStartMonth { get; }

    public Periods(DayOfWeek weekStartsOn = DayOfWeek.Monday, int fiscalYearStartMonth = 1)
    {
        WeekStartsOn = weekStartsOn;
        FiscalYearStartMonth = fiscalYearStartMonth is >= 1 and <= 12 ? fiscalYearStartMonth : 1;
    }

    public DateOnly Start(PeriodType type, DateOnly date) => type switch
    {
        PeriodType.Day => date,
        PeriodType.Week => date.AddDays(-(((int)date.DayOfWeek - (int)WeekStartsOn + 7) % 7)),
        PeriodType.Month => new DateOnly(date.Year, date.Month, 1),
        PeriodType.Quarter => FiscalYearStart(date).AddMonths(MonthsIntoFiscalYear(date) / 3 * 3),
        PeriodType.Year => FiscalYearStart(date),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>First day AFTER the period that starts on <paramref name="start"/>.</summary>
    public DateOnly End(PeriodType type, DateOnly start) => type switch
    {
        PeriodType.Day => start.AddDays(1),
        PeriodType.Week => start.AddDays(7),
        PeriodType.Month => start.AddMonths(1),
        PeriodType.Quarter => start.AddMonths(3),
        PeriodType.Year => start.AddYears(1),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>Last day inside the period (for display).</summary>
    public DateOnly LastDay(PeriodType type, DateOnly start) => End(type, start).AddDays(-1);

    public string Label(PeriodType type, DateOnly start)
    {
        bool fiscal = FiscalYearStartMonth != 1;
        // A fiscal year is named after the calendar year it ends in (FY2027 = Jul 2026 - Jun 2027).
        int fy = fiscal ? FiscalYearStart(start).Year + 1 : start.Year;
        string yearLabel = fiscal ? $"FY{fy}" : fy.ToString(CultureInfo.InvariantCulture);
        return type switch
        {
            PeriodType.Day => start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            PeriodType.Week => $"{start:yyyy-MM-dd}",
            PeriodType.Month => start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            PeriodType.Quarter => $"{yearLabel}-Q{MonthsIntoFiscalYear(start) / 3 + 1}",
            PeriodType.Year => yearLabel,
            _ => start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }

    public static string Name(PeriodType type) => type switch
    {
        PeriodType.Day => "Daily",
        PeriodType.Week => "Weekly",
        PeriodType.Month => "Monthly",
        PeriodType.Quarter => "Quarterly",
        PeriodType.Year => "Yearly",
        _ => type.ToString(),
    };

    public static bool TryParse(string text, out PeriodType type)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "day": case "daily": type = PeriodType.Day; return true;
            case "week": case "weekly": type = PeriodType.Week; return true;
            case "month": case "monthly": type = PeriodType.Month; return true;
            case "quarter": case "quarterly": type = PeriodType.Quarter; return true;
            case "year": case "yearly": case "annual": type = PeriodType.Year; return true;
            default: type = PeriodType.Day; return false;
        }
    }

    private DateOnly FiscalYearStart(DateOnly d) =>
        d.Month >= FiscalYearStartMonth ? new DateOnly(d.Year, FiscalYearStartMonth, 1) : new DateOnly(d.Year - 1, FiscalYearStartMonth, 1);

    private int MonthsIntoFiscalYear(DateOnly d) => ((d.Month - FiscalYearStartMonth) % 12 + 12) % 12;
}
