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

    // 記録係でないもののタスクは，説明の文を替えて登録できる
    [Fact]
    public void BuildTaskXml_Description_CanBeReplaced()
    {
        var xml = AutostartRegistrar.BuildTaskXml(@"C:\Apps\PlayLedger\tool.exe", "S-1-5-21-1-2-3-1001", true, "別の常駐を起動する．");

        Assert.Equal("別の常駐を起動する．", V(XDocument.Parse(xml), "Description"));
    }

    // 省いたときは，いまの記録係の文のまま
    [Fact]
    public void BuildTaskXml_DefaultDescription_IsTheRecorderOne() =>
        Assert.Equal("PlayLedger の記録係を起動する．落ちても 1 分以内に戻す．", V(Xml(), "Description"));

    // ビルドの出力先にある exe を登録すると，clean やビルドのやり直しで消えたときに記録係が起動しなくなる
    [Theory]
    [InlineData(@"C:\repo\src\Recorder\bin\Release\net11.0-windows\Recorder.exe")]
    [InlineData(@"C:\repo\src\Recorder\bin\Debug\net11.0-windows\Recorder.exe")]
    [InlineData(@"C:\repo\src\Recorder\obj\Release\net11.0-windows\Recorder.exe")]
    [InlineData("C:/repo/artifacts/BIN/x64/RELEASE/Recorder.exe")]
    public void IsBuildOutputPath_UnderBinOrObjOfABuild_IsTrue(string path) => Assert.True(AutostartRegistrar.IsBuildOutputPath(path));

    [Theory]
    [InlineData(@"C:\Apps\PlayLedger\Recorder.exe")]
    [InlineData(@"C:\Users\someone\AppData\Local\Programs\PlayLedger\Recorder.exe")]
    [InlineData(@"D:\bin\PlayLedger\Recorder.exe")]                 // bin という名前だけでは決めない
    [InlineData(@"C:\Release\PlayLedger\Recorder.exe")]             // Release という名前だけでは決めない
    [InlineData(@"C:\Release\bin\PlayLedger\Recorder.exe")]         // 両方あっても，Release が bin より前なら出力先ではない
    public void IsBuildOutputPath_Elsewhere_IsFalse(string path) => Assert.False(AutostartRegistrar.IsBuildOutputPath(path));

    // 起動できないものを登録しない（1 分ごとに失敗し続けるタスクを残さないため）
    [Theory]
    [InlineData(@"Z:\no\such\YuukaDev.PlayLedger.Recorder.exe")]
    [InlineData("")]
    public void Install_ExeDoesNotExist_ThrowsWithoutRegistering(string path)
    {
        var registrar = new AutostartRegistrar("PlayLedger Test (never registered)");
        Assert.Throws<ArgumentException>(() => registrar.Install(path));
        Assert.False(registrar.IsInstalled());
    }

    // 「dotnet Recorder.dll」で動かしたときの exe は dotnet.exe．それを登録すると，記録係ではなく dotnet が起動する
    [Fact]
    public void Install_DotnetHost_ThrowsWithoutRegistering()
    {
        var dotnet = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"), "dotnet.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(dotnet)!);
        File.WriteAllText(dotnet, "x");
        var registrar = new AutostartRegistrar("PlayLedger Test (never registered)");
        Assert.Throws<ArgumentException>(() => registrar.Install(dotnet));
        Assert.False(registrar.IsInstalled());
    }
}
