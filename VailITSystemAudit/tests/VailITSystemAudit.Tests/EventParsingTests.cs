using VailITSystemAudit.Configuration;
using VailITSystemAudit.EventParsing;
using VailITSystemAudit.Model;

namespace VailITSystemAudit.Tests;

public class EventParsingTests
{
    private static string Event(string provider, int id, string channel, string eventData, long recordId = 1234) => $"""
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="{provider}" Guid="{"{"}54849625-5478-4994-a5ba-3e3b0328c30d{"}"}" />
            <EventID>{id}</EventID>
            <TimeCreated SystemTime="2026-12-01T14:30:00.1234567Z" />
            <EventRecordID>{recordId}</EventRecordID>
            <Channel>{channel}</Channel>
            <Computer>SERVER01.corp.local</Computer>
          </System>
          {eventData}
        </Event>
        """;

    private static LogonOptions Logons() => new()
    {
        LogonTypes = [2, 7, 10, 11],
        FailedLogonTypes = [2, 3, 10],
        IgnoredAccounts = ["SYSTEM", "DWM-*"],
        IgnoreMachineAccounts = true,
    };

    private const string Logon4624 = """
        <EventData>
          <Data Name="SubjectUserName">SERVER01$</Data>
          <Data Name="TargetUserName">joe</Data>
          <Data Name="TargetDomainName">CORP</Data>
          <Data Name="LogonType">10</Data>
          <Data Name="WorkstationName">LAPTOP7</Data>
          <Data Name="ProcessName">C:\Windows\System32\svchost.exe</Data>
          <Data Name="IpAddress">10.1.2.3</Data>
        </EventData>
        """;

    [Fact]
    public void ParsesRemoteDesktopLogon()
    {
        var xml = EventXml.Parse(Event("Microsoft-Windows-Security-Auditing", 4624, "Security", Logon4624));
        Assert.Equal(1234, xml.RecordId);
        Assert.Equal(new DateTime(2026, 12, 1, 14, 30, 0, DateTimeKind.Utc).ToLocalTime(), xml.TimeCreatedLocal, TimeSpan.FromSeconds(1));

        Assert.True(new LogonEventParser(Logons()).TryParse(xml, out var r));
        Assert.Equal(LogonActions.Logon, r.Action);
        Assert.Equal(@"CORP\joe", r.User);
        Assert.Equal(10, r.LogonType);
        Assert.Equal("Remote Desktop", r.LogonTypeName);
        Assert.Equal("10.1.2.3", r.SourceAddress);
        Assert.Equal("LAPTOP7", r.Workstation);
        Assert.Equal("svchost.exe", r.Process);
    }

    [Fact]
    public void SkipsLogonTypesNotConfigured()
    {
        var xml = EventXml.Parse(Event("Microsoft-Windows-Security-Auditing", 4624, "Security", Logon4624.Replace(">10<", ">3<")));
        Assert.False(new LogonEventParser(Logons()).TryParse(xml, out _));
    }

    [Theory]
    [InlineData("SERVER01$", "CORP")]
    [InlineData("SYSTEM", "NT AUTHORITY")]
    [InlineData("DWM-3", "Window Manager")]
    public void SkipsIgnoredAccounts(string user, string domain)
    {
        var data = Logon4624.Replace(">joe<", $">{user}<").Replace(">CORP<", $">{domain}<");
        var xml = EventXml.Parse(Event("Microsoft-Windows-Security-Auditing", 4624, "Security", data));
        Assert.False(new LogonEventParser(Logons()).TryParse(xml, out _));
    }

    [Fact]
    public void ParsesFailedNetworkLogonWithReason()
    {
        var xml = EventXml.Parse(Event("Microsoft-Windows-Security-Auditing", 4625, "Security", """
            <EventData>
              <Data Name="TargetUserName">administrator</Data>
              <Data Name="TargetDomainName">SERVER01</Data>
              <Data Name="Status">0xc000006d</Data>
              <Data Name="SubStatus">0xc000006a</Data>
              <Data Name="LogonType">3</Data>
              <Data Name="WorkstationName">-</Data>
              <Data Name="IpAddress">203.0.113.9</Data>
              <Data Name="ProcessName">-</Data>
            </EventData>
            """));
        Assert.True(new LogonEventParser(Logons()).TryParse(xml, out var r));
        Assert.Equal(LogonActions.Failed, r.Action);
        Assert.Equal(@"SERVER01\administrator", r.User);
        Assert.Equal("Wrong password (0xc000006a)", r.Status);
        Assert.Equal("203.0.113.9", r.SourceAddress);
        Assert.Equal("", r.Workstation);
    }

    [Fact]
    public void ParsesSecurityLogClearedFromUserData()
    {
        var xml = EventXml.Parse(Event("Microsoft-Windows-Eventlog", 1102, "Security", """
            <UserData>
              <LogFileCleared xmlns="http://manifests.microsoft.com/win/2004/08/windows/eventlog">
                <SubjectUserSid>S-1-5-21-1</SubjectUserSid>
                <SubjectUserName>joe</SubjectUserName>
                <SubjectDomainName>CORP</SubjectDomainName>
              </LogFileCleared>
            </UserData>
            """));
        Assert.True(new LogonEventParser(Logons()).TryParse(xml, out var r));
        Assert.Equal(LogonActions.LogCleared, r.Action);
        Assert.Equal(@"CORP\joe", r.User);
    }

    [Fact]
    public void ParsesRdpReconnect()
    {
        var xml = EventXml.Parse(Event("Microsoft-Windows-Security-Auditing", 4778, "Security", """
            <EventData>
              <Data Name="AccountName">ann</Data><Data Name="AccountDomain">CORP</Data>
              <Data Name="ClientName">HOMEPC</Data><Data Name="ClientAddress">192.168.1.20</Data>
            </EventData>
            """));
        Assert.True(new LogonEventParser(Logons()).TryParse(xml, out var r));
        Assert.Equal(LogonActions.Reconnect, r.Action);
        Assert.Equal("HOMEPC", r.Workstation);
    }

    [Fact]
    public void ParsesWindowsUpdateInstalledAndFailed()
    {
        var ok = EventXml.Parse(Event(UpdateEventParser.WindowsUpdateProvider, 19, "System", """
            <EventData><Data Name="updateTitle">2026-11 Cumulative Update for Windows Server (KB5099999)</Data></EventData>
            """));
        Assert.True(UpdateEventParser.TryParse(ok, null, out var r));
        Assert.Equal(UpdateCategories.WindowsUpdate, r.Category);
        Assert.Equal("Installed", r.Status);
        Assert.Contains("KB5099999", r.Title);

        var bad = EventXml.Parse(Event(UpdateEventParser.WindowsUpdateProvider, 20, "System", """
            <EventData><Data Name="errorCode">0x80070643</Data><Data Name="updateTitle">Security Intelligence Update</Data></EventData>
            """));
        Assert.True(UpdateEventParser.TryParse(bad, null, out var f));
        Assert.Equal("Failed", f.Status);
        Assert.Equal("Error 0x80070643", f.Details);
    }

    [Fact]
    public void ParsesMsiInstallAndRemove()
    {
        const string data = "<EventData><Data>7-Zip 24.08 (x64)</Data><Data>24.08.00.0</Data><Data>1033</Data><Data>0</Data><Data>Igor Pavlov</Data><Data>(NULL)</Data><Data></Data></EventData>";
        Assert.True(UpdateEventParser.TryParse(EventXml.Parse(Event("MsiInstaller", 1033, "Application", data)), null, out var i));
        Assert.Equal(UpdateCategories.Software, i.Category);
        Assert.Equal("Installed", i.Status);
        Assert.Equal("7-Zip 24.08 (x64) 24.08.00.0", i.Title);
        Assert.Contains("Igor Pavlov", i.Details);

        Assert.True(UpdateEventParser.TryParse(EventXml.Parse(Event("MsiInstaller", 1034, "Application", data)), null, out var r));
        Assert.Equal("Removed", r.Status);

        Assert.True(UpdateEventParser.TryParse(EventXml.Parse(Event("MsiInstaller", 1033, "Application", data.Replace("<Data>0</Data>", "<Data>1603</Data>"))), null, out var f));
        Assert.Equal("Failed", f.Status);
    }

    [Fact]
    public void ParsesDriverInstallFromMessage()
    {
        var xml = EventXml.Parse(Event(UpdateEventParser.PnpProvider, 20001, "System", "<UserData><InstallDeviceID xmlns=\"x\"><DriverDescription>Intel(R) Ethernet</DriverDescription></InstallDeviceID></UserData>"));
        Assert.True(UpdateEventParser.TryParse(xml, "Driver Management concluded the process to install driver e1d.inf ... with the following status: 0x0.", out var r));
        Assert.Equal(UpdateCategories.Driver, r.Category);
        Assert.Equal("Installed", r.Status);
        Assert.Equal("Intel(R) Ethernet", r.Title);
    }

    [Fact]
    public void ServicingEventsFromWindowsUpdateAreNotDuplicated()
    {
        string Data(string client) => $"""
            <EventData><Data Name="PackageIdentifier">KB5011111</Data><Data Name="IntendedPackageState">Installed</Data>
            <Data Name="ErrorCode">0x0</Data><Data Name="Client">{client}</Data></EventData>
            """;
        Assert.False(UpdateEventParser.TryParse(EventXml.Parse(Event(UpdateEventParser.ServicingProvider, 2, "Setup", Data("WindowsUpdateAgent"))), null, out _));
        Assert.True(UpdateEventParser.TryParse(EventXml.Parse(Event(UpdateEventParser.ServicingProvider, 2, "Setup", Data("DISM Package Manager Provider"))), null, out var r));
        Assert.Equal(UpdateCategories.WindowsPackage, r.Category);
        Assert.Equal("KB5011111", r.Title);
    }

    [Fact]
    public void QueriesResumeAfterLastRecord()
    {
        var o = new AuditOptions();
        o.Logons.LogonTypes = [2, 10];
        var watches = EventLogQueries.Build(o);
        var logon = watches.Single(w => w.Key == "security-logon");

        Assert.Equal(
            "*[System[(EventID=4624 or EventID=4634) and EventRecordID > 500]] and *[EventData[(Data[@Name='LogonType']='2' or Data[@Name='LogonType']='10')]]",
            EventLogQueries.XPath(logon, 500));
        Assert.Contains("timediff(@SystemTime) <= 86400000", EventLogQueries.XPath(logon, null));
        Assert.Contains(watches, w => w.Channel == "Application" && w.Kind == EventLogKind.Update);
    }
}
