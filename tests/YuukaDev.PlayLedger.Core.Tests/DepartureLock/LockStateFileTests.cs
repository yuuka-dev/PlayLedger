using System.Diagnostics;
using System.Text.Json.Nodes;
using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockStateFileTests
{
    private static DateTimeOffset Utc(int day, int hour, int minute) => new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

    /// <summary>全部の項目を埋めた状態（回 2 つ，台帳 2 件，印，写し，確かめの予定，依頼の ID）．</summary>
    private static LockState Full()
    {
        var steam = new GameKey(GameKind.Steam, "730");
        var folder = new GameKey(GameKind.Folder, "Foo");
        var emulator = new GameKey(GameKind.Emulator, "PS2|たとえのゲーム");
        var first = new ProcessIdentity(100, Utc(23, 9, 0));
        var second = new ProcessIdentity(200, Utc(23, 9, 30));
        var untouched = new UntouchedSet([steam, emulator], [folder]);

        var running = new ConfirmedRound(
            "20261223T1100Z", new DateOnly(2026, 12, 23), Utc(23, 11, 0), Utc(23, 12, 0), untouched,
            [new EmulatorDecision(first, true), new EmulatorDecision(second, false)],
            [
                new HandsOffGroup(folder, HandsOffReason.AntiCheat),
                new HandsOffGroup(steam, HandsOffReason.ScanFailed),
                new HandsOffGroup(emulator, HandsOffReason.OpenFailed),
            ],
            [first], 2, Utc(23, 11, 10), Utc(23, 11, 0), Utc(23, 11, 1), ["30", "10"], false);
        var released = new ConfirmedRound(
            "20261230T1100Z", new DateOnly(2026, 12, 30), Utc(30, 11, 0), Utc(30, 12, 0), UntouchedSet.Empty,
            [], [], [], 0, null, null, null, [], true);

        var ledger = new[]
        {
            new LedgerEntry(first, @"D:\Games\Foo\foo.exe", folder, "Foo", 1, LedgerStage.Suspended),
            new LedgerEntry(second, @"E:\Emu\pcsx2-qt.exe", emulator, "たとえのゲーム", 0, LedgerStage.BeforeSuspend),
        };

        var settings = LockTestSettings.W() with
        {
            Overrides = [new(new DateOnly(2026, 12, 27), null)],
            AiGames = [steam],
            LockMinutes = 90,
        };

        return new LockState(
            [running, released], ledger, true, settings, untouched,
            [new ResumeCheck(first, "Foo", Utc(23, 12, 1))], ["request-1", "request-2"], Utc(23, 11, 5));
    }

    /// <summary>何もない状態に，区別のための心拍を入れたもの．</summary>
    private static LockState Beat(int minute) => LockState.Empty with { HeartbeatUtc = Utc(23, 11, minute) };

    private static LockState Loaded(LockStateFile file) => Assert.IsType<LockStateRead.Loaded>(file.Load()).State;

    private static void AssertSameSet(UntouchedSet expected, UntouchedSet actual)
    {
        Assert.Equal(expected.AiKeys, actual.AiKeys);
        Assert.Equal(expected.IgnoredKeys, actual.IgnoredKeys);
    }

    private static void AssertSameRound(ConfirmedRound expected, ConfirmedRound actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.LocalDate, actual.LocalDate);
        Assert.Equal(expected.StartUtc, actual.StartUtc);
        Assert.Equal(expected.EndUtc, actual.EndUtc);
        AssertSameSet(expected.Untouched, actual.Untouched);
        Assert.Equal(expected.EmulatorDecisions, actual.EmulatorDecisions);
        Assert.Equal(expected.HandsOff, actual.HandsOff);
        Assert.Equal(expected.Dead, actual.Dead);
        Assert.Equal(expected.MinutesUsed, actual.MinutesUsed);
        Assert.Equal(expected.MinuteEndsUtc, actual.MinuteEndsUtc);
        Assert.Equal(expected.BlockedSinceUtc, actual.BlockedSinceUtc);
        Assert.Equal(expected.LastBeepUtc, actual.LastBeepUtc);
        Assert.Equal(expected.NoticesShown, actual.NoticesShown);
        Assert.Equal(expected.Released, actual.Released);
    }

    // 保存して読み直すと，全部の項目が戻る．もう一度保存したファイルの中身は，同じ
    [Fact]
    public void Save_ThenLoad_RoundTrips()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        var state = Full();

        Assert.True(file.TrySave(state));
        var loaded = Loaded(file);

        Assert.Equal(2, loaded.Rounds.Count);
        AssertSameRound(state.Rounds[0], loaded.Rounds[0]);
        AssertSameRound(state.Rounds[1], loaded.Rounds[1]);
        Assert.Equal(state.Ledger, loaded.Ledger);
        Assert.Equal(state.LedgerUnreadable, loaded.LedgerUnreadable);
        Assert.NotNull(loaded.LastGoodSettings);
        Assert.Equal(LockSettingsJson.Serialize(state.LastGoodSettings!), LockSettingsJson.Serialize(loaded.LastGoodSettings));
        AssertSameSet(state.LastGoodUntouched, loaded.LastGoodUntouched);
        Assert.Equal(state.ResumeChecks, loaded.ResumeChecks);
        Assert.Equal(state.HandledRequests, loaded.HandledRequests);
        Assert.Equal(state.HeartbeatUtc, loaded.HeartbeatUtc);

        var written = File.ReadAllText(path);
        Assert.True(file.TrySave(loaded));
        Assert.Equal(written, File.ReadAllText(path));
    }

    // 何もない状態（設定の写しもまだない）も，往復する
    [Fact]
    public void Save_ThenLoad_EmptyState()
    {
        using var folder = new TempFolder();
        var file = new LockStateFile(folder.File("lock-state.json"));

        Assert.True(file.TrySave(LockState.Empty));
        var loaded = Loaded(file);

        Assert.Empty(loaded.Rounds);
        Assert.Empty(loaded.Ledger);
        Assert.Null(loaded.LastGoodSettings);
        Assert.Equal(DateTimeOffset.MinValue, loaded.HeartbeatUtc);
    }

    // ファイルは版から始まり，時刻は ISO 8601 の UTC で書く
    [Fact]
    public void Save_WritesTheVersionAndUtcTimes()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        var local = new DateTimeOffset(2026, 12, 23, 20, 0, 0, TimeSpan.FromHours(9));

        Assert.True(file.TrySave(LockState.Empty with { HeartbeatUtc = local }));

        var text = File.ReadAllText(path);
        Assert.StartsWith("""{"Version":1,""", text, StringComparison.Ordinal);
        Assert.Contains("\"HeartbeatUtc\":\"2026-12-23T11:00:00+00:00\"", text, StringComparison.Ordinal);
        Assert.Equal(local, Loaded(file).HeartbeatUtc);
    }

    // ファイルがなければ Missing
    [Fact]
    public void Load_NoFile_IsMissing()
    {
        using var folder = new TempFolder();

        Assert.IsType<LockStateRead.Missing>(new LockStateFile(folder.File("lock-state.json")).Load());
        Assert.IsType<LockStateRead.Missing>(new LockStateFile(Path.Combine(folder.Path, "none", "lock-state.json")).Load());
    }

    // 一瞬つかまれていただけなら，読み直して読める（読み直しは合計 5 秒ほど．つかんでいるのは 0.2 秒）
    [Fact]
    public void Load_LockedBriefly_IsLoadedAfterRetry()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path, readAttempts: 100, retryDelay: TimeSpan.FromMilliseconds(50));
        Assert.True(file.TrySave(Beat(1)));
        var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = new Thread(() =>
        {
            Thread.Sleep(200);
            holder.Dispose();
        });
        release.Start();

        var loaded = Loaded(file);

        release.Join();
        Assert.Equal(Utc(23, 11, 1), loaded.HeartbeatUtc);
    }

    // ずっとつかまれていたら，「ない」ではなく「読めない」（台帳を空として始めないため）．ファイルは変えない
    [Fact]
    public void Load_LockedForAllAttempts_IsBroken()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path, readAttempts: 3, retryDelay: TimeSpan.FromMilliseconds(10));
        Assert.True(file.TrySave(Full()));
        var before = File.ReadAllBytes(path);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.IsType<LockStateRead.Broken>(file.Load());
        }

        Assert.Equal(before, File.ReadAllBytes(path));
    }

    // 中身が壊れているときは，読み直さない（待っても直らない）
    [Fact]
    public void Load_BrokenContent_DoesNotRetry()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        File.WriteAllText(path, "x");
        var file = new LockStateFile(path, readAttempts: 2, retryDelay: TimeSpan.FromSeconds(30));
        var watch = Stopwatch.StartNew();

        var read = file.Load();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"読み直している: {watch.Elapsed}");
        Assert.IsType<LockStateRead.Broken>(read);
    }

    // ファイルがないときも，読み直さない
    [Fact]
    public void Load_NoFile_DoesNotRetry()
    {
        using var folder = new TempFolder();
        var file = new LockStateFile(folder.File("lock-state.json"), readAttempts: 2, retryDelay: TimeSpan.FromSeconds(30));
        var watch = Stopwatch.StartNew();

        var read = file.Load();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"読み直している: {watch.Elapsed}");
        Assert.IsType<LockStateRead.Missing>(read);
    }

    // ほかが開いたままでも読める（書き込みのアクセスで開いている相手がいても，こちらは読むだけなので読める）
    [Theory]
    [InlineData(FileAccess.Read)]
    [InlineData(FileAccess.ReadWrite)]
    public void Load_WhileAnotherReaderHoldsTheFile_IsLoaded(FileAccess access)
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        Assert.True(file.TrySave(Beat(1)));

        using var reader = new FileStream(path, FileMode.Open, access, FileShare.ReadWrite | FileShare.Delete);

        Assert.Equal(Utc(23, 11, 1), Loaded(file).HeartbeatUtc);
    }

    // 空のファイルは，読めない
    [Fact]
    public void Load_EmptyFile_IsBroken()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        File.WriteAllText(path, string.Empty);

        Assert.IsType<LockStateRead.Broken>(new LockStateFile(path).Load());
    }

    // 途中で切れているファイルは，読めない
    [Fact]
    public void Load_TruncatedJson_IsBroken()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        Assert.True(file.TrySave(Full()));
        var text = File.ReadAllText(path);
        File.WriteAllText(path, text[..(text.Length / 2)]);

        Assert.IsType<LockStateRead.Broken>(file.Load());
    }

    // 版が違うファイルは，読めない
    [Fact]
    public void Load_OtherVersion_IsBroken()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        Assert.True(file.TrySave(Full()));
        var text = File.ReadAllText(path);
        Assert.Contains("\"Version\":1", text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace("\"Version\":1", "\"Version\":2", StringComparison.Ordinal));

        Assert.IsType<LockStateRead.Broken>(file.Load());
    }

    // 形が違うものは，読めない
    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"Version":1}""")]
    public void Load_WrongShape_IsBroken(string text)
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        File.WriteAllText(path, text);

        Assert.IsType<LockStateRead.Broken>(new LockStateFile(path).Load());
    }

    // 保存したものを書き直しただけなら読める（下のテストが，書き直し方のせいで通っているのではないことを確かめる）
    [Fact]
    public void Load_RewrittenWithoutChange_IsLoaded()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        Assert.True(file.TrySave(Full()));

        File.WriteAllText(path, JsonNode.Parse(File.ReadAllText(path))!.ToJsonString());

        Assert.IsType<LockStateRead.Loaded>(file.Load());
    }

    // 項目が欠けている・null・知らない値のものは，使わずに「読めない」とする（value が null なら項目を消す）
    [Theory]
    [InlineData("Version", null)]
    [InlineData("Version", "\"1\"")]
    [InlineData("Ledger", null)]
    [InlineData("Ledger", "null")]
    [InlineData("Rounds", "[null]")]
    [InlineData("ResumeChecks", "[null]")]
    [InlineData("HandledRequests", "[null]")]
    [InlineData("LastGoodUntouched", "null")]
    [InlineData("HeartbeatUtc", "\"きのう\"")]
    [InlineData("Extra", "1")]
    [InlineData("Ledger/0/SuspendCount", null)]
    [InlineData("Ledger/0/Stage", "\"Nope\"")]
    [InlineData("Ledger/0/Stage", "1")]
    [InlineData("Ledger/0/ExePath", "null")]
    [InlineData("Ledger/0/Process/StartUtc", null)]
    [InlineData("Ledger/0/Process/Pid", null)]
    [InlineData("Ledger/0/Group/Value", "null")]
    [InlineData("Ledger/0/Group/Kind", null)]
    [InlineData("Rounds/0/Untouched", "null")]
    [InlineData("Rounds/0/Released", null)]
    [InlineData("Rounds/0/NoticesShown", "[null]")]
    [InlineData("Rounds/0/HandsOff", "[null]")]
    [InlineData("Rounds/0/EmulatorDecisions", "[null]")]
    public void Load_DamagedMember_IsBroken(string memberPath, string? value)
    {
        Assert.IsType<LockStateRead.Broken>(LoadDamaged(memberPath, value));
    }

    // 設定の控えだけが読めないときは，控えを捨てて，台帳と確定した回は読む（台帳のほうが大事）
    [Theory]
    [InlineData("LastGoodSettings", "\"x\"")]
    [InlineData("LastGoodSettings/LockMinutes", "5")]
    public void Load_UnreadableSettingsCopy_DropsOnlyTheCopy(string memberPath, string value)
    {
        var loaded = Assert.IsType<LockStateRead.Loaded>(LoadDamaged(memberPath, value)).State;

        Assert.Null(loaded.LastGoodSettings);
        Assert.Equal(Full().Ledger, loaded.Ledger);
        Assert.Equal(2, loaded.Rounds.Count);
    }

    /// <summary>全部の項目を埋めた状態を保存し，JSON の memberPath の項目を value にして（null なら消して）読み直す．</summary>
    private static LockStateRead LoadDamaged(string memberPath, string? value)
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        Assert.True(file.TrySave(Full()));
        var root = JsonNode.Parse(File.ReadAllText(path))!;

        var segments = memberPath.Split('/');
        var parent = root;
        foreach (var segment in segments[..^1])
        {
            parent = int.TryParse(segment, CultureInfo.InvariantCulture, out var index) ? parent[index]! : parent[segment]!;
        }

        if (value is null)
        {
            Assert.True(parent.AsObject().Remove(segments[^1]));
        }
        else
        {
            parent.AsObject()[segments[^1]] = JsonNode.Parse(value);
        }

        File.WriteAllText(path, root.ToJsonString());

        return file.Load();
    }

    // まだないフォルダは作る
    [Fact]
    public void TrySave_CreatesTheFolder()
    {
        using var folder = new TempFolder();
        var file = new LockStateFile(Path.Combine(folder.Path, "new", "deeper", "lock-state.json"));

        Assert.True(file.TrySave(Beat(1)));

        Assert.Equal(Utc(23, 11, 1), Loaded(file).HeartbeatUtc);
    }

    // 一時ファイルは残らない
    [Fact]
    public void TrySave_LeavesNoTempFile()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);

        Assert.True(file.TrySave(Full()));
        Assert.True(file.TrySave(Beat(2)));

        Assert.Equal([path], Directory.GetFiles(folder.Path));
    }

    // 置き換えられないとき（ほかで開かれている）は false．前の中身のまま，一時ファイルも残さない
    [Fact]
    public void TrySave_TargetLocked_ReturnsFalse_AndKeepsOldContent()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path);
        Assert.True(file.TrySave(Beat(1)));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(file.TrySave(Beat(2)));
        }

        Assert.Equal(Utc(23, 11, 1), Loaded(file).HeartbeatUtc);
        Assert.Equal([path], Directory.GetFiles(folder.Path));
    }

    // 読み手と重なって置き換えが拒まれても，読み手が離せば，置き換え直して保存できる（やり直しは合計 1 秒ほど．読み手は 0.1 秒で離す）
    [Fact]
    public void TrySave_WhileAReaderHoldsTheFile_SucceedsOnceTheReaderLetsGo()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path, writeAttempts: 100, writeRetryDelay: TimeSpan.FromMilliseconds(10));
        Assert.True(file.TrySave(Beat(1)));
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var release = new Thread(() =>
        {
            Thread.Sleep(100);
            reader.Dispose();
        });
        release.Start();

        var saved = file.TrySave(Beat(2));

        release.Join();
        Assert.True(saved);
        Assert.Equal(Utc(23, 11, 2), Loaded(file).HeartbeatUtc);
        Assert.Equal([path], Directory.GetFiles(folder.Path));
    }

    // ずっとつかまれていたら false．前の中身は残り，一時ファイルも残さない
    [Fact]
    public void TrySave_HeldForAllAttempts_ReturnsFalse_AndKeepsTheOldContent()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        var file = new LockStateFile(path, writeAttempts: 3, writeRetryDelay: TimeSpan.FromMilliseconds(5));
        Assert.True(file.TrySave(Beat(1)));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(file.TrySave(Beat(2)));
        }

        Assert.Equal(Utc(23, 11, 1), Loaded(file).HeartbeatUtc);
        Assert.Equal([path], Directory.GetFiles(folder.Path));
    }

    // 書けない場所（同じ名前のフォルダがある）でも，例外にせず false
    [Fact]
    public void TrySave_PathIsAFolder_ReturnsFalse()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        Directory.CreateDirectory(path);

        Assert.False(new LockStateFile(path).TrySave(Beat(1)));
    }

    // 保存に失敗した理由は LastError で分かる（例外の型の名前とメッセージ）．成功すると消える
    [Fact]
    public void TrySave_Failure_SetsLastError_AndSuccessClearsIt()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-state.json");
        Directory.CreateDirectory(path);
        var file = new LockStateFile(path);
        Assert.Null(file.LastError);

        Assert.False(file.TrySave(Beat(1)));
        Assert.Matches("^(UnauthorizedAccessException|IOException): .", file.LastError);

        Directory.Delete(path);
        Assert.True(file.TrySave(Beat(1)));
        Assert.Null(file.LastError);
    }

    // 取り込んだ依頼の ID は，新しいほうから 32 件だけを残す
    [Fact]
    public void TrySave_KeepsOnlyLast32HandledRequests()
    {
        using var folder = new TempFolder();
        var file = new LockStateFile(folder.File("lock-state.json"));
        var ids = Enumerable.Range(1, 40).Select(i => $"request-{i}").ToList();

        Assert.True(file.TrySave(LockState.Empty with { HandledRequests = ids }));

        Assert.Equal(ids.Skip(8), Loaded(file).HandledRequests);
    }
}
