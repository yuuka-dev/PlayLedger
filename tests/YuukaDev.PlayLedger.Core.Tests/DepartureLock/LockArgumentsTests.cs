using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockArgumentsTests
{
    // 引数がなければ，止める役を動かす
    [Fact]
    public void NoArguments_IsRun()
    {
        var arguments = LockArguments.Parse([]);

        Assert.Equal(LockMode.Run, arguments.Mode);
        Assert.Empty(arguments.Values);
        Assert.False(arguments.Quiet);
    }

    // タスクスケジューラからの起動も，同じく動かす
    [Fact]
    public void Scheduled_IsRun() => Assert.Equal(LockMode.Run, LockArguments.Parse(["--scheduled"]).Mode);

    [Fact]
    public void Release_IsRelease() => Assert.Equal(LockMode.Release, LockArguments.Parse(["--release"]).Mode);

    [Theory]
    [InlineData("--install-autostart", LockMode.InstallAutostart)]
    [InlineData("--uninstall-autostart", LockMode.UninstallAutostart)]
    public void AutostartCommands_AreRead(string argument, LockMode expected) =>
        Assert.Equal(expected, LockArguments.Parse([argument]).Mode);

    [Fact]
    public void ApplySettings_TakesOneValue()
    {
        var arguments = LockArguments.Parse(["--apply-settings", @"D:\Games\lock.json"]);

        Assert.Equal(LockMode.ApplySettings, arguments.Mode);
        Assert.Equal([@"D:\Games\lock.json"], arguments.Values);
    }

    [Fact]
    public void ApplySettings_WithoutValue_IsInvalid() =>
        Assert.Equal(LockMode.Invalid, LockArguments.Parse(["--apply-settings"]).Mode);

    // 打ち間違いと，値の数の違いは，動かさない（打ち間違いで常駐が始まらないように）
    [Theory]
    [InlineData("--relase")]
    [InlineData("release")]
    [InlineData("--release", "extra")]
    [InlineData("--scheduled", "--release")]
    public void Unknown_IsInvalid(params string[] args)
    {
        var arguments = LockArguments.Parse(args);

        Assert.Equal(LockMode.Invalid, arguments.Mode);
        Assert.Empty(arguments.Values);
    }

    // --quiet は，どこに書いても読み，値には数えない
    [Theory]
    [InlineData("--quiet")]
    [InlineData("--quiet", "--release")]
    [InlineData("--release", "--quiet")]
    [InlineData("--apply-settings", "--quiet", "a.json")]
    public void Quiet_IsReadAnywhere(params string[] args)
    {
        var arguments = LockArguments.Parse(args);

        Assert.True(arguments.Quiet);
        Assert.NotEqual(LockMode.Invalid, arguments.Mode);
    }

    [Fact]
    public void CaseIsIgnored()
    {
        var arguments = LockArguments.Parse(["--Release", "--QUIET"]);

        Assert.Equal(LockMode.Release, arguments.Mode);
        Assert.True(arguments.Quiet);
    }
}
