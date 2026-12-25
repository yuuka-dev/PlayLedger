using YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.Tests.DepartureLock;

public class ShutdownPriorityTests
{
    // 自分のプロセス（テストのホスト）の順番を変えるだけで，例外を出さずに成功する（ほかには触らない）
    [Fact]
    public void TryNotifyBeforeGames_ThisProcess_Succeeds()
    {
        var set = ShutdownPriority.TryNotifyBeforeGames(out var error);

        Assert.True(set, $"Windows のエラー: {error}");
        Assert.Equal(0, error);
    }
}
