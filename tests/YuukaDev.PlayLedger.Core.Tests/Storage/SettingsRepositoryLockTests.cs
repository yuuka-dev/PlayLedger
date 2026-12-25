using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class SettingsRepositoryLockTests
{
    /// <summary>保存されている出発ロックの設定を読む．読めていなければ，テストを失敗させる．</summary>
    private static LockSettings Loaded(SettingsRepository repository) =>
        Assert.IsType<LockSettingsRead.Loaded>(repository.LoadLockSettings()).Settings;

    // 何も保存していなければ，Missing
    [Fact]
    public void LoadLockSettings_NothingSaved_IsMissing()
    {
        using var t = TestDb.Create();

        Assert.IsType<LockSettingsRead.Missing>(new SettingsRepository(t.Db).LoadLockSettings());
    }

    // 保存すると読み直せて，設定の版の番号が 1 進む
    [Fact]
    public void UpdateLockSettings_Saves_AndBumpsRevision()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();

        var saved = r.UpdateLockSettings(_ => LockTestSettings.W(), T("10:00:00"));

        Assert.True(saved);
        Assert.Equal(new TimeOnly(20, 0), Loaded(r).Weekly[DayOfWeek.Wednesday]);
        Assert.Equal(before + 1, r.GetRevision());
    }

    // 変える関数が null を返したら，何も書かない（版も進めない）．まとまりを残さないので，そのあともふつうに保存できる
    [Fact]
    public void UpdateLockSettings_ReturningNull_SavesNothing()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();

        var saved = r.UpdateLockSettings(_ => null, T("10:00:00"));

        Assert.False(saved);
        Assert.IsType<LockSettingsRead.Missing>(r.LoadLockSettings());
        Assert.Equal(before, r.GetRevision());

        // まとまりが残っていれば，ここで入れ子の開始になって失敗する．
        Assert.True(r.UpdateLockSettings(_ => LockTestSettings.W(), T("10:00:01")));
    }

    // 正しくない設定を返したら，例外にして，何も保存しない
    [Fact]
    public void UpdateLockSettings_InvalidResult_Throws_AndSavesNothing()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();

        Assert.Throws<ArgumentException>(
            () => r.UpdateLockSettings(_ => LockTestSettings.W() with { LockMinutes = 5 }, T("10:00:00")));

        Assert.IsType<LockSettingsRead.Missing>(r.LoadLockSettings());
        Assert.Equal(before, r.GetRevision());
        Assert.True(r.UpdateLockSettings(_ => LockTestSettings.W(), T("10:00:01")));
    }

    // 2 回目の呼び出しでは，前に保存した設定が渡る
    [Fact]
    public void UpdateLockSettings_PassesCurrentSettings()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        r.UpdateLockSettings(_ => LockTestSettings.W() with { LockMinutes = 90 }, T("10:00:00"));
        LockSettings? seen = null;

        r.UpdateLockSettings(current => { seen = current; return null; }, T("10:00:01"));

        Assert.NotNull(seen);
        Assert.Equal(90, seen.LockMinutes);
        Assert.Equal(new TimeOnly(20, 0), seen.Weekly[DayOfWeek.Wednesday]);
    }

    // 保存してあるものが壊れているときは，null が渡る
    [Fact]
    public void UpdateLockSettings_BrokenStored_PassesNull()
    {
        using var t = TestDb.Create();
        Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('lock','x',0)");
        var r = new SettingsRepository(t.Db);
        var called = false;
        LockSettings? seen = LockTestSettings.W();

        r.UpdateLockSettings(current => { called = true; seen = current; return null; }, T("10:00:00"));

        Assert.True(called);
        Assert.Null(seen);
    }

    // JSON で取り込むと保存され，版の番号が 1 進む
    [Fact]
    public void ImportLockSettings_ValidJson_SavesAndBumpsRevision()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        var before = r.GetRevision();

        r.ImportLockSettings(
            """{ "Version": 1, "TimeZoneId": "Tokyo Standard Time", "Weekly": { "Friday": "19:30" } }""",
            T("10:00:00"));

        Assert.Equal(new TimeOnly(19, 30), Loaded(r).Weekly[DayOfWeek.Friday]);
        Assert.Equal(before + 1, r.GetRevision());
    }

    // 読めない JSON は，例外にして，いまの設定を変えない
    [Fact]
    public void ImportLockSettings_BrokenJson_ThrowsFormatException_AndKeepsCurrent()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        r.UpdateLockSettings(_ => LockTestSettings.W(), T("10:00:00"));
        var revision = r.GetRevision();

        Assert.Throws<FormatException>(() => r.ImportLockSettings("{", T("10:00:01")));

        Assert.Equal(new TimeOnly(20, 0), Loaded(r).Weekly[DayOfWeek.Wednesday]);
        Assert.Equal(revision, r.GetRevision());
    }

    // 読めても，値が範囲の外なら取り込まない
    [Fact]
    public void ImportLockSettings_InvalidValue_ThrowsFormatException_AndKeepsCurrent()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        r.UpdateLockSettings(_ => LockTestSettings.W(), T("10:00:00"));

        Assert.Throws<FormatException>(() => r.ImportLockSettings(
            """{ "Version": 1, "TimeZoneId": "Tokyo Standard Time", "LockMinutes": 5 }""",
            T("10:00:01")));

        Assert.Equal(60, Loaded(r).LockMinutes);
    }

    // 記録の設定と出発ロックの設定は，別のキーに保存する（互いに上書きしない）
    [Fact]
    public void LockAndRecorderSettings_DoNotOverwriteEachOther()
    {
        using var t = TestDb.Create();
        var r = new SettingsRepository(t.Db);
        r.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"D:\Games"] }, T("10:00:00"));

        r.UpdateLockSettings(_ => LockTestSettings.W(), T("10:00:01"));

        Assert.Equal([@"D:\Games"], r.LoadRecorderSettings().WatchFolders);

        r.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"E:\Games"] }, T("10:00:02"));

        Assert.Equal(new TimeOnly(20, 0), Loaded(r).Weekly[DayOfWeek.Wednesday]);
    }

    // 別の接続が書き込みロックを持っている間に呼んでも，ロックが解けたあとの内容を読んで変える（先に読むと，その間に確定した変更を，古い内容で消す）
    [Fact]
    public async Task UpdateLockSettings_AnotherConnectionHoldsTheWriteLock_ReadsAfterItIsReleased()
    {
        var token = TestContext.Current.CancellationToken;
        var waitLimit = TimeSpan.FromSeconds(10);           // 待つ上限．ふだんは一瞬で終わる．
        var stillWaiting = TimeSpan.FromMilliseconds(300);  // 「まだ戻っていない」ことを確かめる時間．
        using var t = TestDb.Create();
        using var other = PlayLedgerDatabase.Open(t.Path);

        // 別の接続が，書き込みロックと，確定していない書き込み（水曜の時刻）を持つ．
        using var holder = other.Connection.BeginTransaction(deferred: false);
        var stored = LockSettingsJson.Serialize(LockTestSettings.W());
        Exec(other, $"INSERT INTO settings(key,value,updated_utc_ms) VALUES('lock','{stored}',0)");

        var started = new ManualResetEventSlim();
        var update = Task.Run(
            () =>
            {
                started.Set();
                return new SettingsRepository(t.Db).UpdateLockSettings(
                    current => (current ?? LockSettings.Empty("Tokyo Standard Time")) with { LockMinutes = 90 },
                    T("10:00:01"));
            },
            token);

        // 呼び出しが始まっても，ロックが解けるまでは戻らない．戻らないことを確かめてから，別の接続の書き込みを確定させる．
        Assert.True(started.Wait(waitLimit, token));
        Assert.NotSame(update, await Task.WhenAny(update, Task.Delay(stillWaiting, token)));
        holder.Commit();

        Assert.True(await update.WaitAsync(waitLimit, token));
        var loaded = Loaded(new SettingsRepository(t.Db));
        Assert.Equal(90, loaded.LockMinutes);
        Assert.Equal(new TimeOnly(20, 0), loaded.Weekly[DayOfWeek.Wednesday]);
    }
}
