# PlayLedger 計画 1: 記録の土台 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** ゲーム（Steam・監視フォルダ・登録したエミュレータ）を起動すると，常駐する記録係が開始と終了を SQLite に記録し，落ちても 1 分以内に戻って記録をつなぐところまでを作る．

**Architecture:** 判断はすべて共通ライブラリ `Core`（WPF にも Windows 専用 API にも依存しない）に置き，テストを先に書いて作る．Windows からの取得（プロセス一覧・ウィンドウタイトル・レジストリ・タスクスケジューラ）は `Platform.Windows` に閉じ込め，`Core` のインターフェースを実装する．記録係 `Recorder` はこの 2 つを組み合わせるだけの薄い常駐アプリにする．

**Tech Stack:** C# / .NET 11（`net11.0`，`net11.0-windows`），Microsoft.Data.Sqlite，Windows Forms（トレイアイコンのみ），xUnit v3，coverlet，Microsoft.Extensions.TimeProvider.Testing．

**Spec:** `docs/superpowers/specs/2026-12-22-playledger-design.md`（以下「設計書」）．全体の順番は `docs/superpowers/plans/2026-12-22-playledger-roadmap.md`．

## Global Constraints

- namespace は `YuukaDev.PlayLedger.*`．リポジトリは `C:\dev\repo\public\PlayLedger`，public，ライセンスは GPLv3．
- 依存ライブラリは GPLv3 と両立するライセンス（MIT，Apache-2.0，BSD）に限る．FluentAssertions は使わない（v8 から商用ライセンス）．検証は xUnit の `Assert` で書く．
- `Core` は `net11.0`．WPF，Windows Forms，`Microsoft.Win32`，P/Invoke を参照しない．
- ゲームのプロセスに対して行うのは，一覧の取得とウィンドウタイトルの読み取りだけ．注入・メモリの読み取り・フック・サスペンドはしない．
- 管理者権限なしで動くこと．
- 記録は自動では消さない．この計画には削除の処理を入れない．
- 時刻は UTC で保存する（SQLite には Unix ミリ秒の INTEGER）．
- コード内のコメントと docstring は日本語．句読点は「，」「．」．
- 文言（トレイのメニューなど）はコードに直接書かず，`Core` の言語ファイルから引く．フォントは Meiryo UI．
- 既定値（設計書の値）: 見張りの間隔 5 秒，「最後に確認した時刻」の書き込み間隔 30 秒，同じゲームをつなぐ間隔 60 秒，スリープとみなす間隔 90 秒，復帰のための起動の試行 1 分ごと．
- コミットメッセージは日本語で `<型>(スコープ): タイトル`．`Co-Authored-By` などの付記は入れない．PR と issue にも生成ツールの付記を入れない．
- ブランチ: `main` ← `dev` ← `feature/*`．Task 1 は chore なので issue なしで `main` と `dev` を作る．Task 2 以降は着手時に issue を 1 件作り，`feature/<issue 番号>-<短い名前>` を `dev` から切り，PR は `dev` 向けに出す．完了したら issue に PR 番号を書いて閉じる．
- `.claude/`，`.superpowers/`，`reference/`（Steam のスクリーンショット）はコミットしない．

## Review Focus

設計書が暗に求めているが，放っておくとどのテストも踏まない入力．各行のテストは担当 Task に入れてある．

1. **時計が巻き戻る**（時刻の手動変更・同期）: 終了が開始より前のセッションを書かない．→ Task 3，Task 9
2. **データベースが一時的にロックされている**（画面がインポート中など）: 記録係は落ちず，次の周期でやり直す．→ Task 13
3. **パスの揺れ**（大文字小文字，末尾の `\`，`/` 区切り，監視フォルダがドライブ直下，名前が前方一致するだけの別フォルダ）: 同じ場所は同じ判定になり，別の場所を巻き込まない．→ Task 6
4. **タイトルや自作パターンの癖**（ゲーム名に `|` や括弧が入る，全角括弧，壊れた正規表現，終わらない正規表現）: 誤った名前で記録せず，記録係を止めない．→ Task 7
5. **Steam が入っていない・VDF が壊れている**: Steam 抜きで動き続ける．→ Task 5，Task 13

## File Structure

```
PlayLedger.slnx
Directory.Build.props                  共通のビルド設定
.gitignore  LICENSE  README.md
.github/workflows/ci.yml
src/YuukaDev.PlayLedger.Core/
  AppPaths.cs                          データの置き場所
  Games/GameKind.cs GameKey.cs Game.cs
  Sessions/Session.cs SessionTracker.cs TrackerOptions.cs SessionChange.cs
  Storage/PlayLedgerDatabase.cs GameRepository.cs SessionRepository.cs SettingsRepository.cs
  Settings/RecorderSettings.cs EmulatorKind.cs EmulatorRegistration.cs EmulatorPresets.cs
  Steam/VdfNode.cs VdfParser.cs SteamApp.cs SteamLibraryIndex.cs SteamDefaults.cs
  Detection/ProcessInfo.cs IProcessSource.cs IWindowTitleSource.cs Classification.cs
            ProcessClassifier.cs EmulatorTitleParser.cs ActiveGame.cs ActiveGameResolver.cs
  Recording/RecordingService.cs RecorderDefaults.cs
  Lifecycle/StopMarker.cs
  Localization/Languages.cs Localizer.cs Strings/ja.json ja-kansai.json en.json ja-inmu.json
src/YuukaDev.PlayLedger.Platform.Windows/
  Win32ProcessSource.cs Win32WindowTitleSource.cs SteamPathLocator.cs LogonSession.cs
  AutostartRegistrar.cs NativeMethods.cs
src/YuukaDev.PlayLedger.Recorder/
  Program.cs RecorderApplicationContext.cs FileLog.cs WindowDump.cs
tests/YuukaDev.PlayLedger.Core.Tests/            Core の各クラスに 1 ファイルずつ + TestDb.cs
tests/YuukaDev.PlayLedger.Platform.Windows.Tests/
docs/spike/2026-12-emulator-titles.md  2026-12-autostart.md
```

---

### Task 1: リポジトリとソリューションの土台

**Files:**
- Create: `.gitignore`，`LICENSE`，`README.md`，`Directory.Build.props`，`PlayLedger.slnx`，`.github/workflows/ci.yml`
- Create: 上の 5 プロジェクトの `.csproj`，`tests/YuukaDev.PlayLedger.Core.Tests/SmokeTests.cs`

**Interfaces:**
- Produces: `dotnet build` と `dotnet test` が通るソリューション．プロジェクト参照は `Platform.Windows → Core`，`Recorder → Core, Platform.Windows`，各テスト → 対象プロジェクト．

- [ ] **Step 1: `git init` して `.gitignore` を置く**

`dotnet new gitignore` の内容に，次の 3 行を足す．

```
.claude/
.superpowers/
reference/
```

- [ ] **Step 2: `LICENSE` に GPLv3 の全文を置く**

`gh api licenses/gpl-3.0 --jq .body > LICENSE`

- [ ] **Step 3: `Directory.Build.props` を書く**

```xml
<Project>
  <PropertyGroup>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <Authors>YuukaDev</Authors>
    <PackageLicenseExpression>GPL-3.0-only</PackageLicenseExpression>
  </PropertyGroup>
</Project>
```

- [ ] **Step 4: ソリューションとプロジェクトを作る**

| プロジェクト | 種類 | TargetFramework | 追加設定 |
|---|---|---|---|
| `Core` | classlib | `net11.0` | `Localization/Strings/*.json` を `EmbeddedResource` にする |
| `Platform.Windows` | classlib | `net11.0-windows` | `AllowUnsafeBlocks` は使わない |
| `Recorder` | winexe | `net11.0-windows` | `UseWindowsForms=true`，`ApplicationHighDpiMode=PerMonitorV2` |
| `Core.Tests` | xunit | `net11.0` | `xunit.v3`，`xunit.runner.visualstudio`，`Microsoft.NET.Test.Sdk`，`coverlet.msbuild`，`Microsoft.Extensions.TimeProvider.Testing` |
| `Platform.Windows.Tests` | xunit | `net11.0-windows` | 同上（`TimeProvider.Testing` は不要） |

パッケージは最新の安定版を使う．`Core` には `Microsoft.Data.Sqlite` を入れる．

- [ ] **Step 5: 動作確認用のテストを 1 つ書く**

```csharp
public class SmokeTests
{
    [Fact]
    public void CoreAssembly_HasExpectedNamespace() =>
        Assert.Equal("YuukaDev.PlayLedger.Core", typeof(YuukaDev.PlayLedger.Core.AppPaths).Namespace);
}
```

`AppPaths` は空の `public static class` として置く（中身は Task 2）．

- [ ] **Step 6: ビルドとテストを通す**

Run: `dotnet build PlayLedger.slnx -c Release` → Expected: 警告 0，エラー 0
Run: `dotnet test PlayLedger.slnx -c Release` → Expected: 1 件成功

- [ ] **Step 7: CI を置く**

`.github/workflows/ci.yml`: `push` と `pull_request`（`main`，`dev`）で起動．`runs-on: windows-latest`，`actions/setup-dotnet` で `11.0.x`，`dotnet build -c Release`，`dotnet test -c Release --no-build`．

- [ ] **Step 8: README を置く**

ユーザーの README テンプレート（`~/.claude/CLAUDE.md` の「Raadme Template」）に沿って書く．この時点では「概要」「技術スタック」「はじめ方（ビルドとテスト）」「ライセンス」だけ埋め，スクリーンショットとデモの節は「画面ができてから追加」と書く．バッジの URL の所有者は `gh api user --jq .login` の値を使う（テンプレートの `yuuka_overdose` ではなく，実際のログイン名）．

- [ ] **Step 9: 最初のコミットと `dev` ブランチ**

```bash
git add -A
git commit -m "chore(repo): ソリューションと CI の土台を作成"
git branch -M main
git switch -c dev
```

- [ ] **Step 10: GitHub に public リポジトリを作る（ユーザーの確認を取ってから）**

外に公開する操作なので，実行前にユーザーへ「`gh repo create PlayLedger --public --source . --push` を実行してよいか」を聞く．承認後に実行し，`main` と `dev` を push する．CI が緑になることを `gh run watch` で確かめる．

---

### Task 2: データの置き場所とデータベース

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/AppPaths.cs`，`Storage/PlayLedgerDatabase.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/TestDb.cs`，`Storage/PlayLedgerDatabaseTests.cs`

**Interfaces:**
- Produces:
  - `static class AppPaths { static string DataDirectory; static string DatabasePath; static string LogDirectory; static string StopMarkerPath; }`
    値はそれぞれ `%LOCALAPPDATA%\PlayLedger`，`…\playledger.db`，`…\logs`，`…\stopped-at.txt`（`Environment.SpecialFolder.LocalApplicationData` から組み立てる）．
  - `sealed class PlayLedgerDatabase : IDisposable { const int SchemaVersion = 1; static PlayLedgerDatabase Open(string path); SqliteConnection Connection { get; } }`
  - テスト用 `sealed class TestDb : IDisposable { PlayLedgerDatabase Db; string Path; static TestDb Create(); }`（一時フォルダにファイルを作り，`Dispose` で消す）

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class PlayLedgerDatabaseTests
{
    [Fact]
    public void Open_NewFile_CreatesSchemaVersion1()
    {
        using var t = TestDb.Create();
        Assert.Equal(1L, Scalar(t.Db, "PRAGMA user_version"));
        Assert.Equal(3L, Scalar(t.Db, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('games','sessions','settings')"));
    }

    [Fact]
    public void Open_UsesWalAndBusyTimeout()
    {
        using var t = TestDb.Create();
        Assert.Equal("wal", (string)ScalarObj(t.Db, "PRAGMA journal_mode"));
        Assert.Equal(5000L, Scalar(t.Db, "PRAGMA busy_timeout"));
        Assert.Equal(1L, Scalar(t.Db, "PRAGMA foreign_keys"));
    }

    [Fact]
    public void Open_ExistingFile_KeepsData()
    {
        using var t = TestDb.Create();
        Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('k','v',0)");
        t.Db.Dispose();
        using var again = PlayLedgerDatabase.Open(t.Path);
        Assert.Equal(1L, Scalar(again, "SELECT count(*) FROM settings"));
    }

    [Fact]
    public void Open_CreatesMissingDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "nested");
        using var db = PlayLedgerDatabase.Open(Path.Combine(dir, "x.db"));
        Assert.True(Directory.Exists(dir));
    }
}
```

`Scalar`／`ScalarObj`／`Exec` はテストクラス内の小さな補助関数として書く．

- [ ] **Step 2: 失敗を確かめる**

Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~PlayLedgerDatabaseTests"` → Expected: コンパイルエラー（`PlayLedgerDatabase` がない）

- [ ] **Step 3: `AppPaths` と `PlayLedgerDatabase.Open` を実装する**

`Open` は，フォルダの作成 → 接続 → `PRAGMA journal_mode=WAL; busy_timeout=5000; foreign_keys=ON` → `user_version` が 0 なら下のスキーマを 1 つのトランザクションで作って `user_version=1` にする．`user_version` が `SchemaVersion` より大きいときは `InvalidOperationException`（新しい版のデータを古い版で開かない）．

```sql
CREATE TABLE games(
  id INTEGER PRIMARY KEY,
  kind INTEGER NOT NULL,
  key TEXT NOT NULL COLLATE NOCASE,
  display_name TEXT NOT NULL,
  platform TEXT,
  ignored INTEGER NOT NULL DEFAULT 0,
  merged_into_id INTEGER REFERENCES games(id),
  cover_path TEXT,
  created_utc_ms INTEGER NOT NULL,
  UNIQUE(kind, key));
CREATE TABLE sessions(
  id INTEGER PRIMARY KEY,
  game_id INTEGER NOT NULL REFERENCES games(id),
  start_utc_ms INTEGER NOT NULL,
  end_utc_ms INTEGER,
  last_seen_utc_ms INTEGER NOT NULL,
  origin INTEGER NOT NULL DEFAULT 0);
CREATE INDEX ix_sessions_game_start ON sessions(game_id, start_utc_ms);
CREATE INDEX ix_sessions_start ON sessions(start_utc_ms);
CREATE INDEX ix_sessions_open ON sessions(end_utc_ms) WHERE end_utc_ms IS NULL;
CREATE TABLE settings(
  key TEXT PRIMARY KEY,
  value TEXT NOT NULL,
  updated_utc_ms INTEGER NOT NULL);
```

- [ ] **Step 4: 成功を確かめる**

Run: 同じコマンド → Expected: 4 件成功

- [ ] **Step 5: コミット**

`git commit -m "feat(core): データベースの作成と置き場所を追加"`

---

### Task 3: ゲームとセッションの読み書き

**Files:**
- Create: `Games/GameKind.cs`，`Games/GameKey.cs`，`Games/Game.cs`，`Sessions/Session.cs`，`Storage/GameRepository.cs`，`Storage/SessionRepository.cs`
- Test: `Storage/GameRepositoryTests.cs`，`Storage/SessionRepositoryTests.cs`

**Interfaces:**
- Consumes: `PlayLedgerDatabase`，`TestDb`
- Produces:

```csharp
public enum GameKind { Steam = 0, Folder = 1, Emulator = 2 }
public readonly record struct GameKey(GameKind Kind, string Value);
public sealed record Game(long Id, GameKey Key, string DisplayName, string? Platform, bool Ignored, long? MergedIntoId, string? CoverPath);
public enum SessionOrigin { Recorded = 0, Manual = 1 }
public sealed record Session(long Id, long GameId, DateTimeOffset StartUtc, DateTimeOffset? EndUtc, DateTimeOffset LastSeenUtc, SessionOrigin Origin);

public sealed class GameRepository(PlayLedgerDatabase db)
{
    public Game GetOrCreate(GameKey key, string displayName, string? platform, DateTimeOffset nowUtc);
    public Game? Find(long id);
    public Game Resolve(Game game);          // 統合先をたどった先を返す
    public void SetIgnored(long id, bool ignored);
    public void SetMergedInto(long id, long? targetId);
}
public sealed class SessionRepository(PlayLedgerDatabase db)
{
    public IReadOnlyList<Session> GetOpen();
    public Session? GetLastClosed(long gameId);
    public Session Insert(long gameId, DateTimeOffset startUtc, DateTimeOffset lastSeenUtc, SessionOrigin origin);
    public void UpdateLastSeen(long sessionId, DateTimeOffset lastSeenUtc);
    public void Close(long sessionId, DateTimeOffset endUtc);
    public void Reopen(long sessionId, DateTimeOffset lastSeenUtc);
}
```

- [ ] **Step 1: 失敗するテストを書く**

時刻の補助関数 `static DateTimeOffset T(string hms) => DateTimeOffset.Parse($"2026-12-22T{hms}Z");` を `TestDb.cs` に置く．

```csharp
public class GameRepositoryTests
{
    static readonly GameKey Key = new(GameKind.Steam, "1062090");

    [Fact] public void GetOrCreate_SameKey_ReturnsSameGame()
    { using var t = TestDb.Create(); var r = new GameRepository(t.Db);
      var a = r.GetOrCreate(Key, "Timberborn", null, T("10:00:00"));
      var b = r.GetOrCreate(Key, "Timberborn", null, T("11:00:00"));
      Assert.Equal(a.Id, b.Id); }

    [Fact] public void GetOrCreate_ExistingGame_KeepsDisplayName()   // 手動で付け替えた名前を自動記録が上書きしない
    { using var t = TestDb.Create(); var r = new GameRepository(t.Db);
      r.GetOrCreate(Key, "手で付けた名前", null, T("10:00:00"));
      Assert.Equal("手で付けた名前", r.GetOrCreate(Key, "Timberborn", null, T("11:00:00")).DisplayName); }

    [Fact] public void GetOrCreate_KeyDiffersOnlyByCase_IsSameGame()
    { using var t = TestDb.Create(); var r = new GameRepository(t.Db);
      var a = r.GetOrCreate(new(GameKind.Folder, "Foo"), "Foo", null, T("10:00:00"));
      Assert.Equal(a.Id, r.GetOrCreate(new(GameKind.Folder, "FOO"), "FOO", null, T("10:00:00")).Id); }

    [Fact] public void GetOrCreate_SameValueDifferentKind_IsDifferentGame()
    { using var t = TestDb.Create(); var r = new GameRepository(t.Db);
      var a = r.GetOrCreate(new(GameKind.Folder, "X"), "X", null, T("10:00:00"));
      Assert.NotEqual(a.Id, r.GetOrCreate(new(GameKind.Steam, "X"), "X", null, T("10:00:00")).Id); }

    [Fact] public void Resolve_MergedGame_ReturnsTarget()
    { using var t = TestDb.Create(); var r = new GameRepository(t.Db);
      var a = r.GetOrCreate(new(GameKind.Folder, "A"), "A", null, T("10:00:00"));
      var b = r.GetOrCreate(new(GameKind.Folder, "B"), "B", null, T("10:00:00"));
      r.SetMergedInto(a.Id, b.Id);
      Assert.Equal(b.Id, r.Resolve(r.Find(a.Id)!).Id); }

    [Fact] public void Resolve_CyclicMerge_StopsWithoutHanging()
    { using var t = TestDb.Create(); var r = new GameRepository(t.Db);
      var a = r.GetOrCreate(new(GameKind.Folder, "A"), "A", null, T("10:00:00"));
      var b = r.GetOrCreate(new(GameKind.Folder, "B"), "B", null, T("10:00:00"));
      r.SetMergedInto(a.Id, b.Id); r.SetMergedInto(b.Id, a.Id);
      Assert.NotNull(r.Resolve(r.Find(a.Id)!)); }
}

public class SessionRepositoryTests
{
    [Fact] public void Insert_ThenGetOpen_ReturnsIt()
    { using var t = TestDb.Create(); var (g, s) = Repos(t);
      var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
      var open = Assert.Single(s.GetOpen());
      Assert.Equal(x.Id, open.Id); Assert.Null(open.EndUtc); Assert.Equal(T("10:00:00"), open.StartUtc); }

    [Fact] public void Close_RemovesFromOpen_AndSetsEnd()
    { using var t = TestDb.Create(); var (g, s) = Repos(t);
      var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
      s.Close(x.Id, T("11:30:00"));
      Assert.Empty(s.GetOpen()); Assert.Equal(T("11:30:00"), s.GetLastClosed(g.Id)!.EndUtc); }

    [Fact] public void Close_EndBeforeStart_ClampsToStart()          // Review Focus 1
    { using var t = TestDb.Create(); var (g, s) = Repos(t);
      var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
      s.Close(x.Id, T("09:00:00"));
      Assert.Equal(T("10:00:00"), s.GetLastClosed(g.Id)!.EndUtc); }

    [Fact] public void UpdateLastSeen_NeverMovesBackward()           // Review Focus 1
    { using var t = TestDb.Create(); var (g, s) = Repos(t);
      var x = s.Insert(g.Id, T("10:00:00"), T("10:05:00"), SessionOrigin.Recorded);
      s.UpdateLastSeen(x.Id, T("10:01:00"));
      Assert.Equal(T("10:05:00"), s.GetOpen().Single().LastSeenUtc); }

    [Fact] public void Reopen_ClearsEnd()
    { using var t = TestDb.Create(); var (g, s) = Repos(t);
      var x = s.Insert(g.Id, T("10:00:00"), T("10:00:05"), SessionOrigin.Recorded);
      s.Close(x.Id, T("10:30:00")); s.Reopen(x.Id, T("10:30:40"));
      var open = Assert.Single(s.GetOpen()); Assert.Null(open.EndUtc); Assert.Equal(T("10:30:40"), open.LastSeenUtc); }

    [Fact] public void GetLastClosed_ReturnsLatestByEnd()
    { using var t = TestDb.Create(); var (g, s) = Repos(t);
      s.Close(s.Insert(g.Id, T("08:00:00"), T("08:00:00"), SessionOrigin.Recorded).Id, T("09:00:00"));
      s.Close(s.Insert(g.Id, T("10:00:00"), T("10:00:00"), SessionOrigin.Recorded).Id, T("11:00:00"));
      Assert.Equal(T("11:00:00"), s.GetLastClosed(g.Id)!.EndUtc); }
}
```

`Repos(t)` は `GameRepository` でゲームを 1 つ作り，`(Game, SessionRepository)` を返す補助関数．

- [ ] **Step 2: 失敗を確かめる**

Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~RepositoryTests"` → Expected: コンパイルエラー

- [ ] **Step 3: 型と 2 つのリポジトリを実装する**

`Resolve` は `MergedIntoId` を最大 8 段たどり，それ以上は打ち切ってその時点のゲームを返す．`Close` は `end < start` のとき `start` を書く．`UpdateLastSeen` は `max(現在の値, 引数)` を書く．

- [ ] **Step 4: 成功を確かめる**

Run: 同じコマンド → Expected: 12 件成功

- [ ] **Step 5: コミット**

`git commit -m "feat(core): ゲームとセッションの読み書きを追加"`

---

### Task 4: 設定とエミュレータのプリセット

**Files:**
- Create: `Settings/EmulatorKind.cs`，`EmulatorRegistration.cs`，`RecorderSettings.cs`，`EmulatorPresets.cs`，`Storage/SettingsRepository.cs`
- Test: `Settings/EmulatorPresetsTests.cs`，`Storage/SettingsRepositoryTests.cs`

**Interfaces:**
- Produces:

```csharp
public sealed record EmulatorKind(string Id, string DisplayName, string Platform, string TitlePattern);
public sealed record EmulatorRegistration(string ExePath, string KindId);
public sealed record RecorderSettings(
    IReadOnlyList<string> WatchFolders,
    IReadOnlyList<string> ExcludedFolders,
    IReadOnlyList<string> ExcludedExePatterns,
    IReadOnlyList<EmulatorRegistration> Emulators,
    IReadOnlyList<EmulatorKind> CustomEmulatorKinds)
{
    public static RecorderSettings Default { get; }
    public EmulatorKind? FindKind(string kindId);   // プリセット → 自作の順に探す
}
public static class EmulatorPresets { public static IReadOnlyList<EmulatorKind> All { get; } }
public sealed class SettingsRepository(PlayLedgerDatabase db)
{
    public RecorderSettings LoadRecorderSettings();
    public void SaveRecorderSettings(RecorderSettings settings, DateTimeOffset nowUtc);
    public long GetRevision();
    public string GetLanguage();
    public void SetLanguage(string languageId, DateTimeOffset nowUtc);
}
```

- `RecorderSettings.Default`: フォルダとエミュレータは空．`ExcludedExePatterns` は `unins*.exe`，`*Updater*.exe`，`UnityCrashHandler*.exe`，`CrashReport*.exe`，`DolphinTool.exe`，`DSPTool.exe`．
- `EmulatorPresets.All`（設計書 9 章．パターンは Task 12 で実物に合わせて直す）:

```csharp
new("desmume",  "DeSmuME",            "DS",      @"^DeSmuME[^|]*\|\s*(?<title>.+?)\s*$"),
new("dolphin",  "Dolphin",            "Wii・GC", @"^Dolphin\b.*\|\s*(?<title>[^|]+?)\s*[（(](?<id>[A-Z0-9]{6})[)）]\s*$"),
new("pcsx2-qt", "PCSX2（Qt 版）",     "PS2",     @"^(?!PCSX2\b)(?<title>.+?)\s*$"),
new("ppsspp",   "PPSSPP",             "PSP",     @"^PPSSPP.*? - (?<id>[A-Z]{4}\d{5})\s*:\s*(?<title>.+?)\s*$"),
new("vbam",     "VisualBoyAdvance-M", "GBA",     @"^(?<title>.+?) - VisualBoyAdvance-M\b.*$"),
new("rpcs3",    "RPCS3",              "PS3",     @"\|\s*(?<title>[^|]+?)\s*[\[（(](?<id>[A-Z]{4}\d{5})[\]）)]\s*$"),
```

- 保存の形: `settings` 表の `recorder` キーに JSON，`revision` キーに整数，`ui.language` キーに言語 ID．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class EmulatorPresetsTests
{
    [Fact] public void All_HasSixKindsWithUniqueIds()
    { Assert.Equal(new[] { "desmume", "dolphin", "pcsx2-qt", "ppsspp", "vbam", "rpcs3" }, EmulatorPresets.All.Select(k => k.Id)); }

    [Fact] public void All_PatternsCompileAndHaveTitleGroup()
    { foreach (var k in EmulatorPresets.All)
        Assert.Contains("title", new Regex(k.TitlePattern).GetGroupNames()); }
}

public class SettingsRepositoryTests
{
    [Fact] public void Load_Empty_ReturnsDefault()
    { using var t = TestDb.Create();
      var s = new SettingsRepository(t.Db).LoadRecorderSettings();
      Assert.Empty(s.WatchFolders); Assert.Equal(6, s.ExcludedExePatterns.Count); }

    [Fact] public void SaveThenLoad_RoundTrips()
    { using var t = TestDb.Create(); var r = new SettingsRepository(t.Db);
      var s = RecorderSettings.Default with {
          WatchFolders = [@"E:\Games"], ExcludedFolders = [@"E:\Games\_notGame"],
          Emulators = [new(@"E:\Games\PCSX2\pcsx2-qt.exe", "pcsx2-qt")],
          CustomEmulatorKinds = [new("fceux", "FCEUX", "FC", "^FCEUX.*: (?<title>.+)$")] };
      r.SaveRecorderSettings(s, T("10:00:00"));
      var loaded = r.LoadRecorderSettings();
      Assert.Equal(s.WatchFolders, loaded.WatchFolders);
      Assert.Equal(s.Emulators, loaded.Emulators);
      Assert.Equal("FC", loaded.FindKind("fceux")!.Platform); }

    [Fact] public void Save_IncrementsRevision()
    { using var t = TestDb.Create(); var r = new SettingsRepository(t.Db);
      var before = r.GetRevision();
      r.SaveRecorderSettings(RecorderSettings.Default, T("10:00:00"));
      Assert.Equal(before + 1, r.GetRevision()); }

    [Fact] public void Load_BrokenJson_ReturnsDefault()
    { using var t = TestDb.Create();
      Exec(t.Db, "INSERT INTO settings(key,value,updated_utc_ms) VALUES('recorder','{broken',0)");
      Assert.Equal(6, new SettingsRepository(t.Db).LoadRecorderSettings().ExcludedExePatterns.Count); }

    [Fact] public void FindKind_PresetWinsOverCustomWithSameId()
    { var s = RecorderSettings.Default with { CustomEmulatorKinds = [new("dolphin", "偽物", "X", "^(?<title>.+)$")] };
      Assert.Equal("Wii・GC", s.FindKind("dolphin")!.Platform); }

    [Fact] public void Language_DefaultsToJa_AndRoundTrips()
    { using var t = TestDb.Create(); var r = new SettingsRepository(t.Db);
      Assert.Equal("ja", r.GetLanguage());
      r.SetLanguage("ja-kansai", T("10:00:00")); Assert.Equal("ja-kansai", r.GetLanguage()); }
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~EmulatorPresetsTests|FullyQualifiedName~SettingsRepositoryTests"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する** — JSON は `System.Text.Json`．保存と `revision` の加算は 1 つのトランザクションにする．
- [ ] **Step 4: 成功を確かめる** — Expected: 8 件成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): 記録の設定とエミュレータのプリセットを追加"`

---

### Task 5: Steam のライブラリを読む

**Files:**
- Create: `Steam/VdfNode.cs`，`VdfParser.cs`，`SteamApp.cs`，`SteamLibraryIndex.cs`，`SteamDefaults.cs`，`Detection/PathNormalizer.cs`
- Test: `Steam/VdfParserTests.cs`，`Steam/SteamLibraryIndexTests.cs`，`Steam/SteamFixture.cs`

**Interfaces:**
- Produces（テスト用）: `sealed class SteamFixture : IDisposable { static SteamFixture Create(); string Root; string SteamPath; string Library2; void AddApp(string libraryPath, string appId, string name, string installDir); }`．一時フォルダ `Root` の下に `<Root>\Steam`（本体兼ライブラリ 1）と `<Root>\SteamLibrary`（ライブラリ 2）を作り，`libraryfolders.vdf` を書く．`Create()` の時点で，ライブラリ 1 に `1062090 / Timberborn / Timberborn`，ライブラリ 2 に `427520 / Factorio / Factorio` を入れておく．下のテストの `MakeSteam()` は `SteamFixture.Create()` のこと．
- Produces:

```csharp
public static class PathNormalizer
{
    public static string Normalize(string path);                 // GetFullPath → 区切りを \ に → 末尾の \ を落とす（ドライブ直下 "E:\" は "E:" になる）
    public static bool IsUnder(string path, string folder);      // 正規化した folder + "\" で前方一致（OrdinalIgnoreCase）
}
public sealed class VdfNode
{
    public string? Value { get; }                                   // 葉のとき
    public IReadOnlyDictionary<string, VdfNode> Children { get; }   // キーは大文字小文字を区別しない
    public VdfNode? this[string key] { get; }
}
public static class VdfParser { public static VdfNode Parse(string text); }   // 壊れた入力は FormatException
public sealed record SteamApp(string AppId, string Name, string InstallDir);
public sealed class SteamLibraryIndex
{
    public static SteamLibraryIndex Empty { get; }
    public static SteamLibraryIndex Load(string steamPath);         // 例外を投げない
    public IReadOnlyList<string> LibraryPaths { get; }
    public bool TryResolve(string exePath, out SteamApp app);
}
public static class SteamDefaults { public static IReadOnlySet<string> IgnoredAppIds { get; } }   // "228980"（Steamworks Common Redistributables）
```

- `Load` は `<steamPath>\steamapps\libraryfolders.vdf` の各 `path` を読み，各ライブラリの `steamapps\appmanifest_*.acf` から `appid`，`name`，`installdir` を集める．
- `TryResolve` は，`<ライブラリ>\steamapps\common\<installdir>\` 配下の exe に対して真を返す．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class VdfParserTests
{
    const string Sample = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\n\t}\n}\n";

    [Fact] public void Parse_NestedBlocks_ReadsValuesAndUnescapesBackslashes()
    { var root = VdfParser.Parse(Sample);
      Assert.Equal(@"C:\Program Files (x86)\Steam", root["libraryfolders"]!["0"]!["path"]!.Value);
      Assert.Equal(@"D:\SteamLibrary", root["LibraryFolders"]!["1"]!["PATH"]!.Value); }

    [Fact] public void Parse_SkipsLineComments()
    { Assert.Equal("v", VdfParser.Parse("// c\n\"a\"\n{\n\t\"k\"\t\"v\" // tail\n}\n")["a"]!["k"]!.Value); }

    [Theory] [InlineData("\"a\"\n{\n\t\"k\"\t\"v\"\n")] [InlineData("\"a\" \"b\" \"c\"")] [InlineData("{")]
    public void Parse_Malformed_ThrowsFormatException(string text) => Assert.Throws<FormatException>(() => VdfParser.Parse(text));
}

public class SteamLibraryIndexTests
{
    // 一時フォルダに <steam>\steamapps\libraryfolders.vdf と，2 つのライブラリの appmanifest を作る補助関数 MakeSteam() を用意する．
    // ライブラリ 1（steam 本体）: appid 1062090 / name Timberborn / installdir Timberborn
    // ライブラリ 2: appid 427520 / name Factorio / installdir Factorio

    [Fact] public void Load_ReadsAllLibraries()
    { using var s = MakeSteam(); Assert.Equal(2, SteamLibraryIndex.Load(s.SteamPath).LibraryPaths.Count); }

    [Fact] public void TryResolve_ExeUnderInstallDir_ReturnsApp()
    { using var s = MakeSteam(); var idx = SteamLibraryIndex.Load(s.SteamPath);
      Assert.True(idx.TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\x64\factorio.exe"), out var app));
      Assert.Equal(new SteamApp("427520", "Factorio", "Factorio"), app); }

    [Fact] public void TryResolve_IsCaseInsensitive_AndAcceptsForwardSlashes()   // Review Focus 3
    { using var s = MakeSteam(); var idx = SteamLibraryIndex.Load(s.SteamPath);
      var p = Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe").ToUpperInvariant().Replace('\\', '/');
      Assert.True(idx.TryResolve(p, out _)); }

    [Fact] public void TryResolve_SteamClientItself_ReturnsFalse()
    { using var s = MakeSteam(); Assert.False(SteamLibraryIndex.Load(s.SteamPath).TryResolve(Path.Combine(s.SteamPath, "steam.exe"), out _)); }

    [Fact] public void TryResolve_InstallDirIsPrefixOfAnother_DoesNotMatch()   // "Factorio" と "Factorio Demo"
    { using var s = MakeSteam(); var idx = SteamLibraryIndex.Load(s.SteamPath);
      Assert.False(idx.TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio Demo\x.exe"), out _)); }

    [Fact] public void Load_MissingSteam_ReturnsEmptyIndex()                    // Review Focus 5
    { Assert.Empty(SteamLibraryIndex.Load(@"Z:\no\such\steam").LibraryPaths); }

    [Fact] public void Load_BrokenLibraryFoldersVdf_ReturnsEmptyIndex()        // Review Focus 5
    { using var s = MakeSteam(); File.WriteAllText(Path.Combine(s.SteamPath, @"steamapps\libraryfolders.vdf"), "{{{");
      Assert.Empty(SteamLibraryIndex.Load(s.SteamPath).LibraryPaths); }

    [Fact] public void Load_OneBrokenManifest_SkipsItAndKeepsOthers()          // Review Focus 5
    { using var s = MakeSteam(); File.WriteAllText(Path.Combine(s.Library2, @"steamapps\appmanifest_999.acf"), "broken");
      Assert.True(SteamLibraryIndex.Load(s.SteamPath).TryResolve(Path.Combine(s.Library2, @"steamapps\common\Factorio\f.exe"), out _)); }
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~Steam"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する** — VDF は「引用符つきの文字列」「`{`」「`}`」「`//` コメント」だけを扱う字句解析で足りる．文字列中の `\\` は `\` に戻す．パスの比較は `PathNormalizer` を通す．
- [ ] **Step 4: 成功を確かめる** — Expected: 13 件成功（Theory は 3 件）
- [ ] **Step 5: コミット** — `git commit -m "feat(core): Steam のライブラリ読み取りを追加"`

---

### Task 6: プロセスをゲームに分類する

**Files:**
- Create: `Detection/Classification.cs`，`Detection/ProcessClassifier.cs`
- Test: `Detection/ProcessClassifierTests.cs`

**Interfaces:**
- Consumes: `RecorderSettings`，`EmulatorKind`，`SteamLibraryIndex`，`SteamApp`
- Produces:

```csharp
public abstract record Classification
{
    public sealed record Ignored : Classification;
    public sealed record Steam(SteamApp App) : Classification;
    public sealed record Folder(string GameName) : Classification;
    public sealed record Emulator(EmulatorKind Kind) : Classification;
}
public sealed class ProcessClassifier(RecorderSettings settings, SteamLibraryIndex steam)
{
    public Classification Classify(string exePath);
}
```

判定の順番（設計書 8.1）: ①登録済みエミュレータの exe に一致 → `Emulator` ②除外 exe パターンに一致，または除外フォルダ配下 → `Ignored` ③Steam のライブラリ配下 → `Steam` ④監視フォルダ配下 → `Folder` ⑤それ以外 → `Ignored`．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class ProcessClassifierTests
{
    static RecorderSettings S => RecorderSettings.Default with {
        WatchFolders = [@"E:\Games"], ExcludedFolders = [@"E:\Games\_notGame"],
        Emulators = [new(@"E:\Games\PCSX2\pcsx2-qt.exe", "pcsx2-qt"), new(@"E:\Games\X\tool.exe", "no-such-kind")] };
    static ProcessClassifier C(RecorderSettings? s = null) => new(s ?? S, SteamLibraryIndex.Empty);

    [Fact] public void GameInSubfolder_UsesTopFolderName()
    { Assert.Equal(new Classification.Folder("Foo"), C().Classify(@"E:\Games\Foo\bin\x64\foo.exe")); }

    [Fact] public void ExeDirectlyUnderWatchFolder_UsesFileNameWithoutExtension()
    { Assert.Equal(new Classification.Folder("solo"), C().Classify(@"E:\Games\solo.exe")); }

    [Fact] public void RegisteredEmulator_WinsOverWatchFolder()
    { Assert.IsType<Classification.Emulator>(C().Classify(@"E:\Games\PCSX2\pcsx2-qt.exe")); }

    [Fact] public void RegisteredEmulator_WithUnknownKind_IsIgnored()
    { Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\X\tool.exe")); }

    [Fact] public void OtherExeInEmulatorFolder_IsExcludedByPattern()
    { Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\PCSX2\updater.exe")); }

    [Fact] public void ExcludedFolder_IsIgnored()
    { Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\_notGame\App\app.exe")); }

    [Fact] public void FolderWhoseNameOnlyStartsWithExcludedName_IsNotExcluded()      // Review Focus 3
    { Assert.Equal(new Classification.Folder("_notGameX"), C().Classify(@"E:\Games\_notGameX\a.exe")); }

    [Fact] public void FolderWhoseNameOnlyStartsWithWatchFolder_IsIgnored()           // Review Focus 3
    { Assert.IsType<Classification.Ignored>(C().Classify(@"E:\GamesBackup\Foo\foo.exe")); }

    [Theory]                                                                          // Review Focus 3
    [InlineData(@"e:\games\foo\FOO.EXE")] [InlineData("E:/Games/Foo/foo.exe")] [InlineData(@"E:\Games\Foo\..\Foo\foo.exe")]
    public void PathVariants_ClassifyTheSame(string path)
        => Assert.Equal("Foo", Assert.IsType<Classification.Folder>(C().Classify(path)).GameName, ignoreCase: true);

    [Fact] public void WatchFolderWithTrailingSeparator_Works()                       // Review Focus 3
    { Assert.Equal(new Classification.Folder("Foo"), C(S with { WatchFolders = [@"E:\Games\"] }).Classify(@"E:\Games\Foo\foo.exe")); }

    [Fact] public void WatchFolderIsDriveRoot_Works()                                 // Review Focus 3
    { Assert.Equal(new Classification.Folder("Foo"), C(S with { WatchFolders = [@"E:\"], ExcludedFolders = [] }).Classify(@"E:\Foo\foo.exe")); }

    [Fact] public void ExcludedPattern_MatchesFileNameCaseInsensitively()
    { Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\Foo\UNINS000.EXE")); }

    [Fact] public void OutsideEverything_IsIgnored()
    { Assert.IsType<Classification.Ignored>(C().Classify(@"C:\Windows\explorer.exe")); }

    [Fact] public void SteamGame_WinsOverWatchFolder()            // 監視フォルダの中に Steam のライブラリがある場合
    { using var s = SteamFixture.Create();
      var c = new ProcessClassifier(RecorderSettings.Default with { WatchFolders = [s.Root] }, SteamLibraryIndex.Load(s.SteamPath));
      var r = Assert.IsType<Classification.Steam>(c.Classify(Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe")));
      Assert.Equal("427520", r.App.AppId); }
}
```

ゲーム名は入力のパスから切り出した表記のまま返す．大文字小文字の違いを同じゲームにまとめるのはデータベース側（`key` 列の `COLLATE NOCASE`）の役目とする．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~ProcessClassifierTests"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する** — パスの正規化と「配下」の判定は Task 5 の `PathNormalizer` を使う．exe パターンは `System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true)`．
- [ ] **Step 4: 成功を確かめる** — Expected: 16 件成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): プロセスの分類を追加"`

---

### Task 7: エミュレータのタイトルを読む

**Files:**
- Create: `Detection/EmulatorTitleParser.cs`
- Test: `Detection/EmulatorTitleParserTests.cs`

**Interfaces:**
- Consumes: `EmulatorKind`，`EmulatorPresets`
- Produces:

```csharp
public sealed record ParsedTitle(string Title, string? Id);
public static class EmulatorTitleParser
{
    public static ParsedTitle? Parse(EmulatorKind kind, IEnumerable<string> windowTitles);   // 最初に合ったタイトルを返す．合わなければ null
}
```

下のタイトルは，ユーザーが 2026-12-22 に報告した**形式**から組み立てた見本で，実物ではない．Task 12 で実物に差し替える．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class EmulatorTitleParserTests
{
    static EmulatorKind K(string id) => EmulatorPresets.All.Single(k => k.Id == id);

    [Theory]
    [InlineData("desmume", "DeSmuME 0.9.13 x64 | ポケットモンスター ハートゴールド", "ポケットモンスター ハートゴールド", null)]
    [InlineData("dolphin", "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii (RMCJ01)", "マリオカートWii", "RMCJ01")]
    [InlineData("dolphin", "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii（RMCJ01）", "マリオカートWii", "RMCJ01")]
    [InlineData("pcsx2-qt", "ラチェット&クランク", "ラチェット&クランク", null)]
    [InlineData("ppsspp", "PPSSPP v1.17.1 - ULJM05500 : モンスターハンターポータブル 2nd G", "モンスターハンターポータブル 2nd G", "ULJM05500")]
    [InlineData("vbam", "POKEMON_EMER_BPEJ01.gba - VisualBoyAdvance-M 2.0.0", "POKEMON_EMER_BPEJ01.gba", null)]
    [InlineData("rpcs3", "FPS: 30.00 | OpenGL | 0.0.4 | ラチェット＆クランク (BCJS30014)", "ラチェット＆クランク", "BCJS30014")]
    [InlineData("rpcs3", "FPS: 59.94 | OpenGL | 0.0.4 | Ratchet & Clank Trilogy [NPEA00386]", "Ratchet & Clank Trilogy", "NPEA00386")]
    public void Preset_ParsesReportedFormat(string kind, string windowTitle, string title, string? id)
        => Assert.Equal(new ParsedTitle(title, id), EmulatorTitleParser.Parse(K(kind), [windowTitle]));

    [Theory]                                                    // ゲームを読み込んでいないとき
    [InlineData("desmume", "DeSmuME 0.9.13 x64")] [InlineData("dolphin", "Dolphin 2503")] [InlineData("pcsx2-qt", "PCSX2 v2.7.361")]
    [InlineData("ppsspp", "PPSSPP v1.17.1")] [InlineData("vbam", "VisualBoyAdvance-M 2.0.0")] [InlineData("rpcs3", "RPCS3 0.0.4")]
    public void Preset_IdleTitle_ReturnsNull(string kind, string windowTitle)
        => Assert.Null(EmulatorTitleParser.Parse(K(kind), [windowTitle]));

    [Fact] public void Parse_ChecksAllWindows_NotOnlyTheFirst()   // Dolphin と RPCS3 はゲームが別ウィンドウ
    { Assert.Equal("RMCJ01", EmulatorTitleParser.Parse(K("dolphin"), ["Dolphin 2503", "", "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii (RMCJ01)"])!.Id); }

    [Fact] public void GameNameContainingParentheses_KeepsThem()   // Review Focus 4
    { Assert.Equal(new ParsedTitle("ゼルダの伝説 (風のタクト)", "GZLJ01"),
        EmulatorTitleParser.Parse(K("dolphin"), ["Dolphin 2503 | JIT64 DC | OpenGL | HLE | ゼルダの伝説 (風のタクト) (GZLJ01)"])); }

    [Fact] public void GameNameContainingPipe_DesmumeKeepsEverythingAfterFirstPipe()   // Review Focus 4
    { Assert.Equal("A | B", EmulatorTitleParser.Parse(K("desmume"), ["DeSmuME 0.9.13 x64 | A | B"])!.Title); }

    [Fact] public void EmptyOrWhitespaceTitles_ReturnNull()        // Review Focus 4
    { Assert.Null(EmulatorTitleParser.Parse(K("pcsx2-qt"), ["", "   "])); }

    [Fact] public void CustomKind_InvalidRegex_ReturnsNullInsteadOfThrowing()   // Review Focus 4
    { Assert.Null(EmulatorTitleParser.Parse(new("x", "X", "X", "(?<title>"), ["anything"])); }

    [Fact] public void CustomKind_WithoutTitleGroup_ReturnsNull()   // Review Focus 4
    { Assert.Null(EmulatorTitleParser.Parse(new("x", "X", "X", "^.+$"), ["anything"])); }

    [Fact] public void CustomKind_CatastrophicRegex_TimesOutAndReturnsNull()   // Review Focus 4
    { Assert.Null(EmulatorTitleParser.Parse(new("x", "X", "X", "^(?<title>(a+)+)$"), [new string('a', 40) + "!"])); }
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~EmulatorTitleParserTests"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する** — `Regex` は `RegexOptions.CultureInvariant`，照合の制限時間は 100 ミリ秒．`ArgumentException`（壊れたパターン）と `RegexMatchTimeoutException` は握って「合わなかった」として扱う．コンパイル済みの `Regex` はパターン文字列をキーにキャッシュする．`title` は前後の空白を落とし，空なら合わなかった扱いにする．
- [ ] **Step 4: 成功を確かめる** — Expected: 21 件成功．見本と合わないプリセットがあれば，Task 4 の表のパターンを直す．
- [ ] **Step 5: コミット** — `git commit -m "feat(core): エミュレータのタイトル解釈を追加"`

---

### Task 8: 動いているゲームの一覧を作る

**Files:**
- Create: `Detection/ProcessInfo.cs`，`IProcessSource.cs`，`IWindowTitleSource.cs`，`ActiveGame.cs`，`ActiveGameResolver.cs`
- Test: `Detection/ActiveGameResolverTests.cs`

**Interfaces:**
- Consumes: `ProcessClassifier`，`EmulatorTitleParser`，`SteamDefaults`，`GameKey`
- Produces:

```csharp
public sealed record ProcessInfo(int Pid, string ExePath, DateTimeOffset StartUtc);
public interface IProcessSource { IReadOnlyList<ProcessInfo> Snapshot(); }            // パスを取れないプロセスは含めない
public interface IWindowTitleSource { IReadOnlyList<string>? GetTitles(int pid); }    // null は「読めなかった」
public sealed record ActiveGame(GameKey Key, string DisplayName, string? Platform, DateTimeOffset ProcessStartUtc, bool StartsWithProcess);
public sealed class ActiveGameResolver(ProcessClassifier classifier, IWindowTitleSource titles)
{
    public IReadOnlyList<ActiveGame> Resolve(IReadOnlyList<ProcessInfo> snapshot);
}
```

鍵の作り方（設計書 8.3.1）:

| 種別 | `Key.Value` | `DisplayName` | `Platform` | `StartsWithProcess` |
|---|---|---|---|---|
| Steam | appid | appmanifest の name | null | true |
| フォルダ | ゲーム名 | ゲーム名 | null | true |
| エミュレータ（タイトルが合った） | `<機種>\|<ID．なければタイトル>` | タイトル | 機種 | false |
| エミュレータ（タイトルを読めなかった） | `<機種>\|?<種類の Id>` | 種類の DisplayName | 機種 | false |

エミュレータでどのタイトルも合わないときは，何も返さない．同じ鍵のプロセスが複数あれば 1 件にまとめ，`ProcessStartUtc` は最も早いものにする．

- [ ] **Step 1: 失敗するテストを書く**

テスト用に `FakeTitles : IWindowTitleSource`（pid → タイトルの辞書．登録のない pid は空のリスト，`Unreadable` に入れた pid は null）を作る．

```csharp
public class ActiveGameResolverTests
{
    [Fact] public void FolderGame_WithLauncherAndMainExe_IsOneGameWithEarliestStart()
    { var r = Resolver(out _);
      var a = Assert.Single(r.Resolve([new(1, @"E:\Games\Foo\launcher.exe", T("10:00:00")), new(2, @"E:\Games\Foo\bin\foo.exe", T("10:00:20"))]));
      Assert.Equal(new GameKey(GameKind.Folder, "Foo"), a.Key); Assert.Equal(T("10:00:00"), a.ProcessStartUtc); Assert.True(a.StartsWithProcess); }

    [Fact] public void Emulator_WithMatchingTitle_UsesPlatformAndId()
    { var r = Resolver(out var titles); titles.Set(5, "Dolphin 2503", "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii (RMCJ01)");
      var a = Assert.Single(r.Resolve([new(5, @"E:\Games\Dolphin\Dolphin.exe", T("09:00:00"))]));
      Assert.Equal(new GameKey(GameKind.Emulator, "Wii・GC|RMCJ01"), a.Key);
      Assert.Equal("マリオカートWii", a.DisplayName); Assert.Equal("Wii・GC", a.Platform); Assert.False(a.StartsWithProcess); }

    [Fact] public void Emulator_WithoutId_UsesTitleInKey()
    { var r = Resolver(out var titles); titles.Set(6, "ラチェット&クランク");
      Assert.Equal("PS2|ラチェット&クランク", Assert.Single(r.Resolve([new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))])).Key.Value); }

    [Fact] public void Emulator_NoGameLoaded_ReturnsNothing()
    { var r = Resolver(out var titles); titles.Set(6, "PCSX2 v2.7.361");
      Assert.Empty(r.Resolve([new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))])); }

    [Fact] public void Emulator_TitlesUnreadable_RecordsUnderEmulatorName()
    { var r = Resolver(out var titles); titles.Unreadable.Add(6);
      var a = Assert.Single(r.Resolve([new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))]));
      Assert.Equal("PS2|?pcsx2-qt", a.Key.Value); Assert.Equal("PCSX2（Qt 版）", a.DisplayName); }

    [Fact] public void SteamApp_InDefaultIgnoreList_IsSkipped()
    { using var s = SteamFixture.Create(); s.AddApp(s.Library2, "228980", "Steamworks Common Redistributables", "Steamworks Shared");
      var r = new ActiveGameResolver(new ProcessClassifier(RecorderSettings.Default, SteamLibraryIndex.Load(s.SteamPath)), new FakeTitles());
      Assert.Empty(r.Resolve([new(3, Path.Combine(s.Library2, @"steamapps\common\Steamworks Shared\_CommonRedist\vcredist.exe"), T("09:00:00"))])); }

    [Fact] public void SteamGame_UsesAppIdAndManifestName()
    { using var s = SteamFixture.Create();
      var r = new ActiveGameResolver(new ProcessClassifier(RecorderSettings.Default, SteamLibraryIndex.Load(s.SteamPath)), new FakeTitles());
      var a = Assert.Single(r.Resolve([new(4, Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe"), T("09:00:00"))]));
      Assert.Equal(new GameKey(GameKind.Steam, "427520"), a.Key); Assert.Equal("Factorio", a.DisplayName); Assert.True(a.StartsWithProcess); }

    [Fact] public void IgnoredProcesses_ReturnNothing()
    { Assert.Empty(Resolver(out _).Resolve([new(9, @"C:\Windows\explorer.exe", T("08:00:00"))])); }
}
```

`Resolver(out FakeTitles)` は，Task 6 のテストと同じ設定（監視 `E:\Games`，エミュレータに Dolphin と PCSX2 を登録）で組み立てる補助関数．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~ActiveGameResolverTests"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 成功を確かめる** — Expected: 8 件成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): 動いているゲームの解決を追加"`

---

### Task 9: セッションを追跡する

**Files:**
- Create: `Sessions/TrackerOptions.cs`，`Sessions/SessionChange.cs`，`Sessions/SessionTracker.cs`
- Test: `Sessions/SessionTrackerTests.cs`

**Interfaces:**
- Consumes: `GameRepository`，`SessionRepository`，`ActiveGame`
- Produces:

```csharp
public sealed record TrackerOptions(TimeSpan MergeGap, TimeSpan SleepGap, TimeSpan HeartbeatInterval)
{
    public static TrackerOptions Default { get; }   // 60 秒，90 秒，30 秒．SleepGap <= MergeGap は ArgumentException
}
public enum SessionChangeKind { Opened, Reopened, Closed }
public sealed record SessionChange(SessionChangeKind Kind, Game Game, Session Session);
public sealed class SessionTracker(GameRepository games, SessionRepository sessions, TrackerOptions options)
{
    public IReadOnlyList<SessionChange> Recover(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc);   // 起動時に 1 回
    public IReadOnlyList<SessionChange> Tick(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc);
    public IReadOnlyList<SessionChange> CloseAll(DateTimeOffset nowUtc);                                    // 終了・ログオフ時
}
```

決まり（設計書 8.4，8.5）．追跡器が覚えておくのは「前回の Tick の時刻」と「前回 LastSeen を書いた時刻」だけで，開いているセッションは毎回データベースから読む（インポートでセッションが消えても，次の Tick で作り直される）．

`Tick(active, now)`:
1. 前回の Tick から `SleepGap` を超えて空いていたら，開いているセッションをすべて各自の `LastSeenUtc` で閉じ，この Tick を「復帰直後」とする．
2. `active` の各ゲームを `GetOrCreate` → `Resolve` し，`Ignored` のものは捨てる．
3. 開いているセッションがあるゲームは，前回の書き込みから `HeartbeatInterval` 以上たっていれば `LastSeenUtc` を `now` にする．
4. 開いているセッションがないゲームは，開始の候補を決める．「復帰直後」か `StartsWithProcess` が偽なら `now`，それ以外は `ProcessStartUtc`．そのゲームの最後に閉じたセッションがあり，`候補 − その終了 <= MergeGap`（候補が終了より前の場合を含む）なら，そのセッションを開き直す．そうでなければ，候補を開始として新しく作る．
5. 開いているセッションのうち，ゲームが `active` にないものは `now` で閉じる．
6. 前回の Tick の時刻を `now` にする．

`Recover(active, now)`: 開いている各セッションについて，そのゲームが `active` にあり `ProcessStartUtc <= LastSeenUtc` なら続ける（`LastSeenUtc` を `now` にする）．それ以外は `LastSeenUtc` で閉じる．最後に前回の Tick の時刻を `now` にする．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class SessionTrackerTests
{
    static ActiveGame Steam(string start) => new(new(GameKind.Steam, "1062090"), "Timberborn", null, T(start), true);
    static ActiveGame Emu(string start) => new(new(GameKind.Emulator, "PS2|ラチェット"), "ラチェット", "PS2", T(start), false);
    // Make(t) は (SessionTracker tracker, SessionRepository sessions, GameRepository games) を返す補助関数

    [Fact] public void Tick_NewGame_OpensSessionAtProcessStart()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      var ch = tr.Tick([Steam("10:00:00")], T("10:00:03"));
      Assert.Equal(SessionChangeKind.Opened, Assert.Single(ch).Kind);
      Assert.Equal(T("10:00:00"), s.GetOpen().Single().StartUtc); }

    [Fact] public void Tick_NewEmulatorGame_OpensSessionAtNow()        // エミュレータの起動時刻ではない
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Emu("09:00:00")], T("10:00:03"));
      Assert.Equal(T("10:00:03"), s.GetOpen().Single().StartUtc); }

    [Fact] public void Tick_GameGone_ClosesAtNow()
    { using var t = TestDb.Create(); var (tr, s, g) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05")); var ch = tr.Tick([], T("10:00:10"));
      Assert.Equal(SessionChangeKind.Closed, Assert.Single(ch).Kind); Assert.Empty(s.GetOpen()); }

    [Fact] public void Tick_RestartWithin60Seconds_ReopensSameSession()   // ランチャー → 本体の受け渡し
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05")); tr.Tick([], T("10:00:10"));
      var ch = tr.Tick([Steam("10:00:40")], T("10:00:45"));
      Assert.Equal(SessionChangeKind.Reopened, Assert.Single(ch).Kind);
      Assert.Equal(T("10:00:00"), s.GetOpen().Single().StartUtc); Assert.Equal(1L, Count(t, "sessions")); }

    [Fact] public void Tick_RestartAfter61Seconds_OpensNewSession()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05")); tr.Tick([], T("10:00:10"));
      tr.Tick([Steam("10:01:11")], T("10:01:15"));
      Assert.Equal(2L, Count(t, "sessions")); Assert.Equal(T("10:01:11"), s.GetOpen().Single().StartUtc); }

    [Fact] public void Tick_HeartbeatIsThrottledTo30Seconds()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05")); tr.Tick([Steam("10:00:00")], T("10:00:10"));
      Assert.Equal(T("10:00:05"), s.GetOpen().Single().LastSeenUtc);
      tr.Tick([Steam("10:00:00")], T("10:00:35"));
      Assert.Equal(T("10:00:35"), s.GetOpen().Single().LastSeenUtc); }

    [Fact] public void Tick_AfterSleepGap_ClosesAtLastSeen_AndStartsNewSessionAtNow()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05")); tr.Tick([Steam("10:00:00")], T("10:00:35"));
      tr.Tick([Steam("10:00:00")], T("18:00:00"));                    // 7 時間半のスリープ
      Assert.Equal(2L, Count(t, "sessions"));
      Assert.Equal(T("18:00:00"), s.GetOpen().Single().StartUtc);
      Assert.Equal(T("10:00:35"), Scalar(t, "SELECT end_utc_ms FROM sessions WHERE end_utc_ms IS NOT NULL")); }

    [Fact] public void Tick_TwoGamesAtOnce_AreTrackedIndependently()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00"), Emu("09:00:00")], T("10:00:05")); tr.Tick([Emu("09:00:00")], T("10:00:10"));
      Assert.Single(s.GetOpen()); Assert.Equal(2L, Count(t, "sessions")); }

    [Fact] public void Tick_IgnoredGame_IsNotRecorded()
    { using var t = TestDb.Create(); var (tr, s, g) = Make(t);
      g.SetIgnored(g.GetOrCreate(new(GameKind.Steam, "1062090"), "Timberborn", null, T("09:00:00")).Id, true);
      Assert.Empty(tr.Tick([Steam("10:00:00")], T("10:00:05"))); Assert.Empty(s.GetOpen()); }

    [Fact] public void Tick_MergedGame_RecordsUnderTarget()
    { using var t = TestDb.Create(); var (tr, s, g) = Make(t);
      var a = g.GetOrCreate(new(GameKind.Steam, "1062090"), "A", null, T("09:00:00"));
      var b = g.GetOrCreate(new(GameKind.Folder, "B"), "B", null, T("09:00:00")); g.SetMergedInto(a.Id, b.Id);
      tr.Tick([Steam("10:00:00")], T("10:00:05"));
      Assert.Equal(b.Id, s.GetOpen().Single().GameId); }

    [Fact] public void Tick_OpenSessionDeletedFromOutside_IsRecreated()   // インポートで中身が入れ替わった場合
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05")); Exec(t, "DELETE FROM sessions");
      tr.Tick([Steam("10:00:00")], T("10:00:10"));
      Assert.Single(s.GetOpen()); }

    [Fact] public void Tick_WhenClockGoesBack_NeverWritesEndBeforeStart()   // Review Focus 1
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05")); tr.Tick([], T("09:00:00"));
      Assert.Equal(0L, Count(t, "sessions WHERE end_utc_ms < start_utc_ms")); }

    [Fact] public void Recover_ProcessStillRunning_ContinuesSession()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05"));
      var (tr2, _, _) = Make(t);                                         // 記録係が落ちて起動し直した
      Assert.Empty(tr2.Recover([Steam("10:00:00")], T("10:00:50")));
      Assert.Equal(T("10:00:50"), s.GetOpen().Single().LastSeenUtc); Assert.Equal(1L, Count(t, "sessions")); }

    [Fact] public void Recover_ProcessGone_ClosesAtLastSeen()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05"));
      var (tr2, _, _) = Make(t);
      Assert.Equal(SessionChangeKind.Closed, Assert.Single(tr2.Recover([], T("12:00:00"))).Kind);
      Assert.Equal(T("10:00:05"), Scalar(t, "SELECT end_utc_ms FROM sessions")); }

    [Fact] public void Recover_SameGameButProcessStartedAfterLastSeen_ClosesOldOne()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00")], T("10:00:05"));
      var (tr2, _, _) = Make(t);
      tr2.Recover([Steam("11:00:00")], T("11:00:10"));
      Assert.Empty(s.GetOpen()); }

    [Fact] public void CloseAll_ClosesEverythingAtNow()
    { using var t = TestDb.Create(); var (tr, s, _) = Make(t);
      tr.Tick([Steam("10:00:00"), Emu("09:00:00")], T("10:00:05"));
      Assert.Equal(2, tr.CloseAll(T("10:10:00")).Count); Assert.Empty(s.GetOpen()); }

    [Fact] public void Options_SleepGapNotGreaterThanMergeGap_Throws()
    { Assert.Throws<ArgumentException>(() => new TrackerOptions(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(30))); }
}
```

`Scalar` は Unix ミリ秒を `DateTimeOffset` に直して返す補助関数，`Count(t, "表 [WHERE …]")` は行数を返す補助関数，`Exec` は SQL を実行する補助関数．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~SessionTrackerTests"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する** — 上の「決まり」のとおり．1 回の Tick の読み書きは 1 つのトランザクションにまとめる．
- [ ] **Step 4: 成功を確かめる** — Expected: 17 件成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): セッションの追跡を追加"`

---

### Task 10: 表示言語

**Files:**
- Create: `Localization/Languages.cs`，`Localization/Localizer.cs`，`Localization/Strings/ja.json`，`ja-kansai.json`，`en.json`，`ja-inmu.json`
- Test: `Localization/LocalizerTests.cs`

**Interfaces:**
- Produces:

```csharp
public static class Languages
{
    public const string Japanese = "ja", Kansai = "ja-kansai", English = "en", Inmu = "ja-inmu";
    public static IReadOnlyList<string> All { get; }
}
public sealed class Localizer
{
    public static Localizer Load(string languageId);        // 知らない ID は ja
    public string LanguageId { get; }
    public string this[string key] { get; }                 // その言語にない → ja → それもなければキーそのもの
}
```

言語ファイルは「キー: 文言」の平らな JSON で，埋め込みリソースにする．この計画で使うキーと文言（関西弁と淫夢語録は仮の文言．ユーザーが直す前提で置く）:

| キー | ja | ja-kansai | en | ja-inmu |
|---|---|---|---|---|
| `tray.tooltip` | PlayLedger（記録中） | PlayLedger（記録しとるで） | PlayLedger (recording) | PlayLedger（記録中だゾ） |
| `tray.open_viewer` | 画面を開く | 画面開くで | Open PlayLedger | 見たけりゃ見せてやるよ |
| `tray.stop_and_exit` | 記録を止めて終了 | 記録止めて終わるわ | Stop recording and exit | もう終わりでいいんじゃない？ |
| `tray.stop_confirm` | 次にログオンするまで記録を止めます．よろしいですか？ | 次ログオンするまで記録止めるで．ええか？ | Recording will stay off until you next sign in. Continue? | 次のログオンまで記録止まるけど，いいっすか？ |

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class LocalizerTests
{
    [Fact] public void Load_Japanese_ReturnsText() => Assert.Equal("画面を開く", Localizer.Load("ja")["tray.open_viewer"]);
    [Fact] public void Load_English_ReturnsText() => Assert.Equal("Open PlayLedger", Localizer.Load("en")["tray.open_viewer"]);
    [Fact] public void UnknownLanguage_FallsBackToJapanese() => Assert.Equal("ja", Localizer.Load("xx").LanguageId);
    [Fact] public void UnknownKey_ReturnsKeyItself() => Assert.Equal("no.such.key", Localizer.Load("ja")["no.such.key"]);

    [Fact] public void EveryLanguage_HasNoKeyThatJapaneseLacks()      // 打ち間違いのキーを見つける
    { var ja = Keys("ja"); foreach (var id in Languages.All) Assert.Empty(Keys(id).Except(ja)); }

    [Fact] public void EveryLanguage_TranslatesEveryJapaneseKey()     // 訳し漏れを見つける
    { var ja = Keys("ja"); foreach (var id in Languages.All) Assert.Empty(ja.Except(Keys(id))); }

    [Fact] public void Languages_All_HasTheFourLanguages()
    { Assert.Equal(new[] { "ja", "ja-kansai", "en", "ja-inmu" }, Languages.All); }
}
```

`Keys(id)` は埋め込みリソースの JSON からキーの集合を読む補助関数．値を埋め込む文言（`{0}` を使うもの）はこの計画にはないので，その仕組みは必要になった計画で足す．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~LocalizerTests"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 成功を確かめる** — Expected: 7 件成功
- [ ] **Step 5: コミット** — `git commit -m "feat(core): 4 言語の文言の仕組みを追加"`

---

### Task 11: Windows からプロセスとウィンドウを取る

**Files:**
- Create: `src/YuukaDev.PlayLedger.Platform.Windows/NativeMethods.cs`，`Win32ProcessSource.cs`，`Win32WindowTitleSource.cs`，`SteamPathLocator.cs`，`LogonSession.cs`
- Test: `tests/YuukaDev.PlayLedger.Platform.Windows.Tests/Win32SourcesTests.cs`

**Interfaces:**
- Consumes: `IProcessSource`，`IWindowTitleSource`，`ProcessInfo`
- Produces:

```csharp
public sealed class Win32ProcessSource : IProcessSource { public IReadOnlyList<ProcessInfo> Snapshot(); }
public sealed class Win32WindowTitleSource : IWindowTitleSource { public IReadOnlyList<string>? GetTitles(int pid); }
public static class SteamPathLocator { public static string? TryGetSteamPath(); }   // HKCU\Software\Valve\Steam の SteamPath．なければ null
public static class LogonSession { public static DateTimeOffset GetLogonTimeUtc(); } // いまのセッションのログオン時刻
```

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class Win32SourcesTests
{
    [Fact] public void Snapshot_ContainsCurrentProcess_WithPathAndStartTime()
    { var me = new Win32ProcessSource().Snapshot().Single(p => p.Pid == Environment.ProcessId);
      Assert.Equal(Environment.ProcessPath, me.ExePath, ignoreCase: true);
      Assert.InRange(me.StartUtc, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow); }

    [Fact] public void Snapshot_DoesNotThrowOnProtectedProcesses() => Assert.NotEmpty(new Win32ProcessSource().Snapshot());

    [Fact] public void GetTitles_ForCurrentProcess_ReturnsListNotNull() => Assert.NotNull(new Win32WindowTitleSource().GetTitles(Environment.ProcessId));

    [Fact] public void GetTitles_ForNonexistentPid_ReturnsEmpty() => Assert.Empty(new Win32WindowTitleSource().GetTitles(int.MaxValue - 7)!);

    [Fact] public void LogonTime_IsInThePast()
    { Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") == "true", "CI は対話セッションではないため");
      Assert.InRange(LogonSession.GetLogonTimeUtc(), DateTimeOffset.UtcNow.AddDays(-400), DateTimeOffset.UtcNow); }
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Platform.Windows.Tests` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する**
  - プロセス: `Process.GetProcesses()` の各 pid を `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` で開き，`QueryFullProcessImageNameW` でパス，`GetProcessTimes` で開始時刻を取る．どれかが失敗した pid は飛ばす（`Process.MainModule` は権限やビット数の違いで失敗するので使わない）．
  - ウィンドウ: `EnumWindows` で全トップレベルウィンドウを回し，`GetWindowThreadProcessId` が pid に一致し `IsWindowVisible` が真のものについて `GetWindowTextW` でタイトルを取る．`EnumWindows` 自体が失敗したら null を返す．
  - ログオン時刻: `WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, WTS_CURRENT_SESSION, WTSSessionInfo)` の `LogonTime`．取得に失敗したとき，または値が 0 のときは，PC の起動時刻（`DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64)`）を返す．
  - P/Invoke は `LibraryImport`（ソース生成）で書き，`NativeMethods` にまとめる．
- [ ] **Step 4: 成功を確かめる** — Expected: 5 件成功
- [ ] **Step 5: コミット** — `git commit -m "feat(platform): プロセスとウィンドウの取得を追加"`

---

### Task 12: 実物で確かめる（エミュレータのタイトルと権限）

設計書 15 章の 2，3，5，6．**ユーザーに操作してもらう作業が入る．**

**Files:**
- Create: `src/YuukaDev.PlayLedger.Recorder/WindowDump.cs`，`docs/spike/2026-12-emulator-titles.md`
- Modify: `src/YuukaDev.PlayLedger.Recorder/Program.cs`，`Settings/EmulatorPresets.cs`，`Detection/EmulatorTitleParserTests.cs`

**Interfaces:**
- Consumes: `Win32ProcessSource`，`Win32WindowTitleSource`
- Produces: コマンド `YuukaDev.PlayLedger.Recorder.exe --dump-windows <パスに含まれる文字列> <出力ファイル>`．exe のパスに文字列を含むプロセスについて，「pid，exe のパス，読めたか，全タイトル」を UTF-8 で 1 行ずつ書く．

- [ ] **Step 1: `WindowDump.Run(string filter, string outFile)` と，`Program.Main` の引数の分岐を書く**（この時点の `Main` は `--dump-windows` だけを処理し，それ以外は何もせず終わる）
- [ ] **Step 2: ユーザーに頼む**

次を 1 つずつお願いする．各状態で `--dump-windows` を実行し，出力を集める．

| エミュレータ | 状態 |
|---|---|
| 6 種それぞれ | ①起動しただけ（ゲームなし） ②ゲームを動かしている ③設定などのダイアログを開いている |
| どれか 1 つ | 管理者として実行し，ゲームを動かしている |
| 管理者権限で動く Steam のゲームが手元にあれば | 起動中 |

出力にはほかのウィンドウのタイトルが入らないよう，`<パスに含まれる文字列>` にはエミュレータのフォルダ名を指定する．

- [ ] **Step 3: 結果を `docs/spike/2026-12-emulator-titles.md` に書く**

エミュレータごとに「未読み込み時のタイトル」「ゲーム中のタイトル」「ダイアログのタイトル」「管理者権限のとき読めたか」を表にする．個人の情報（ユーザー名を含むパスなど）は伏せる．

- [ ] **Step 4: テストの見本を実物に差し替え，足す**

`EmulatorTitleParserTests` の `Preset_ParsesReportedFormat` と `Preset_IdleTitle_ReturnsNull` の `InlineData` を実物のタイトルに置き換える．ダイアログのタイトルは `Preset_IdleTitle_ReturnsNull` に足す（ゲームとして拾ってはいけない）．

Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~EmulatorTitleParserTests"` → Expected: 合わないプリセットが失敗する

- [ ] **Step 5: `EmulatorPresets` のパターンを直して通す**

PCSX2（Qt 版）は「ゲーム名だけ」なので，ダイアログのタイトルと区別できない場合がある．区別できないと分かったら，`EmulatorKind` に `bool MainWindowOnly` を足して PCSX2 だけメインウィンドウを見る形にするか，ユーザーに相談する（この判断は結果を見てから行い，`docs/spike/` に理由を書く）．

- [ ] **Step 6: 管理者権限の結果を設計に反映する**

読めなかった場合の動きは Task 8 のとおり（エミュレータ名で記録）．Steam のゲームのパスが取れなかった場合は，`RunningAppID` を補助に使う作業を issue に起こす（この計画には含めない）．

- [ ] **Step 7: コミット** — `git commit -m "test(core): エミュレータのタイトルを実物に合わせて調整"`

---

### Task 13: 記録の 1 周期をまとめる

**Files:**
- Create: `Recording/RecorderDefaults.cs`，`Recording/RecordingService.cs`
- Test: `Recording/RecordingServiceTests.cs`

**Interfaces:**
- Consumes: `IProcessSource`，`IWindowTitleSource`，`PlayLedgerDatabase`，`SettingsRepository`，`SteamLibraryIndex`，`ProcessClassifier`，`ActiveGameResolver`，`SessionTracker`，`SessionChange`
- Produces:

```csharp
public static class RecorderDefaults
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SteamReloadInterval = TimeSpan.FromMinutes(10);
}
public sealed class RecordingService(
    IProcessSource processes, IWindowTitleSource titles, PlayLedgerDatabase db,
    Func<SteamLibraryIndex> loadSteam, TimeProvider time, Action<string> log)
{
    public void Start();       // 設定と Steam を読み，Recover する
    public bool TickOnce();    // 成功したら true．例外は握ってログに書き false を返す
    public void Stop();        // CloseAll
}
```

- 設定は `SettingsRepository.GetRevision()` が変わったときだけ読み直す．Steam は `SteamReloadInterval` ごとに `loadSteam()` で読み直す．
- `log` には，セッションの開始・再開・終了を 1 行ずつ書く（例: `opened Timberborn 2026-12-22T10:00:00Z`）．

- [ ] **Step 1: 失敗するテストを書く**

`FakeProcesses : IProcessSource`（`Set(params ProcessInfo[])` で中身を差し替える．`ThrowOnce` に例外を入れると次の `Snapshot()` で 1 回だけ投げる）と Task 8 の `FakeTitles`，`FakeTimeProvider` を使う．`Make(t, watch, loadSteam = null)` は，`watch` が null でなければ監視フォルダとして保存したうえで，`t.Db` を渡して `RecordingService` を組み立て，`Service`，`Processes`，`Time`，`Logs`（`List<string>`）を持つ入れ物を返す補助関数．

```csharp
public class RecordingServiceTests
{
    [Fact] public void StartThenTick_RecordsFolderGame()
    { using var t = TestDb.Create(); var x = Make(t, watch: @"E:\Games");
      x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
      x.Service.Start(); Assert.True(x.Service.TickOnce());
      Assert.Single(new SessionRepository(t.Db).GetOpen()); }

    [Fact] public void SettingsChangedWhileRunning_IsPickedUpOnNextTick()
    { using var t = TestDb.Create(); var x = Make(t, watch: null);
      x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
      x.Service.Start(); x.Service.TickOnce(); Assert.Empty(new SessionRepository(t.Db).GetOpen());
      new SettingsRepository(t.Db).SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"E:\Games"] }, x.Time.GetUtcNow());
      x.Time.Advance(TimeSpan.FromSeconds(5)); x.Service.TickOnce();
      Assert.Single(new SessionRepository(t.Db).GetOpen()); }

    [Fact] public void Stop_ClosesOpenSessions()
    { using var t = TestDb.Create(); var x = Make(t, watch: @"E:\Games");
      x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
      x.Service.Start(); x.Service.TickOnce(); x.Service.Stop();
      Assert.Empty(new SessionRepository(t.Db).GetOpen()); }

    [Fact] public void TickOnce_WhenDatabaseIsLocked_ReturnsFalseAndRecoversNextTick()   // Review Focus 2
    { using var t = TestDb.Create(); var x = Make(t, watch: @"E:\Games");
      x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
      x.Service.Start();
      Exec(t.Db, "PRAGMA busy_timeout=50");                       // テストを速くするため
      using (var other = new SqliteConnection($"Data Source={t.Path}")) {
          other.Open(); using var cmd = other.CreateCommand(); cmd.CommandText = "BEGIN IMMEDIATE"; cmd.ExecuteNonQuery();
          Assert.False(x.Service.TickOnce());                     // 落ちない
          cmd.CommandText = "ROLLBACK"; cmd.ExecuteNonQuery(); }
      Assert.True(x.Service.TickOnce());
      Assert.Single(new SessionRepository(t.Db).GetOpen());
      Assert.Contains(x.Logs, l => l.Contains("locked", StringComparison.OrdinalIgnoreCase) || l.Contains("busy", StringComparison.OrdinalIgnoreCase)); }

    [Fact] public void ProcessSourceThrows_TickReturnsFalse_AndNextTickWorks()
    { using var t = TestDb.Create(); var x = Make(t, watch: @"E:\Games");
      x.Service.Start(); x.Processes.ThrowOnce = new InvalidOperationException("boom");
      Assert.False(x.Service.TickOnce()); Assert.True(x.Service.TickOnce()); }

    [Fact] public void WorksWithoutSteam()                                               // Review Focus 5
    { using var t = TestDb.Create(); var x = Make(t, watch: @"E:\Games", loadSteam: () => SteamLibraryIndex.Empty);
      x.Service.Start(); Assert.True(x.Service.TickOnce()); }

    [Fact] public void LoadSteamThrows_IsTreatedAsNoSteam()                              // Review Focus 5
    { using var t = TestDb.Create(); var x = Make(t, watch: @"E:\Games", loadSteam: () => throw new IOException("x"));
      x.Service.Start(); Assert.True(x.Service.TickOnce()); }

    [Fact] public void LogsSessionOpenAndClose()
    { using var t = TestDb.Create(); var x = Make(t, watch: @"E:\Games");
      x.Processes.Set(new ProcessInfo(1, @"E:\Games\Foo\foo.exe", x.Time.GetUtcNow()));
      x.Service.Start(); x.Service.TickOnce(); x.Processes.Set(); x.Time.Advance(TimeSpan.FromSeconds(5)); x.Service.TickOnce();
      Assert.Contains(x.Logs, l => l.StartsWith("opened Foo")); Assert.Contains(x.Logs, l => l.StartsWith("closed Foo")); }
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~RecordingServiceTests"` → Expected: コンパイルエラー
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 成功を確かめる** — Expected: 8 件成功
- [ ] **Step 5: Core のカバレッジを確かめる**

Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests /p:CollectCoverage=true /p:Include="[YuukaDev.PlayLedger.Core]*" /p:Threshold=80 /p:ThresholdType=line`
Expected: 成功（行カバレッジ 80% 以上）．足りなければ，足りないクラスにテストを足す．

- [ ] **Step 6: コミット** — `git commit -m "feat(core): 記録の 1 周期をまとめるサービスを追加"`

---

### Task 14: 記録係（常駐・トレイ・止めた印）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Lifecycle/StopMarker.cs`，`src/YuukaDev.PlayLedger.Recorder/RecorderApplicationContext.cs`，`FileLog.cs`
- Modify: `src/YuukaDev.PlayLedger.Recorder/Program.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Lifecycle/StopMarkerTests.cs`

**Interfaces:**
- Consumes: `RecordingService`，`Win32ProcessSource`，`Win32WindowTitleSource`，`SteamPathLocator`，`LogonSession`，`Localizer`，`AppPaths`
- Produces:

```csharp
public static class StopMarker
{
    public static DateTimeOffset? Read(string path);                       // ない・壊れている → null
    public static void Write(string path, DateTimeOffset stoppedAtUtc);
    public static void Clear(string path);
    public static bool ShouldStayStopped(DateTimeOffset? stoppedAtUtc, DateTimeOffset logonUtc);   // 印がいまのログオン以後なら true
}
```

記録係の起動引数:

| 引数 | 動き |
|---|---|
| なし（手動で起動） | 止めた印を消して，記録を始める |
| `--scheduled`（タスクスケジューラから） | 止めた印がいまのログオン以後ならすぐ終わる．そうでなければ記録を始める |
| `--dump-windows …` | Task 12 のとおり |
| `--install-autostart` / `--uninstall-autostart` | Task 15 |

- [ ] **Step 1: `StopMarker` の失敗するテストを書く**

```csharp
public class StopMarkerTests
{
    [Fact] public void WriteThenRead_RoundTrips()
    { var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "stopped-at.txt");
      StopMarker.Write(p, T("20:00:00")); Assert.Equal(T("20:00:00"), StopMarker.Read(p)); }

    [Fact] public void Read_MissingFile_ReturnsNull() => Assert.Null(StopMarker.Read(@"Z:\no\such\file.txt"));

    [Fact] public void Read_Garbage_ReturnsNull()
    { var p = Path.GetTempFileName(); File.WriteAllText(p, "???"); Assert.Null(StopMarker.Read(p)); }

    [Fact] public void StoppedAfterLogon_StaysStopped() => Assert.True(StopMarker.ShouldStayStopped(T("20:00:00"), T("08:00:00")));
    [Fact] public void StoppedBeforeLogon_IsIgnored() => Assert.False(StopMarker.ShouldStayStopped(T("07:00:00"), T("08:00:00")));
    [Fact] public void NoMarker_DoesNotStop() => Assert.False(StopMarker.ShouldStayStopped(null, T("08:00:00")));

    [Fact] public void Clear_RemovesFile_AndIsSafeWhenMissing()
    { var p = Path.GetTempFileName(); StopMarker.Clear(p); StopMarker.Clear(p); Assert.False(File.Exists(p)); }
}
```

- [ ] **Step 2: 失敗を確かめ，実装し，通す** — Run: `dotnet test tests/YuukaDev.PlayLedger.Core.Tests --filter "FullyQualifiedName~StopMarkerTests"` → Expected: 最初はコンパイルエラー，実装後は 7 件成功
- [ ] **Step 3: `FileLog` を書く** — `AppPaths.LogDirectory` に日付ごとのファイル（`recorder-yyyyMMdd.log`）へ追記する．30 日より古いログファイルは起動時に消す（記録ではなくログなので消してよい）．書き込みの失敗は握りつぶす．
- [ ] **Step 4: `Program.Main` を書く**

順番: ①引数の分岐 ②`--scheduled` なら `StopMarker.ShouldStayStopped(StopMarker.Read(AppPaths.StopMarkerPath), LogonSession.GetLogonTimeUtc())` を見て，真なら終了．手動起動なら `StopMarker.Clear` ③名前付きミューテックス `Local\YuukaDev.PlayLedger.Recorder` を取れなければ終了（多重起動しない） ④`ApplicationConfiguration.Initialize()` ⑤`Application.Run(new RecorderApplicationContext(...))`．
未処理の例外は `FileLog` に書いてから終了コード 1 で終わる（タスクスケジューラが 1 分以内に起動し直す）．

- [ ] **Step 5: `RecorderApplicationContext` を書く**

- `RecordingService` を作り，`Start()` のあと，別スレッドの `PeriodicTimer`（`RecorderDefaults.PollInterval`）で `TickOnce()` を回す．
- `NotifyIcon`: アイコンはいまは `SystemIcons.Application`（専用のアイコンは計画 2），ツールチップは `tray.tooltip`．
- `ContextMenuStrip`（フォントは `new Font("Meiryo UI", 9f)`）:
  - `tray.open_viewer`: 同じフォルダの `YuukaDev.PlayLedger.Viewer.exe` を起動する．ファイルがなければ項目を無効にする．
  - `tray.stop_and_exit`: `tray.stop_confirm` を `MessageBox` で確認 → `StopMarker.Write(AppPaths.StopMarkerPath, now)` → `Stop()` → 終了．
- 言語は起動時に `SettingsRepository.GetLanguage()` で読む．
- `SystemEvents.SessionEnding` と `SystemEvents.PowerModeChanged`（`Suspend`）で `Stop()` 相当（開いているセッションを閉じる）を行う．`Resume` では何もしない（次の Tick が新しいセッションを始める）．

- [ ] **Step 6: 手で確かめる**

`dotnet run --project src/YuukaDev.PlayLedger.Recorder` で起動し，次を確かめる．結果は PR に書く．

| 確かめること | 期待 |
|---|---|
| トレイにアイコンが出て，メニューが Meiryo UI で出る | 出る |
| 2 つ目を起動する | すぐ終わる（タスクマネージャーで 1 つだけ） |
| 監視フォルダを設定してゲームを起動・終了する（設定はまだ画面がないので，テスト用に `settings` 表へ直接入れる） | ログに `opened` と `closed` が出る |
| 「記録を止めて終了」のあと `--scheduled` で起動する | すぐ終わる |
| そのあと引数なしで起動する | 記録が始まる |

- [ ] **Step 7: コミット** — `git commit -m "feat(recorder): 常駐とトレイと止めた印を追加"`

---

### Task 15: 自動起動と復帰

設計書 15 章の 1 と 12 章．

**Files:**
- Create: `src/YuukaDev.PlayLedger.Platform.Windows/AutostartRegistrar.cs`，`docs/spike/2026-12-autostart.md`
- Modify: `src/YuukaDev.PlayLedger.Recorder/Program.cs`
- Test: `tests/YuukaDev.PlayLedger.Platform.Windows.Tests/AutostartRegistrarTests.cs`

**Interfaces:**
- Produces:

```csharp
public sealed class AutostartRegistrar
{
    public const string TaskName = "PlayLedger Recorder";
    public static string BuildTaskXml(string recorderExePath, string userSid, bool includeLogonTrigger);
    public void Install(string recorderExePath);    // schtasks /Create /TN … /XML … /F
    public void Uninstall();                        // schtasks /Delete /TN … /F．なくても成功扱い
    public bool IsInstalled();                      // schtasks /Query /TN …
}
```

- [ ] **Step 1: `BuildTaskXml` の失敗するテストを書く**

```csharp
public class AutostartRegistrarTests
{
    static XDocument Xml(bool logon = true) => XDocument.Parse(AutostartRegistrar.BuildTaskXml(@"C:\Apps\PlayLedger\YuukaDev.PlayLedger.Recorder.exe", "S-1-5-21-1-2-3-1001", logon));
    static readonly XNamespace N = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    static string V(XDocument d, string name) => d.Descendants(N + name).Single().Value;

    [Fact] public void RepeatsEveryMinute_Forever()
    { var d = Xml(); Assert.Equal("PT1M", V(d, "Interval")); Assert.Equal("false", V(d, "StopAtDurationEnd")); }

    [Fact] public void DoesNotStartSecondInstance() => Assert.Equal("IgnoreNew", V(Xml(), "MultipleInstancesPolicy"));
    [Fact] public void HasNoExecutionTimeLimit() => Assert.Equal("PT0S", V(Xml(), "ExecutionTimeLimit"));

    [Fact] public void RunsOnBattery()
    { var d = Xml(); Assert.Equal("false", V(d, "DisallowStartIfOnBatteries")); Assert.Equal("false", V(d, "StopIfGoingOnBatteries")); }

    [Fact] public void RunsInteractivelyWithoutElevation()
    { var d = Xml(); Assert.Equal("InteractiveToken", V(d, "LogonType")); Assert.Equal("LeastPrivilege", V(d, "RunLevel")); }

    [Fact] public void StartsRecorderWithScheduledArgument()
    { var d = Xml(); Assert.EndsWith("YuukaDev.PlayLedger.Recorder.exe", V(d, "Command")); Assert.Equal("--scheduled", V(d, "Arguments")); }

    [Fact] public void LogonTrigger_IsOptional()
    { Assert.Single(Xml(true).Descendants(N + "LogonTrigger")); Assert.Empty(Xml(false).Descendants(N + "LogonTrigger")); }

    [Fact] public void PathWithAmpersand_IsEscaped()
    { Assert.Contains("A&B", XDocument.Parse(AutostartRegistrar.BuildTaskXml(@"C:\A&B\r.exe", "S-1-5-21-1-2-3-1001", true)).Descendants(N + "Command").Single().Value); }
}
```

- [ ] **Step 2: 失敗を確かめ，`BuildTaskXml` を実装し，通す** — Run: `dotnet test tests/YuukaDev.PlayLedger.Platform.Windows.Tests --filter "FullyQualifiedName~AutostartRegistrarTests"` → Expected: 8 件成功．XML は `XDocument` で組み立てる（文字列の連結で作らない）．
- [ ] **Step 3: `Install`／`Uninstall`／`IsInstalled` を実装し，`Program.Main` に `--install-autostart`／`--uninstall-autostart` を足す** — `schtasks.exe` を呼ぶ．XML は一時ファイル（UTF-16）に書いて渡し，終わったら消す．終了コードが 0 以外なら，標準エラーの内容を付けて例外にする．
- [ ] **Step 4: 管理者権限なしで登録できるか確かめる**

通常権限のターミナルで実行する．

Run: `YuukaDev.PlayLedger.Recorder.exe --install-autostart` → `schtasks /Query /TN "PlayLedger Recorder" /V /FO LIST`

| 結果 | 対応 |
|---|---|
| 登録できた | そのまま進む |
| ログオンのトリガーが原因で拒否された | `includeLogonTrigger: false` で登録する形に `Install` を直す（1 分ごとの起動だけで，ログオンから 1 分以内に立ち上がる） |
| どちらも拒否された | ここで止めて，ユーザーに相談する（設計書 12 章の前提が崩れるため） |

結果を `docs/spike/2026-12-autostart.md` に書く．

- [ ] **Step 5: 復帰を手で確かめる**

| 確かめること | 期待 |
|---|---|
| 登録後，記録係をタスクマネージャーで強制終了する | 1 分以内にまた動いている |
| ゲームを動かしたまま記録係を強制終了し，復帰を待つ | セッションが 1 つのままつながっている（ログに `opened` が増えない） |
| 記録係が動いている間に 3 分待つ | プロセスは 1 つのまま |
| 「記録を止めて終了」のあと 2 分待つ | 起動してこない |
| サインアウトしてサインインし直す | 記録係が動いている |
| PC をスリープして 3 分後に戻す（ゲーム起動中） | スリープ前のセッションが閉じ，戻ったあとに新しいセッションができている |

- [ ] **Step 6: コミット** — `git commit -m "feat(recorder): 自動起動と復帰を追加"`

---

### Task 16: 通しの確認と文書

**Files:**
- Modify: `README.md`，`docs/superpowers/plans/2026-12-22-playledger-roadmap.md`

- [ ] **Step 1: 実際に 1 日使って確かめる**

監視フォルダとエミュレータを設定し（画面がないので `settings` 表へ直接入れる．入れ方は README に書く），Steam のゲーム，フォルダ置きのゲーム，エミュレータのゲームをそれぞれ 1 回以上遊ぶ．`sessions` 表とログを見て，開始と終了が実際と合っているかを確かめる．食い違いは issue にする．

- [ ] **Step 2: 全テストとカバレッジ**

Run: `dotnet test PlayLedger.slnx -c Release` → Expected: すべて成功
Run: Task 13 Step 5 のコマンド → Expected: 80% 以上

- [ ] **Step 3: README を更新する** — 「主な機能」（この時点でできること），「アーキテクチャ」（設計書 7 章の図），「はじめ方」（ビルド，`--install-autostart`，設定の入れ方）を書く．
- [ ] **Step 4: 順番表を更新する** — `roadmap.md` の計画 1 の状態を「完了」にし，計画 2 を書く準備ができたことを書く．
- [ ] **Step 5: コミットして `dev` に PR を出す** — `git commit -m "docs(readme): 記録の土台の使い方を追加"`
