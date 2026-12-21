namespace YuukaDev.PlayLedger.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void CoreAssembly_HasExpectedNamespace() =>
        Assert.Equal("YuukaDev.PlayLedger.Core", typeof(YuukaDev.PlayLedger.Core.AppPaths).Namespace);
}
