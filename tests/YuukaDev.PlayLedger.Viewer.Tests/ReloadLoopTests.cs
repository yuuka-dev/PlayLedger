namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ReloadLoopTests
{
    /// <summary>合図を待つ時間の上限．合図が来ないとき，テストが止まり続けないようにする．</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    /// <summary>読む関数の中で読みを待たせ，テストの側から放すための合図（<c>PeriodViewModelTests</c> と同じ形）．</summary>
    private sealed class Gate
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _released = new();

        /// <summary>読む関数の中で呼ぶ．読みに入ったことを知らせ，放されるまで待つ．</summary>
        public void Enter()
        {
            _entered.Set();
            _released.Wait(WaitLimit);
        }

        /// <summary>テストの側で呼ぶ．読みが読む関数に入るまで待つ．上限までに入れば true．</summary>
        public bool WaitUntilEntered() => _entered.Wait(WaitLimit);

        /// <summary>待たせている読みを放す．</summary>
        public void Release() => _released.Set();
    }

    // 読めたら，いまのキーと，そのキーで読んだ結果を出す
    [Fact]
    public async Task RunAsync_Loads_ShowsTheResultOfTheCurrentKey()
    {
        var shown = new List<(string Key, string Result)>();
        var loop = new ReloadLoop<string, string>(() => "A", key => () => $"{key} の結果", (key, result) => shown.Add((key, result)));

        await loop.RunAsync();

        Assert.Equal([("A", "A の結果")], shown);
    }

    // 読んでいる途中に呼ばれたら，読まずにすぐ戻る
    [Fact]
    public async Task RunAsync_WhileALoadIsRunning_DoesNotStartAnother()
    {
        var gate = new Gate();
        var loads = 0;
        var shown = new List<int>();
        var loop = new ReloadLoop<int, int>(
            () => 1,
            key => () =>
            {
                if (Interlocked.Increment(ref loads) == 1)
                {
                    gate.Enter();
                }

                return key;
            },
            (_, result) => shown.Add(result));

        var running = loop.RunAsync();
        try
        {
            Assert.True(gate.WaitUntilEntered());
            var second = loop.RunAsync();
            Assert.True(second.IsCompletedSuccessfully);
            Assert.Equal(1, Volatile.Read(ref loads));
            Assert.Empty(shown);
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal(1, loads);
        Assert.Equal([1], shown);
    }

    // 読んでいる間にキーが変わったら，古いキーの結果は出さずに，いまのキーをもう一度読んで出す
    [Fact]
    public async Task RunAsync_WhenTheKeyChangesWhileLoading_SkipsTheStaleResultAndLoadsAgain()
    {
        var gate = new Gate();
        var current = 1;
        var loaded = new List<int>();
        var shown = new List<(int Key, string Result)>();
        var loop = new ReloadLoop<int, string>(
            () => current,
            key => () =>
            {
                loaded.Add(key);
                if (loaded.Count == 1)
                {
                    gate.Enter();
                }

                return $"{key} の結果";
            },
            (key, result) => shown.Add((key, result)));

        var running = loop.RunAsync();
        try
        {
            Assert.True(gate.WaitUntilEntered());
            current = 2;
            await loop.RunAsync();                                  // 画面の移動と同じで，変えたあとに読み直しを頼む
        }
        finally
        {
            gate.Release();
        }

        await running;

        Assert.Equal([1, 2], loaded);
        Assert.Equal([(2, "2 の結果")], shown);
    }

    // prepare と show は呼んだスレッドで呼び，読む関数だけを別のスレッドで呼ぶ
    [Fact]
    public void RunAsync_PreparesOnTheCallingThreadAndLoadsOnAnother()
    {
        // 読みの続きは，このスレッドで動かす（画面のスレッドと同じ）．終わったら，元の文脈へ戻す．
        var original = SynchronizationContext.Current;
        var pump = PumpContext.Attach();
        try
        {
            var calling = Environment.CurrentManagedThreadId;
            int? prepared = null;
            int? loaded = null;
            int? shown = null;
            var loop = new ReloadLoop<int, int>(
                () => 1,
                key =>
                {
                    prepared = Environment.CurrentManagedThreadId;
                    return () =>
                    {
                        loaded = Environment.CurrentManagedThreadId;
                        return key;
                    };
                },
                (_, _) => shown = Environment.CurrentManagedThreadId);

            pump.RunUntil(loop.RunAsync());

            Assert.Equal(calling, prepared);
            Assert.NotNull(loaded);
            Assert.NotEqual(calling, loaded);
            Assert.Equal(calling, shown);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(original);
        }
    }

    // 読む関数の例外は，そのまま呼んだ側へ届き，次の読み直しは読み始める
    [Fact]
    public async Task RunAsync_WhenTheLoadThrows_CanRunAgain()
    {
        var loads = 0;
        var shown = new List<int>();
        var loop = new ReloadLoop<int, int>(
            () => 1,
            key => () => ++loads == 1 ? throw new InvalidOperationException("壊れた") : key,
            (_, result) => shown.Add(result));

        await Assert.ThrowsAsync<InvalidOperationException>(() => loop.RunAsync());
        Assert.Empty(shown);

        await loop.RunAsync();

        Assert.Equal(2, loads);
        Assert.Equal([1], shown);
    }

    // null を取るキーは値で比べる（null と null は同じ）．読んでいる間に null でなくなったら，読み直す
    [Fact]
    public async Task RunAsync_NullableKey_ComparesByValue()
    {
        int? current = null;
        var changeWhileLoading = false;
        var loaded = new List<int?>();
        var shown = new List<int?>();
        var loop = new ReloadLoop<int?, int?>(
            () => current,
            key => () =>
            {
                // 比べ方を間違えると読み直しが終わらないので，回数で打ち切る．
                if (loaded.Count >= 4)
                {
                    throw new InvalidOperationException("読み直しが終わりません．");
                }

                loaded.Add(key);
                if (changeWhileLoading)
                {
                    changeWhileLoading = false;
                    current = 2026;
                }

                return key;
            },
            (key, _) => shown.Add(key));

        await loop.RunAsync();                                      // null と null は同じなので，1 回で出る

        Assert.Equal([null], loaded);
        Assert.Equal([null], shown);

        changeWhileLoading = true;
        await loop.RunAsync();                                      // 読んでいる間に null → 2026

        Assert.Equal([null, null, 2026], loaded);
        Assert.Equal([null, 2026], shown);
    }
}
