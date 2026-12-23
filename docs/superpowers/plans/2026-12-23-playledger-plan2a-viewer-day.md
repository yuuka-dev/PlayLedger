# PlayLedger 計画 2a: 画面の土台と「日」の画面 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 記録係が残した記録を，選んだ 1 日について（合計，ゲームごとの時間と割合，0〜24 時の帯，セッションごとの開始・終了の時刻）画面で確かめられるようにする．

**Architecture:** 集計と書き方は共通ライブラリ `Core` に，入力から結果を作るだけの部品として足す（テストを先に書く）．データベースは，新しく足す読み取り専用の入口から読む．画面 `Viewer`（WPF）は，読み直しのたびにデータベースを開いて `Core` の集計を呼び，結果を表示する値に直して出すだけにする．依存は足さない（画面の土台は自前で書き，帯は WPF の図形で描く）．

**Tech Stack:** C# / .NET 11（`net11.0`，`net11.0-windows`），WPF，Microsoft.Data.Sqlite（既存），xUnit v3，coverlet，Microsoft.Extensions.TimeProvider.Testing．

**Spec:** `docs/superpowers/specs/2026-12-23-playledger-viewer-day-design.md`（以下「設計書」）．その親は `docs/superpowers/specs/2026-12-22-playledger-design.md`（以下「親」）．全体の順番は `docs/superpowers/plans/2026-12-22-playledger-roadmap.md`．

## Global Constraints

- namespace は `YuukaDev.PlayLedger.*`．public リポジトリ，GPLv3．個人のパス，ユーザー名，実際のゲームのフォルダ名を，コード・テスト・文書に書かない．
- **NuGet の依存を `src` に足さない**（`Core` の `Microsoft.Data.Sqlite` だけのまま）．テストのプロジェクトは，既存のテストと同じパッケージと版を使う．
- `Core` は `net11.0`．WPF，Windows Forms，`Microsoft.Win32`，P/Invoke を参照しない．集計と書き方は `Core` に置く．
- **画面はデータベースを読むだけ**．ファイルもスキーマも作らない．スキーマの版は 1 のまま（`PlayLedgerDatabase.SchemaVersion` を変えない）．
- 画面の exe の名前は `YuukaDev.PlayLedger.Viewer.exe`（記録係が，起動と除外にこの名前を使っている）．`Viewer` が参照するのは `Core` だけ．
- 文言はコードに直接書かず，`Core` の 4 つの言語ファイル（`ja`，`ja-kansai`，`en`，`ja-inmu`）に同じキーで足す．フォントは Meiryo UI．
- 設計書の値: 描き直し 5 秒，開いたままのセッションを「途切れている」とみなすのは 90 秒より古いとき（`TrackerOptions.Default.SleepGap` を使い，値を書き写さない），ウィンドウは最初 1100×720・最小 860×520，ナビの幅 132，基準の文字 13．
- `Directory.Build.props` が全プロジェクトに効く: `Nullable=enable`，`ImplicitUsings=enable`，`TreatWarningsAsErrors=true`．ビルドは警告 0 で通す．WPF の型（`System.Windows` など）は暗黙の using に入らないので，使うファイルで using を書く．
- コメントと docstring は日本語．句読点は「，」「．」．テストは `対象_条件_期待` の名前にし，上に意図を日本語で 1 行書く．検証は xUnit の `Assert`．
- コミットメッセージは日本語で `<型>(スコープ): タイトル`．`Co-Authored-By` などの付記は入れない．PR と issue にも生成ツールの付記を入れない．
- ブランチ: 着手時に issue を 1 件作り（公開の操作．ユーザーに断ってから），`feature/<issue 番号>-viewer-day` を `dev` から切る．最初のコミットに，設計書とこの計画を入れる．PR は `dev` 向け．
- 実機の記録係を止める・入れ替える操作は，ユーザーに断ってから行う（Task 13）．
- テストの実行: `dotnet test --project <テストのプロジェクト> --filter-class "*<クラス名>"`．全体は `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build`．

## Review Focus

設計書が暗に求めているが，放っておくとどのテストも踏まない入力．各行のテストは担当 Task に入れてある．

1. **記録係が書いている最中に読む**（確定していない書き込みがある）: 確定済みの内容を読み，記録係を待たせない．→ Task 1，Task 4
2. **何日も動き続けているセッション**（開始が前日以前で，まだ記録中）: 見ている日に入る分だけを数える．前の日は 24 時間ぶん埋まる．→ Task 4
3. **時計が戻る**（「いま」が開始より前）: 長さ 0 として扱い，負の時間を出さない．→ Task 4
4. **画面を先に開いた**（データベースがまだない）あとで記録係が動き出す．逆に，読めていたものが読めなくなる: 次の読み直しで拾う．読めなくなったら，前に出していた内容を残す．→ Task 8
5. **画面を開いたまま日付が変わる**: 今日を見ていたなら新しい今日へ移り，前の日を見ていたなら動かさない．→ Task 8

## File Structure

```
PlayLedger.slnx                                        Viewer と Viewer.Tests を足す
src/YuukaDev.PlayLedger.Core/
  Storage/PlayLedgerDatabase.cs                        OpenReadOnly を足す
  Storage/DatabaseVersionMismatchException.cs          新規
  Storage/SessionRepository.cs  GameRepository.cs      GetOverlapping，GetAll を足す
  Reports/DayRange.cs                                  新規．日の区切り
  Reports/DayReport.cs                                 新規．集計の結果の型
  Reports/DayReportBuilder.cs                          新規．集計（入力から結果を作るだけ）
  Reports/DayReportReader.cs                           新規．データベースから読んで集計する
  Localization/DisplayFormat.cs                        新規．時間・日付・割合の書き方
  Localization/Strings/*.json                          文言を足す（4 言語）
  Lifecycle/FileLog.cs                                 ファイル名の頭を選べるようにする
src/YuukaDev.PlayLedger.Viewer/                        新規（WPF）
  YuukaDev.PlayLedger.Viewer.csproj
  App.xaml  App.xaml.cs                                起動の配線
  MainWindow.xaml  MainWindow.xaml.cs                  枠（ナビと中身），描き直しのタイマー
  ShellViewModel.cs  IRefreshable.cs                   並べる画面と，選んでいる画面（画面の切り替えの土台）
  ViewerArguments.cs  ViewerStartup.cs  ViewerDefaults.cs  SingleInstance.cs
  Mvvm/ObservableObject.cs  RelayCommand.cs
  Localization/Texts.cs  TextExtension.cs              XAML から文言を引く
  Themes/Dark.xaml  ThemeLoader.cs
  Day/IDayReportSource.cs  DayLoadResult.cs  DatabaseDayReportSource.cs
      DayViewModel.cs  DayRows.cs  TimelineSegment.cs  TimelineTrack.cs
      DayView.xaml  DayView.xaml.cs
tests/YuukaDev.PlayLedger.Core.Tests/
  Reports/DayRangeTests.cs  DayReportBuilderTests.cs  DayReportReaderTests.cs    新規
  Localization/DisplayFormatTests.cs                                           新規
  （既存のテストに足す: PlayLedgerDatabaseTests，SessionRepositoryTests，GameRepositoryTests，FileLogTests）
tests/YuukaDev.PlayLedger.Viewer.Tests/                新規
  YuukaDev.PlayLedger.Viewer.Tests.csproj
  TempFolder.cs  Sta.cs  FakeDayReportSource.cs
  各クラスに 1 ファイルずつ
```

---

### Task 1: 読み取り専用で開く入口

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Storage/PlayLedgerDatabase.cs`
- Create: `src/YuukaDev.PlayLedger.Core/Storage/DatabaseVersionMismatchException.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Storage/PlayLedgerDatabaseTests.cs`

**Interfaces:**
- Consumes: 既存の `PlayLedgerDatabase`（コンストラクタは private．`ReadUserVersion`，`Execute`，`BusyTimeoutSeconds` が同じクラスにある）．
- Produces:

```csharp
// PlayLedgerDatabase に足す
/// <summary>読み取り専用で開く．ファイルがない，またはスキーマがまだ作られていないときは null．</summary>
/// <exception cref="DatabaseVersionMismatchException">スキーマの版が，このプログラムの版と違う．</exception>
public static PlayLedgerDatabase? OpenReadOnly(string path)

public sealed class DatabaseVersionMismatchException(long found, int expected) : Exception
{
    public long Found { get; }
    public int Expected { get; }
}
```

- [ ] **Step 1: 失敗するテストを書く**（`PlayLedgerDatabaseTests` に足す）

```csharp
// 画面が先に起動しても，データベースのファイルもフォルダも作らない
[Fact]
public void OpenReadOnly_NoFile_ReturnsNullAndCreatesNothing()
{
    var dir = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
    Assert.Null(PlayLedgerDatabase.OpenReadOnly(Path.Combine(dir, "x.db")));
    Assert.False(Directory.Exists(dir));
}

// 記録係がファイルだけ作って，スキーマを作る前に止まった場合．「まだ記録がない」と同じに扱い，ファイルに触らない
[Fact]
public void OpenReadOnly_SchemaNotCreatedYet_ReturnsNullAndLeavesTheFileAlone()
{
    var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"))).FullName;
    var path = Path.Combine(dir, "x.db");
    File.WriteAllBytes(path, []);
    Assert.Null(PlayLedgerDatabase.OpenReadOnly(path));
    Assert.Equal(0, new FileInfo(path).Length);
    Directory.Delete(dir, recursive: true);
}

// 記録係と画面の版がずれている
[Theory]
[InlineData(2)]
[InlineData(99)]
public void OpenReadOnly_OtherSchemaVersion_ThrowsVersionMismatch(int version)
{
    using var t = TestDb.Create();
    Exec(t.Db, $"PRAGMA user_version={version}");
    t.Db.Dispose();
    var e = Assert.Throws<DatabaseVersionMismatchException>(() => PlayLedgerDatabase.OpenReadOnly(t.Path));
    Assert.Equal(version, e.Found);
    Assert.Equal(PlayLedgerDatabase.SchemaVersion, e.Expected);
}

// 記録係が動いていないとき（きれいに閉じたあと）でも読める
[Fact]
public void OpenReadOnly_AfterWriterClosed_ReadsRows()
{
    using var t = TestDb.Create();
    Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('k','v',0)");
    t.Db.Dispose();
    using var db = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
    Assert.Equal(1L, Scalar(db, "SELECT count(*) FROM settings"));
}

// 記録係が書いている最中でも，確定済みの内容を読めて，記録係の書き込みを止めない
[Fact]
public void OpenReadOnly_WhileWriterIsInTheMiddleOfAWrite_ReadsCommittedRowsAndDoesNotBlockTheWriter()
{
    using var t = TestDb.Create();
    Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('a','1',0)");
    using var write = t.Db.Connection.BeginTransaction(deferred: false);
    Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('b','2',0)");
    using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
    Assert.Equal(1L, Scalar(reader, "SELECT count(*) FROM settings"));
    write.Commit();
    Assert.Equal(2L, Scalar(reader, "SELECT count(*) FROM settings"));
}

// 画面は，誤って書こうとしても書けない
[Fact]
public void OpenReadOnly_Write_Throws()
{
    using var t = TestDb.Create();
    t.Db.Dispose();
    using var db = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
    Assert.Throws<SqliteException>(() => Exec(db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('k','v',0)"));
}
```

- [ ] **Step 2: 失敗を確かめる**

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*PlayLedgerDatabaseTests"`
Expected: ビルドエラー（`OpenReadOnly` と `DatabaseVersionMismatchException` がない）

- [ ] **Step 3: `OpenReadOnly` と例外の型を実装する**

決めること: ファイルがなければ，ディスクに触らずに null を返す．接続は `Mode = SqliteOpenMode.ReadOnly`，`Pooling = false`，`DefaultTimeout = BusyTimeoutSeconds`．開いたら `PRAGMA busy_timeout` だけ設定する（`journal_mode` と `Migrate` は実行しない）．`user_version` が 0 なら接続を閉じて null．0 でも `SchemaVersion` でもなければ，接続を閉じて `DatabaseVersionMismatchException` を投げる．例外のメッセージは日本語で，両方の版を入れる．

もし `OpenReadOnly_AfterWriterClosed_ReadsRows` が「開けない」で落ちる場合（読み取り専用の接続では，WAL の補助ファイルを用意できない場合）は，`Mode = SqliteOpenMode.ReadWrite` で開いて `PRAGMA query_only=ON` を設定する形に切り替える．このときも，ファイルがなければ開かない（`ReadWrite` はファイルを作らない）．ほかのテストは，そのまま通ること．

- [ ] **Step 4: 通ることを確かめる**

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*PlayLedgerDatabaseTests"`
Expected: すべて成功

- [ ] **Step 5: コミット** — `git commit -m "feat(core): データベースを読み取り専用で開く入口を追加"`

---

### Task 2: 期間に重なるセッションと，ゲームの一覧を読む

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Storage/SessionRepository.cs`，`src/YuukaDev.PlayLedger.Core/Storage/GameRepository.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Storage/SessionRepositoryTests.cs`，`tests/YuukaDev.PlayLedger.Core.Tests/Storage/GameRepositoryTests.cs`

**Interfaces:**
- Produces:

```csharp
// SessionRepository
/// <summary>期間 [fromUtc, toUtc) に重なりうるセッションを，始まった順に返す．開いたままのものは，toUtc より前に始まっていれば入る．</summary>
public IReadOnlyList<Session> GetOverlapping(DateTimeOffset fromUtc, DateTimeOffset toUtc)

// GameRepository
/// <summary>すべてのゲームを，ID の順に返す（統合したもの，今後記録しないものも含む）．</summary>
public IReadOnlyList<Game> GetAll()
```

- [ ] **Step 1: 失敗するテストを書く**

```csharp
// SessionRepositoryTests に足す
// 端がちょうど触れるだけのものは入れない．開いたままのものは入れる（どこまで数えるかは集計が決める）
[Fact]
public void GetOverlapping_ReturnsSessionsThatReachIntoTheRange_OrderedByStart()
{
    using var t = TestDb.Create();
    var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("00:00:00"));
    var s = new SessionRepository(t.Db);
    long Closed(string start, string end)
    {
        var x = s.Insert(game.Id, T(start), T(start), SessionOrigin.Recorded);
        s.Close(x.Id, T(end));
        return x.Id;
    }

    Closed("09:00:00", "10:00:00");                       // 10:00 ちょうどで終わる → 入らない
    var crossesFrom = Closed("09:30:00", "10:00:01");
    var inside = Closed("10:30:00", "10:40:00");
    var crossesTo = Closed("11:59:59", "12:30:00");
    Closed("12:00:00", "12:10:00");                       // 12:00 ちょうどに始まる → 入らない
    var open = s.Insert(game.Id, T("08:00:00"), T("08:00:30"), SessionOrigin.Recorded).Id;

    var ids = s.GetOverlapping(T("10:00:00"), T("12:00:00")).Select(x => x.Id).ToArray();

    Assert.Equal([open, crossesFrom, inside, crossesTo], ids);
}

// GameRepositoryTests に足す
[Fact]
public void GetAll_ReturnsEveryGameIncludingIgnoredAndMerged_OrderedById()
{
    using var t = TestDb.Create();
    var games = new GameRepository(t.Db);
    var a = games.GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
    var b = games.GetOrCreate(new GameKey(GameKind.Folder, "b"), "B", null, T("10:00:00"));
    var c = games.GetOrCreate(new GameKey(GameKind.Emulator, "PS3:c"), "C", "PS3", T("10:00:00"));
    games.SetIgnored(b.Id, true);
    games.SetMergedInto(c.Id, a.Id);

    var all = games.GetAll();

    Assert.Equal([a.Id, b.Id, c.Id], all.Select(g => g.Id));
    Assert.True(all[1].Ignored);
    Assert.Equal(a.Id, all[2].MergedIntoId);
    Assert.Equal("PS3", all[2].Platform);
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*RepositoryTests"` → Expected: ビルドエラー（メソッドがない）
- [ ] **Step 3: 実装する** — `GetOverlapping` の条件は `start_utc_ms < $to AND (end_utc_ms IS NULL OR end_utc_ms > $from OR start_utc_ms >= $from)`，並びは `start_utc_ms, id`．どちらも既存の `Columns` と `Read` を使う．（計画から変えた．理由は，時計が戻ったときにできる，長さ 0 のセッションを，始まった日の起動に数えるため．最後の `OR start_utc_ms >= $from` を足した．レビュー 1 の直し）
- [ ] **Step 4: 通ることを確かめる** — 同じコマンド → Expected: すべて成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): 期間に重なるセッションと，ゲームの一覧を読めるようにする"`

---

### Task 3: 日の区切り

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Reports/DayRange.cs`
- Modify: `tests/YuukaDev.PlayLedger.Core.Tests/GlobalUsings.cs`（`global using YuukaDev.PlayLedger.Core.Reports;` と `global using System.Globalization;` を足す）
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Reports/DayRangeTests.cs`

**Interfaces:**
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>ある日の区間（その日の 0:00 から，次の日の 0:00 の手前まで）．</summary>
public readonly record struct DayRange(DateOnly Date, DateTimeOffset StartUtc, DateTimeOffset EndUtc)
{
    /// <summary>そのタイムゾーンでの，その日の区間．</summary>
    public static DayRange For(DateOnly date, TimeZoneInfo zone);

    /// <summary>その時刻が，そのタイムゾーンで何日に当たるか．</summary>
    public static DateOnly DateOf(DateTimeOffset instant, TimeZoneInfo zone);

    /// <summary>その時刻が，区間のどの位置にあるか（0〜1．区間の外は端に寄せる）．</summary>
    public double Fraction(DateTimeOffset instant);
}
```

- [ ] **Step 1: 失敗するテストを書く**

```csharp
namespace YuukaDev.PlayLedger.Core.Tests;

public class DayRangeTests
{
    private static DateTimeOffset Utc(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");

    /// <summary>3 月の第 2 日曜の 2:00 に 1 時間進み，11 月の第 1 日曜の 2:00 に戻る（基準は UTC-8）．2026 年は 3/8 と 11/1．</summary>
    private static readonly TimeZoneInfo Minus8WithDst = TimeZoneInfo.CreateCustomTimeZone(
        "test-8", TimeSpan.FromHours(-8), "test-8", "test-8", "test-8-dst",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday))]);

    /// <summary>11/4 の 0:00 に 1 時間進み（0 時台がない），2/18 の 1:00 に戻る（0 時台が 2 回ある）．基準は UTC-3．</summary>
    private static readonly TimeZoneInfo Minus3ChangingAtMidnight = TimeZoneInfo.CreateCustomTimeZone(
        "test-3", TimeSpan.FromHours(-3), "test-3", "test-3", "test-3-dst",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 11, 4),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 2, 18))]);

    [Fact]
    public void For_ZoneWithoutDaylightSaving_Is24HoursFromLocalMidnight()
    {
        var range = DayRange.For(new DateOnly(2026, 12, 22), Plus9);
        Assert.Equal(Utc("2026-12-21T15:00:00Z"), range.StartUtc);
        Assert.Equal(Utc("2026-12-22T15:00:00Z"), range.EndUtc);
        Assert.Equal(new DateOnly(2026, 12, 22), range.Date);
    }

    // 夏時間に入る日は 23 時間，明ける日は 25 時間
    [Theory]
    [InlineData(2026, 3, 8, 23)]
    [InlineData(2026, 11, 1, 25)]
    [InlineData(2026, 6, 1, 24)]
    public void For_DayWithDaylightSavingChange_HasThatManyHours(int year, int month, int day, int hours)
    {
        var range = DayRange.For(new DateOnly(year, month, day), Minus8WithDst);
        Assert.Equal(TimeSpan.FromHours(hours), range.EndUtc - range.StartUtc);
    }

    // 0:00 が存在しない日は，その日で最初に存在する時刻（1:00）から始める．前の日は，同じ瞬間で終わる
    [Fact]
    public void For_DayWhoseMidnightDoesNotExist_StartsAtTheFirstExistingTime()
    {
        var range = DayRange.For(new DateOnly(2026, 11, 4), Minus3ChangingAtMidnight);
        Assert.Equal(Utc("2026-11-04T03:00:00Z"), range.StartUtc);
        Assert.Equal(range.StartUtc, DayRange.For(new DateOnly(2026, 11, 3), Minus3ChangingAtMidnight).EndUtc);
    }

    // 0 時台が 2 回ある日は，早いほうの 0:00 から始める
    [Fact]
    public void For_DayWhoseMidnightHappensTwice_StartsAtTheEarlierOne()
    {
        var range = DayRange.For(new DateOnly(2026, 2, 18), Minus3ChangingAtMidnight);
        Assert.Equal(Utc("2026-02-18T02:00:00Z"), range.StartUtc);
        Assert.Equal(TimeSpan.FromHours(25), range.EndUtc - range.StartUtc);
    }

    [Theory]
    [InlineData("2026-12-21T14:59:59Z", 2026, 12, 21)]
    [InlineData("2026-12-21T15:00:00Z", 2026, 12, 22)]
    public void DateOf_ReturnsTheLocalDate(string instant, int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), DayRange.DateOf(Utc(instant), Plus9));

    [Fact]
    public void Fraction_IsThePositionInsideTheDay_ClampedToTheEnds()
    {
        var range = DayRange.For(new DateOnly(2026, 12, 22), TimeZoneInfo.Utc);
        Assert.Equal(0.25, range.Fraction(Utc("2026-12-22T06:00:00Z")), 6);
        Assert.Equal(0.0, range.Fraction(Utc("2026-12-21T23:00:00Z")), 6);
        Assert.Equal(1.0, range.Fraction(Utc("2026-12-23T05:00:00Z")), 6);
    }
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*DayRangeTests"` → Expected: ビルドエラー（`DayRange` がない）
- [ ] **Step 3: `DayRange` を実装する**

区間の終わりは「次の日の始まり」．日の始まりは，次の決まりで求める（テストだけでは決まらないので書く）．

```csharp
private static DateTimeOffset StartOf(DateOnly date, TimeZoneInfo zone)
{
    var local = date.ToDateTime(TimeOnly.MinValue);
    // 0:00 が存在しない日は，その日で最初に存在する時刻から始める．
    while (zone.IsInvalidTime(local))
    {
        local = local.AddMinutes(15);
    }

    // 0 時台が 2 回ある日は，早いほう（UTC との差が大きいほう）から始める．
    var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
    return new DateTimeOffset(local, offset).ToUniversalTime();
}
```

- [ ] **Step 4: 通ることを確かめる** — 同じコマンド → Expected: すべて成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): 日の区切り（ローカルの 0:00 から次の 0:00 まで）を追加"`

---

### Task 4: 1 日ぶんの集計

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Reports/DayReport.cs`，`DayReportBuilder.cs`，`DayReportReader.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Reports/DayReportBuilderTests.cs`，`DayReportReaderTests.cs`

**Interfaces:**
- Consumes: `DayRange`（Task 3），`SessionRepository.GetOverlapping`，`GameRepository.GetAll`（Task 2），`PlayLedgerDatabase.OpenReadOnly`（Task 1），`Game`，`Session`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>セッションの状態．Running は記録中，Stalled は開いたままで確認が途切れている．</summary>
public enum SessionState { Closed, Running, Stalled }

/// <summary>帯 1 本．時刻は，その日の区間で切ったあとのもの．</summary>
public sealed record DaySegment(DateTimeOffset StartUtc, DateTimeOffset EndUtc, SessionState State);

/// <summary>帯の表の 1 行．Game は統合先をたどったあとのゲーム．</summary>
public sealed record DayGameRow(Game Game, TimeSpan Time, int SharePercent, bool IsRunning, IReadOnlyList<DaySegment> Segments);

/// <summary>セッションの表の 1 行．Session は保存されているままの値．TimeInDay は，その日に入る長さ．</summary>
public sealed record DaySessionRow(Session Session, Game Game, SessionState State, TimeSpan TimeInDay);

public sealed record DayReport(
    DayRange Range, TimeSpan Total, int GamesPlayed, int Launches,
    IReadOnlyList<DayGameRow> Games, IReadOnlyList<DaySessionRow> Sessions);

public static class DayReportBuilder
{
    public static DayReport Build(
        DayRange range, IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, DateTimeOffset nowUtc, TimeSpan stalledAfter);
}

public static class DayReportReader
{
    /// <summary>その日に重なるセッションとゲームを，1 つの読み取りのトランザクションで読んで集計する．</summary>
    public static DayReport Read(PlayLedgerDatabase db, DateOnly date, TimeZoneInfo zone, DateTimeOffset nowUtc, TimeSpan stalledAfter);
}
```

**`Build` の決まり**（設計書 5.3 と 6 章）

1. ゲームは `MergedIntoId` をたどった先で数える．通ったゲームを覚え，輪になっていたら止まる．先が一覧になければ，最後に見つかったゲームにする（`GameRepository.Resolve` と同じ結果）．一覧にないゲームのセッションは捨てる．
2. 状態と，数える終わり: `EndUtc` があれば Closed で，終わりは `EndUtc`．なければ，`nowUtc - LastSeenUtc <= stalledAfter` のとき Running で終わりは `nowUtc`，それ以外は Stalled で終わりは `LastSeenUtc`．終わりが `StartUtc` より前なら，`StartUtc` にする（長さ 0）．
3. その日の分は，`[StartUtc, 終わり)` と `[range.StartUtc, range.EndUtc)` の重なり．
4. セッションの表に載せるのは，その日の分が 0 より大きいもの，または `StartUtc` がその日の区間に入っているもの．並びは `StartUtc`，同じなら `Id`．
5. `Launches` は，表に載せたうち `StartUtc` がその日の区間に入っているものの数．
6. 帯の表は，その日の分が 0 より大きいセッションを，ゲームごとにまとめる．`Time` は合計，`Segments` はその日で切った区間を始まった順に，`IsRunning` は Running のセッションが 1 つでもあれば true．並びは `Time` の多い順，同じなら最初の帯の始まりが早い順，それも同じなら `Game.Id`．
7. `Total` は行の `Time` の合計．`GamesPlayed` は行の数．
8. 割合: `Total` が 0 なら全部 0．それ以外は `Time / Total × 100` の小数を切り捨て，足して 100 に足りない分を，切り捨てた端数の大きい行から 1 ずつ足す（端数が同じなら上の行から）．

- [ ] **Step 1: 失敗するテストを書く**（`DayReportBuilderTests`）

```csharp
namespace YuukaDev.PlayLedger.Core.Tests;

public class DayReportBuilderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);
    private static readonly DayRange Day = DayRange.For(new DateOnly(2026, 12, 22), TimeZoneInfo.Utc);

    private static Game G(long id, string name, long? mergedInto = null, bool ignored = false) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, ignored, mergedInto, null);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    private static Session Open(long id, long gameId, DateTimeOffset start, DateTimeOffset lastSeen) =>
        new(id, gameId, start, null, lastSeen, SessionOrigin.Recorded);

    private static DayReport Build(IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, DateTimeOffset now) =>
        DayReportBuilder.Build(Day, sessions, games, now, StalledAfter);

    // 設計書 5.2 の見本と同じ数字
    [Fact]
    public void Build_TwoGamesOnTheDay_SumsTimesAndSharesAddUpTo100()
    {
        var report = Build(
            [Closed(1, 1, T("19:02:11"), T("21:42:30")), Closed(2, 2, T("12:05:40"), T("13:35:02"))],
            [G(1, "A"), G(2, "B")],
            T("23:00:00"));

        Assert.Equal(new TimeSpan(4, 9, 41), report.Total);
        Assert.Equal(2, report.GamesPlayed);
        Assert.Equal(2, report.Launches);
        Assert.Equal(["A", "B"], report.Games.Select(g => g.Game.DisplayName));               // 時間の多い順
        Assert.Equal([64, 36], report.Games.Select(g => g.SharePercent));
        Assert.Equal(new TimeSpan(2, 40, 19), report.Games[0].Time);
        Assert.Equal([2L, 1L], report.Sessions.Select(s => s.Session.Id));                    // 始まった順
        Assert.Equal(new TimeSpan(1, 29, 22), report.Sessions[0].TimeInDay);
    }

    // 日をまたぐセッションは，その日に入る分だけを数える．起動の回数は，始まった日にだけ数える
    [Fact]
    public void Build_SessionsAcrossMidnight_CountOnlyThePartInsideTheDay()
    {
        var report = Build(
            [
                Closed(1, 1, T("00:00:00").AddHours(-1), T("00:30:00")),        // 前の日の 23:00 から
                Closed(2, 1, T("23:30:00"), T("00:00:00").AddHours(25)),         // 次の日の 1:00 まで
            ],
            [G(1, "A")],
            T("00:00:00").AddDays(2));

        var row = Assert.Single(report.Games);
        Assert.Equal(TimeSpan.FromHours(1), row.Time);
        Assert.Equal(1, report.Launches);
        Assert.Equal([(Day.StartUtc, T("00:30:00")), (T("23:30:00"), Day.EndUtc)], row.Segments.Select(s => (s.StartUtc, s.EndUtc)));
        Assert.Equal([TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(30)], report.Sessions.Select(s => s.TimeInDay));
    }

    // 同時に動いたゲームは別々に数える．合計は実時間（1 時間 30 分）を超える
    [Fact]
    public void Build_GamesRunningAtTheSameTime_AreCountedSeparately()
    {
        var report = Build(
            [Closed(1, 1, T("10:00:00"), T("11:00:00")), Closed(2, 2, T("10:30:00"), T("11:30:00"))],
            [G(1, "A"), G(2, "B")],
            T("23:00:00"));

        Assert.Equal(TimeSpan.FromHours(2), report.Total);
        Assert.Equal([50, 50], report.Games.Select(g => g.SharePercent));
    }

    // 割り切れない割合は，足して 100 になるように配る（端数が同じなら上の行から）
    [Fact]
    public void Build_SharesThatDoNotDivideEvenly_StillAddUpTo100()
    {
        var report = Build(
            [
                Closed(1, 1, T("10:00:00"), T("10:10:00")),
                Closed(2, 2, T("11:00:00"), T("11:10:00")),
                Closed(3, 3, T("12:00:00"), T("12:10:00")),
            ],
            [G(1, "A"), G(2, "B"), G(3, "C")],
            T("23:00:00"));

        Assert.Equal(["A", "B", "C"], report.Games.Select(g => g.Game.DisplayName));   // 時間が同じなら，早く始まった順
        Assert.Equal([34, 33, 33], report.Games.Select(g => g.SharePercent));
    }

    // 開いたままのセッション: 最後の確認が 90 秒以内なら「いま」まで，より古ければ最後の確認まで
    [Theory]
    [InlineData("10:29:40", SessionState.Running, "00:30:00")]
    [InlineData("10:28:30", SessionState.Running, "00:30:00")]   // ちょうど 90 秒
    [InlineData("10:28:29", SessionState.Stalled, "00:28:29")]   // 91 秒
    public void Build_OpenSession_RunsUntilNowOnlyWhileItWasSeenRecently(string lastSeen, SessionState state, string time)
    {
        var report = Build([Open(1, 1, T("10:00:00"), T(lastSeen))], [G(1, "A")], T("10:30:00"));

        var row = Assert.Single(report.Games);
        Assert.Equal(TimeSpan.Parse(time, CultureInfo.InvariantCulture), row.Time);
        Assert.Equal(state == SessionState.Running, row.IsRunning);
        Assert.Equal(state, Assert.Single(row.Segments).State);
        Assert.Equal(state, Assert.Single(report.Sessions).State);
    }

    // 統合したゲームは，統合先として数える（2 段たどる）
    [Fact]
    public void Build_MergedGames_AreCountedAsTheFinalTarget()
    {
        var report = Build(
            [Closed(1, 1, T("10:00:00"), T("10:10:00")), Closed(2, 3, T("11:00:00"), T("11:20:00"))],
            [G(1, "Old", mergedInto: 2), G(2, "Middle", mergedInto: 3), G(3, "New")],
            T("23:00:00"));

        var row = Assert.Single(report.Games);
        Assert.Equal("New", row.Game.DisplayName);
        Assert.Equal(TimeSpan.FromMinutes(30), row.Time);
        Assert.All(report.Sessions, s => Assert.Equal("New", s.Game.DisplayName));
    }

    // 統合が輪になっていても止まる．統合先が一覧になければ，たどれたところまで
    [Fact]
    public void Build_MergeCycleOrMissingTarget_StillReturns()
    {
        var cycle = Build([Closed(1, 1, T("10:00:00"), T("10:10:00"))], [G(1, "A", mergedInto: 2), G(2, "B", mergedInto: 1)], T("23:00:00"));
        Assert.Equal("B", Assert.Single(cycle.Games).Game.DisplayName);

        var missing = Build([Closed(1, 1, T("10:00:00"), T("10:10:00"))], [G(1, "A", mergedInto: 9)], T("23:00:00"));
        Assert.Equal("A", Assert.Single(missing.Games).Game.DisplayName);
    }

    // 「今後記録しない」にしたゲームも，すでにある記録は出す
    [Fact]
    public void Build_IgnoredGame_IsStillShown() =>
        Assert.Single(Build([Closed(1, 1, T("10:00:00"), T("10:10:00"))], [G(1, "A", ignored: true)], T("23:00:00")).Games);

    // 時計が戻って「いま」が開始より前になった．負の時間にせず，長さ 0 で表に残す
    [Fact]
    public void Build_NowBeforeStart_CountsZeroAndKeepsTheSessionRow()
    {
        var report = Build([Open(1, 1, T("10:00:00"), T("10:00:00"))], [G(1, "A")], T("09:59:00"));

        Assert.Empty(report.Games);
        Assert.Equal(TimeSpan.Zero, report.Total);
        Assert.Equal(0, report.GamesPlayed);
        Assert.Equal(1, report.Launches);
        Assert.Equal(TimeSpan.Zero, Assert.Single(report.Sessions).TimeInDay);
    }

    // 何日も動き続けているセッション: 見ている日に入る分だけ．前の日を見れば 24 時間ぶん
    [Fact]
    public void Build_SessionRunningSinceBeforeTheDay_FillsTheDayUpToNow()
    {
        var session = Open(1, 1, T("00:00:00").AddDays(-2), T("09:59:50"));
        var today = Build([session], [G(1, "A")], T("10:00:00"));
        Assert.Equal(TimeSpan.FromHours(10), today.Total);
        Assert.Equal(0, today.Launches);
        Assert.True(Assert.Single(today.Games).IsRunning);

        var dayBefore = DayReportBuilder.Build(
            DayRange.For(new DateOnly(2026, 12, 21), TimeZoneInfo.Utc), [session], [G(1, "A")], T("10:00:00"), StalledAfter);
        Assert.Equal(TimeSpan.FromHours(24), dayBefore.Total);
        Assert.Equal(SessionState.Running, Assert.Single(dayBefore.Sessions).State);
    }

    // 何日も前に確認が途切れたままのセッションは，その日には出さない
    [Fact]
    public void Build_SessionThatStalledDaysAgo_IsNotOnTheDay()
    {
        var report = Build([Open(1, 1, T("00:00:00").AddDays(-3), T("01:00:00").AddDays(-3))], [G(1, "A")], T("10:00:00"));
        Assert.Empty(report.Sessions);
        Assert.Empty(report.Games);
    }

    [Fact]
    public void Build_NoSessions_IsEmptyWithZeroTotals()
    {
        var report = Build([], [G(1, "A")], T("10:00:00"));
        Assert.Equal((TimeSpan.Zero, 0, 0), (report.Total, report.GamesPlayed, report.Launches));
        Assert.Empty(report.Games);
        Assert.Empty(report.Sessions);
        Assert.Equal(Day, report.Range);
    }

    // 読んでいる間に足されたゲームなど，一覧にないゲームのセッションは捨てる
    [Fact]
    public void Build_SessionOfAGameNotInTheList_IsSkipped() =>
        Assert.Empty(Build([Closed(1, 7, T("10:00:00"), T("10:10:00"))], [G(1, "A")], T("23:00:00")).Sessions);
}
```

`DayReportReaderTests`:

```csharp
namespace YuukaDev.PlayLedger.Core.Tests;

public class DayReportReaderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    // 読み取り専用の接続から，その日の集計が取れる
    [Fact]
    public void Read_ThroughAReadOnlyConnection_ReturnsTheDay()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        var sessions = new SessionRepository(t.Db);
        sessions.Close(sessions.Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("10:30:00"));

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = DayReportReader.Read(reader, new DateOnly(2026, 12, 22), TimeZoneInfo.Utc, T("23:00:00"), StalledAfter);

        Assert.Equal(TimeSpan.FromMinutes(30), report.Total);
        Assert.Equal("A", Assert.Single(report.Games).Game.DisplayName);
    }

    // 記録係が書いている最中（確定前）のセッションは，まだ出さない．例外にもならない
    [Fact]
    public void Read_WhileWriterHasAnUncommittedSession_ShowsOnlyCommittedOnes()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        using var write = t.Db.Connection.BeginTransaction(deferred: false);
        new SessionRepository(t.Db).Insert(game.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded);

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var report = DayReportReader.Read(reader, new DateOnly(2026, 12, 22), TimeZoneInfo.Utc, T("10:00:30"), StalledAfter);

        Assert.Empty(report.Sessions);
    }
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*DayReport*"` → Expected: ビルドエラー（型がない）
- [ ] **Step 3: 型，`DayReportBuilder.Build`，`DayReportReader.Read` を実装する** — `Build` は上の「決まり」のとおり．`Read` は `db.Connection.BeginTransaction(deferred: true)` の中で `GetOverlapping(range.StartUtc, range.EndUtc)` と `GetAll()` を呼び（同じ時点の内容を読むため），`Build` に渡す．
- [ ] **Step 4: 通ることを確かめる** — 同じコマンド → Expected: すべて成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): 1 日ぶんの集計（ゲームごとの時間と割合，帯，セッションの一覧）を追加"`

---

### Task 5: 時間・日付・割合の書き方と，画面の文言

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Localization/DisplayFormat.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/Strings/ja.json`，`ja-kansai.json`，`en.json`，`ja-inmu.json`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Localization/DisplayFormatTests.cs`（既存の `LocalizerTests` が，4 言語のキーの過不足を確かめる）

**Interfaces:**
- Consumes: `Localizer`（`text[key]`．差し込みは `string.Format(CultureInfo.InvariantCulture, text[key], …)`）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Localization;

/// <summary>時間・日付・割合を，選んだ言語の書き方で文字にする．</summary>
public sealed class DisplayFormat(Localizer text)
{
    public string DurationLong(TimeSpan value);    // 「4 時間 9 分」．1 時間に満たなければ「9 分」．秒は切り捨て
    public string DurationShort(TimeSpan value);   // 「2:40」（h:mm．秒は切り捨て．24 時間以上は「25:00」）
    public string DurationExact(TimeSpan value);   // 「1:29:22」（h:mm:ss）
    public string Date(DateOnly date);             // 「2026-12-23（水）」
    public string Time(DateTimeOffset instant, TimeZoneInfo zone, DateOnly shownDay);   // 「12:05:40」．shownDay と違う日なら「12-22 23:50:10」
    public string Percent(int value);              // 「64%」
}
```

**足す文言**（4 つのファイルすべてに，同じキーで足す．値が同じ欄は「←」）

| キー | ja | ja-kansai | en | ja-inmu |
|---|---|---|---|---|
| `format.duration.hours_minutes` | `{0} 時間 {1} 分` | ← | `{0} h {1} min` | ← |
| `format.duration.minutes` | `{0} 分` | ← | `{0} min` | ← |
| `format.date` | `{0:yyyy-MM-dd}（{1}）` | ← | `{1}, {0:MMM d, yyyy}` | ← |
| `format.time_other_day` | `{0:MM-dd HH:mm:ss}` | ← | `{0:MMM d HH:mm:ss}` | ← |
| `format.weekday.0`〜`format.weekday.6` | `日` `月` `火` `水` `木` `金` `土` | ← | `Sun` `Mon` `Tue` `Wed` `Thu` `Fri` `Sat` | ← |
| `viewer.nav.day` | `日` | ← | `Day` | ← |
| `viewer.tag.steam` | `Steam` | ← | ← | ← |
| `viewer.day.previous` | `前の日` | ← | `Previous day` | ← |
| `viewer.day.next` | `次の日` | ← | `Next day` | ← |
| `viewer.day.today` | `今日` | ← | `Today` | ← |
| `viewer.day.games_played` | `遊んだゲーム` | ← | `Games played` | ← |
| `viewer.day.launches` | `起動` | ← | `Launches` | ← |
| `viewer.day.launch_count` | `{0} 回` | ← | `{0}` | ← |
| `viewer.day.column.game` | `ゲーム` | ← | `Game` | ← |
| `viewer.day.column.time` | `時間` | ← | `Time` | ← |
| `viewer.day.column.share` | `割合` | ← | `Share` | ← |
| `viewer.day.running` | `起動中` | `起動しとる` | `Running` | `起動中だゾ` |
| `viewer.day.sessions` | `セッション` | ← | `Sessions` | ← |
| `viewer.day.column.start` | `開始` | ← | `Start` | ← |
| `viewer.day.column.end` | `終了` | ← | `End` | ← |
| `viewer.day.column.time_in_day` | `この日の分` | ← | `On this day` | ← |
| `viewer.day.until_now` | `→ いま` | ← | `→ now` | ← |
| `viewer.day.last_seen` | `→ 最後に確認 {0}` | ← | `→ last seen {0}` | ← |
| `viewer.day.segment` | `{0} {1}〜{2}（{3}）` | ← | `{0} {1}–{2} ({3})` | ← |
| `viewer.day.segment_running` | `{0} {1}〜（起動中）` | `{0} {1}〜（起動しとる）` | `{0} {1}– (running)` | `{0} {1}〜（起動中だゾ）` |
| `viewer.day.no_database` | `まだ記録がありません．記録係を動かすと，ここに出ます．` | `まだ記録があらへん．記録係を動かしたら，ここに出るで．` | `No records yet. They appear here once the recorder is running.` | `まだ記録がないゾ．記録係を動かしたら，ここに出るゾ` |
| `viewer.day.no_sessions` | `この日の記録はありません．` | `この日の記録はあらへん．` | `No records on this day.` | `この日の記録はないゾ` |
| `viewer.day.cannot_open` | `データベースを開けません．ログを確かめてください．` | `データベースが開かれへん．ログ確かめてや．` | `The database cannot be opened. Check the log.` | `データベースが開けないゾ…．ログを確かめて，どうぞ．` |
| `viewer.day.version_mismatch` | `記録係と画面の版が合っていません．両方を同じ版に入れ替えてください．` | `記録係と画面の版が合うてへん．両方おんなじ版に入れ替えてや．` | `The recorder and the viewer are different versions. Update both to the same version.` | `記録係と画面の版が合ってないゾ．両方を同じ版に入れ替えて，どうぞ．` |
| `viewer.day.read_failed` | `読めませんでした．前に読めた内容を出しています．` | `読まれへんかったわ．前に読めた分を出しとるで．` | `Could not read. Showing what was read last time.` | `読めなかったゾ…．前に読めた内容を出してるゾ` |
| `viewer.error.fatal` | `予期しないエラーで終了します．ログを確かめてください．` | `思てへんエラーで終わるわ．ログ確かめてや．` | `PlayLedger has to close because of an unexpected error. Check the log.` | `予期しないエラーで終わるゾ…．ログを確かめて，どうぞ．` |

- [ ] **Step 1: 失敗するテストを書く**

```csharp
namespace YuukaDev.PlayLedger.Core.Tests;

public class DisplayFormatTests
{
    private static readonly TimeZoneInfo Plus9 = TimeZoneInfo.CreateCustomTimeZone("test+9", TimeSpan.FromHours(9), "test+9", "test+9");
    private static DisplayFormat Format(string language) => new(Localizer.Load(language));
    private static DateTimeOffset Utc(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("ja", "04:09:41", "4 時間 9 分")]
    [InlineData("ja", "00:09:59", "9 分")]
    [InlineData("ja", "00:00:00", "0 分")]
    [InlineData("ja", "1.01:00:00", "25 時間 0 分")]
    [InlineData("en", "04:09:41", "4 h 9 min")]
    [InlineData("en", "00:09:59", "9 min")]
    [InlineData("ja-kansai", "04:09:41", "4 時間 9 分")]
    [InlineData("ja-inmu", "04:09:41", "4 時間 9 分")]
    public void DurationLong_DropsSeconds(string language, string value, string expected) =>
        Assert.Equal(expected, Format(language).DurationLong(TimeSpan.Parse(value, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("02:40:19", "2:40")]
    [InlineData("00:05:59", "0:05")]
    [InlineData("1.01:00:00", "25:00")]
    public void DurationShort_IsHoursAndMinutes(string value, string expected) =>
        Assert.Equal(expected, Format("ja").DurationShort(TimeSpan.Parse(value, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("01:29:22", "1:29:22")]
    [InlineData("00:00:05", "0:00:05")]
    [InlineData("1.00:00:00", "24:00:00")]
    public void DurationExact_KeepsSeconds(string value, string expected) =>
        Assert.Equal(expected, Format("ja").DurationExact(TimeSpan.Parse(value, CultureInfo.InvariantCulture)));

    // 英語のときだけ，日付を英語の形式にする（親 11 章）
    [Theory]
    [InlineData("ja", "2026-12-23（水）")]
    [InlineData("ja-kansai", "2026-12-23（水）")]
    [InlineData("ja-inmu", "2026-12-23（水）")]
    [InlineData("en", "Wed, Dec 23, 2026")]
    public void Date_HasTheWeekday(string language, string expected) =>
        Assert.Equal(expected, Format(language).Date(new DateOnly(2026, 12, 23)));

    // 見ている日ではない時刻には，日付を付ける
    [Theory]
    [InlineData("ja", "2026-12-22T03:05:40Z", 22, "12:05:40")]
    [InlineData("ja", "2026-12-22T14:50:10Z", 23, "12-22 23:50:10")]
    [InlineData("en", "2026-12-22T14:50:10Z", 23, "Dec 22 23:50:10")]
    public void Time_IsLocal_AndNamesTheDayWhenItIsNotTheShownDay(string language, string instant, int shownDay, string expected) =>
        Assert.Equal(expected, Format(language).Time(Utc(instant), Plus9, new DateOnly(2026, 12, shownDay)));

    [Fact]
    public void Percent_IsTheNumberAndThePercentSign() => Assert.Equal("64%", Format("ja").Percent(64));
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*DisplayFormatTests"` → Expected: ビルドエラー（`DisplayFormat` がない）
- [ ] **Step 3: 文言を 4 つのファイルに足し，`DisplayFormat` を実装する** — 差し込みと日時の書式には，つねに `CultureInfo.InvariantCulture` を使う（`ja-kansai` などは .NET のカルチャ名ではないので，カルチャに頼らない．月の名前と曜日は文言のファイルから出す）．`Time` の「見ている日」の時刻は `HH:mm:ss`，`Percent` は `{0}%`（どの言語でも同じなので，文言のファイルには置かない）．
- [ ] **Step 4: 通ることを確かめる**

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*DisplayFormatTests"` と `--filter-class "*LocalizerTests"`
Expected: すべて成功（`LocalizerTests` が，4 言語のキーがそろっていることを確かめる）

- [ ] **Step 5: コミット** — `git commit -m "feat(core): 時間と日付の書き方と，日の画面の文言（4 言語）を追加"`

---

### Task 6: ログのファイル名の頭を選べるようにする

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Lifecycle/FileLog.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Lifecycle/FileLogTests.cs`

**Interfaces:**
- Produces: `public sealed class FileLog(string directory, TimeProvider time, string name = "recorder")`．ファイルは `<name>-yyyyMMdd.log`．`DeleteOld` が消すのは，自分の `name` のファイルだけ．引数 2 つの呼び出し（記録係）は，いままでどおり動く．

- [ ] **Step 1: 失敗するテストを書く**（`FileLogTests` に足す．一時フォルダの作り方と時刻の固定は，同じファイルの既存のテストに合わせる）

```csharp
// 画面のログは，記録係のログと別のファイルに書く
[Fact]
public void Write_WithAName_UsesThatNameInTheFileName()
{
    new FileLog(directory, time, "viewer").Write("hello");
    Assert.Equal(["viewer-20261222.log"], Directory.EnumerateFiles(directory).Select(Path.GetFileName));
}

// 古いログを消すとき，ほかの名前のログには触らない
[Fact]
public void DeleteOld_WithAName_DeletesOnlyItsOwnOldFiles()
{
    Directory.CreateDirectory(directory);
    foreach (var file in new[] { "viewer-20261101.log", "recorder-20261101.log" })
    {
        File.WriteAllText(Path.Combine(directory, file), "x");
        File.SetLastWriteTimeUtc(Path.Combine(directory, file), time.GetUtcNow().UtcDateTime.AddDays(-31));
    }

    new FileLog(directory, time, "viewer").DeleteOld();

    Assert.Equal(["recorder-20261101.log"], Directory.EnumerateFiles(directory).Select(Path.GetFileName));
}
```

（`directory` は一時フォルダ，`time` は `new FakeTimeProvider(T("10:00:00"))`．）

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*FileLogTests"` → Expected: ビルドエラー（引数 3 つのコンストラクタがない）
- [ ] **Step 3: 実装する** — `Prefix` の定数を，`name + "-"` から作る値に置き換える．クラスと `DeleteOld` の説明のコメントも直す．
- [ ] **Step 4: 通ることを確かめる** — 同じコマンド → Expected: すべて成功（既存のテストも含む）
- [ ] **Step 5: Core の全体とカバレッジを確かめる**

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --coverlet --coverlet-include "[YuukaDev.PlayLedger.Core]*" --coverlet-threshold 80 --coverlet-threshold-type line`
Expected: すべて成功，しきい値を通過

- [ ] **Step 6: コミット** — `git commit -m "feat(core): ログのファイル名の頭を選べるようにする（画面のログを分けるため）"`

---

### Task 7: 画面のプロジェクトと土台

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/YuukaDev.PlayLedger.Viewer.csproj`，`App.xaml`，`App.xaml.cs`，`ViewerArguments.cs`，`ViewerStartup.cs`，`ViewerDefaults.cs`，`Mvvm/ObservableObject.cs`，`Mvvm/RelayCommand.cs`，`Day/IDayReportSource.cs`，`Day/DayLoadResult.cs`，`Day/DatabaseDayReportSource.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/YuukaDev.PlayLedger.Viewer.Tests.csproj`，`TempFolder.cs`，`ObservableObjectTests.cs`，`RelayCommandTests.cs`，`ViewerArgumentsTests.cs`，`ViewerStartupTests.cs`，`DatabaseDayReportSourceTests.cs`
- Modify: `PlayLedger.slnx`

**Interfaces:**
- Consumes: `PlayLedgerDatabase.OpenReadOnly`，`DatabaseVersionMismatchException`（Task 1），`DayReportReader.Read`，`DayReport`（Task 4），`SettingsRepository.GetLanguage()`，`Localizer.Load(string)`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer;

/// <summary>起動引数．受けるのは <c>--database ファイル</c> だけ．</summary>
public sealed record ViewerArguments(string? DatabasePath, bool IsValid)
{
    public static ViewerArguments Parse(IReadOnlyList<string> args);
}

public static class ViewerDefaults
{
    public static TimeSpan RefreshInterval { get; } = TimeSpan.FromSeconds(5);
    public const string LogName = "viewer";
    public const string InstanceName = "YuukaDev.PlayLedger.Viewer";
}

public static class ViewerStartup
{
    /// <summary>データベースの設定から表示言語を読む．データベースがない・読めないときは日本語（読めなかったときはログに残す）．</summary>
    public static Localizer LoadText(string databasePath, Action<string> log);
}

namespace YuukaDev.PlayLedger.Viewer.Mvvm;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null);   // 値が変わったときだけ通知して true
    protected void Raise([CallerMemberName] string? name = null);
}

public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public void RaiseCanExecuteChanged();
}

namespace YuukaDev.PlayLedger.Viewer.Day;

public abstract record DayLoadResult
{
    public sealed record Loaded(DayReport Report) : DayLoadResult;
    public sealed record NoDatabase : DayLoadResult;
    public sealed record VersionMismatch : DayLoadResult;
    public sealed record Failed : DayLoadResult;   // （計画から変えた．理由は，読めなかった理由の文字列を，どこも読まないため．理由はログに別に書く．レビュー 3 の直し）
}

public interface IDayReportSource
{
    DayLoadResult Load(DateOnly date, DateTimeOffset nowUtc);
}

/// <summary>呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．</summary>
public sealed class DatabaseDayReportSource(string databasePath, TimeZoneInfo zone, TimeSpan stalledAfter, Action<string> log) : IDayReportSource;
```

- [ ] **Step 1: プロジェクトを 2 つ作り，ソリューションに足す**

`src/YuukaDev.PlayLedger.Viewer/YuukaDev.PlayLedger.Viewer.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net11.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
  </PropertyGroup>

  <ItemGroup>
    <!-- 画面の裏側（internal）を，テストから直接作って確かめるため． -->
    <InternalsVisibleTo Include="YuukaDev.PlayLedger.Viewer.Tests" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\YuukaDev.PlayLedger.Core\YuukaDev.PlayLedger.Core.csproj" />
  </ItemGroup>

</Project>
```

`tests/YuukaDev.PlayLedger.Viewer.Tests/YuukaDev.PlayLedger.Viewer.Tests.csproj` は，`tests/YuukaDev.PlayLedger.Recorder.Tests/YuukaDev.PlayLedger.Recorder.Tests.csproj` を写し，`UseWindowsForms` を `UseWPF` に，参照を `Viewer` のプロジェクトに変え，`<PackageReference Include="Microsoft.Extensions.TimeProvider.Testing" Version="11.1.0" />` を足す．

`PlayLedger.slnx` の `/src/` と `/tests/` に，それぞれ 1 行ずつ足す．

`App.xaml` は `StartupUri` を書かない（ウィンドウは Task 10 で，コードから作る）．この Task の `App.xaml.cs` は，空の `App` クラスだけ．

- [ ] **Step 2: 失敗するテストを書く**

`TempFolder.cs`（テスト用の一時フォルダ．`%TEMP%\PlayLedgerTests\<guid>` を作り，`Dispose` で消す．`public string Path { get; }`，`public string File(string name)`）．

```csharp
// ViewerArgumentsTests
[Theory]
[InlineData(new string[0], null, true)]
[InlineData(new[] { "--database", @"X:\a\b.db" }, @"X:\a\b.db", true)]
[InlineData(new[] { "--DATABASE", "b.db" }, "b.db", true)]
[InlineData(new[] { "--database" }, null, false)]                    // 値がない
[InlineData(new[] { "--database", "a.db", "extra" }, null, false)]   // 余分な引数
[InlineData(new[] { "--other" }, null, false)]
public void Parse_AcceptsOnlyTheDatabaseOption(string[] args, string? path, bool valid) =>
    Assert.Equal(new ViewerArguments(path, valid), ViewerArguments.Parse(args));
```

```csharp
// ViewerStartupTests（Core の公開の API でデータベースを作る）
[Fact]
public void LoadText_NoDatabase_IsJapaneseAndCreatesNothing()
{
    using var folder = new TempFolder();
    var logs = new List<string>();
    Assert.Equal(Languages.Japanese, ViewerStartup.LoadText(folder.File("playledger.db"), logs.Add).LanguageId);
    Assert.False(File.Exists(folder.File("playledger.db")));
    Assert.Empty(logs);
}

[Fact]
public void LoadText_LanguageSetInTheDatabase_IsThatLanguage()
{
    using var folder = new TempFolder();
    using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
    {
        new SettingsRepository(db).SetLanguage(Languages.English, DateTimeOffset.UnixEpoch);
    }

    Assert.Equal(Languages.English, ViewerStartup.LoadText(folder.File("playledger.db"), _ => { }).LanguageId);
}

// 読めないデータベースでも起動は続ける（日本語で出し，ログに残す）
[Fact]
public void LoadText_UnreadableDatabase_IsJapaneseAndLogsIt()
{
    using var folder = new TempFolder();
    File.WriteAllText(folder.File("playledger.db"), new string('x', 4096));
    var logs = new List<string>();
    Assert.Equal(Languages.Japanese, ViewerStartup.LoadText(folder.File("playledger.db"), logs.Add).LanguageId);
    Assert.StartsWith("error language:", Assert.Single(logs));
}
```

```csharp
// DatabaseDayReportSourceTests
private static readonly DateOnly Day = new(2026, 12, 22);
private static readonly DateTimeOffset Now = new(2026, 12, 22, 23, 0, 0, TimeSpan.Zero);
private static DatabaseDayReportSource Source(string path, List<string> logs) =>
    new(path, TimeZoneInfo.Utc, TimeSpan.FromSeconds(90), logs.Add);

[Fact]
public void Load_NoDatabase_IsNoDatabase()
{
    using var folder = new TempFolder();
    Assert.IsType<DayLoadResult.NoDatabase>(Source(folder.File("playledger.db"), []).Load(Day, Now));
}

[Fact]
public void Load_DatabaseWithASession_IsLoadedWithTheReport()
{
    using var folder = new TempFolder();
    using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
    {
        var game = new GameRepository(db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, Now);
        var sessions = new SessionRepository(db);
        sessions.Close(sessions.Insert(game.Id, Now.AddHours(-2), Now.AddHours(-2), SessionOrigin.Recorded).Id, Now.AddHours(-1));
    }

    var loaded = Assert.IsType<DayLoadResult.Loaded>(Source(folder.File("playledger.db"), []).Load(Day, Now));
    Assert.Equal(TimeSpan.FromHours(1), loaded.Report.Total);
}

[Fact]
public void Load_OtherSchemaVersion_IsVersionMismatchAndLogsIt()
{
    using var folder = new TempFolder();
    using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "PRAGMA user_version=2";
        command.ExecuteNonQuery();
    }

    var logs = new List<string>();
    Assert.IsType<DayLoadResult.VersionMismatch>(Source(folder.File("playledger.db"), logs).Load(Day, Now));
    Assert.StartsWith("error day:", Assert.Single(logs));
}

// データベースではないファイル．落ちずに，失敗として返す
[Fact]
public void Load_FileThatIsNotADatabase_IsFailedAndLogsIt()
{
    using var folder = new TempFolder();
    File.WriteAllText(folder.File("playledger.db"), new string('x', 4096));
    var logs = new List<string>();
    Assert.IsType<DayLoadResult.Failed>(Source(folder.File("playledger.db"), logs).Load(Day, Now));
    Assert.StartsWith("error day:", Assert.Single(logs));
}

// 読んだあと，データベースを握り続けない（記録係の入れ替えや，ファイルの差し替えを邪魔しない）
[Fact]
public void Load_AfterReturning_DoesNotKeepTheFileOpen()
{
    using var folder = new TempFolder();
    PlayLedgerDatabase.Open(folder.File("playledger.db")).Dispose();
    Source(folder.File("playledger.db"), []).Load(Day, Now);
    File.Delete(folder.File("playledger.db"));   // 握っていれば，ここで例外になる
    Assert.False(File.Exists(folder.File("playledger.db")));
}
```

`ObservableObjectTests`（テスト用に，`Set` を呼ぶプロパティを 1 つ持つ小さな派生クラスを，テストのファイルの中に作る）:

| テスト | 確かめること |
|---|---|
| `Set_NewValue_RaisesOnceWithThePropertyNameAndReturnsTrue` | `PropertyChanged` が 1 回，プロパティの名前つきで上がる．戻り値は true |
| `Set_SameValue_DoesNotRaiseAndReturnsFalse` | 上がらない．戻り値は false |

`RelayCommandTests`:

| テスト | 確かめること |
|---|---|
| `CanExecute_WithoutACondition_IsTrue` | `canExecute` を渡さなければ true |
| `CanExecute_WithACondition_IsItsResult` | 渡した関数の結果になる |
| `RaiseCanExecuteChanged_RaisesTheEvent` | `CanExecuteChanged` が 1 回上がる |
| `Execute_CallsTheAction` | `execute` が 1 回呼ばれる |

- [ ] **Step 3: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests` → Expected: ビルドエラー（型がない）
- [ ] **Step 4: 実装する**

決めること:
- `ViewerArguments.Parse`: 引数なしは `(null, true)`．`--database <値>`（大文字小文字を区別しない）ちょうど 2 つは `(値, true)`．それ以外は `(null, false)`．
- `ViewerStartup.LoadText`: ファイルがなければ，作らずに日本語（記録係の `RecorderCommands.LoadText` と同じ考え方）．`OpenReadOnly` が null なら日本語．「読めなかった」として扱う例外（`ReadFailure.Is`）は `error language: <例外の型>: <内容>` をログに書いて日本語．（計画から変えた．理由は，どの例外を「読めなかった」とするかを，読み元と同じ 1 か所（`ReadFailure`）にまとめたため．レビュー 3 の直し）
- `DatabaseDayReportSource.Load`: `OpenReadOnly` が null なら `NoDatabase`．`DatabaseVersionMismatchException` は `VersionMismatch`．「読めなかった」として扱う例外（`ReadFailure.Is`．`SqliteException`，`IOException`，`UnauthorizedAccessException`，`InvalidOperationException`，データの中の範囲外の値などで出る `ArgumentException`（`ArgumentOutOfRangeException` を含む），`FormatException`，`InvalidCastException`，`OverflowException`）は `Failed`（理由は持たない）．失敗の 2 つは `error day: <例外の型>: <内容>` をログに書くが，同じ内容が続く間は最初の 1 回だけ書き，読めるようになったら `day: readable again` を 1 回書く．接続は `using` で必ず閉じる．（計画から変えた．理由は，5 秒ごとに読み直すので，同じ失敗でログが増え続けないようにするため（レビュー 2），データの中の範囲外の値で画面が「予期しないエラー」で終わらないようにするため（レビュー 3））

- [ ] **Step 5: 通ることと，警告 0 を確かめる**

Run: `dotnet build PlayLedger.slnx -c Release` → Expected: 警告 0，エラー 0
Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests` → Expected: すべて成功

- [ ] **Step 6: コミット** — `git commit -m "feat(viewer): 画面のプロジェクトと土台（引数，文言の読み込み，読み取りの入口）を追加"`

---

### Task 8: 日の画面の裏側（表示する値を作る）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/IRefreshable.cs`，`Day/DayViewModel.cs`，`Day/DayRows.cs`，`Day/TimelineSegment.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/FakeDayReportSource.cs`，`DayViewModelTests.cs`

**Interfaces:**
- Consumes: `IDayReportSource`，`DayLoadResult`，`ObservableObject`，`RelayCommand`（Task 7），`DisplayFormat`，文言のキー（Task 5），`DayReport`，`DayRange.DateOf`，`DayRange.Fraction`（Task 3，4）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer;

/// <summary>中身を読み直せる画面．ウィンドウが，選ばれている画面に対して呼ぶ．</summary>
public interface IRefreshable
{
    Task RefreshAsync();     // 読み直す
    Task TickAsync();        // 一定の間隔で呼ばれる
    Task ActivatedAsync();   // ウィンドウが前に出たときに呼ばれる
}

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>帯 1 本の位置（その日の中の 0〜1）と，マウスを載せたときの文言．</summary>
public sealed record TimelineSegment(double Start, double End, string ToolTip);

public sealed record DayGameRowViewModel(
    string Name, string? Tag, bool IsRunning, int SeriesIndex, string TimeText, string ShareText, IReadOnlyList<TimelineSegment> Segments);

public sealed record DaySessionRowViewModel(string Name, string StartText, string EndText, string TimeText, bool IsStalled);

public sealed class DayViewModel : ObservableObject, IRefreshable
{
    public DayViewModel(IDayReportSource source, DisplayFormat format, Localizer text, TimeProvider time, TimeZoneInfo zone);

    public DateOnly Date { get; }              // 見ている日．最初は今日
    public bool IsFollowingToday { get; }      // 今日を追いかけているか．最初は true
    public string DateText { get; }            // 「2026-12-22（火）」
    public string TotalText { get; }           // 「4 時間 9 分」
    public string GamesPlayedText { get; }     // 「2」
    public string LaunchesText { get; }        // 「2 回」
    public IReadOnlyList<DayGameRowViewModel> Games { get; }
    public IReadOnlyList<DaySessionRowViewModel> Sessions { get; }
    public string? Message { get; }            // 記録がない・読めない，の知らせ．なければ null

    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }   // 今日より先へは進めない
    public RelayCommand TodayCommand { get; }

    public Task GoPreviousAsync();
    public Task GoNextAsync();
    public Task GoTodayAsync();
    public Task RefreshAsync();                // 読み直す
    public Task TickAsync();                   // タイマーから呼ぶ
    public Task ActivatedAsync();              // ウィンドウが前に出たときに呼ぶ
}
```

**決まり**

- 「今日」は `DayRange.DateOf(time.GetUtcNow(), zone)`．
- 日付の移動: 前の日へ行くと `IsFollowingToday` は false．次の日へは，今日より前を見ているときだけ進める．進んだ先が今日なら，また true．「今日」は，今日へ移って true．コマンドは，同じ名前の `Go…Async` を呼ぶ．日付が変わるたびに `NextCommand.RaiseCanExecuteChanged()` を呼ぶ．
- `TickAsync`: 今日を追いかけている間だけ働く．今日が変わっていたら新しい今日へ移り，読み直す．前の日を見ているときは何もしない．
- `ActivatedAsync`: いつでも読み直す．
- 読み直し: `source.Load(Date, time.GetUtcNow())` を `Task.Run` で呼ぶ．読んでいる途中に呼ばれたら，新しく読み始めない．ただし，読んでいる間に日付が変わっていたら，終わったあとにもう一度読む（古い日の内容を，新しい日付の下に出さない）．
- 結果の出し方:

| 結果 | 行 | 数字 | `Message` |
|---|---|---|---|
| `Loaded`（セッションあり） | 結果のとおり | 結果のとおり | null |
| `Loaded`（セッションなし） | 空 | 0 | `viewer.day.no_sessions` |
| `NoDatabase` | 空 | 0 | `viewer.day.no_database` |
| `VersionMismatch` | 空 | 0 | `viewer.day.version_mismatch` |
| `Failed`（同じ日を読めたことがある．0 件の日も含む．計画から変えた．理由は，行の有無で分けると，記録のない日を読めたあとの失敗が「開けません」になってしまうため） | そのまま残す | そのまま | `viewer.day.read_failed` |
| `Failed`（その日を読めたことがない．別の日へ移ったとき，間に `NoDatabase`・`VersionMismatch` になったときも） | 空 | 0 | `viewer.day.cannot_open` |

- 行の作り方: `Tag` は，Steam のゲームが `viewer.tag.steam`，エミュレータのゲームが `Game.Platform`，フォルダ置きは null．`SeriesIndex` は行の番号を 7 で割った余り．`TimeText` は `DurationShort`，`ShareText` は `Percent`．帯は `Range.Fraction` で位置にし，文言は `viewer.day.segment`（名前，開始，終了，`DurationExact` の長さ）．Running の帯だけ `viewer.day.segment_running`（名前，開始）．
- セッションの行: `StartText` は `Time(Session.StartUtc, …)`．`EndText` は，Closed が終了の時刻，Running が `viewer.day.until_now`，Stalled が `viewer.day.last_seen` に「最後に確認した時刻」を差し込んだもの．`TimeText` は `DurationExact(TimeInDay)`．`IsStalled` は Stalled のとき true．
- 数字が 0 のときの文言は，`DurationLong(TimeSpan.Zero)`，`"0"`，`viewer.day.launch_count` に 0．

- [ ] **Step 1: 失敗するテストを書く**

`FakeDayReportSource`: `public Func<DateOnly, DateTimeOffset, DayLoadResult> OnLoad { get; set; }`，`public List<DateOnly> Calls { get; }`（呼ばれた日付を順に覚える）．`Load` は `Calls` に足してから `OnLoad` を呼ぶ．

`DayViewModelTests` の準備: タイムゾーンは `TimeZoneInfo.Utc`，言語は日本語，時計は `new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 23, 0, 0, TimeSpan.Zero))`．補助は次のとおり．

- `Make(Func<DateOnly, DayLoadResult> onLoad)`: `FakeDayReportSource` と `DayViewModel` を作り，`(vm, source)` で返す（時計を進めるテストでは，時計も返す）．
- `At("hh:mm:ss")`: 2026-12-22 の UTC の時刻．
- `Closed(id, gameId, start, end)`，`Open(id, gameId, start, lastSeen)`: `Session` を作る．
- `Report(params Session[] sessions)`: ゲーム 1（名前「A」）とゲーム 2（名前「B」）を Steam のゲームとして，`DayReportBuilder.Build(DayRange.For(new DateOnly(2026, 12, 22), TimeZoneInfo.Utc), sessions, ゲーム, At("23:00:00"), TimeSpan.FromSeconds(90))` で作る．
- `TwoGames()`: `Report(Closed(1, 1, At("19:02:11"), At("21:42:30")), Closed(2, 2, At("12:05:40"), At("13:35:02")))`（Task 4 の `Build_TwoGamesOnTheDay_…` と同じ）．

```csharp
[Fact]
public async Task RefreshAsync_Loaded_ShowsTheNumbersAndRows()
{
    var (vm, _) = Make(_ => new DayLoadResult.Loaded(TwoGames()));
    await vm.RefreshAsync();

    Assert.Equal("2026-12-22（火）", vm.DateText);
    Assert.Equal("4 時間 9 分", vm.TotalText);
    Assert.Equal("2", vm.GamesPlayedText);
    Assert.Equal("2 回", vm.LaunchesText);
    Assert.Null(vm.Message);

    var first = vm.Games[0];
    Assert.Equal(("A", "Steam", false, 0, "2:40", "64%"), (first.Name, first.Tag, first.IsRunning, first.SeriesIndex, first.TimeText, first.ShareText));
    Assert.Equal(1, vm.Games[1].SeriesIndex);
    var segment = Assert.Single(first.Segments);
    Assert.Equal(68531.0 / 86400, segment.Start, 6);     // 19:02:11
    Assert.Equal(78150.0 / 86400, segment.End, 6);       // 21:42:30
    Assert.Equal("A 19:02:11〜21:42:30（2:40:19）", segment.ToolTip);

    Assert.Equal(new DaySessionRowViewModel("B", "12:05:40", "13:35:02", "1:29:22", false), vm.Sessions[0]);
}

// 記録中は「→ いま」，確認が途切れていれば「→ 最後に確認 …」
[Fact]
public async Task RefreshAsync_OpenSessions_ShowUntilNowOrLastSeen()
{
    var (vm, _) = Make(_ => new DayLoadResult.Loaded(Report(
        Open(1, 1, At("22:00:00"), At("22:59:50")),      // 10 秒前に確認 → 記録中
        Open(2, 2, At("20:00:00"), At("20:28:29")))));   // ずっと前に確認 → 途切れている
    await vm.RefreshAsync();

    Assert.Equal(("→ 最後に確認 20:28:29", true), (vm.Sessions[0].EndText, vm.Sessions[0].IsStalled));
    Assert.Equal(("→ いま", false), (vm.Sessions[1].EndText, vm.Sessions[1].IsStalled));
    Assert.True(vm.Games.Single(g => g.Name == "A").IsRunning);
    Assert.Equal("A 22:00:00〜（起動中）", vm.Games.Single(g => g.Name == "A").Segments[0].ToolTip);
}
```

残りのテスト（名前，準備，確かめること）:

| テスト | 準備 | 確かめること |
|---|---|---|
| `Constructor_StartsOnTodayAndFollowsIt` | なし | `Date` が 2026-12-22，`IsFollowingToday` が true，`NextCommand.CanExecute(null)` が false |
| `RefreshAsync_NoSessions_ShowsZerosAndTheNoSessionsMessage` | セッションなしの `Loaded` | `TotalText` が「0 分」，`GamesPlayedText` が「0」，`LaunchesText` が「0 回」，`Message` が「この日の記録はありません．」 |
| `RefreshAsync_NoDatabase_ShowsTheNoDatabaseMessage` | `NoDatabase` | `Message` が「まだ記録がありません．記録係を動かすと，ここに出ます．」，行は空 |
| `RefreshAsync_VersionMismatch_ShowsTheVersionMessage` | `VersionMismatch` | `Message` が `viewer.day.version_mismatch` の文言，行は空 |
| `RefreshAsync_NoDatabaseThenLoaded_ShowsTheRows` | 1 回目 `NoDatabase`，2 回目 `Loaded` | 2 回目のあと，行が 2 つで `Message` が null |
| `RefreshAsync_FailedAfterLoaded_KeepsTheRowsAndSaysSo` | 1 回目 `Loaded`，2 回目 `Failed` | 行が 2 つのまま，`TotalText` もそのまま，`Message` が「読めませんでした．前に読めた内容を出しています．」 |
| `RefreshAsync_FailedFirst_ShowsCannotOpen` | `Failed` | 行は空，`Message` が「データベースを開けません．ログを確かめてください．」 |
| `GoPreviousAsync_MovesBackOneDayAndStopsFollowing` | — | `Date` が 12-21，`IsFollowingToday` が false，`NextCommand.CanExecute(null)` が true，`Calls` の最後が 12-21 |
| `GoNextAsync_OnToday_DoesNothing` | — | `Date` が 12-22 のまま，`Calls` が空 |
| `GoNextAsync_BackToToday_FollowsAgain` | 前の日へ行ってから次の日へ | `Date` が 12-22，`IsFollowingToday` が true |
| `GoTodayAsync_FromAPastDay_ReturnsToToday` | 前の日へ 2 回行ってから | `Date` が 12-22，`IsFollowingToday` が true |
| `TickAsync_FollowingToday_Reloads` | — | `Calls` が `[12-22]` |
| `TickAsync_LookingAtAPastDay_DoesNotReload` | 前の日へ行ったあと `Calls` を空にする | `Calls` が空のまま |
| `TickAsync_DateChangedWhileFollowing_MovesToTheNewToday` | 時計を 2 時間進める（12-23 の 1:00） | `Date` が 12-23，`DateText` が「2026-12-23（水）」，`Calls` の最後が 12-23 |
| `TickAsync_DateChangedWhileLookingAtAPastDay_StaysThere` | 前の日へ行ってから時計を 2 時間進める | `Date` が 12-21 のまま |
| `ActivatedAsync_LookingAtAPastDay_Reloads` | 前の日へ行ったあと `Calls` を空にする | `Calls` が `[12-21]` |
| `TickAsync_WhileALoadIsRunning_DoesNotStartAnother` | `OnLoad` を，合図があるまで待たせる | 待たせている間に `TickAsync` を 2 回呼んでも，`Calls` は 1 件のまま |
| `GoPreviousAsync_WhileALoadIsRunning_EndsUpShowingTheNewDay` | `OnLoad` を，1 回目だけ待たせる．結果は日付ごとに変える | 合図のあと，`Calls` が `[12-22, 12-21]` で，行は 12-21 の結果 |

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DayViewModelTests"` → Expected: ビルドエラー（`DayViewModel` がない）
- [ ] **Step 3: `DayViewModel` と行の型を実装する**（上の「決まり」のとおり）
- [ ] **Step 4: 通ることを確かめる** — 同じコマンド → Expected: すべて成功
- [ ] **Step 5: コミット** — `git commit -m "feat(viewer): 日の画面に出す値を作る部分を追加"`

---

### Task 9: テーマ，文言の引き方，帯の部品，日の画面

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Themes/Dark.xaml`，`Themes/ThemeLoader.cs`，`Localization/Texts.cs`，`Localization/TextExtension.cs`，`Day/TimelineTrack.cs`，`Day/DayView.xaml`，`Day/DayView.xaml.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/Sta.cs`，`ThemeLoaderTests.cs`，`TextExtensionTests.cs`，`TimelineTrackTests.cs`，`DayViewTests.cs`

**Interfaces:**
- Consumes: `DayViewModel`，`DayGameRowViewModel`，`DaySessionRowViewModel`，`TimelineSegment`（Task 8），文言のキー（Task 5）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer.Themes;

public static class ThemeLoader
{
    public const string Dark = "Dark";
    /// <summary>色の一覧（名前と値）を読み込む．</summary>
    public static ResourceDictionary Load(string name);
}

namespace YuukaDev.PlayLedger.Viewer.Localization;

/// <summary>画面が使う文言．起動時に 1 回入れる．既定は日本語．</summary>
public static class Texts
{
    public static Localizer Current { get; set; }
}

/// <summary>XAML から文言を引く．<c>{l:Text viewer.day.today}</c> と書く．</summary>
public sealed class TextExtension(string key) : MarkupExtension
{
    internal TextExtension(string key, Localizer text);   // （計画から足した．理由は，Texts.Current（プロセス全体のもの）を書き換えずに，ほかの言語の文言をテストで確かめるため）
}

namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>帯 1 行ぶんを描く部品．3 時間ごとの縦の線と，帯（角丸 3）を描く．色はテーマから引く．</summary>
public sealed class TimelineTrack : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty;      // IReadOnlyList<TimelineSegment>
    public static readonly DependencyProperty SeriesIndexProperty;   // int．帯の色は「Series{n+1}Brush」
    internal static Rect BarRect(double start, double end, double width, double height);
    internal static int SegmentAt(IReadOnlyList<TimelineSegment> segments, double x, double width);

    // ここから下は，計画から足した（理由は，ツールチップを部品が自分で持って開け閉めする作りにしたため．Task 9 の「ツールチップ」の説明を見る）
    internal static IReadOnlyList<string> ThemeBrushKeys { get; }    // 部品が名前でテーマから引く色の名前すべて（テストが，テーマにそろっているかを確かめる）
    internal static string? ToolTipTextAt(IReadOnlyList<TimelineSegment>? segments, double x, double width);   // x にある帯の文言．なければ null
    internal string? CurrentToolTipText { get; }                     // いまツールチップに出している文言．出していなければ null
    internal void UpdateToolTip(Point mouse);                        // マウスの位置の帯の文言を出す（帯の外では消す）
    internal void HideToolTip();                                     // ツールチップを消す
    internal void ApplyToolTipLook(ToolTip toolTip);                 // ツールチップの色（テーマの名前で引く）と字体を整える
}

public partial class DayView : UserControl;   // DataContext は DayViewModel
```

**色の名前と値**（`Themes/Dark.xaml`．設計書 5.5．どれも `SolidColorBrush`）

| キー | 値 | キー | 値 |
|---|---|---|---|
| `PlaneBrush` | `#0d0d0d` | `Series1Brush` | `#3987e5` |
| `SurfaceBrush` | `#1a1a19` | `Series2Brush` | `#d95926` |
| `NavBackgroundBrush` | `#141413` | `Series3Brush` | `#199e70` |
| `NavSelectedBrush` | `#2a2a28` | `Series4Brush` | `#c98500` |
| `InkBrush` | `#f0efec` | `Series5Brush` | `#d55181` |
| `Ink2Brush` | `#c3c2b7` | `Series6Brush` | `#008300` |
| `MutedBrush` | `#898781` | `Series7Brush` | `#9085e9` |
| `GridBrush` | `#2c2c2a` | `OtherBrush` | `#5a5955` |
| `AxisBrush` | `#383835` | | |

画面は，色を `{DynamicResource キー}` で参照する（色の値を XAML に直接書かない）．

**日の画面の中身**（上から．配置と大きさは設計書 5.2 と 5.5）

1. 操作の行: 「◀」（`PreviousCommand`．ツールチップは `viewer.day.previous`），`DateText`（16，太め），「▶」（`NextCommand`．`viewer.day.next`），「今日」（`TodayCommand`．文言は `viewer.day.today`）．
2. 数字の行: `TotalText`（34，太字），`viewer.day.games_played` と `GamesPlayedText`（ラベル 12，数字 18 太め），`viewer.day.launches` と `LaunchesText`．
3. `Message` が null でないときだけ，その文言（補助の色）．
4. 帯の表: 見出しの行（`viewer.day.column.game`，目盛りの数字 0・6・12・18・24 を 0%・25%・50%・75%・100% の位置に，`viewer.day.column.time`，`viewer.day.column.share`．どれも 11，補助の色）と，`Games` の各行（名前，`Tag` があれば札，`IsRunning` なら `viewer.day.running` の札，`TimelineTrack`，`TimeText`，`ShareText`）．列は，名前（幅は中身に合わせる．下限 190，名前そのものは 360 まで，帯の表とセッションの表で，見出しの行も各行も同じ幅）／帯は残り全部／時間 52／割合 44．360 を超える名前は末尾を省略し，名前にマウスを載せると全部が出る．札は省略されない位置（名前のすぐ右）に置く．（計画から変えた．理由は，名前の列を 190 に固定すると，26 文字ほどの名前が実機で見切れたため．設計書 5.2 と 5.5 も同じに直してある）
5. セッションの表: 見出し `viewer.day.sessions`，列の見出し（`viewer.day.column.game`，`.start`，`.end`，`.time_in_day`），`Sessions` の各行（`Name`，`StartText`，`EndText`，`TimeText`）．`IsStalled` の行は，終了の欄を補助の色にする．
6. 行が多いときは，画面の中身が縦にスクロールする．
7. 数字を出すところ（合計，時間，割合，時刻）は，桁がそろう書き方にする（`Typography.NumeralAlignment="Tabular"`）．

- [ ] **Step 1: 失敗するテストを書く**

`Sta.cs`: `public static void Run(Action body)`．STA のスレッドで `body` を動かし，30 秒で終わらなければ `TimeoutException`（一度上限に達したら，あとの `Run` は待たずに，動かさずに，すぐ `TimeoutException`．計画から変えた．理由は，呼び出しが 60 回あまりあり，止まったときに 1 回ずつ待つと，CI の 15 分で切られて，どのテストか残らないため），中で起きた例外はそのまま投げ直す（`tests/YuukaDev.PlayLedger.Recorder.Tests/RecorderApplicationContextTests.cs` の `OnUiThread` と同じ考え方．一時フォルダは作らない）．

```csharp
// ThemeLoaderTests: 画面が参照する名前がすべてあり，値が設計書のとおり
[Theory]
[InlineData("PlaneBrush", "#FF0D0D0D")]
[InlineData("SurfaceBrush", "#FF1A1A19")]
[InlineData("NavBackgroundBrush", "#FF141413")]
[InlineData("NavSelectedBrush", "#FF2A2A28")]
[InlineData("InkBrush", "#FFF0EFEC")]
[InlineData("Ink2Brush", "#FFC3C2B7")]
[InlineData("MutedBrush", "#FF898781")]
[InlineData("GridBrush", "#FF2C2C2A")]
[InlineData("AxisBrush", "#FF383835")]
[InlineData("Series1Brush", "#FF3987E5")]
[InlineData("Series2Brush", "#FFD95926")]
[InlineData("Series3Brush", "#FF199E70")]
[InlineData("Series4Brush", "#FFC98500")]
[InlineData("Series5Brush", "#FFD55181")]
[InlineData("Series6Brush", "#FF008300")]
[InlineData("Series7Brush", "#FF9085E9")]
[InlineData("OtherBrush", "#FF5A5955")]
public void Load_Dark_HasTheBrushWithTheDesignColor(string key, string color) =>
    Sta.Run(() => Assert.Equal(color, ((SolidColorBrush)ThemeLoader.Load(ThemeLoader.Dark)[key]).Color.ToString()));
```

```csharp
// TimelineTrackTests
[Theory]
[InlineData(0.5, 0.75, 200, 100)]      // ふつうの帯
[InlineData(0.5, 0.5001, 200, 3)]      // どんなに短くても幅 3 は描く
[InlineData(0.999, 1.0, 397, 3)]       // 右端では，はみ出さないように左へ寄せる
[InlineData(0.0, 1.0, 0, 400)]
public void BarRect_PlacesTheBarInsideTheTrack(double start, double end, double x, double width) =>
    Assert.Equal(new Rect(x, 2, width, 14), TimelineTrack.BarRect(start, end, 400, 18));

[Theory]
[InlineData(250, 0)]     // 1 本目（0.5〜0.75）の上
[InlineData(390, 1)]     // 2 本目（0.9〜1.0）の上
[InlineData(100, -1)]    // 帯のないところ
public void SegmentAt_FindsTheBarUnderTheMouse(double x, int expected) =>
    Assert.Equal(expected, TimelineTrack.SegmentAt([new(0.5, 0.75, "a"), new(0.9, 1.0, "b")], x, 400));
```

```csharp
// TextExtensionTests
[Fact]
public void ProvideValue_ReturnsTheTextOfTheCurrentLanguage() =>
    Assert.Equal("今日", new TextExtension("viewer.day.today").ProvideValue(null!));
```

```csharp
// DayViewTests: 実際に組み立てて並べる．XAML の誤り（存在しない名前，型の違い）は，ここで例外になる
[Fact]
public void Layout_WithRows_CreatesOneTrackPerGameAndDoesNotThrow() => Sta.Run(() =>
{
    var view = Build(TwentyGamesWithOneVeryLongName());   // Task 8 の FakeDayReportSource と DayViewModel で作り，RefreshAsync を待つ
    Assert.Equal(20, Descendants<TimelineTrack>(view).Count());
});

[Fact]
public void Layout_WithNoDatabase_ShowsTheMessageAndNoTracks() => Sta.Run(() =>
{
    var view = Build(new DayLoadResult.NoDatabase());
    Assert.Empty(Descendants<TimelineTrack>(view));
    Assert.Contains(Descendants<TextBlock>(view), t => t.Text == "まだ記録がありません．記録係を動かすと，ここに出ます．");
});
```

`Build(DayLoadResult result)` は，その結果を返す `FakeDayReportSource` と `DayViewModel` を作って `RefreshAsync` を待ち（`GetAwaiter().GetResult()`），`new DayView { DataContext = vm }` を作り，`view.Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark))`，`view.Measure(new Size(960, 700))`，`view.Arrange(new Rect(0, 0, 960, 700))`，`view.UpdateLayout()` の順に呼ぶ（ウィンドウは作らない）．`Descendants<T>` は `VisualTreeHelper` で子をたどる．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests` → Expected: ビルドエラー（型がない）
- [ ] **Step 3: 実装する**

決めること:
- `ThemeLoader.Load` は `Application.LoadComponent(new Uri($"/YuukaDev.PlayLedger.Viewer;component/Themes/{name}.xaml", UriKind.Relative))` で読む（`Application` のインスタンスがなくても読める形にする）．
- `TextExtension.ProvideValue` は `Texts.Current[key]` を返す（文言を指定して作ったときは，その文言から引く）．`Texts.Current` の既定は `Localizer.Load(Languages.Japanese)`．
- `TimelineTrack.BarRect`: 左端は `start × width`，幅は `(end − start) × width` と 3 の大きいほう．右端からはみ出すなら左へ寄せる．高さは 14 で，縦の中央（行の高さ 18 なら上から 2）．
- `TimelineTrack.SegmentAt`: `BarRect` に `x` が入っている帯の番号．重なっていれば後ろの帯．なければ -1．
- `TimelineTrack` の描き方（`OnRender`）: 縦の線を幅の 1/8 ごと（両端を含めて 9 本），`GridBrush` で幅 1．帯は `Series{(SeriesIndex % 7) + 1}Brush` を `TryFindResource` で引いて，角丸 3 で塗る．マウスが動いたら（`OnMouseMove`），`SegmentAt` で見つけた帯の文言（`TimelineSegment.ToolTip`）を，部品が自分で持つ `ToolTip` に出す（帯の外では消す）．高さは 18．（計画から変えた．理由は，`FrameworkElement.ToolTip` プロパティに入れる作りでは，WPF が，マウスの下の要素が変わったときにしか持ち主を探さず，1 行ぜんたいが 1 つの要素のこの部品では，帯のない所から入って横にずらして帯に載せても出ないため．そのため `ToolTip` プロパティには何も入れず，マウスの動き・外へ出たとき・部品が画面の木から外れたとき・帯の入れ替えで，自分で開け閉めする．レビュー 2 の直し）
- `DayView` は，上の「日の画面の中身」のとおり．

- [ ] **Step 4: 通ることと，警告 0 を確かめる**

Run: `dotnet build PlayLedger.slnx -c Release` → Expected: 警告 0，エラー 0
Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests` → Expected: すべて成功

- [ ] **Step 5: コミット** — `git commit -m "feat(viewer): ダークのテーマ，帯の部品，日の画面を追加"`

---

### Task 10: ウィンドウと，起動の配線

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/ShellViewModel.cs`，`MainWindow.xaml`，`MainWindow.xaml.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/App.xaml.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/ShellViewModelTests.cs`，`MainWindowTests.cs`

**Interfaces:**
- Consumes: `DayView`，`ThemeLoader`，`Texts`（Task 9），`DayViewModel`，`IRefreshable`（Task 8），`ObservableObject`，`ViewerArguments`，`ViewerStartup.LoadText`，`ViewerDefaults`，`DatabaseDayReportSource`（Task 7），`FileLog(directory, time, name)`（Task 6），`AppPaths.DatabasePath`，`AppPaths.LogDirectory`，`TrackerOptions.Default.SleepGap`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer;

/// <summary>ナビに並べる画面 1 つ．Title はナビに出す名前，ViewModel はその画面の裏側．</summary>
public sealed record ScreenEntry(string Title, object ViewModel);

/// <summary>枠の裏側．並べる画面と，いま選んでいる画面を持つ．</summary>
public sealed class ShellViewModel : ObservableObject
{
    public ShellViewModel(IReadOnlyList<ScreenEntry> screens);   // 1 つ以上．最初の 1 つを選んだ状態で始まる
    public IReadOnlyList<ScreenEntry> Screens { get; }
    public ScreenEntry Selected { get; set; }                   // 変わったら通知する
}

public partial class MainWindow : Window
{
    public MainWindow(ShellViewModel shell);
    public void BringToFront();
}
```

**ウィンドウ**（設計書 5.1）

- タイトルは「PlayLedger」．最初 1100×720，最小 860×520．`FontFamily` は `Meiryo UI`，`FontSize` は 13．背景は `PlaneBrush`．`DataContext` は `ShellViewModel`．
- 左にナビ（幅 132，背景 `NavBackgroundBrush`）．上に「PlayLedger」，その下に `Screens` を並べる（`ListBox`．出すのは `Title`．選んだものが `Selected` に入る．選択中の見た目: 背景 `NavSelectedBrush`，太字）．この計画で並ぶのは「日」の 1 つだけ．
- 右に，選んでいる画面の中身を出す（`ContentControl` の `Content` を `Selected.ViewModel` につなぐ．背景 `SurfaceBrush`）．`DayViewModel` には `DayView` を当てる（ウィンドウの `Resources` に，`DataType` が `DayViewModel` の `DataTemplate` を 1 つ置く）．あとの区切りで画面を足すときは，`ScreenEntry` と `DataTemplate` を 1 つずつ足す．
- 読み直し: 表示されたら，選んでいる画面が `IRefreshable` なら `RefreshAsync()` を 1 回呼び，`ViewerDefaults.RefreshInterval` ごとのタイマー（`DispatcherTimer`）で `TickAsync()` を呼ぶ．ウィンドウが前に出たら（`Activated`）`ActivatedAsync()` を呼ぶ．選ぶ画面が変わったら，新しい画面の `RefreshAsync()` を呼ぶ．閉じたらタイマーを止める．
- `BringToFront()`: 最小化していたら元に戻し，前に出す（`Activate()`．前に出ない環境に備えて，`Topmost` を true にしてから false に戻す）．

**起動**（`App.OnStartup`）

1. ログを用意する（`new FileLog(AppPaths.LogDirectory, TimeProvider.System, ViewerDefaults.LogName)`．`DeleteOld()` を呼ぶ）．
2. 予期しない例外を受ける（`DispatcherUnhandledException` と `AppDomain.CurrentDomain.UnhandledException`）．`fatal <例外>` をログに書き，`viewer.error.fatal` をメッセージで出して，終了コード 1 で終わる．（計画から変えた．終わり方は `FatalExit` に分けた．行うのは最初の呼び出しだけで，メッセージを出している間に届いた例外では，ログもメッセージも増やさない．戻るとプロセスが終わる受け口（`AppDomain.CurrentDomain.UnhandledException`）から届いたものだけ，1 行残す．PR #8 のレビューの指摘への対応）
3. 引数を読む（`ViewerArguments.Parse(e.Args)`）．正しくなければ `error invalid arguments: <引数>` をログに書いて，引数なしとして続ける．
4. データベースの場所は，`--database` があればそのファイル，なければ `AppPaths.DatabasePath`．
5. 文言を読む（`Texts.Current = ViewerStartup.LoadText(場所, log.Write)`）．
6. テーマを入れる（`Resources.MergedDictionaries.Add(ThemeLoader.Load(ThemeLoader.Dark))`）．
7. `DayViewModel` を作る（`new DatabaseDayReportSource(場所, TimeZoneInfo.Local, TrackerOptions.Default.SleepGap, log.Write)`，`new DisplayFormat(Texts.Current)`，`Texts.Current`，`TimeProvider.System`，`TimeZoneInfo.Local`）．
8. `ShellViewModel` を作る（`new ScreenEntry(Texts.Current["viewer.nav.day"], 日の DayViewModel)` の 1 つ）．
9. `MainWindow` を作って出す．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
// ShellViewModelTests
[Fact]
public void Constructor_SelectsTheFirstScreen()
{
    var first = new ScreenEntry("日", new object());
    var shell = new ShellViewModel([first, new ScreenEntry("週・月", new object())]);
    Assert.Same(first, shell.Selected);
    Assert.Equal(2, shell.Screens.Count);
}

[Fact]
public void Selected_Changed_RaisesPropertyChanged()
{
    var second = new ScreenEntry("週・月", new object());
    var shell = new ShellViewModel([new ScreenEntry("日", new object()), second]);
    var raised = new List<string?>();
    shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

    shell.Selected = second;

    Assert.Equal([nameof(ShellViewModel.Selected)], raised);
}

[Fact]
public void Constructor_NoScreens_Throws() => Assert.Throws<ArgumentException>(() => new ShellViewModel([]));
```

```csharp
// MainWindowTests: ウィンドウを作るだけ（出さない）．XAML の誤りは，ここで例外になる
[Fact]
public void Constructor_SetsTheFontTheSizeAndTheNavigation() => Sta.Run(() =>
{
    var shell = new ShellViewModel([new ScreenEntry("日", SampleDayViewModel())]);
    var window = new MainWindow(shell);

    Assert.Equal("PlayLedger", window.Title);
    Assert.Equal("Meiryo UI", window.FontFamily.Source);
    Assert.Equal(13, window.FontSize);
    Assert.Equal((1100.0, 720.0, 860.0, 520.0), (window.Width, window.Height, window.MinWidth, window.MinHeight));
    Assert.Same(shell, window.DataContext);
    var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
    Assert.Equal(1, navigation.Items.Count);
    Assert.NotNull(window.TryFindResource(new DataTemplateKey(typeof(DayViewModel))));   // 日の画面を当てる決まりがある
});
```

`LogicalDescendants<T>` は `LogicalTreeHelper` で子をたどる．`SampleDayViewModel()` は，Task 8 の `FakeDayReportSource` で作る．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ShellViewModelTests"` と `--filter-class "*MainWindowTests"` → Expected: ビルドエラー（`ShellViewModel` と `MainWindow` がない）
- [ ] **Step 3: `ShellViewModel`，`MainWindow`，`App.OnStartup` を実装する**（上のとおり）
- [ ] **Step 4: 通ることを確かめる** — 同じコマンド → Expected: すべて成功
- [ ] **Step 5: 手で動かして確かめる**

Run: `dotnet run --project src/YuukaDev.PlayLedger.Viewer -c Release`
Expected: ウィンドウが出て，今日の記録（なければ「この日の記録はありません．」か「まだ記録がありません．…」）が出る．「◀」「▶」「今日」で日が変わる．閉じると終わる．`%LOCALAPPDATA%\PlayLedger\logs` に `viewer-*.log` ができていないか，できていても `fatal` と `error` がない．

- [ ] **Step 6: コミット** — `git commit -m "feat(viewer): ウィンドウの枠と起動の配線を追加"`

---

### Task 11: 画面は 1 つだけ開く

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/SingleInstance.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/App.xaml.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/SingleInstanceTests.cs`

**Interfaces:**
- Consumes: `ViewerDefaults.InstanceName`，`ViewerArguments.DatabasePath`（Task 7），`MainWindow.BringToFront()`（Task 10）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer;

/// <summary>同じ名前で動いているのは 1 つだけにする．2 つ目は，先に動いているものへ合図して引き下がる．</summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>最初の 1 つなら，それを返す（あとから来た合図で <paramref name="activate"/> が呼ばれる）．すでに動いていれば，合図を送って null を返す．</summary>
    public static SingleInstance? TryAcquire(string name, Action activate);
    public void Dispose();
}
```

- [ ] **Step 1: 失敗するテストを書く**（名前は，テストごとに `"PlayLedgerTests." + Guid.NewGuid().ToString("N")`）

```csharp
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
    Assert.True(activated.Wait(TimeSpan.FromSeconds(10)));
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
    Assert.True(count.Wait(TimeSpan.FromSeconds(10)));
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
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*SingleInstanceTests"` → Expected: ビルドエラー（`SingleInstance` がない）
- [ ] **Step 3: 実装して，起動につなぐ**

決めること: 名前つきの `Mutex`（`Local\<name>`）を新しく作れたら最初の 1 つ．合図は名前つきの `EventWaitHandle`（`Local\<name>.Activate`，自動で戻る種類）で送る．最初の 1 つは，合図を待ち続け，来るたびに `activate` を呼ぶ（`Dispose` で待つのをやめ，両方を離す）．

`App.OnStartup` では，Task 10 の手順 3（引数を読む）のあとに入れる．`--database` を付けた起動は対象にしない（確認用のデータを，いつもの画面と並べて開けるようにする）．それ以外は `SingleInstance.TryAcquire(ViewerDefaults.InstanceName, …)` を呼び，null なら，ウィンドウを作らずに終了コード 0 で終わる．`activate` は，UI のスレッドで `MainWindow.BringToFront()` を呼ぶ（`Dispatcher.BeginInvoke`）．終了時に `Dispose` する．

- [ ] **Step 4: 通ることを確かめる** — 同じコマンド → Expected: すべて成功
- [ ] **Step 5: 手で動かして確かめる** — `dotnet run --project src/YuukaDev.PlayLedger.Viewer -c Release` を 2 回実行する → Expected: ウィンドウは 1 つのまま．2 回目は，開いているウィンドウが前に出て，すぐ終わる．
- [ ] **Step 6: 全体を確かめる**

Run: `dotnet build PlayLedger.slnx -c Release` → Expected: 警告 0
Run: `dotnet test --solution PlayLedger.slnx -c Release --no-build` → Expected: すべて成功
Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests -c Release --no-build --coverlet --coverlet-include "[YuukaDev.PlayLedger.Core]*" --coverlet-threshold 80 --coverlet-threshold-type line` → Expected: しきい値を通過

- [ ] **Step 7: コミット** — `git commit -m "feat(viewer): 画面を 1 つだけ開くようにする（2 つ目は，開いている画面を前に出して終わる）"`

---

### Task 12: 文書

**Files:**
- Modify: `README.md`，`docs/superpowers/specs/2026-12-22-playledger-design.md`，`docs/superpowers/plans/2026-12-22-playledger-roadmap.md`

- [ ] **Step 1: README を直す**

- 「主な機能」: できていること（記録係，日の画面）を書く．
- 「技術スタック」: 画面の行の「WPF（予定）」を「WPF」にする．
- 「記録係を動かす（画面ができるまでの手順）」: 見出しから「（画面ができるまでの手順）」を外す．publish の手順に，画面を同じ置き場所へ出す 1 行を足す（`dotnet publish src/YuukaDev.PlayLedger.Viewer -c Release -r win-x64 --self-contained false -o <同じ置き場所>`）．画面と記録係は同じフォルダに置くこと，同じ版にそろえることを書く．
- 「画面を開く」の節を足す: トレイのメニューの「画面を開く」から開く．2 回押しても 1 つ．読むだけで，記録は変えない．確認用の `--database <ファイル>`．
- 「記録係を入れ替える」: 手順 2 を，記録係と画面の両方を publish する形に直す．
- 表のコマンドは cmd の書き方のまま（ほかのシェルの書き方は，既存の表を使う）．個人のパスを書かない．

- [ ] **Step 2: 親の設計書を直す**（`docs/superpowers/specs/2026-12-22-playledger-design.md`）

- 11 章の表の「日」の行に，セッションごとの開始・終了の時刻の表を足す．
- 11 章の「日の画面」の略図のあとに，次を足す: 目盛りの数字は 0・6・12・18・24（縦の線は 3 時間ごと）／開いたままのセッションは，「最後に確認した時刻」が 90 秒より古ければ，そこで止めて描く／最初の区切りの設計は `2026-12-23-playledger-viewer-day-design.md`．
- 7 章の「画面」の説明に，最初の区切りの画面はデータベースを読み取り専用で開くことを足す．

- [ ] **Step 3: 順番表を直す**（`docs/superpowers/plans/2026-12-22-playledger-roadmap.md`）

- 計画 2 の「状態」を，「区切り 1（画面の土台と日の画面）: `2026-12-23-playledger-plan2a-viewer-day.md`．残りの 6 画面は未計画」にする．
- 「計画 2 と 3 をいま書かない理由」の段落に，計画 2 の最初の区切りだけを前倒しにした理由（通しの確認を画面で行うため．待つ理由だった型と名前は，実物ができたので満たしている）を 1 文で足す．

- [ ] **Step 4: コミット** — `git commit -m "docs: 画面の入れ方と開き方，日の画面の決まり，計画 2 の区切りを追記"`

---

### Task 13: 実機で確かめる

**ユーザーに操作してもらう作業が入る．実機の記録係を止めて入れ替えるので，始める前にユーザーに断る．** ゲームが動いていないときに行う．

- [ ] **Step 1: 記録係と画面を，同じ版に入れ替える**

1. トレイのメニューの「記録を止めて終了」で記録係を止める．
2. 記録係と画面を，動いている記録係と同じ置き場所へ入れる（README の手順．記録係は，自分のフォルダの画面の exe を探す．別の場所へ入れると，トレイの「画面を開く」が選べないままになる）．
3. 記録係を引数なしで起動する（止めた状態が解ける）．
4. ログに `recorder started` があり，`fatal` と `error` がないことを見る．

- [ ] **Step 2: 画面を確かめる**

| 確かめること | 期待 |
|---|---|
| トレイの「画面を開く」を押す | 画面が出る．今日の記録が出る |
| もう一度「画面を開く」を押す | 画面は 1 つのまま．前に出る |
| ゲームを起動する | 5 秒ほどで行が増え，「起動中」の札が付き，帯が伸びていく．セッションの表の終了は「→ いま」 |
| ゲームを終える | 帯が止まり，終了に時刻が入る．Steam のゲームなら，Steam 側の「最後に遊んだ時刻」と比べる |
| 「◀」で前の日へ | 前の日の記録が出る．「▶」は今日で止まる |
| 画面を開いたまま，記録係の動きを見る | 記録が遅れたり止まったりしない（ログに `error`，`health: recording is failing` がない） |
| 起動の通し: 画面を，トレイからではなく，直接起動する | 起動の手順（ログ，二重起動の確認，文言，テーマ，日の画面，ウィンドウ）が最後まで通り，画面が出る．画面のログ（`viewer-yyyyMMdd.log`）に `fatal` と `error` がない |
| 2 つ目の起動: 画面を開いたまま，画面の exe をもう一度起動する | 新しいウィンドウは出ない．終了コードは 0．開いている画面が前に出る |
| 前に出す動き: 別のアプリを前にして（最小化していても），「画面を開く」を押す | 画面が前に出て，フォーカスを取る（タスクバーが点滅するだけで終わらない）．最小化していれば元に戻り，最前面のままにならない |
| 予期しない例外 | メッセージが 1 回だけ出て，終了コードが 1，ログに `fatal` が残る（起こす方法がなければ，コードを読んで済ませ，PR にそう書く） |
| 帯のツールチップ: 帯のない所から入り，横にずらして帯に載せる．動かす．隣の帯へ移る．帯の外へ出る | 載せると出る．動かすとついてくる．隣の帯で文言が切り替わる．帯の外で消える |
| 帯のツールチップ: 今日を見たまま 5〜10 秒待つ．Alt+Tab で別のアプリへ移る | 取り残されたツールチップが出ない．ほかのアプリの上に残らない |
| 札の位置: 札（Steam，機種，「起動中」） | 名前のすぐ右にあり，名前と重ならない．長い名前（360 を超える）は末尾が省略され，名前にマウスを載せると全部が出る |
| 文字の見え方: 13 の大きさの日本語（Meiryo UI） | 数字・札・目盛りが読める．数字の桁がそろっている．欠けや詰まりがない |
| 5 秒ごとの作り直し: 今日を見ている間（5 秒ごとに行を作り直している） | 帯の上でマウスを 10 秒以上動かさなくても，ツールチップが消えたままにならない（一瞬の瞬きは許す）．行が多いとき，スクロールの位置が先頭に戻らない |

- [ ] **Step 3: 確認用のデータで，途切れたセッションの表示を確かめる**

本物のデータベースの写しを一時フォルダに作り（`sqlite3 -readonly <本物> ".backup <写し>"`），写しに，開いたままで「最後に確認した時刻」が古いセッションを 1 件足す．画面を `--database <写し>` で起動する．
Expected: その行の終了が「→ 最後に確認 HH:mm:ss」で，帯がその時刻で止まっている．「起動中」の札は付かない．本物のデータベースは変わらない．

- [ ] **Step 4: 通しの確認**（計画 1 の Task 16 の Step 1）

1 日使い，画面の日の表示（開始，終了，合計）が実際と合っているかを確かめる．食い違いは issue にする．合っていたら，順番表の計画 1 の状態を「完了」にする（計画 1 の Task 16 の Step 4）．

- [ ] **Step 5: PR を出す**（公開の操作．ユーザーに断ってから）— `dev` 向け．データと並行処理に関わる変更なので，Copilot レビューを 1 回依頼する．
