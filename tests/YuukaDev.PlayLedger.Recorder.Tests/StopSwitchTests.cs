namespace YuukaDev.PlayLedger.Recorder.Tests;

public sealed class StopSwitchTests : IDisposable
{
    private static readonly DateTimeOffset Logon = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));

    public StopSwitchTests() => Directory.CreateDirectory(_directory);

    private string MarkerPath => Path.Combine(_directory, "stop-marker.txt");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // 消せなくてもテストの結果には関係しない．
        }
    }

    // トレイから止めたあと，同じログオンの間は，タスクスケジューラからの起動を止めたままにする
    [Fact]
    public void TryStop_ThenIsStopped_InTheSameLogon_IsTrue()
    {
        var stop = new StopSwitch(MarkerPath, () => Logon);
        Assert.False(stop.IsStopped());

        Assert.Null(stop.TryStop());
        Assert.True(stop.IsStopped());

        // 次の起動（別のプロセス）が同じ印を見ても，同じ答えになる．
        Assert.True(new StopSwitch(MarkerPath, () => Logon).IsStopped());
    }

    // 次のログオンでは，止めたままにしない
    [Fact]
    public void IsStopped_InTheNextLogon_IsFalse()
    {
        Assert.Null(new StopSwitch(MarkerPath, () => Logon).TryStop());
        Assert.False(new StopSwitch(MarkerPath, () => Logon.AddHours(12)).IsStopped());
    }

    // ログオン時刻がわからないときは止めない（止めても，次の起動で同じログオンかを確かめられない）
    [Fact]
    public void TryStop_LogonTimeUnknown_ReturnsTheReasonAndWritesNothing()
    {
        var stop = new StopSwitch(MarkerPath, () => null);
        Assert.Equal("could not read the logon time", stop.TryStop());
        Assert.False(File.Exists(MarkerPath));
        Assert.False(stop.IsStopped());
    }

    // 印を書けないときも止めない
    [Fact]
    public void TryStop_MarkerCannotBeWritten_ReturnsTheReason()
    {
        Directory.CreateDirectory(MarkerPath);      // 印の場所にフォルダがあると，書けない
        Assert.Equal("could not write the stop marker", new StopSwitch(MarkerPath, () => Logon).TryStop());
    }

    // 止めたあとでログオン時刻が読めなくなったら，止めたままにしない（記録が黙って止まったままになるのを避ける）
    [Fact]
    public void IsStopped_LogonTimeUnknown_IsFalse()
    {
        Assert.Null(new StopSwitch(MarkerPath, () => Logon).TryStop());
        Assert.False(new StopSwitch(MarkerPath, () => null).IsStopped());
    }

    // 手動の起動は印を消す．そのあとは止めたままにしない
    [Fact]
    public void TryClear_ThenIsStopped_IsFalse()
    {
        var stop = new StopSwitch(MarkerPath, () => Logon);
        Assert.Null(stop.TryStop());
        Assert.True(stop.TryClear());
        Assert.False(stop.IsStopped());
    }

    // タスクスケジューラからの起動: 同じログオンの間に止められていたら，始めない．
    // 多重起動の確認にも触れない（触れると，同時に来た手動の起動を「すでに動いている」として追い返してしまう）
    [Fact]
    public void MayStart_Scheduled_StoppedInThisLogon_IsFalseWithoutCheckingForAnotherInstance()
    {
        var stop = new StopSwitch(MarkerPath, () => Logon);
        Assert.Null(stop.TryStop());
        var checkedForAnotherInstance = false;

        Assert.False(stop.MayStart(scheduled: true, BecomeOnlyInstance, _ => { }));
        Assert.False(checkedForAnotherInstance);

        bool BecomeOnlyInstance()
        {
            checkedForAnotherInstance = true;
            return true;
        }
    }

    // タスクスケジューラからの起動: 止められておらず，ほかに動いていなければ，始める
    [Fact]
    public void MayStart_Scheduled_NotStoppedAndNoOtherInstance_IsTrue()
    {
        var stop = new StopSwitch(MarkerPath, () => Logon);
        Assert.True(stop.MayStart(scheduled: true, () => true, _ => { }));
    }

    // ほかの記録係が動いていたら，始めない（タスクスケジューラからでも，手動でも）
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MayStart_AnotherInstanceIsRunning_IsFalse(bool scheduled)
    {
        var stop = new StopSwitch(MarkerPath, () => Logon);
        Assert.False(stop.MayStart(scheduled, () => false, _ => { }));
    }

    // 最初に印を確かめたあと，多重起動を確かめるまでの間に，動いていた記録係が「記録を止めて終了」で終わった．
    // 印が書かれたあとなので，始めない（始めると，止めたのに，同じログオンの間に戻ってくる）
    [Fact]
    public void MayStart_Scheduled_StoppedWhileCheckingForAnotherInstance_IsFalse()
    {
        var starting = new StopSwitch(MarkerPath, () => Logon);
        var running = new StopSwitch(MarkerPath, () => Logon);          // 動いていた記録係（別のプロセス）

        Assert.False(starting.MayStart(scheduled: true, RunningOneStopsAndExits, _ => { }));

        bool RunningOneStopsAndExits()
        {
            Assert.Null(running.TryStop());                             // 止めた印を書いて，終わった
            return true;                                                // その結果，こちらが「動いている 1 つ」になれた
        }
    }

    // 手動の起動: 止められていても，印を消して始める
    [Fact]
    public void MayStart_Manual_ClearsTheMarkerAndStarts()
    {
        var stop = new StopSwitch(MarkerPath, () => Logon);
        Assert.Null(stop.TryStop());

        Assert.True(stop.MayStart(scheduled: false, () => true, _ => { }));
        Assert.False(File.Exists(MarkerPath));
    }

    // 手動の起動: 止めた印を消せなくても（ほかのプログラムが開いている），印を見ずに始める．消せなかったことはログに残す
    [Fact]
    public void MayStart_Manual_MarkerCannotBeCleared_LogsItAndStillStarts()
    {
        var stop = new StopSwitch(MarkerPath, () => Logon);
        Assert.Null(stop.TryStop());
        var logs = new List<string>();

        // 開いている間は，読めるが消せない．
        using (File.Open(MarkerPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(stop.MayStart(scheduled: false, () => true, logs.Add));
        }

        Assert.Equal(["error could not clear the stop marker"], logs);

        // 印は残っている（この起動は，印が有効なまま始めた）．
        Assert.True(stop.IsStopped());
    }
}
