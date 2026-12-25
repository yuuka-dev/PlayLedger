using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class AntiCheatMarksTests
{
    // 印は名前の頭から照らし，大文字小文字は区別しない
    [Theory]
    [InlineData("EasyAntiCheat", true)]
    [InlineData("easyanticheat_eos.sys", true)]
    [InlineData("BattlEye", true)]
    [InlineData("GameGuard.des", true)]
    [InlineData("ACE-BASE.sys", true)]
    [InlineData("vgc.exe", true)]
    [InlineData("nProtect", true)]
    [InlineData("XIGNCODE3", true)]
    [InlineData("mhyprot2.sys", true)]
    [InlineData("AntiCheatExpert", true)]
    [InlineData("Game.exe", false)]
    [InlineData("MyEasyAntiCheat", false)]
    [InlineData("ACE.dll", false)]
    [InlineData("", false)]
    public void AntiCheatMarks_Matches(string name, bool expected)
    {
        Assert.Equal(expected, AntiCheatMarks.Matches(name));
    }

    // 印は，決めた 9 つ
    [Fact]
    public void AntiCheatMarks_Patterns_AreTheNine()
    {
        Assert.Equal(
            ["EasyAntiCheat*", "BattlEye*", "GameGuard*", "xigncode*", "mhyprot*", "ACE-*", "AntiCheatExpert*", "vgc*", "nProtect*"],
            AntiCheatMarks.Patterns);
    }
}
