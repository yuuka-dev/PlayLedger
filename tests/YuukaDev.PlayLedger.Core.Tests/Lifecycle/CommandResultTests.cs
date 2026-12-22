namespace YuukaDev.PlayLedger.Core.Tests;

public class CommandResultTests
{
    [Fact]
    public void ToMessage_WithoutWarnings_IsJustTheDetail() =>
        Assert.Equal("Emulators: 1", new CommandResult("Emulators: 1", []).ToMessage("注意:"));

    // 成功していても，注意があれば必ず本文に出す（出さないと，記録されない理由に気づけない）
    [Fact]
    public void ToMessage_WithWarnings_ListsThemUnderTheHeading() =>
        Assert.Equal(
            "Emulators: 1\n\n注意:\n- A がありません\n- B がありません",
            new CommandResult("Emulators: 1", ["A がありません", "B がありません"]).ToMessage("注意:"));

    [Fact]
    public void ToMessage_WithoutDetail_StartsWithTheHeading() =>
        Assert.Equal("注意:\n- A がありません", new CommandResult(string.Empty, ["A がありません"]).ToMessage("注意:"));
}
