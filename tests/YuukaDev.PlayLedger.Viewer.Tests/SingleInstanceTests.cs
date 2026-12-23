namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class SingleInstanceTests
{
    /// <summary>テストごとに別の名前にする．並べて動いても，ほかのテストや本物の画面とぶつからない．</summary>
    private static string Name() => "PlayLedgerTests." + Guid.NewGuid().ToString("N");

    // 誰も動いていなければ，最初の 1 つになれる
    [Fact]
    public void TryAcquire_First_ReturnsAnInstance()
    {
        using var first = SingleInstance.TryAcquire(Name(), () => { });
        Assert.NotNull(first);
    }

    // 2 つ目は引き下がり，1 つ目に「前に出て」と合図が届く
    [Fact]
    public void TryAcquire_SecondWhileFirstIsAlive_ReturnsNullAndSignalsTheFirst()
    {
        var name = Name();
        using var activated = new ManualResetEventSlim();
        using var first = SingleInstance.TryAcquire(name, activated.Set);

        Assert.Null(SingleInstance.TryAcquire(name, () => { }));
        Assert.True(activated.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    // 合図は何度でも届く
    [Fact]
    public void TryAcquire_SecondTwice_SignalsTheFirstTwice()
    {
        var name = Name();
        using var count = new CountdownEvent(2);
        using var first = SingleInstance.TryAcquire(name, () => count.Signal());

        Assert.Null(SingleInstance.TryAcquire(name, () => { }));
        Assert.True(SpinWait.SpinUntil(() => count.CurrentCount == 1, TimeSpan.FromSeconds(10)));
        Assert.Null(SingleInstance.TryAcquire(name, () => { }));
        Assert.True(count.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    // 1 つ目が終わったあとは，また最初の 1 つになれる
    [Fact]
    public void TryAcquire_AfterFirstIsDisposed_ReturnsAnInstanceAgain()
    {
        var name = Name();
        SingleInstance.TryAcquire(name, () => { })!.Dispose();
        using var again = SingleInstance.TryAcquire(name, () => { });
        Assert.NotNull(again);
    }

    // 終わった 1 つ目は，合図を待つ処理もハンドルも残さない．残っていれば，同じ名前で取り直した新しい 1 つ目への合図を，古い方が横取りする
    [Fact]
    public void Dispose_ThenTheSameNameIsAcquiredAgain_TheOldActivateIsNeverCalled()
    {
        var name = Name();
        var oldCalls = 0;
        SingleInstance.TryAcquire(name, () => Interlocked.Increment(ref oldCalls))!.Dispose();
        using var activated = new ManualResetEventSlim();
        using var again = SingleInstance.TryAcquire(name, activated.Set);

        Assert.Null(SingleInstance.TryAcquire(name, () => { }));
        Assert.True(activated.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(0, Volatile.Read(ref oldCalls));
    }

    // Dispose は 2 回呼んでも，何も起きない（using と明示の Dispose が重なっても落ちない）
    [Fact]
    public void Dispose_CalledTwice_DoesNotThrow()
    {
        var instance = SingleInstance.TryAcquire(Name(), () => { })!;
        instance.Dispose();

        Assert.Null(Record.Exception(instance.Dispose));
    }
}
