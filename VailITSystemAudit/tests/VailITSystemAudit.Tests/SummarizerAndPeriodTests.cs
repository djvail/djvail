using VailITSystemAudit.Model;
using VailITSystemAudit.Processing;

namespace VailITSystemAudit.Tests;

public class RepeatActionSummarizerTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0);

    private static FileActivity Act(int secondsAfter, FileAction action = FileAction.Modified, string path = @"C:\data\a.xlsx",
                                    string process = "EXCEL.EXE", string user = @"CORP\joe") =>
        new(T0.AddSeconds(secondsAfter), action, path, process, @"C:\Office\EXCEL.EXE", 100, user);

    [Fact]
    public void FewActionsAreWrittenIndividuallyWhenTheWindowEnds()
    {
        var s = new RepeatActionSummarizer(5, TimeSpan.FromMinutes(15));
        var output = new List<FileActivity>();
        for (int i = 0; i < 4; i++) s.Add(Act(i * 60), output);
        Assert.Empty(output);                                    // held until the window closes

        s.FlushExpired(T0.AddMinutes(14), output);
        Assert.Empty(output);
        s.FlushExpired(T0.AddMinutes(15), output);
        Assert.Equal(4, output.Count);
        Assert.All(output, a => Assert.Equal(1, a.Count));
        Assert.Equal(0, s.TrackedKeys);
    }

    [Fact]
    public void RepeatedActionsBecomeOneSummaryRow()
    {
        var s = new RepeatActionSummarizer(5, TimeSpan.FromMinutes(15));
        var output = new List<FileActivity>();
        for (int i = 0; i < 47; i++) s.Add(Act(i * 10), output);
        s.FlushExpired(T0.AddMinutes(15), output);

        var row = Assert.Single(output);
        Assert.Equal(47, row.Count);
        Assert.Equal(T0, row.Time);
        Assert.Equal(T0.AddSeconds(460), row.LastTime);
    }

    [Fact]
    public void DifferentUsersProcessesActionsAndFilesAreSeparate()
    {
        var s = new RepeatActionSummarizer(3, TimeSpan.FromMinutes(15));
        var output = new List<FileActivity>();
        for (int i = 0; i < 3; i++)
        {
            s.Add(Act(i), output);
            s.Add(Act(i, user: @"CORP\ann"), output);
            s.Add(Act(i, process: "notepad.exe"), output);
            s.Add(Act(i, FileAction.Deleted), output);
            s.Add(Act(i, path: @"C:\data\b.xlsx"), output);
        }
        Assert.Equal(5, s.TrackedKeys);
        s.FlushAll(output);
        Assert.Equal(5, output.Count);
        Assert.All(output, a => Assert.Equal(3, a.Count));
    }

    [Fact]
    public void KeyMatchingIgnoresCase()
    {
        var s = new RepeatActionSummarizer(2, TimeSpan.FromMinutes(15));
        var output = new List<FileActivity>();
        s.Add(Act(0), output);
        s.Add(Act(1, path: @"c:\DATA\A.XLSX", process: "excel.exe", user: @"corp\JOE"), output);
        s.FlushAll(output);
        Assert.Equal(2, Assert.Single(output).Count);
    }

    [Fact]
    public void EventAfterTheWindowStartsANewWindow()
    {
        var s = new RepeatActionSummarizer(2, TimeSpan.FromMinutes(15));
        var output = new List<FileActivity>();
        s.Add(Act(0), output);
        s.Add(Act(60), output);
        s.Add(Act(16 * 60), output);          // closes the first window
        Assert.Equal(2, Assert.Single(output).Count);
        s.FlushAll(output);
        Assert.Equal(2, output.Count);
        Assert.Equal(1, output[1].Count);
    }

    [Fact]
    public void ThresholdOfOneDisablesSummaries()
    {
        var s = new RepeatActionSummarizer(1, TimeSpan.FromMinutes(15));
        var output = new List<FileActivity>();
        s.Add(Act(0), output);
        s.Add(Act(1), output);
        Assert.Equal(2, output.Count);
        Assert.Equal(0, s.TrackedKeys);
    }

    [Fact]
    public void MemoryIsBounded()
    {
        var s = new RepeatActionSummarizer(5, TimeSpan.FromMinutes(15), maxKeys: 100);
        var output = new List<FileActivity>();
        for (int i = 0; i < 1000; i++) s.Add(Act(i, path: $@"C:\f{i}.txt"), output);
        Assert.True(s.TrackedKeys <= 100);
        s.FlushAll(output);
        Assert.Equal(1000, output.Count);     // nothing lost, just written earlier
    }
}

public class PeriodsTests
{
    private static readonly Periods Calendar = new(DayOfWeek.Monday, 1);

    [Fact]
    public void CalendarPeriods()
    {
        var d = new DateOnly(2026, 12, 20);   // a Sunday
        Assert.Equal(new DateOnly(2026, 12, 14), Calendar.Start(PeriodType.Week, d));
        Assert.Equal(new DateOnly(2026, 12, 1), Calendar.Start(PeriodType.Month, d));
        Assert.Equal(new DateOnly(2026, 10, 1), Calendar.Start(PeriodType.Quarter, d));
        Assert.Equal(new DateOnly(2026, 1, 1), Calendar.Start(PeriodType.Year, d));
        Assert.Equal(new DateOnly(2027, 1, 1), Calendar.End(PeriodType.Quarter, new DateOnly(2026, 10, 1)));
        Assert.Equal(new DateOnly(2026, 12, 31), Calendar.LastDay(PeriodType.Quarter, new DateOnly(2026, 10, 1)));
        Assert.Equal("2026-Q4", Calendar.Label(PeriodType.Quarter, new DateOnly(2026, 10, 1)));
        Assert.Equal("2026-12", Calendar.Label(PeriodType.Month, new DateOnly(2026, 12, 1)));
        Assert.Equal("2026", Calendar.Label(PeriodType.Year, new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void WeekCanStartOnSunday()
    {
        var p = new Periods(DayOfWeek.Sunday, 1);
        Assert.Equal(new DateOnly(2026, 12, 20), p.Start(PeriodType.Week, new DateOnly(2026, 12, 20)));
        Assert.Equal(new DateOnly(2026, 12, 13), p.Start(PeriodType.Week, new DateOnly(2026, 12, 19)));
    }

    [Fact]
    public void FiscalYearStartingInJuly()
    {
        var p = new Periods(DayOfWeek.Monday, 7);
        Assert.Equal(new DateOnly(2026, 7, 1), p.Start(PeriodType.Year, new DateOnly(2027, 3, 15)));
        Assert.Equal(new DateOnly(2027, 1, 1), p.Start(PeriodType.Quarter, new DateOnly(2027, 3, 15)));
        Assert.Equal(new DateOnly(2026, 7, 1), p.Start(PeriodType.Quarter, new DateOnly(2026, 9, 30)));
        Assert.Equal("FY2027-Q3", p.Label(PeriodType.Quarter, new DateOnly(2027, 1, 1)));
        Assert.Equal("FY2027-Q1", p.Label(PeriodType.Quarter, new DateOnly(2026, 7, 1)));
        Assert.Equal("FY2027", p.Label(PeriodType.Year, new DateOnly(2026, 7, 1)));
    }

    [Theory]
    [InlineData("monthly", PeriodType.Month)]
    [InlineData("Quarter", PeriodType.Quarter)]
    [InlineData("annual", PeriodType.Year)]
    public void ParsesNames(string text, PeriodType expected)
    {
        Assert.True(Periods.TryParse(text, out var t));
        Assert.Equal(expected, t);
    }
}
