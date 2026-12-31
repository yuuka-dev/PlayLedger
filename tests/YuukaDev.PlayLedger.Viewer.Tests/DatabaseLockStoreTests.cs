using System.IO;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>出発ロックの入口（本物）のテスト．データベースと状態のファイルは，テストが作った一時フォルダの中だけ．</summary>
public sealed class DatabaseLockStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    private static LockSettings W() => LockSettings.Empty("Tokyo Standard Time") with
    {
        Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Wednesday] = new(20, 0) },
    };

    private static DatabaseLockStore Store(TempFolder folder, List<string> log, string database = "playledger.db") =>
        new(folder.File(database), folder.File("lock-state.json"), new FakeTimeProvider(Now), log.Add);

    /// <summary>確定した回がある状態を，状態のファイルに書く．</summary>
    private static void SaveState(TempFolder folder) =>
        Assert.True(new LockStateFile(folder.File("lock-state.json")).TrySave(
            LockConfirmation.Apply(LockState.Empty, W(), UntouchedSet.Empty, Now)));

    private static LockSettings? Saved(TempFolder folder)
    {
        using var db = PlayLedgerDatabase.Open(folder.File("playledger.db"));
        return (new SettingsRepository(db).LoadLockSettings() as LockSettingsRead.Loaded)?.Settings;
    }

    // データベースがなければ，まだ設定がないものとして，状態と一緒に返す．何も作らない
    [Fact]
    public void Read_NoDatabase_IsNoSettingsWithTheState()
    {
        using var folder = new TempFolder();
        SaveState(folder);
        var log = new List<string>();

        var read = Store(folder, log, "not-yet\\playledger.db").Read();

        Assert.NotNull(read);
        Assert.Null(read.Settings);
        Assert.Empty(read.Games);
        Assert.False(read.DatabaseUnreadable);
        Assert.Single(Assert.IsType<LockStateRead.Loaded>(read.State).State.Rounds);
        Assert.False(Directory.Exists(folder.File("not-yet")));
        Assert.Empty(log);
    }

    // 保存してある設定と，全部のゲームと，状態を返す
    [Fact]
    public void Read_SavedSettingsAndGames_ReturnsThem()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            new SettingsRepository(db).UpdateLockSettings(_ => W(), Now);
            new GameRepository(db).GetOrCreate(new GameKey(GameKind.Folder, "Foo"), "Foo", null, Now);
        }

        var read = Store(folder, []).Read();

        Assert.NotNull(read);
        Assert.Equal(new TimeOnly(20, 0), read.Settings?.Weekly[DayOfWeek.Wednesday]);
        Assert.Equal("Foo", Assert.Single(read.Games).DisplayName);
        Assert.False(read.DatabaseUnreadable);
        Assert.IsType<LockStateRead.Missing>(read.State);
        Assert.False(read.StateUnreadable);
    }

    // 記録の設定の，登録したエミュレータと，足した種類を返す
    [Fact]
    public void Read_ReturnsRegisteredEmulators()
    {
        using var folder = new TempFolder();
        using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
            new SettingsRepository(db).SaveRecorderSettings(
                RecorderSettings.Default with
                {
                    Emulators = [new EmulatorRegistration(@"E:\Emu\my.exe", "mine")],
                    CustomEmulatorKinds = [new EmulatorKind("mine", "自作エミュ", "MY", "(?<title>.+)")],
                },
                Now);
        }

        var read = Store(folder, []).Read();

        Assert.Equal(new EmulatorRegistration(@"E:\Emu\my.exe", "mine"), Assert.Single(read.Emulators!));
        Assert.Equal("自作エミュ", Assert.Single(read.EmulatorKinds!).DisplayName);
    }

    // データベースを読めなければ，印を立てて，状態と一緒に返し，ログに残す
    [Fact]
    public void Read_UnreadableDatabase_KeepsTheStateAndLogs()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("playledger.db"), "これはデータベースではない");
        SaveState(folder);
        var log = new List<string>();

        var read = Store(folder, log).Read();

        Assert.NotNull(read);
        Assert.True(read.DatabaseUnreadable);
        Assert.Null(read.Settings);
        Assert.Empty(read.Games);
        Assert.IsType<LockStateRead.Loaded>(read.State);
        Assert.StartsWith("error lock settings:", Assert.Single(log), StringComparison.Ordinal);
    }

    // 状態のファイルが壊れていれば，そのまま返して，読めない印を立て，ログに残す
    [Fact]
    public void Read_BrokenState_ReturnsItAndLogs()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("lock-state.json"), "{");
        var log = new List<string>();

        var read = Store(folder, log).Read();

        Assert.IsType<LockStateRead.Broken>(read.State);
        Assert.True(read.StateUnreadable);
        Assert.StartsWith("error lock state:", Assert.Single(log), StringComparison.Ordinal);
    }

    // 状態のファイルを，ほかのソフトがつかみ続けていれば（読み直しても開けなければ），読めない印を立てる
    [Fact]
    public void Read_StateHeldByAnother_IsStateUnreadable()
    {
        using var folder = new TempFolder();
        SaveState(folder);
        using var holder = new FileStream(folder.File("lock-state.json"), FileMode.Open, FileAccess.Read, FileShare.None);

        var read = Store(folder, []).Read();

        Assert.True(read.StateUnreadable);
    }

    // 変更を当てて保存し，設定の版の番号を進める
    [Fact]
    public void TryUpdate_SavesAndBumpsTheRevision()
    {
        using var folder = new TempFolder();

        var outcome = Store(folder, []).TryUpdate(current => (current ?? W()) with { LockMinutes = 90 });

        Assert.Equal(SaveOutcome.Saved, outcome);
        Assert.Equal(90, Saved(folder)?.LockMinutes);
        using var db = PlayLedgerDatabase.Open(folder.File("playledger.db"));
        Assert.Equal(1, new SettingsRepository(db).GetRevision());
    }

    // 当てない変更では，データベースを作らない
    [Fact]
    public void TryUpdate_NoChange_DoesNotCreateTheDatabase()
    {
        using var folder = new TempFolder();

        Assert.Equal(SaveOutcome.NotSaved, Store(folder, []).TryUpdate(_ => null));
        Assert.False(File.Exists(folder.File("playledger.db")));
    }

    // 開けないデータベース（壊れている）には保存できず，ログに残す
    [Fact]
    public void TryUpdate_UnreadableDatabase_FailsAndLogs()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("playledger.db"), "これはデータベースではない");
        var log = new List<string>();

        Assert.Equal(SaveOutcome.Failed, Store(folder, log).TryUpdate(_ => W()));
        Assert.StartsWith("error lock settings:", Assert.Single(log), StringComparison.Ordinal);
    }

    // 変更を当てる関数の例外は，保存できなかったことにせず，そのまま外へ出す（何も保存しない）
    [Fact]
    public void TryUpdate_EditThrows_Propagates()
    {
        using var folder = new TempFolder();
        using (PlayLedgerDatabase.Open(folder.File("playledger.db")))
        {
        }

        Assert.Throws<InvalidOperationException>(
            () => Store(folder, []).TryUpdate(_ => throw new InvalidOperationException("テスト")));
        Assert.Null(Saved(folder));
    }
}
