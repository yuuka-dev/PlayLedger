namespace YuukaDev.PlayLedger.Core.Tests;

public class EmulatorPresetsTests
{
    [Fact]
    public void All_HasSixKindsWithUniqueIds()
    {
        Assert.Equal(new[] { "desmume", "dolphin", "pcsx2-qt", "ppsspp", "vbam", "rpcs3" }, EmulatorPresets.All.Select(k => k.Id));
    }

    [Fact]
    public void All_PatternsCompileAndHaveTitleGroup()
    {
        foreach (var k in EmulatorPresets.All)
        {
            Assert.Contains("title", new Regex(k.TitlePattern).GetGroupNames());
        }
    }
}
