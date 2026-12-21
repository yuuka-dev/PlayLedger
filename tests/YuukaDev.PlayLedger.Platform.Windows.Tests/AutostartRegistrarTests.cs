using System.Xml.Linq;

namespace YuukaDev.PlayLedger.Platform.Windows.Tests;

public class AutostartRegistrarTests
{
    private static readonly XNamespace N = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static XDocument Xml(bool logon = true) =>
        XDocument.Parse(AutostartRegistrar.BuildTaskXml(@"C:\Apps\PlayLedger\YuukaDev.PlayLedger.Recorder.exe", "S-1-5-21-1-2-3-1001", logon));

    private static string V(XDocument d, string name) => d.Descendants(N + name).Single().Value;

    [Fact]
    public void RepeatsEveryMinute_Forever()
    {
        var d = Xml();
        Assert.Equal("PT1M", V(d, "Interval"));
        Assert.Equal("false", V(d, "StopAtDurationEnd"));
        Assert.Empty(d.Descendants(N + "Duration"));
    }

    [Fact]
    public void DoesNotStartSecondInstance() => Assert.Equal("IgnoreNew", V(Xml(), "MultipleInstancesPolicy"));

    [Fact]
    public void HasNoExecutionTimeLimit() => Assert.Equal("PT0S", V(Xml(), "ExecutionTimeLimit"));

    [Fact]
    public void RunsOnBattery()
    {
        var d = Xml();
        Assert.Equal("false", V(d, "DisallowStartIfOnBatteries"));
        Assert.Equal("false", V(d, "StopIfGoingOnBatteries"));
    }

    [Fact]
    public void RunsInteractivelyWithoutElevation()
    {
        var d = Xml();
        Assert.Equal("InteractiveToken", V(d, "LogonType"));
        Assert.Equal("LeastPrivilege", V(d, "RunLevel"));
    }

    [Fact]
    public void RunsAsTheGivenUser()
    {
        var d = Xml();
        Assert.All(d.Descendants(N + "UserId"), e => Assert.Equal("S-1-5-21-1-2-3-1001", e.Value));
        Assert.NotEmpty(d.Descendants(N + "UserId"));
    }

    [Fact]
    public void StartsRecorderWithScheduledArgument()
    {
        var d = Xml();
        Assert.EndsWith("YuukaDev.PlayLedger.Recorder.exe", V(d, "Command"));
        Assert.Equal("--scheduled", V(d, "Arguments"));
    }

    [Fact]
    public void LogonTrigger_IsOptional()
    {
        Assert.Single(Xml(true).Descendants(N + "LogonTrigger"));
        Assert.Empty(Xml(false).Descendants(N + "LogonTrigger"));
    }

    [Fact]
    public void PathWithAmpersand_IsEscaped()
    {
        var xml = AutostartRegistrar.BuildTaskXml(@"C:\A&B\r.exe", "S-1-5-21-1-2-3-1001", true);
        Assert.Contains("A&amp;B", xml);
        Assert.Contains("A&B", XDocument.Parse(xml).Descendants(N + "Command").Single().Value);
    }

    [Fact]
    public void TaskName_IsStable() => Assert.Equal("PlayLedger Recorder", AutostartRegistrar.TaskName);
}
