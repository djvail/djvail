using VailITSystemAudit.Configuration;
using VailITSystemAudit.EventParsing;
using VailITSystemAudit.Model;

namespace VailITSystemAudit.Tests;

public class ShareAccessTests
{
    private const string Success = "0x8020000000000000", Failure = "0x8010000000000000";

    private static string Xml(string relative, string mask, string keywords = Success, string share = @"\\*\Finance",
                              string user = "jsmith", string objectType = "File") => $"""
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-Security-Auditing" />
            <EventID>5145</EventID>
            <Keywords>{keywords}</Keywords>
            <TimeCreated SystemTime="2026-12-01T15:00:00.000Z" />
            <EventRecordID>777</EventRecordID>
            <Channel>Security</Channel>
          </System>
          <EventData>
            <Data Name="SubjectUserSid">S-1-5-21-1-2-3-1105</Data>
            <Data Name="SubjectUserName">{user}</Data>
            <Data Name="SubjectDomainName">CORP</Data>
            <Data Name="SubjectLogonId">0x3e7</Data>
            <Data Name="ObjectType">{objectType}</Data>
            <Data Name="IpAddress">10.20.1.15</Data>
            <Data Name="IpPort">50123</Data>
            <Data Name="ShareName">{share}</Data>
            <Data Name="ShareLocalPath">\??\D:\Shares\Finance</Data>
            <Data Name="RelativeTargetName">{relative}</Data>
            <Data Name="AccessMask">{mask}</Data>
            <Data Name="AccessList">%%4417</Data>
          </EventData>
        </Event>
        """;

    private static ShareAccessParser Parser() => new(new FileShareOptions
    {
        IgnoredShares = ["IPC$", "SYSVOL"],
        IgnoredAccounts = ["ANONYMOUS LOGON"],
        IgnoreMachineAccounts = true,
    });

    private static bool Parse(string xml, out FileActivity a) =>
        Parser().TryParse(ShareAccessEvent.FromXml(EventXml.Parse(xml)), out a);

    [Fact]
    public void WriteThroughShareIsModifiedByTheRemoteUser()
    {
        Assert.True(Parse(Xml(@"Budget\2027.xlsx", "0x120196"), out var a));
        Assert.Equal(FileAction.Modified, a.Action);
        Assert.Equal(@"D:\Shares\Finance\Budget\2027.xlsx", a.Path);
        Assert.Equal(@"CORP\jsmith", a.User);
        Assert.Equal(ShareAccessParser.ProcessName, a.Process);
        Assert.Equal(@"\\*\Finance from 10.20.1.15", a.ProcessPath);
    }

    [Fact]
    public void DeleteAccessIsDeleted() =>
        Assert.Equal(FileAction.Deleted, Parse(Xml("old.csv", "0x10080"), out var a) ? a.Action : (FileAction)(-1));

    [Fact]
    public void RefusedRequestIsDenied()
    {
        Assert.True(Parse(Xml("Payroll.xlsx", "0x1", Failure), out var a));
        Assert.Equal(FileAction.Denied, a.Action);
    }

    [Theory]
    [InlineData("report.docx", "0x120089", Success, @"\\*\Finance", "jsmith", "File")]       // read only
    [InlineData("", "0x2", Success, @"\\*\Finance", "jsmith", "File")]                       // share root
    [InlineData("x", "0x2", Success, @"\\*\IPC$", "jsmith", "File")]                         // ignored share
    [InlineData("x", "0x2", Success, @"\\*\Finance", "FILESRV01$", "File")]                  // machine account
    [InlineData("x", "0x2", Success, @"\\*\Finance", "ANONYMOUS LOGON", "File")]             // ignored account
    [InlineData("Budget", "0x2", Success, @"\\*\Finance", "jsmith", "Directory")]            // folder (TrackDirectories off)
    public void Ignored(string relative, string mask, string keywords, string share, string user, string type) =>
        Assert.False(Parse(Xml(relative, mask, keywords, share, user, type), out _));

    [Fact]
    public void DeniedCanBeTurnedOff()
    {
        var p = new ShareAccessParser(new FileShareOptions { TrackDenied = false });
        Assert.False(p.TryParse(ShareAccessEvent.FromXml(EventXml.Parse(Xml("a.txt", "0x2", Failure))), out _));
    }

    [Theory]
    [InlineData(@"\??\D:\Shares\Finance", @"a\b.txt", @"D:\Shares\Finance\a\b.txt")]
    [InlineData(@"D:\Shares\Finance\", @"\a.txt", @"D:\Shares\Finance\a.txt")]
    [InlineData(@"\??\UNC\other\share", "a.txt", "")]
    public void BuildsLocalPaths(string root, string relative, string expected) =>
        Assert.Equal(expected, ShareAccessParser.LocalPath(root, relative));

    [Fact]
    public void ShareWatchIsAddedFromNowOn()
    {
        var w = EventLogQueries.Build(new AuditOptions()).Single(x => x.Kind == EventLogKind.FileShare);
        Assert.Equal("Security", w.Channel);
        Assert.Equal("*[System[(EventID=5145) and TimeCreated[timediff(@SystemTime) <= 60000]]]", EventLogQueries.XPath(w, null));
        Assert.DoesNotContain(EventLogQueries.Build(new AuditOptions { FileShares = { Enabled = false } }), x => x.Kind == EventLogKind.FileShare);
    }
}
