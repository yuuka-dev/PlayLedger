namespace YuukaDev.PlayLedger.Core.Tests;

public class RecorderArgumentsTests
{
    private static RecorderArguments Parse(params string[] args) => RecorderArguments.Parse(args);

    [Fact]
    public void NoArguments_IsManualRun() => Assert.Equal(RecorderMode.Run, Parse().Mode);

    [Fact]
    public void Scheduled_IsScheduledRun() => Assert.Equal(RecorderMode.Scheduled, Parse("--scheduled").Mode);

    [Fact]
    public void InstallAndUninstall_AreRecognized()
    {
        Assert.Equal(RecorderMode.InstallAutostart, Parse("--install-autostart").Mode);
        Assert.Equal(RecorderMode.UninstallAutostart, Parse("--uninstall-autostart").Mode);
    }

    [Fact]
    public void ApplySettings_TakesOneFile()
    {
        var a = Parse("--apply-settings", @"C:\x\settings.json");
        Assert.Equal(RecorderMode.ApplySettings, a.Mode);
        Assert.Equal([@"C:\x\settings.json"], a.Values);
    }

    [Fact]
    public void DumpWindows_TakesFilterAndOutputFile()
    {
        var a = Parse("--dump-windows", "PCSX2", @"C:\x\out.txt");
        Assert.Equal(RecorderMode.DumpWindows, a.Mode);
        Assert.Equal(["PCSX2", @"C:\x\out.txt"], a.Values);
    }

    [Fact]
    public void Quiet_CanBeAddedAnywhere()
    {
        Assert.True(Parse("--install-autostart", "--quiet").Quiet);
        Assert.True(Parse("--quiet", "--apply-settings", "f.json").Quiet);
        Assert.Equal(RecorderMode.ApplySettings, Parse("--quiet", "--apply-settings", "f.json").Mode);
        Assert.False(Parse("--install-autostart").Quiet);
    }

    [Fact]
    public void Command_IsCaseInsensitive() => Assert.Equal(RecorderMode.Scheduled, Parse("--SCHEDULED").Mode);

    // 打ち間違いを「手動の起動」として扱わない（止めた印を消して記録を始めてしまうため）
    [Theory]
    [InlineData("--install-autostar")]
    [InlineData("--apply-settings")]
    [InlineData("--apply-settings", "a.json", "b.json")]
    [InlineData("--dump-windows", "only-filter")]
    [InlineData("--scheduled", "extra")]
    [InlineData("settings.json")]
    public void UnknownOrMalformed_IsInvalid(params string[] args) => Assert.Equal(RecorderMode.Invalid, Parse(args).Mode);
}
