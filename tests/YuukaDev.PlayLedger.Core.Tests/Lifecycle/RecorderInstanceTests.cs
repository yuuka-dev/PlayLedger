namespace YuukaDev.PlayLedger.Core.Tests;

public class RecorderInstanceTests
{
    // 印の名前は，記録係と画面が同じものを使う．値を変えると，前の版の記録係と，互いに見えなくなる
    [Fact]
    public void MutexName_IsTheSessionLocalName() =>
        Assert.Equal(@"Local\YuukaDev.PlayLedger.Recorder", RecorderInstance.MutexName);
}
