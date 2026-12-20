using VailITSystemAudit.Configuration;
using VailITSystemAudit.Filtering;
using VailITSystemAudit.Processing;

namespace VailITSystemAudit.Tests;

public class WildcardTests
{
    [Theory]
    [InlineData(@"C:\Users\joe\AppData\Local\Temp\x.txt", @"*\AppData\Local\Temp\*", true)]
    [InlineData(@"C:\Users\joe\appdata\local\temp\x.txt", @"*\AppData\Local\Temp\*", true)]
    [InlineData(@"C:\Users\joe\Documents\x.txt", @"*\AppData\Local\Temp\*", false)]
    [InlineData(@"C:\$Mft", @"?:\$*", true)]
    [InlineData(@"C:\Data\$file.txt", @"?:\$*", false)]
    [InlineData("SearchIndexer.exe", "Search*.exe", true)]
    [InlineData("abc", "a?c", true)]
    [InlineData("abc", "a?d", false)]
    [InlineData("", "*", true)]
    public void Matches(string text, string pattern, bool expected) =>
        Assert.Equal(expected, Wildcard.IsMatch(text, pattern));
}

public class ExclusionMatcherTests
{
    private static ExclusionMatcher Make(Action<FileMonitoringOptions>? configure = null, params string[] always)
    {
        var o = new FileMonitoringOptions
        {
            ExcludedFolders = [@"C:\Windows\WinSxS", @"D:\Scratch\"],
            ExcludedPathPatterns = [@"*\AppData\Local\Temp\*"],
            ExcludedExtensions = ["tmp", ".ETL"],
            ExcludedProcesses = ["SearchIndexer.exe", "backup*.exe"],
        };
        configure?.Invoke(o);
        return new ExclusionMatcher(o, always);
    }

    [Theory]
    [InlineData(@"C:\Windows\WinSxS\amd64\file.dll", true)]
    [InlineData(@"c:\windows\winsxs", true)]
    [InlineData(@"C:\Windows\WinSxSOther\file.dll", false)]
    [InlineData(@"D:\Scratch\a.txt", true)]
    [InlineData(@"C:\Users\joe\AppData\Local\Temp\a.txt", true)]
    [InlineData(@"C:\Users\joe\report.TMP", true)]
    [InlineData(@"C:\trace.etl", true)]
    [InlineData(@"C:\Users\joe\report.docx", false)]
    [InlineData(@"\Device\Mup\server\share\a.txt", true)]
    [InlineData(@"\\server\share\a.txt", true)]
    [InlineData("", true)]
    public void Paths(string path, bool excluded) => Assert.Equal(excluded, Make().IsExcludedPath(path));

    [Fact]
    public void OwnFoldersAreAlwaysExcluded()
    {
        var m = Make(null, @"C:\ProgramData\VailITSystemAudit", @"C:\Program Files\VailITSystemAudit\");
        Assert.True(m.IsExcludedPath(@"C:\ProgramData\VailITSystemAudit\Data\summary.db"));
        Assert.True(m.IsExcludedPath(@"C:\Program Files\VailITSystemAudit\VailITSystemAudit.exe"));
        Assert.False(m.IsExcludedPath(@"C:\ProgramData\Other\x.db"));
    }

    [Fact]
    public void IncludedPathsLimitMonitoring()
    {
        var m = Make(o => o.IncludedPaths = [@"E:\Shares"]);
        Assert.False(m.IsExcludedPath(@"E:\Shares\Finance\q4.xlsx"));
        Assert.True(m.IsExcludedPath(@"C:\Users\joe\x.txt"));
    }

    [Fact]
    public void EnvironmentVariablesAreExpanded()
    {
        Environment.SetEnvironmentVariable("VAIL_TEST_ROOT", @"F:\Root");
        var m = Make(o => o.ExcludedFolders = [@"%VAIL_TEST_ROOT%\Cache"]);
        Assert.True(m.IsExcludedPath(@"F:\Root\Cache\x.bin"));
        Assert.False(m.IsExcludedPath(@"F:\Root\Keep\x.bin"));
    }

    [Theory]
    [InlineData("SearchIndexer.exe", true)]
    [InlineData("searchindexer.EXE", true)]
    [InlineData("BackupAgent.exe", true)]
    [InlineData("WINWORD.EXE", false)]
    public void Processes(string name, bool excluded) => Assert.Equal(excluded, Make().IsExcludedProcess(name));

    [Fact]
    public void ProviderSwapsMatcherWhenSettingsChange()
    {
        var p = new ExclusionProvider(new FileMonitoringOptions(), []);
        Assert.False(p.Current.IsExcludedPath(@"C:\a\b.log"));
        p.Update(new FileMonitoringOptions { ExcludedExtensions = [".log"] });
        Assert.True(p.Current.IsExcludedPath(@"C:\a\b.log"));
    }
}

public class WriteCoalescerTests
{
    [Fact]
    public void BurstOfWritesCountsOnce()
    {
        var c = new WriteCoalescer(TimeSpan.FromSeconds(2));
        var t = new DateTime(2026, 12, 1, 9, 0, 0);
        Assert.True(c.ShouldRecord(10, @"C:\a.txt", t));
        Assert.False(c.ShouldRecord(10, @"C:\A.TXT", t.AddMilliseconds(500)));
        Assert.False(c.ShouldRecord(10, @"C:\a.txt", t.AddSeconds(2)));       // gap measured from the last write
        Assert.True(c.ShouldRecord(11, @"C:\a.txt", t.AddSeconds(2)));        // other process
        Assert.True(c.ShouldRecord(10, @"C:\a.txt", t.AddSeconds(4.5)));      // new burst
    }

    [Fact]
    public void ForgetStartsANewBurst()
    {
        var c = new WriteCoalescer(TimeSpan.FromSeconds(2));
        var t = DateTime.Now;
        Assert.True(c.ShouldRecord(1, "C:\\x", t));
        c.Forget(1, "C:\\x");
        Assert.True(c.ShouldRecord(1, "C:\\x", t.AddMilliseconds(10)));
    }
}
