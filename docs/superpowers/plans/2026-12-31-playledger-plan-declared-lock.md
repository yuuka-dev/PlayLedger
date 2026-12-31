# 宣言のロック（計画 1） Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 当日に画面のボタンで宣言した日だけ，選んだゲームを，宣言を受け取った時点から，出発の時刻＋ロックの長さまで，止める・起動させない．宣言は取り消せない．曜日の回は，いまのまま並んで動く．

**Architecture:** 回に種類（曜日／宣言）を持たせ，エンジン（Core の `LockEngine`）を，「いまの回は 1 つ」から「続いている回がいくつかあり，台帳の行ごとに，持ち主の回を覚える」形へ作り替える．宣言は，利用者のフォルダの別のファイル（`lock-declare.json`）に置き，止める役が取り込んで，宣言の回を状態に書く．画面は，ナビの下のボタンと確認の窓，設定の節の一覧を足す．判断は，これまでどおり，全部 Core に置く．

**Tech Stack:** C# / .NET 11，WinForms（止める役），WPF（画面），xUnit v3 + Microsoft.Testing.Platform．製品のコードに NuGet は足さない．

**Spec:** `docs/superpowers/specs/2026-12-31-playledger-declared-lock-design.md`（以下「設計書」）．土台は `2026-12-25-playledger-departure-lock-preview-design.md`（「先行版」）と `2026-12-24-playledger-departure-lock-design.md`（「本編」）．実装する人は，設計書の 6〜9 章，11 章，14 章を読む．

issue: #25．ブランチ: `feature/25-declared-lock`（dev から）．

この計画の範囲は，設計書 13 章の「順 1」．次は入れない: 覆い，「触らずに覆うゲーム」，ゲームごとの扱い（止める／画面を覆う）の表示（計画 2）．サービス，`Declare` キー，守る時間帯（本編の計画）．アンチチートの印がある選んだゲームは，この計画では，曜日の回と同じく「触らず，1 回知らせる」．

## Global Constraints

**名前と置き場所**

- 先行版の計画の決まりを引き継ぐ: 名前空間に `Lock` という区切りを作らない（Core は `YuukaDev.PlayLedger.Core.DepartureLock`）．`Lock` という名前の型は作らない．
- 宣言の置き場: `%LOCALAPPDATA%\PlayLedger\lock-declare.json`（`AppPaths.LockDeclarePath`）．非常口と終了の依頼（`lock-request.json`）とは，別のファイル．
- 設定の JSON と，状態のファイルは，版 2 にする．どちらも，版 1 を読める．書くのは版 2 だけ．
- 公開の文書と画面の文言では，「出勤」と書かず，「出発」と書く．機能の名前は「宣言のロック」，ボタンは「今日は出発する」．

**決まった値（`LockDefaults` の定数にする）**

| もの | 値 |
|---|---|
| 宣言の出発の時刻 | 受け取った時刻より後で，24 時間以内（ちょうど 24 時間は可）．`DeclareMaxAhead` = 24 時間 |
| 宣言の期限 | 置いた時刻から 60 秒まで（ちょうど 60 秒は可．いまの `RequestMaxAge`）．置いた時刻が，いまより先のものは断る |
| 宣言の回の終わり | 出発の時刻＋受け取ったときのロックの長さ（`LastGoodSettings.LockLength`） |
| 宣言の回の ID | `D` + 受け取った時刻の `yyyyMMdd'T'HHmmss'Z'` |
| 宣言の回だけが続いている間の見張り | 1 秒（`DeclaredInterval`）．曜日の回の間隔が当たるときは，短いほう |
| 画面が宣言の結果を待つ長さ | 10 秒（いまの `RequestTimeout`）．200 ミリ秒ごとに読む（`RequestPollInterval`） |
| 心拍が古い | 最後の心拍から 90 秒（`HeartbeatInterval` の 3 倍）を超えた |
| 「1 分」 | 60 秒．回ごとに 3 回（いまのまま） |

**してはいけないこと**

- 宣言の回を，外す・短くする・終わりを動かす道を作らない．宣言の回の `Released` は，いつも false．非常口（`Release`）は，曜日の回だけを外す．
- 宣言の回が，選んでいないゲームを，止めない・終了させない．
- 先行版の計画の「してはいけないこと」は，そのまま: 止める・終了させる権限で開くのは，「止める」と決めたプロセスだけ．台帳に書く前に止めない．記録係に，出発ロックの知識を入れない．判断を，Platform.Windows や exe や画面に書かない．個人のパス，実際のゲームの名前，利用者の PC の観測を，コード・テスト・文書・コミットに書かない（例は `D:\Games\Foo`，`E:\Emu\pcsx2-qt.exe` のような作りもの）．

**テストから，本物に触らない**

- `schtasks` を起こさない．記録係・止める役・画面の exe を起こさない．本物の多重起動の印を作らない．`%LOCALAPPDATA%\PlayLedger` を読み書きしない（一時フォルダを使う）．
- 本物のプロセスを止めるテストは足さない（この計画は，Windows の API の呼び方を変えない）．**実装のエージェントは，環境変数 `PLAYLEDGER_REAL_PROCESS` を立てない．**

**書き方**

- コメント，docstring，コミットのメッセージは日本語．句読点は「，」「．」．コミットは `<型>(スコープ): タイトル`．`Co-Authored-By` の行は付けない．本文の末尾に `refs #25`．
- 文言は 5 言語（`ja`，`ja-kansai`，`en`，`ja-inmu`，`ja-menhera`）に，同じキーで入れる（`LocalizerTests` が通ること）．
- 確かめ: `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build`．Core の行カバレッジ 80%．各 Task の「動かす」は，そのプロジェクトだけ（`dotnet test --project tests/<プロジェクト> -c Release`）でよい．Task 12 で，全体を 1 回動かす．
- テストの名前は `対象_条件_結果`．上に，日本語の 1 行のコメント．

**Task の重さ**: 見出しに【重】【軽】を付ける．【重】は，テストを先に書き，実装のエージェントの effort を high にする．

**レビュー**: 2 回．Task 7 のあと（Core と止める役の土台）と，最後のブランチ全体．

## Review Focus

設計書が黙っているが，使う人が踏みそうな入力．どれも，持ち主の Task にテストを足してある．

1. 版 1 の状態のファイルに，止めたゲームと確定した回が残ったまま，新しい版に入れ替える → 台帳も回も失わない．行の持ち主は，外していない回で補う（Task 2）．
2. 選んだゲームを足して保存した直後（止める役の 5 秒ごとの読み直しの前）に，宣言する → 新しい一覧で回ができる（Task 7）．
3. 確認の窓の時刻の欄に，全角で打つ（`１７：３０`）→ 17:30 として受け取る（Task 11）．
4. PC がスリープして，宣言の回の終わりを過ぎてから戻る → 何も止め直さない．止めたゲームは，「再開する」で戻せる（Task 4，Task 5）．
5. 「宣言する」を続けて 2 回押す・結果を待っている間にもう一度押す → 回は 1 つ．2 つ目は「もう宣言しています」（Task 6，Task 11）．

---

## File Structure

```
src/YuukaDev.PlayLedger.Core/
  AppPaths.cs                          （直す）LockDeclarePath
  Games/GameMerge.cs                   （直す）Groups（UntouchedSet から移す）
  Localization/Strings/*.json          （直す）lock.*，viewer.settings.lock.declared.*，viewer.declare.*
  DepartureLock/
    LockDefaults.cs                    （直す）DeclareMaxAhead，DeclaredInterval，HeartbeatStale
    LockSettings.cs / LockSettingsJson.cs      （直す）既定の出発の時刻，選んだゲーム，選んだエミュレータ．版 2
    LockState.cs / LockStateFile.cs            （直す）回の種類，持ち主，宣言の結果．版 2
    DeclaredSet.cs                     （新）選んだゲームの集合
    LockConfirmation.cs                （直す）Active，CurrentWeekly，UnfinishedDeclared．「1 日に 1 つ」は曜日の回だけ
    LockHolds.cs                       （新）行を，続いている回が持っているか
    LockTargetResolver.cs              （直す）DeclaredVerdict
    LockEngine*.cs / LockEngineTypes.cs        （直す）複数の回，「1 分」，様子，宣言，知らせ
    LockSchedule.cs                    （直す）DeclaredRoundId，ToUtc を internal に
    LockRequestFile.cs                 （直す）種類 Declare，DepartureUtc
    LockCadence.cs / LockService.cs    （直す）宣言の取り込み，見張りの間隔，自分で戻す道
    ReleasePlan.cs                     （直す）曜日の回だけを外す．HeldByDeclared
    LockOverview.cs / LockEditPreview.cs       （直す）宣言の回，非常口を出す条件，NotForDeclared
    AiGameCandidates.cs                （直す）選んだゲームを候補から除く
    DeclaredGameCandidates.cs          （新）選べるゲームとエミュレータ
    DeclarePreview.cs                  （新）時刻 → 出発の瞬間，終わり，長さ

src/YuukaDev.PlayLedger.Lock/
  LockDialogModel.cs / LockDialog.cs   （直す）見出し，ゲームごとの「再開する」，新しい知らせの文
  ReleaseFlow.cs / Program.cs          （直す）HeldByDeclared，宣言のファイルの場所

src/YuukaDev.PlayLedger.Viewer/
  Declare/DeclareButtonViewModel.cs    （新）ナビの下のボタンの裏側
  Declare/DeclareWindowModel.cs        （新）確認の窓の裏側
  Declare/DeclareWindow.xaml(.cs)      （新）確認の窓
  Declare/IDeclareDialog.cs，WindowsDeclareDialog.cs   （新）窓を出す窓口
  ShellViewModel.cs / MainWindow.xaml(.cs) / ViewerComposer.cs / App.xaml.cs   （直す）ボタンを置く，周期で読み直す
  Settings/ILockStore.cs / DatabaseLockStore.cs        （直す）登録したエミュレータも返す
  Settings/ILockControl.cs / WindowsLockControl.cs     （直す）TryDeclare，TryWithdrawDeclare
  Settings/LockSection*.cs / LockSectionView.xaml      （直す）宣言のロックの欄

tests/  それぞれの Tests プロジェクトに，上と対になるテスト．新しいファイル:
  Core.Tests/DepartureLock/LockEngineRoundsTests.cs，LockEngineDeclareTests.cs，DeclaredSetTests.cs，
  LockHoldsTests.cs，DeclarePreviewTests.cs，DeclaredGameCandidatesTests.cs
  Viewer.Tests/DeclareButtonViewModelTests.cs，DeclareWindowModelTests.cs
```

---

### Task 1【重】: 設定に，既定の出発の時刻と，選んだゲームを足す（版 2）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockSettings.cs`，`LockSettingsJson.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockSettingsJsonTests.cs`，`LockTestSettings.cs`
- `LockSettings` を位置引数で作っている所（製品とテスト．`FakeLockStore.Copy` を含む）を，全部直す．

**Interfaces:**
- Produces:

```csharp
public sealed record LockSettings(
    string TimeZoneId,
    IReadOnlyDictionary<DayOfWeek, TimeOnly> Weekly,
    IReadOnlyList<DateOverride> Overrides,
    int LockMinutes,
    int CutoffMinutes,
    IReadOnlyList<GameKey> AiGames,
    TimeOnly? DefaultDeparture,              // 宣言の窓に，はじめに入れる時刻．なければ null
    IReadOnlyList<GameKey> DeclaredGames,    // 宣言で止めるゲーム（Steam と監視フォルダだけ）
    IReadOnlyList<string> DeclaredEmulators) // 宣言で止めるエミュレータの exe（PathNormalizer.Normalize した形）
// Empty は，null と空の一覧．
// LockSettingsJson.Version == 2．キー: "DefaultDeparture"（"HH:mm" か null），"DeclaredGames"（Kind，Value），"DeclaredEmulators"（文字列）
```

- [ ] **Step 1: テストを書く**（`LockSettingsJsonTests`）
  - `Parse_Version1_IsLoaded_WithEmptyDeclared`: 版 1 の JSON（いまの形）→ `Loaded`．`DefaultDeparture is null`，`DeclaredGames` と `DeclaredEmulators` は空．
  - `Parse_Version1_WithDeclaredKeys_IsBroken`: 版 1 に `DeclaredGames` がある → `Broken`．
  - `RoundTrip_Version2_KeepsDeclared`: `DefaultDeparture` = 17:30，ゲーム 2 本，エミュレータ 1 つ → `Parse(Serialize(x))` が同じ中身．書いた JSON の `Version` は 2．
  - `Parse_Version3_IsBroken`．
  - `Validate_DeclaredEmulatorKindGame_IsRejected`: `DeclaredGames` に `GameKind.Emulator` の鍵 → 理由が 1 件．
  - `Validate_SameGameInAiAndDeclared_IsRejected`: 同じ鍵（値の大文字小文字が違う）が，`AiGames` と `DeclaredGames` にある → 理由が 1 件．
  - `Validate_DuplicateDeclared_IsRejected`（ゲーム，エミュレータの両方）．
  - `Validate_RelativeEmulatorPath_IsRejected`．
- [ ] **Step 2: 動かして，落ちるのを見る**（`dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests -c Release`）
- [ ] **Step 3: 実装する．** 版 1 は，足したキーがないものとして読む（あれば，知らないキーとして `Broken`）．`Validate` の理由の文は，いまの理由と同じ形にする．鍵の比べ方は `GameKeyComparer.Instance`，exe の場所は `StringComparer.OrdinalIgnoreCase`．
- [ ] **Step 4: 動かして，通るのを見る**（Core.Tests，Viewer.Tests，Lock.Tests）
- [ ] **Step 5: コミット** `feat(lock): 設定に，既定の出発の時刻と，宣言で止めるゲームを足す`

---

### Task 2【重】: 状態に，回の種類と，行の持ち主を足す（版 2）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/DeclaredSet.cs`
- Modify: `LockState.cs`，`LockStateFile.cs`，`LockConfirmation.cs`，`LockOverview.cs`（55 行目あたり），`LockEditPreview.cs`（44 行目あたり），`LockEngine.Stop.cs`（行を足す所に，持ち主を書く）
- Test: `LockStateFileTests.cs`，`LockConfirmationTests.cs`，`LockEngineFixture.cs`

**Interfaces:**
- Consumes: Task 1 の `LockSettings`．
- Produces:

```csharp
public enum RoundKind { Weekly, Declared }

public sealed record DeclaredSet(IReadOnlyList<GameKey> Games, IReadOnlyList<string> EmulatorExes)
{
    public static DeclaredSet Empty { get; }
    public bool IsEmpty { get; }
}

public enum DeclareOutcome { Accepted, NoSettings, AlreadyDeclared, DepartureNotFuture, DepartureTooFar, NoGames }
public sealed record DeclareResult(string RequestId, DeclareOutcome Outcome);

// ConfirmedRound の末尾に足す:  RoundKind Kind, DateTimeOffset DepartureUtc, DeclaredSet Declared
//   曜日の回: Kind = Weekly，DepartureUtc = StartUtc，Declared = Empty
// LedgerEntry の末尾に足す:     IReadOnlyList<string> Holders      // この行を持っている回の ID
// LockState の末尾に足す:       DeclaredSet LastGoodDeclared, DeclareResult? LastDeclare

// LockConfirmation
public static IEnumerable<ConfirmedRound> Active(LockState state, DateTimeOffset nowUtc);        // Unfinished のうち，StartUtc <= nowUtc．始まりの早い順
public static ConfirmedRound? CurrentWeekly(LockState state, DateTimeOffset nowUtc);             // Unfinished の曜日の回のうち，始まりがいちばん早いもの
public static ConfirmedRound? UnfinishedDeclared(LockState state, DateTimeOffset nowUtc);        // 終わっていない宣言の回（1 つまで）
// Unfinished と Current は，種類を問わないまま残す．
```

- テストの補助（`LockEngineFixture`）: `Entry(int pid, LedgerStage stage, int count, string game = "Foo", params string[] holders)`（省けば，`Confirmed()` の回の ID）．`DeclaredRound(string start = "09:00:00", string departure = "11:00:00", string end = "12:00:00", params GameKey[] games)`．`WithRounds(params ConfirmedRound[] rounds)`．

- [ ] **Step 1: テストを書く**
  - `LockStateFileTests.Load_Version1_IsMigrated_KeepsLedgerAndRounds`（Review Focus 1）: 版 1 のファイル（回 2 つ．片方は `Released`．台帳 1 行．版 1 の `LastGoodSettings`）→ `Loaded`．回は `Kind == Weekly`，`DepartureUtc == StartUtc`，`Declared.IsEmpty`．行の `Holders` は，外していない回の ID だけ．`LastGoodDeclared.IsEmpty`，`LastDeclare is null`．`LedgerUnreadable` は false のまま．
  - `LockStateFileTests.RoundTrip_Version2_KeepsDeclaredRoundAndHolders`: 宣言の回（`Declared` にゲーム 1 本とエミュレータ 1 つ），持ち主 2 つの行，`LastDeclare` → 同じ中身で戻る．
  - `LockStateFileTests.Load_Version2_MissingHolders_IsBroken`．
  - `LockConfirmationTests.Apply_DeclaredRoundOnSameDate_StillConfirmsWeekly`: 同じ `LocalDate` の宣言の回が状態にあっても，締め切りを過ぎた曜日の回は確定する．
  - `LockConfirmationTests.Active_ReturnsStartedUnreleasedUnfinished_InStartOrder`．
  - `LockConfirmationTests.CurrentWeekly_IgnoresDeclared`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する．** `LockStateFile.Version` = 2．版 1 は，読んでから上の形に直す（版 1 の中の `LastGoodSettings` は，Task 1 の読み方で読める）．`LockConfirmation.Apply`，`LockOverview` の `NextUnconfirmed`，`LockEditPreview.ConfirmsAtOnce` の「同じ日付の回があれば」は，曜日の回だけを見る．`LockEngine.Stop.cs` の行を足す所は，この Task では `Holders: [round.Id]` を書くだけ（複数の回は Task 4）．
- [ ] **Step 4: 動かして，通るのを見る**（いまあるテストが，全部通ること）
- [ ] **Step 5: コミット** `feat(lock): 状態に，回の種類と，行の持ち主を足す（版 2．版 1 から移す）`

---

### Task 3【重】: 選んだゲームの集合と，相手の決め方

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Games/GameMerge.cs`，`DepartureLock/UntouchedSet.cs`，`DeclaredSet.cs`，`LockTargetResolver.cs`
- Test: `DeclaredSetTests.cs`（新），`LockTargetResolverTests.cs`

**Interfaces:**
- Produces:

```csharp
// GameMerge（UntouchedSet.MergeGroups を，ここへ移す．UntouchedSet は，これを使う）
public static IReadOnlyDictionary<long, long> Groups(IReadOnlyList<Game> allGames);   // ゲームの ID → 組の代表の ID

// DeclaredSet
public static DeclaredSet Build(IReadOnlyList<GameKey> games, IReadOnlyList<string> emulatorExes, IReadOnlyList<Game> allGames);
public DeclaredSet Union(DeclaredSet other);
public bool Contains(GameKey group);   // Steam・Folder: Games にあるか．Emulator: group.Value が EmulatorExes にあるか

// LockTarget に足す（末尾．省けば null）
TargetVerdict? DeclaredVerdict   // null: 選んだゲームではない．それ以外: AntiCheat / MarkFailed / MarkPending / Stop（Untouched にはならない）

// LockTargetResolver.Resolve の末尾に足す（省けば null ＝ 選んだゲームはない）
DeclaredSet? declared = null
```

- `Build`: 統合でつながったゲームのどれかが選ばれていれば，つながった全部の鍵を入れる（`UntouchedSet.Build` の AI 用の印と同じ見方）．games 表にない鍵は，その鍵だけ．exe は `PathNormalizer.Normalize` する．
- `Resolve`: `Verdict`（曜日の回から見た扱い）は，いまのまま．`DeclaredVerdict` は，`declared.Contains(組の鍵)` のときだけ入れる．エミュレータは，exe だけで決める（読み込んでいるゲームも，AI 用の判断も見ない）．印の調べは，「触らないゲームでない組」と「選んだゲームの組」の両方に行う．

- [ ] **Step 1: テストを書く**
  - `DeclaredSetTests`: `Build_MergedGames_AllKeysAreIn`．`Build_KeyNotInGamesTable_IsKept`．`Contains_Emulator_MatchesByExePath_IgnoringCase`．`Contains_EmulatorGameKeyOfTitle_IsFalse`（タイトルから作ったゲームの鍵は，当たらない）．`Union_HasBoth_NoDuplicates`．
  - `LockTargetResolverTests`: `Resolve_DeclaredGame_HasDeclaredVerdictStop`．`Resolve_NotDeclared_DeclaredVerdictIsNull`．`Resolve_DeclaredAndAiMarked_VerdictUntouched_DeclaredVerdictStop`．`Resolve_DeclaredAndIgnored_StillScansMarks_DeclaredVerdictAntiCheat`（「今後記録しない」のゲームでも，選んだゲームなら印を調べる）．`Resolve_DeclaredEmulator_WithAiGameLoaded_DeclaredVerdictStop_AndNoNewDecisionNeeded`（`decideEmulators: false` でも Stop）．`Resolve_DeclaredNull_SameAsBefore`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 動かして，通るのを見る**
- [ ] **Step 5: コミット** `feat(lock): 宣言で止めるゲームの集合と，相手の決め方を足す`

---

### Task 4【重】: エンジンを，複数の回と，行の持ち主に合わせる

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockHolds.cs`
- Modify: `LockEngine.cs`，`LockEngine.Stop.cs`，`LockEngine.Ledger.cs`，`LockEngine.Commands.cs`，`LockEngineTypes.cs`
- Test: `LockEngineRoundsTests.cs`（新），`LockHoldsTests.cs`（新）．いまの `LockEngine*Tests` は，全部通ること．

**Interfaces:**
- Consumes: Task 2 の `Active`，`Holders`．Task 3 の `DeclaredVerdict`．
- Produces:

```csharp
public static class LockHolds
{
    // entry.Holders のうち，続いている回（LockConfirmation.Active）で，その回が組を手放して（HandsOff）いないもの．
    public static IReadOnlyList<ConfirmedRound> HoldersOf(LockState state, LedgerEntry entry, DateTimeOffset nowUtc);
    public static bool IsHeld(LockState state, LedgerEntry entry, DateTimeOffset nowUtc);
    public static IReadOnlyList<LedgerEntry> FreeRows(LockState state, DateTimeOffset nowUtc);   // 持ち主のいない行
}

// LockCommand に足す
public sealed record ResumeAll(string RequestId) : LockCommand;   // 故障のときの戻し道: 全部戻す．回は変えない
// LockNotice.Terminated の末尾に足す:  bool SelectedOnly = false   // 持ち主が，宣言の回だけ
```

決まり（設計書 8 章）．`Draft` の `CurrentRound`／`ActiveRound`／`UpdateActiveRound`／`ReleaseCurrentRound` は，なくす．

- **持ち主になれる回**（プロセス 1 つについて）: 続いている回のうち，「曜日の回で，`Verdict == Stop`」か「宣言の回で，`DeclaredVerdict == Stop`」で，その回が，その組を手放していないもの．
- **手放す**: `Verdict` が `AntiCheat`／`MarkFailed` なら，続いている曜日の回に．`DeclaredVerdict` が，それなら，続いている宣言の回に．`HandsOff` は，その回に書く．`Skipped` の知らせは，1 周期に，組ごとに 1 回まで．止めていた組に印が見つかったとき（いまの `ResumeAntiCheatGames`）は，印を見つけた種類の回が手放す．ほかの回が，まだ持っていれば，戻さない．
- **止める**: 持ち主になれる回が 1 つ以上あって，台帳にないプロセスを止める．行の `Holders` に，その回の ID を全部書く．もう台帳にあるプロセスは，足りない ID を `Holders` に足すだけ（重ねて止めない）．
- **`Dead`**: 続いている回の全部に書く．どれかにあれば，数えない．
- **ロックの間の起動**: いまの条件のまま．「新しい」は，作られたのが，持ち主になれる回のうち，いちばん早い始まり以後で，作られてから 30 秒以内．`Terminated` の `EndUtc` は，持ち主になれる回の，いちばん遅い終わり．`SelectedOnly` は，その回が全部，宣言の回のとき．
- **排他の全画面の待ち**（`BlockedSinceUtc`，`LastBeepUtc`）: 続いている回のうち，始まりがいちばん早い回に書く．
- **突き合わせ**: 「止めた」のに動いている行は，`IsHeld` なら止め直す（いまの `CanSuspendAgain` の条件．「この周期の一覧で止めるゲーム」は，持ち主の種類に合う扱いが `Stop` であること．「1 分」の最中かは，続いている回のどれかが最中か）．`IsHeld` でなければ，行を消す．
- **`Release`**: 終わっていない曜日の回のうち，始まりがいちばん早い 1 つを外す．そのあと，持ち主のいない行だけを戻す．台帳を読めなかったときの道（いまの `RestoreAll` の後半）でも，続いている宣言の回の相手（`DeclaredVerdict` が null でないもの）は，戻さない．
- **`ResumeAll`**: 依頼を取り込んで，いまの `RestoreAll` を全部の行に行う．回は変えない．
- **`SessionEnding`**: いまのまま（全部戻す）．
- **`Quit`**: 終わっていない回が，種類を問わず 1 つでもあれば，断る．
- **`ResumeGame`**: その組の行が，どれも `IsHeld` でないときだけ効く（いまは「回の最中でないとき」）．

- [ ] **Step 1: テストを書く**（`LockEngineRoundsTests`．補助は `LockEngineFixture`．`DeclaredRound()` は 09:00〜12:00，相手は Foo）
  - `Declared_SuspendsOnlyDeclaredTarget`: 宣言の回だけ．Foo（`DeclaredVerdict: Stop`）と Bar（`Verdict: Stop`，`DeclaredVerdict: null`）が動いている → `Suspend` は Foo だけ．行の `Holders` は，宣言の回の ID．
  - `Declared_LaunchedSelectedGame_IsTerminated_WithSelectedOnly`．
  - `Declared_LaunchedOtherGame_IsLeftAlone`: 操作なし，知らせなし．
  - `Declared_AntiCheatGame_IsHandedOffOnce_NoOperation`: `DeclaredVerdict: AntiCheat` → `Skipped` が 1 回．次の周期は出ない．`HandsOff` は宣言の回にだけある．
  - `BothRounds_SameGame_IsSuspendedOnce_WithBothHolders`．
  - `WeeklyStarts_WhileDeclaredHolds_AddsHolder_WithoutSuspend`．
  - `WeeklyEnds_DeclaredContinues_RowStays_AndResumeGameIsIgnored`．
  - `DeclaredEnds_WeeklyContinues_RowStays`．
  - `Release_ReleasesWeeklyOnly_ResumesRowsNotHeldByDeclared`: 行 Foo（持ち主: 両方），行 Bar（持ち主: 曜日）→ 曜日の回が `Released`．`Resume` は Bar だけ．宣言の回は，そのまま．
  - `Release_OnlyDeclaredRound_ChangesNothing_ButTakesRequest`: 回も台帳も変わらない．`HandledRequests` に ID が入る．
  - `ResumeAll_ResumesEverything_KeepsRounds`．続けて `ResumeAll_ThenNextCycle_SuspendsHeldGameAgain`: 戻したあとの周期で，Foo が動いていれば，`Suspend` が出る（終了ではなく）．
  - `Quit_WithUnfinishedDeclaredRound_IsRefused`．
  - `ResumedFromOutside_HeldByDeclared_IsSuspendedAgain` と `ResumedFromOutside_NotHeld_RowIsRemoved`．
  - `SessionEnding_ResumesAll_EvenIfHeldByDeclared`．
  - `AfterDeclaredEnd_NothingIsSuspendedAgain`（Review Focus 4）: 宣言の回と，止めた行がある状態で，`now` が終わりの 3 時間あと．Foo は止まったまま → 操作なし．行は残る．`LockHolds.IsHeld` は false．
  - `MarkFoundLater_DeclaredHandsOff_ButWeeklyStillHolds_NoResume`．
  - `LockHoldsTests`: `HoldersOf_SkipsEndedReleasedNotStartedAndHandedOff`．`FreeRows_ReturnsRowsWithoutActiveHolder`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する．** 回の書き換えは，ID で回を引いて行う（`Draft` に，ID で 1 つを作り直す手段を置く）．
- [ ] **Step 4: 動かして，通るのを見る**（いまある `LockEngine*Tests` と `LockServiceTests` が，変えずに通ること．変える必要が出たら，理由を報告に書く）
- [ ] **Step 5: コミット** `refactor(lock): エンジンを，複数の回と，行の持ち主に合わせる`

---

### Task 5【重】: 「1 分」と，様子（ダイアログに出す中身）

**Files:**
- Modify: `LockEngine.Minute.cs`，`LockEngine.View.cs`，`LockEngineTypes.cs`
- Test: `LockEngineRoundsTests.cs`，`LockEngineMinuteTests.cs`

**Interfaces:**
- Consumes: Task 4 の `LockHolds`．
- Produces:

```csharp
public sealed record StoppedGame(GameKey Group, string DisplayName, bool CanResume = false);   // CanResume: いま「再開する」で戻せる
public enum DialogHeading { Departure, Declared }
// LockView の末尾に足す:  DialogHeading Heading = DialogHeading.Departure
```

決まり:

- `LockView.CanUseMinute` は，下の「使えない」の裏．
- **「1 分」で戻す行**: 「止めた」行のうち，持ち主（続いている回）が 1 つ以上あって，その全部に残り（`MinutesUsed < 3`）がある行．持ち主のいない行は，相手にしない（「再開する」で戻せる）．
- **引く回**: 戻す行の持ち主の全部．それぞれ，`MinutesUsed` を 1 足し，同じ `MinuteEndsUtc` を入れる．
- **使えない**: 戻す行がない．または，続いている回のどれかが「1 分」の最中．
- **ほかのアプリも止めていたとき**（いまの `CheckOtherHolders`）: その「1 分」で引いた回（`MinuteEndsUtc` が同じ回）の全部に，1 回ずつ戻す．
- **「1 分」が終わったとき**: 「1 分の最中」の行は，`IsHeld` なら止め直し，そうでなければ，いまの「回の外」の扱い．
- **様子**:
  - `Games`: いまの決まりで出す．`CanResume` は，その組の行が，どれも `IsHeld` でないとき true．
  - `Mode`: 出すゲームがなく，全画面の待ちもなければ `None`．続いている回のどれかが「1 分」の最中なら `MinuteGrace`．出すゲームが，全部 `CanResume` なら `Ended`．それ以外は `Locked`．
  - `RoundEndUtc`: 出す行の持ち主のうち，いちばん遅い終わり．持ち主がなければ null．
  - `MinuteUsesLeft`: 出す行の持ち主のうち，残りがいちばん少ない回の残り．持ち主がなければ 0．
  - `MinuteEndsUtc`: 続いている回の `MinuteEndsUtc` のうち，いちばん遅いもの．
  - `Heading`: 持ち主のいる行があって，その持ち主が全部，宣言の回なら `Declared`．それ以外は `Departure`．
  - 全画面の待ち: 続いている回のうち，始まりがいちばん早い回の `BlockedSinceUtc` から出す．

- [ ] **Step 1: テストを書く**
  - `Minute_GameHeldByBoth_ChargesBothRounds`: 両方の回の `MinutesUsed` が 1．`MinuteEndsUtc` は同じ．`Resume` が出る．
  - `Minute_DeclaredExhausted_ResumesOnlyGamesNotHeldByIt`: 宣言の回の `MinutesUsed` = 3．Foo（持ち主: 両方），Bar（持ち主: 曜日）→ `Resume` は Bar だけ．曜日の回だけ 1 増える．
  - `Minute_NoEligibleRow_DoesNothing_AndViewCannotUseMinute`．
  - `Minute_OtherHolderDetected_RefundsEveryChargedRound`．
  - `MinuteEnds_HeldRowIsSuspendedAgain_UnheldRowIsDropped`．
  - `View_AllHoldersDeclared_HeadingIsDeclared` と `View_WeeklyHolder_HeadingIsDeparture`．
  - `View_RoundEndUtc_IsLatestHolderEnd` と `View_MinuteUsesLeft_IsSmallestAmongHolders`．
  - `View_WeeklyEnded_DeclaredContinues_BarCanResume_FooCannot_ModeLocked`．
  - `View_AfterAllRoundsEnd_ModeEnded_AllCanResume`（Review Focus 4 の続き）．
  - `ResumeGame_UnheldGame_WhileDeclaredRoundActive_Resumes`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する．** いまあるテストのうち，`Ended` の `StoppedGame` を比べているものは，`CanResume: true` に直す．
- [ ] **Step 4: 動かして，通るのを見る**
- [ ] **Step 5: コミット** `feat(lock): 「1 分」と様子を，回ごと・ゲームごとにする`

---

### Task 6【重】: 宣言の取り込みと，知らせ

**Files:**
- Modify: `LockEngine.Commands.cs`，`LockEngine.Notices.cs`，`LockEngine.cs`，`LockEngineTypes.cs`，`LockSchedule.cs`，`LockDefaults.cs`
- Test: `LockEngineDeclareTests.cs`（新），`LockEngineNoticeTests.cs`

**Interfaces:**
- Produces:

```csharp
// LockCommand に足す
public sealed record Declare(string RequestId, DateTimeOffset DepartureUtc) : LockCommand;
// LockNotice.Departure の末尾に足す:  bool GamesStop = true    // false: 宣言の回の知らせ（「ゲームが止まります」を添えない）
// LockSchedule
public static string DeclaredRoundId(DateTimeOffset receivedUtc);   // "D" + yyyyMMdd'T'HHmmss'Z'
// LockDefaults
public static readonly TimeSpan DeclareMaxAhead = TimeSpan.FromHours(24);
```

決まり（設計書 6.2）:

- `Declare` は，依頼を取り込んで（同じ ID は二度取り込まない），次の順に確かめ，結果を `LastDeclare` に書く．
  1. `LastGoodSettings` が null → `NoSettings`．
  2. 終わっていない宣言の回がある → `AlreadyDeclared`．
  3. `DepartureUtc <= NowUtc` → `DepartureNotFuture`．
  4. `DepartureUtc > NowUtc + DeclareMaxAhead` → `DepartureTooFar`．
  5. `LastGoodDeclared.IsEmpty` → `NoGames`．
  6. それ以外 → `Accepted`．回を足す: `Id` = `DeclaredRoundId(NowUtc)`，`Kind` = `Declared`，`StartUtc` = `NowUtc`，`DepartureUtc`，`EndUtc` = `DepartureUtc + LastGoodSettings.LockLength`，`LocalDate` = 出発の時刻の，設定のタイムゾーンでの日付，`Untouched` = 空，`Declared` = `LastGoodDeclared`，`Released` = false．
- `Declare` は，ほかの命令より先に扱う（同じ周期で，動いている選んだゲームを止める）．
- 回の相手は，Task 7 で，止める役が「回の写しと，いまの一覧の和」を対象の決めに渡す．エンジンは，`DeclaredVerdict` だけを見る．
- 知らせ: 外していない回のうち，`DepartureUtc > NowUtc` の回に，いまの決まり（30 分前と 10 分前．それぞれ 1 回）で出す．時刻は `DepartureUtc`．宣言の回は `GamesStop: false`．宣言の回と同じ `DepartureUtc` で始まる，外していない曜日の回があれば，宣言の回の知らせは出さない（出したことにする）．

- [ ] **Step 1: テストを書く**（`LockEngineDeclareTests`．状態は，`LastGoodSettings` = `W()`（60 分），`LastGoodDeclared` = Foo）
  - `Declare_Accepted_AddsDeclaredRound`: 10:00 に，出発 11:00 で宣言 → 回 1 つ．`StartUtc` 10:00，`DepartureUtc` 11:00，`EndUtc` 12:00，`Kind == Declared`，`Declared` に Foo，`Released == false`，`Id == "D20261223T100000Z"`．`LastDeclare == (id, Accepted)`．
  - `Declare_SameCycle_SuspendsRunningDeclaredGame`．
  - `Declare_DepartureEqualsNow_IsNotFuture`／`Declare_DepartureInPast_IsNotFuture`／`Declare_DepartureExactly24HoursAhead_IsAccepted`／`Declare_DepartureOneSecondOver24Hours_IsTooFar`．
  - `Declare_WhileDeclaredRoundUnfinished_IsAlreadyDeclared_AndAddsNothing`（Review Focus 5）と，`Declare_AfterPreviousEnded_IsAccepted`．
  - `Declare_NoDeclaredGames_IsNoGames`／`Declare_NoSettings_IsNoSettings`．
  - `Declare_SameRequestTwice_IsAppliedOnce`．
  - `Declare_ThenLockMinutesChanges_EndStays`: 回ができたあとで `LastGoodSettings.LockMinutes` を変えても，`EndUtc` は同じ．
  - `Declare_RejectedOnes_NeverAddRound`（理論: 上の 5 つの断りの全部で，`Rounds` が変わらない）．
  - `Notice_DeclaredRound_30And10MinutesBeforeDeparture_WithGamesStopFalse`．
  - `Notice_DeclaredRound_NothingAtRoundStart`．
  - `Notice_DeclaredWithin30Minutes_FirstNoticeAtOnce`: 出発の 20 分前に宣言 → その周期に，最初の知らせ．
  - `Notice_DeclaredAndWeeklyAtSameDeparture_OnlyWeeklyNotice`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 動かして，通るのを見る**
- [ ] **Step 5: コミット** `feat(lock): 宣言を取り込んで，宣言の回を作る`

---

### Task 7【重】: 止める役の周期（宣言のファイル，見張りの間隔，自分で戻す道）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/AppPaths.cs`，`DepartureLock/LockRequestFile.cs`，`LockService.cs`，`LockCadence.cs`，`LockDefaults.cs`，`src/YuukaDev.PlayLedger.Lock/Program.cs`（`CreateService` に場所を渡すだけ）
- Test: `LockServiceTests.cs`，`LockRequestFileTests.cs`，`LockCadenceTests.cs`

**Interfaces:**
- Consumes: Task 4 の `ResumeAll`，`LockHolds`．Task 6 の `Declare`．Task 3 の `Resolve(..., declared)`．
- Produces:

```csharp
public enum LockRequestKind { Release, Quit, Declare }
public sealed record LockRequest(string Id, LockRequestKind Kind, DateTimeOffset CreatedUtc, DateTimeOffset? DepartureUtc = null);
public static string AppPaths.LockDeclarePath { get; }                 // %LOCALAPPDATA%\PlayLedger\lock-declare.json
public sealed record LockServiceOptions(string StatePath, string RequestPath, IReadOnlyList<string> OwnExePaths, string DeclarePath);
public static readonly TimeSpan LockDefaults.DeclaredInterval = TimeSpan.FromSeconds(1);
```

決まり:

- **宣言のファイル**: 周期ごとに `DeclarePath` を読む．種類が `Declare` でない・`DepartureUtc` がない・置いた時刻が，いまより先・置いてから 60 秒を超えた（ちょうど 60 秒は取り込む）ものは，取り込まずに消す．それ以外は `LockCommand.Declare` にする．状態に書けたあとで，ID が同じなら消す（いまの `RemoveRequest` と同じ形）．
- **依頼のファイル（`RequestPath`）に `Declare` が来たら**: 取り込まずに消す．`CommandOf` は，種類ごとに書く（`Release` でないものを，全部 `Quit` にしない）．
- **宣言がある周期**: 5 秒の間隔を待たずに，データベースを読み直してから，決める（選んだゲームを足した直後の宣言に，新しい一覧を使う．読めなければ，最後に読めたもので進む）．
- **`KeepGood`**: `LastGoodDeclared` = `DeclaredSet.Build(settings.DeclaredGames, settings.DeclaredEmulators, games)`．
- **対象の決め**: 触らないゲームと，エミュレータの判断は，いまの決まりを，`CurrentWeekly` の回で行う．`declared` には，終わっていない宣言の回があるときだけ，`回.Declared.Union(LastGoodDeclared)` を渡す．ないときは渡さない．
- **見張りの間隔**（`LockCadence`）: 終わっていない宣言の回が続いている間は，一覧を取り，間隔は `DeclaredInterval`．曜日の回の決まり（0.5 秒，2 秒）が当たるときは，短いほう．
- **`TakeOver`**（非常口が，止まった止める役の代わりに戻す道）: `ResumeAll` で回す．`ReleaseNow` は，`Release` のまま．
- **「戻し終えた」の判定**（`IsAllResumed`）: 持ち主のいない行（`LockHolds.FreeRows`）がなく，`LedgerUnreadable` でもない．`TakeOver` のあとは，台帳が空．

- [ ] **Step 1: テストを書く**（`LockServiceTests`．補助の `WriteRequest` と同じ形で，`WriteDeclare(id, departure, age)` を足す）
  - `Declare_IsTaken_RoundAppears_FileIsRemoved`．
  - `Declare_Exactly60SecondsOld_IsTaken`／`Declare_61SecondsOld_IsRemoved_WithoutRound`／`Declare_CreatedInFuture_IsRemoved_WithoutRound`．
  - `Declare_InRequestFile_IsRemoved_AndStopperDoesNotQuit`（いまの `CommandOf` の穴）．
  - `ReleaseInDeclareFile_IsRemoved_AndNothingIsReleased`．
  - `Declare_RightAfterSettingsChange_UsesNewDeclaredGames`（Review Focus 2）: 設定に Bar を足して，時刻を進めずに宣言 → 回の `Declared` に Bar がある．
  - `Declare_ThenTicks_SuspendsDeclaredGame_NotOthers`．
  - `DeclaredGameAddedAfterDeclare_IsSuspendedInSameRound` と `DeclaredGameRemovedAfterDeclare_StaysTarget`（設計書 7 章の「和」）．
  - `DeclaredRound_SurvivesRestart_AndTerminatesLaunch`: 同じ状態の場所で，`LockService` を作り直す．
  - `TakeOver_ResumesAll_KeepsDeclaredRound_ThenNextTickSuspendsAgain`．
  - `ReleaseNow_WithGameHeldByDeclared_ReportsDone_AndGameStaysSuspended`．
  - `LockCadenceTests.DeclaredRoundActive_ListsEverySecond`／`DeclaredAndWeeklyNear_UsesShorterInterval`／`DeclaredRoundEnded_FallsBackToIdle`．
  - `LockRequestFileTests.RoundTrip_Declare_KeepsDepartureUtc`／`Read_OldShapeWithoutDepartureUtc_IsRead`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 動かして，通るのを見る**（Core.Tests，Lock.Tests，Platform.Windows.Tests のビルド）
- [ ] **Step 5: コミット** `feat(lock): 止める役が，宣言のファイルを取り込む`

**ここで，レビュー 1 回目**（Task 1〜7．Core と止める役の土台）．

---

### Task 8【重】: 止める役の窓と，非常口

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/DepartureLock/ReleasePlan.cs`，`src/YuukaDev.PlayLedger.Lock/LockDialogModel.cs`，`LockDialog.cs`，`ReleaseFlow.cs`，`Program.cs`，`src/YuukaDev.PlayLedger.Core/Localization/Strings/*.json`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/ReleasePlanTests.cs`（なければ作る），`tests/YuukaDev.PlayLedger.Lock.Tests/LockDialogModelTests.cs`，`ReleaseFlowTests.cs`

**Interfaces:**
- Consumes: Task 5 の `LockView.Heading`，`StoppedGame.CanResume`．Task 4 の `LockHolds`，`Terminated.SelectedOnly`．Task 6 の `Departure.GamesStop`．
- Produces:

```csharp
public enum ReleaseStep { Nothing, WaitThenRelease, ReleaseNow, HeldByDeclared }
internal enum ReleaseOutcome { NothingToDo, Cancelled, HandledByStopper, TakenOver, Failed, HeldByDeclared }
```

決まり（設計書 9.1）:

- `ReleasePlan.For`: 読めない → `ReleaseNow`．終わっていない曜日の回（`CurrentWeekly`）がある → `WaitThenRelease`（その回）．持ち主のいない行がある・`LedgerUnreadable` → `ReleaseNow`．台帳に行はあるが，全部，宣言の回が持っている → `HeldByDeclared`．それ以外 → `Nothing`．
- `ReleaseFlow`: `HeldByDeclared` のときは，待たずに依頼を置き，止める役の応えを 10 秒待つ．応えれば，結果は `HeldByDeclared`（何も戻さない）．応えなければ，いまの「自分で戻す」道（結果は `TakenOver` か `Failed`）．ほかの道の「戻し終えた」は，Task 7 の判定（持ち主のいない行がない）で見る．
- ダイアログ: `Heading == Declared` のときの見出しは，新しい文．「再開する」のボタンは，`Mode` に関わらず，`CanResume` のゲームに出す．
- 文言（`ja` の文．ほかの 4 言語は，同じキーで，その言語の調子に合わせる）:

| キー | 日本語 |
|---|---|
| `lock.dialog.declared.stopped` | `宣言のロック中です．ゲームを止めました．` |
| `lock.notice.departureOnly` | `出発まで {0} 分です．` |
| `lock.notice.departureOnly.final` | `最終警告．出発まで {0} 分です．` |
| `lock.message.terminatedSelected` | `宣言のロック中のため，{0} を終了しました．{1} まで，このゲームを起動できません．` |
| `lock.release.heldByDeclared` | `宣言のロックが続いているので，止めているゲームは戻せません．` |

- [ ] **Step 1: テストを書く**
  - `ReleasePlanTests`: `For_UnfinishedWeekly_WaitsForThatRound_EvenIfDeclaredIsEarlier`．`For_OnlyDeclared_NoRows_IsNothing`．`For_OnlyDeclared_AllRowsHeld_IsHeldByDeclared`．`For_DeclaredAndFreeRow_IsReleaseNow`．`For_Broken_IsReleaseNow`．
  - `ReleaseFlowTests`: `Flow_HeldByDeclared_StopperAnswers_IsHeldByDeclared_WithoutTakeOver`．`Flow_HeldByDeclared_StopperSilent_TakesOver`．`Flow_WeeklyReleased_RowHeldByDeclaredStays_IsHandledByStopper`（いまの `Flow_StopperAnswers_ButRowsStay_IsFailed_WithoutTakeOver` は，持ち主のいない行が残る場合として残す）．`MessageKey_HeldByDeclared_IsItsOwnKey`．
  - `LockDialogModelTests`: `For_HeadingDeclared_UsesDeclaredHeading`．`For_LockedMode_ShowsResumeButtonOnlyForCanResumeGames`．`NoticeText_DepartureWithoutGamesStop_DoesNotMentionStopping`．`NoticeText_TerminatedSelectedOnly_UsesSelectedText`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する．** `Program.CreateService` は，`AppPaths.LockDeclarePath` を渡す．
- [ ] **Step 4: 動かして，通るのを見る**（`LocalizerTests` を含む）
- [ ] **Step 5: コミット** `feat(lock): 止める役の窓と非常口を，宣言の回に合わせる`

---

### Task 9【重】: 画面の裏側（Core の部品と，窓口）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/DeclarePreview.cs`，`DeclaredGameCandidates.cs`
- Modify: `AiGameCandidates.cs`，`LockOverview.cs`，`LockEditPreview.cs`，`LockSchedule.cs`，`src/YuukaDev.PlayLedger.Viewer/Settings/ILockStore.cs`，`DatabaseLockStore.cs`，`ILockControl.cs`，`WindowsLockControl.cs`，`App.xaml.cs`（`WindowsLockControl` に，宣言のファイルを渡す）
- Test: `DeclarePreviewTests.cs`（新），`DeclaredGameCandidatesTests.cs`（新），`LockOverviewTests.cs`，`LockEditPreviewTests.cs`，`Viewer.Tests` の `WindowsLockControlTests.cs`，`DatabaseLockStoreTests.cs`，`FakeLockStore.cs`，`FakeLockControl.cs`

**Interfaces:**
- Produces:

```csharp
public sealed record DeclarePreview(DateTimeOffset DepartureUtc, DateTimeOffset EndUtc, bool EndsTomorrow, TimeSpan Length);
public static class DeclarePreviews
{
    // 「いまより後で，いちばん近いその時刻」．設定のタイムゾーンで読む．Length は，いまから終わりまで．
    public static DeclarePreview For(LockSettings settings, TimeOnly departure, DateTimeOffset nowUtc);
}

public sealed record DeclaredCandidate(GameKey? Game, string? EmulatorExe, string DisplayName, string? Platform);
public static class DeclaredGameCandidates
{
    public static IReadOnlyList<DeclaredCandidate> From(
        IReadOnlyList<Game> allGames, IReadOnlyList<EmulatorRegistration> emulators, LockSettings settings);
}

// AiGameCandidates.From の末尾に足す:  IReadOnlyList<GameKey>? declared = null   // 選んだゲーム（つながったものを含む）は，候補にしない

// LockOverview の末尾に足す:  ConfirmedRound? Declared    // 終わっていない宣言の回
// LockOverviewBuilder.Build の末尾に足す:  bool stopperAlive = true

public enum EditEffect { Normal, NotForToday, ConfirmsNow, NotForDeclared }

// LockStoreRead の末尾に足す:  IReadOnlyList<EmulatorRegistration>? Emulators = null   // 記録の設定の，登録したエミュレータ
// ILockControl に足す
bool TryDeclare(string requestId, DateTimeOffset departureUtc);   // 宣言を置く
bool TryWithdrawDeclare(string requestId);                        // 置いた宣言が，まだあれば消す（ID が同じときだけ）．消せた・もうなかったら true
```

決まり:

- `DeclarePreviews.For`: 設定のタイムゾーンの，今日の日付のその時刻を，`LockSchedule` と同じ直し方（夏時間で，ない時刻・2 回ある時刻）で瞬間にする．それが，いま以前なら，次の日の同じ時刻．`EndUtc` = 出発＋`settings.LockLength`．`EndsTomorrow` は，終わりの日付（設定のタイムゾーン）が，今日より後のとき．
- `DeclaredGameCandidates.From`: ゲームは，統合元でなく，「今後記録しない」でなく，種別が Steam か監視フォルダで，もう選んでいなくて（つながったものを含む），AI 用の印もない（つながったものを含む）もの．エミュレータは，登録したもののうち，まだ選んでいないもの（名前は，種類の表示名と exe のファイル名）．名前の順．ゲームが先，エミュレータが後．
- `LockOverview`: `Next`，`NextIsConfirmed`，`NextCutoffUtc`，`MinutesUsed` は，曜日の回（`CurrentWeekly`）で出す．`CanTurnOff` は，終わっていない回が，種類を問わず，ないとき．`ShowsRelease` は，「終わっていない曜日の回がある」「持ち主のいない行がある」「`LedgerUnreadable`」「状態が読めない」「`stopperAlive` が false で，台帳に行がある」のどれか．`Stopped` は，`CanResume` を入れる．
- `LockEditPreview.For`: いまの決まりのあとに，`NotForDeclared` を足す（優先は `ConfirmsNow` → `NotForToday` → `NotForDeclared`）．当たるのは，終わっていない宣言の回があって，「その回の `Declared` にあるゲーム・エミュレータを，設定の一覧から外す」か，「その回の `Declared` にあるゲームに，AI 用の印を足す」とき．AI 用の印を足すことが，いまは，曜日の回が確定していれば `NotForToday` になるのは，そのまま．
- `WindowsLockControl`: 宣言は，`LockRequestFile`（場所は `AppPaths.LockDeclarePath`）に，種類 `Declare` で置く．置いた時刻は，`TimeProvider` の，いま．

- [ ] **Step 1: テストを書く**
  - `DeclarePreviewTests`（設定は東京．ロック 60 分）: `For_TimeLaterToday_IsToday`（10:00 に 17:30 → 出発は今日 17:30，終わり 18:30，`EndsTomorrow == false`，`Length` 8 時間 30 分）．`For_TimeAlreadyPassed_IsTomorrow`（17:40 に 17:30 → あす 17:30，`EndsTomorrow == true`）．`For_TimeEqualsNow_IsTomorrow`．`For_EndCrossesMidnight_EndsTomorrow`（22:00 に 23:30 → 終わり 0:30）．`For_DaylightSavingGap_MovesForward`（夏時間のある地域で，ない時刻）．`For_DaylightSavingOverlap_SameInstantAsSchedule`（2 回ある時刻．同じ日の曜日の回の始まりと，同じ瞬間になる）．
  - `DeclaredGameCandidatesTests`: `From_ExcludesMergedSources_Ignored_EmulatorGames`．`From_ExcludesAlreadyDeclared_IncludingMerged`．`From_ExcludesAiMarked_IncludingMerged`．`From_ListsRegisteredEmulators_NotYetDeclared`．`From_OrdersGamesThenEmulators_ByName`．
  - `AiGameCandidates`: `From_ExcludesDeclaredGames_IncludingMerged`．
  - `LockOverviewTests`: `Build_OnlyDeclaredRound_NoRelease_CannotTurnOff`．`Build_DeclaredAndFreeRow_ShowsRelease`．`Build_StopperNotAlive_WithRows_ShowsRelease`．`Build_StopperNotAlive_NoRows_NoRelease`．`Build_NextIsWeekly_EvenWhenDeclaredIsEarlier`．`Build_Declared_IsTheUnfinishedDeclaredRound`．
  - `LockEditPreviewTests`: `For_RemovingDeclaredGame_DuringDeclaredRound_IsNotForDeclared`．`For_RemovingDeclaredGame_NoRound_IsNormal`．`For_AddingDeclaredGame_DuringDeclaredRound_IsNormal`．`For_AddingAiMarkToGameInRound_IsNotForDeclared`．`For_ConfirmsNow_WinsOverNotForDeclared`．
  - `WindowsLockControlTests`: `TryDeclare_WritesDeclareRequest_WithDepartureAndNow`．`TryWithdrawDeclare_SameId_Deletes`／`_OtherId_Keeps`／`_NoFile_IsTrue`．
  - `DatabaseLockStoreTests`: `Read_ReturnsRegisteredEmulators`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する．** `LockSchedule` の，日時を瞬間に直す所（いまは private の `ToUtc`）を，internal にして使う．
- [ ] **Step 4: 動かして，通るのを見る**
- [ ] **Step 5: コミット** `feat(viewer): 宣言の窓と設定の節の，裏側の部品を足す`

---

### Task 10【重】: 設定の節に，宣言のロックの欄を足す

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/Settings/LockSectionViewModel.cs`，`LockSectionRows.cs`，`LockSectionView.xaml`，`src/YuukaDev.PlayLedger.Core/Localization/Strings/*.json`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/LockSectionViewModelTests.cs`，`LockSectionViewTests.cs`

**Interfaces:**
- Consumes: Task 9 の `DeclaredGameCandidates`，`LockOverview.Declared`，`EditEffect.NotForDeclared`，`LockStoreRead.Emulators`．
- Produces（`LockSectionViewModel` に足す．AI 用の印の欄と，同じ型で作る）:

```csharp
public string DefaultDepartureText { get; set; }                    // 「17:30」．空なら，なし
public Task CommitDefaultDepartureAsync();                          // 欄を離れたときに保存する（曜日の欄と同じ）
public ObservableCollection<DeclaredGameRow> DeclaredGames { get; }
public IReadOnlyList<DeclaredCandidate> DeclaredCandidates { get; }
public DeclaredCandidate? SelectedDeclaredCandidate { get; set; }
public RelayCommand AddDeclaredCommand { get; }
public Task AddDeclaredAsync();
public Task RemoveDeclaredAsync(DeclaredGameRow row);
public bool ShowsDeclaredEmulatorNote { get; }                      // AI 用の印のゲームがあって，エミュレータを選ぼうとしている・選んでいる
public string? DeclaredRoundText { get; }                           // 「いまの宣言: 12/31（木）18:30 まで（残り 9:20）」．なければ null．周期の読み直しで更新する
// LockSectionRows.cs
public sealed record DeclaredGameRow(GameKey? Game, string? EmulatorExe, string Name, RelayCommand RemoveCommand);
```

決まり:

- 欄の並びは，設計書 11 章の図のとおり（「触らずに覆うゲーム」は，計画 2）．一覧の「止める／画面を覆う」の札も，計画 2．
- 一覧の下に，注意の文を出す（いつも）: `viewer.settings.lock.declared.onlineNote`．
- 保存は，いまの `SaveAsync` の道を通す．`NotForDeclared` のときは，保存の前に確かめる（`viewer.settings.lock.confirm.notForDeclared`）．
- 時刻の欄は，`TimeText.TryParseTime` で読む（全角も受ける）．読めなければ，保存せずに，いまの欄と同じ知らせを出す．
- AI 用の印の候補は，`AiGameCandidates.From(games, aiGames, declaredGames)` で作る（選んだゲームは，出ない）．
- `ShowsRelease` は，`LockOverviewBuilder.Build(..., stopperAlive)` で出す．`stopperAlive` は，「止める役が動いていて（`ILockControl.IsRunning`），最後の心拍から 90 秒を超えていない」．
- 文言（`ja`）:

| キー | 日本語 |
|---|---|
| `viewer.settings.lock.declared.title` | `宣言のロック（「今日は出発する」を押した日だけ）` |
| `viewer.settings.lock.declared.defaultDeparture` | `既定の出発の時刻` |
| `viewer.settings.lock.declared.games` | `宣言で止めるゲーム` |
| `viewer.settings.lock.declared.emulatorNote` | `選んだエミュレータは，AI に遊ばせるゲームを読み込んでいても，止めます．` |
| `viewer.settings.lock.declared.onlineNote` | `オンラインのゲーム（アンチチートがあるもの）は，まだ選ばないでください．印が見つからないと，止めてしまいます．` |
| `viewer.settings.lock.declared.current` | `いまの宣言: {0} まで（残り {1}）` |
| `viewer.settings.lock.confirm.notForDeclared` | `いまの宣言には効きません（次の宣言から効きます）．保存しますか？` |

- [ ] **Step 1: テストを書く**（`LockSectionViewModelTests`．`FakeLockStore`，`FakeLockControl` を使う）
  - `AddDeclared_Game_SavesAndListsIt_AndRemovesFromCandidates`．
  - `AddDeclared_Emulator_SavesNormalizedExe`．
  - `RemoveDeclared_NoRound_SavesWithoutConfirm`．
  - `RemoveDeclared_DuringDeclaredRound_AsksConfirm_AndKeepsWhenDeclined`．
  - `DeclaredGame_IsNotInAiCandidates` と `AiMarkedGame_IsNotInDeclaredCandidates`．
  - `CommitDefaultDeparture_FullWidth_Saves1730`．`CommitDefaultDeparture_Empty_SavesNull`．`CommitDefaultDeparture_Unreadable_DoesNotSave_ShowsMessage`．
  - `DeclaredRoundText_ShowsEndAndRemaining_WhenDeclaredRoundUnfinished` と `DeclaredRoundText_IsNull_AfterRoundEnds`．
  - `ShowsDeclaredEmulatorNote_EmulatorDeclared_AndAiEmulatorGameExists_IsTrue` と `_NoAiEmulatorGame_IsFalse`（AI 用の印に，種別がエミュレータの鍵があるかで見る）．
  - `ShowsRelease_OnlyDeclaredRound_IsFalse`．`ShowsRelease_StopperStale_WithRows_IsTrue`．
  - `StateUnreadable_DoesNotSaveDeclaredChanges`（いまの，読めないときの決まりが，足した欄にも効く）．
  - `LockSectionViewTests`: 足した欄が，裏側につながっている（いまのテストと同じ形で）．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 動かして，通るのを見る**（`LocalizerTests` を含む）
- [ ] **Step 5: コミット** `feat(viewer): 設定の節に，宣言のロックの欄を足す`

---

### Task 11【重】: ナビの下のボタンと，確認の窓

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Declare/DeclareButtonViewModel.cs`，`DeclareWindowModel.cs`，`DeclareWindow.xaml`，`DeclareWindow.xaml.cs`，`IDeclareDialog.cs`，`WindowsDeclareDialog.cs`
- Modify: `ShellViewModel.cs`，`MainWindow.xaml`，`MainWindow.xaml.cs`，`ViewerComposer.cs`，`App.xaml.cs`，`src/YuukaDev.PlayLedger.Core/Localization/Strings/*.json`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/DeclareButtonViewModelTests.cs`（新），`DeclareWindowModelTests.cs`（新），`MainWindowTests.cs`

**Interfaces:**
- Consumes: Task 9 の `DeclarePreviews`，`TryDeclare`，`TryWithdrawDeclare`，`LockOverview`．Task 2 の `DeclareResult`．
- Produces:

```csharp
public sealed record DeclareDialogRequest(TimeOnly? DefaultDeparture, IReadOnlyList<string> GameNames, Func<TimeOnly, DeclarePreview> Preview);
public interface IDeclareDialog { TimeOnly? Ask(DeclareDialogRequest request); }   // やめたら null

public sealed class DeclareWindowModel(DeclareDialogRequest request, Localizer text, DisplayFormat format) : ObservableObject
{
    public string TimeText { get; set; }            // はじめは，既定の時刻（なければ空）
    public IReadOnlyList<string> GameNames { get; }
    public string? PreviewText { get; }             // 「いまから 12/31（木）18:30 まで（これから 9 時間 20 分），次のゲームを始められません．」
    public bool EndsTomorrow { get; }               // true なら，窓が，終わりの日付を目立たせる
    public bool CanConfirm { get; }                 // 時刻を読めたとき
    public TimeOnly? Departure { get; }
}

public sealed class DeclareButtonViewModel(
    ILockStore store, ILockControl control, IDeclareDialog dialog, Localizer text, DisplayFormat format,
    TimeProvider time, Func<TimeSpan, Task>? delay = null) : ObservableObject
{
    public string Label { get; }          // 「今日は出発する」か，「18:30 まで，選んだゲームを始められません」
    public bool CanDeclare { get; }
    public string? Reason { get; }        // 押せない理由（ツールチップに出す）
    public string? Message { get; }       // 直前の結果
    public bool IsBusy { get; }
    public RelayCommand DeclareCommand { get; }
    public Task RefreshAsync();
    public Task DeclareAsync();
}

// ShellViewModel
public ShellViewModel(IReadOnlyList<ScreenEntry> screens, DeclareButtonViewModel? declare = null);
public DeclareButtonViewModel? Declare { get; }
public void Replace(IReadOnlyList<ScreenEntry> screens, int selectedIndex, DeclareButtonViewModel? declare = null);
```

決まり（設計書 6.1）:

- ボタンは，ナビの `DockPanel` のいちばん下（`ListBox` より前に，`DockPanel.Dock="Bottom"` で置く）．`ShellViewModel.Declare` が null のとき（`--database` で開いたとき，など）は，出さない．
- `MainWindow` の周期（5 秒）で，選んでいる画面に加えて，`Declare.RefreshAsync()` も呼ぶ．
- 押せないとき（`CanDeclare == false`）と，その理由:

| 条件（上から順） | `Label` | `Reason` |
|---|---|---|
| 状態を読めない | 今日は出発する | `viewer.declare.reason.stateUnreadable` |
| 終わっていない宣言の回がある | `viewer.declare.active`（終わりの時刻） | なし |
| 止める役が動いていない | 今日は出発する | `viewer.declare.reason.notRunning` |
| 選んだゲームもエミュレータもない | 今日は出発する | `viewer.declare.reason.noGames` |

- `DeclareAsync`: 窓を出す（`GameNames` は，選んだゲームとエミュレータの名前）→ 時刻が返ったら，`Preview` で出発の瞬間を出し，新しい ID で `TryDeclare` → 200 ミリ秒ごとに状態を読み，`LastDeclare.RequestId` が同じになるのを，10 秒まで待つ．
  - `Accepted` → `viewer.declare.done`．
  - ほかの結果 → `viewer.declare.rejected.<結果の名前>`．
  - 10 秒たっても現れない → `TryWithdrawDeclare` → もう 1 回だけ状態を読む．現れていれば，上のとおり．なければ `viewer.declare.failed`．
  - 置けなかった（`TryDeclare` が false）→ `viewer.declare.failed`．
  - 待っている間は `IsBusy`．`IsBusy` の間は，`DeclareCommand` が効かない（Review Focus 5）．
- 確認の窓: 既定のボタンを置かない（`IsDefault` を付けない）．「宣言する」は `Focusable="False"` にして，マウスで押したときだけ効くようにする．「やめる」は，Esc でも効く．時刻を読めない間は，「宣言する」を押せない．`EndsTomorrow` のときは，終わりの文を，注意の色（テーマの名前で参照する）にする．
- 文言（`ja`）:

| キー | 日本語 |
|---|---|
| `viewer.declare.button` | `今日は出発する` |
| `viewer.declare.active` | `{0} まで，選んだゲームを始められません` |
| `viewer.declare.reason.notRunning` | `出発ロックが動いていません（設定 → 出発ロック）．` |
| `viewer.declare.reason.noGames` | `宣言で止めるゲームを，まだ選んでいません（設定 → 出発ロック）．` |
| `viewer.declare.reason.stateUnreadable` | `出発ロックの状態を読めませんでした．` |
| `viewer.declare.window.title` | `今日は出発する` |
| `viewer.declare.window.departure` | `出発の時刻` |
| `viewer.declare.window.preview` | `いまから {0} まで（これから {1}），次のゲームを始められません．` |
| `viewer.declare.window.previewTomorrow` | `いまから，あす {0} まで（これから {1}），次のゲームを始められません．` |
| `viewer.declare.window.warning` | `宣言すると，取り消せません．時刻も変えられません．` |
| `viewer.declare.window.confirm` | `宣言する` |
| `viewer.declare.window.cancel` | `やめる` |
| `viewer.declare.done` | `宣言しました．{0} まで，選んだゲームを始められません．` |
| `viewer.declare.failed` | `宣言できませんでした．出発ロックが動いているかを確かめてください．` |
| `viewer.declare.rejected.AlreadyDeclared` | `もう宣言しています．` |
| `viewer.declare.rejected.DepartureNotFuture` | `出発の時刻が，過ぎています．` |
| `viewer.declare.rejected.DepartureTooFar` | `出発の時刻が，24 時間より先です．` |
| `viewer.declare.rejected.NoGames` | `宣言で止めるゲームを，まだ選んでいません．` |
| `viewer.declare.rejected.NoSettings` | `出発ロックの設定を読めませんでした．` |

- [ ] **Step 1: テストを書く**
  - `DeclareWindowModelTests`: `TimeText_FullWidth_IsRead_As1730`（Review Focus 3）．`TimeText_Unreadable_CannotConfirm_NoPreview`．`TimeText_Empty_CannotConfirm`．`Default_IsShownAsHHmm`．`Preview_Tomorrow_UsesTomorrowText_AndFlag`．
  - `DeclareButtonViewModelTests`（待ちは，渡した `delay` で進める．本物の時間を待たない）:
    - `Refresh_StopperNotRunning_CannotDeclare_WithReason`／`Refresh_NoDeclaredGames_CannotDeclare_WithReason`／`Refresh_DeclaredRoundUnfinished_ShowsEndInLabel_CannotDeclare`／`Refresh_StateUnreadable_CannotDeclare`／`Refresh_Ready_CanDeclare`．
    - `Declare_DialogCancelled_WritesNothing`．
    - `Declare_Accepted_ShowsDone_AndRefreshes`: 窓の代役が 17:30 を返す → `TryDeclare` が 1 回．代役の状態に `LastDeclare(同じ ID, Accepted)` と回を入れる → `Message` が `viewer.declare.done`，`CanDeclare == false`．
    - `Declare_Rejected_ShowsReasonOfOutcome`（`AlreadyDeclared`）．
    - `Declare_NoAnswerIn10Seconds_Withdraws_ThenShowsFailed`: `TryWithdrawDeclare` が，同じ ID で 1 回．
    - `Declare_AnswerArrivesDuringWithdraw_ShowsDone`．
    - `Declare_WriteFails_ShowsFailed_WithoutWaiting`．
    - `Declare_WhileBusy_SecondPressIsIgnored`（Review Focus 5）: 1 つ目が待っている間に，もう一度 → 窓の代役が呼ばれたのは 1 回．
    - `Declare_AnswerOfOtherRequestId_IsNotMine`: `LastDeclare` の ID が違う間は，待ち続ける．
  - `MainWindowTests`: `Nav_ShowsDeclareButton_WhenShellHasDeclare`．`Nav_HidesDeclareButton_WhenNull`．`Tick_RefreshesDeclareButton`．
- [ ] **Step 2: 動かして，落ちるのを見る**
- [ ] **Step 3: 実装する．** `ViewerComposer` は，`_lockControl is not null` のときだけ，ボタンの裏側を作り，言語やテーマを替えたとき（`Rebuild`）にも作り直して，`Shell.Replace` に渡す．`WindowsDeclareDialog` は，`DeclareWindow` を，持ち主を主の窓にして，モーダルで出す．
- [ ] **Step 4: 動かして，通るのを見る**（`LocalizerTests` を含む）
- [ ] **Step 5: コミット** `feat(viewer): ナビの下に「今日は出発する」と，確認の窓を足す`

---

### Task 12【軽】: 文書と，全体の確かめ

**Files:**
- Modify: `README.md`（主な機能に，宣言のロックを 1〜2 行），この計画の末尾（「実装のときに変えたこと」「直していない所」「手で動かす確認」）

- [ ] **Step 1:** `dotnet build PlayLedger.slnx -c Release` → 警告なしで通る．
- [ ] **Step 2:** `dotnet test --solution PlayLedger.slnx -c Release --no-build` → 失敗 0．Core の行カバレッジ 80% 以上（CI と同じコマンド）．
- [ ] **Step 3:** README に足す．この計画の末尾に，実装のときに変えたことと，直していない所を書く．
- [ ] **Step 4: コミット** `docs: 宣言のロックを，README と計画に書く`

**ここで，レビュー 2 回目**（ブランチ全体）．

---

## 入れ替えるときの注意（実機．利用者に断ってから）

- 記録係・画面・止める役の 3 つを，同じ版に，まとめて入れ替える．古い画面や止める役は，版 2 の設定を「読めない」と見て，保存のときに，空の設定で上書きしてしまう．
- 入れ替える前に，「出発ロックを使う」を切る（いまの手順のとおり）．状態のファイルは，版 1 のまま残してよい（新しい止める役が，版 2 に移す）．
- 古い版へ戻すと，版 2 の状態のファイルは「読めない」になり，確定した回と台帳を失う．戻す前に，止めているゲームがないことを確かめる．

## 手で動かす確認（最後に，一覧で渡す）

実機に入れてから行う（入れ替えは，利用者に断ってから）．

1. 設定 → 出発ロックで，既定の出発の時刻と，宣言で止めるゲームを入れられる．日本語入力のまま全角で打って Enter しても通る．欄の並びと余白（4 テーマ，最小の幅）．長い名前の見え方．「外す」のあとのフォーカス．
2. ナビの下のボタンから，確認の窓が出る（主の窓の中央．開いた直後のフォーカスは時刻の欄）．時刻を打つと，終わりの時刻と長さが変わる．過ぎた時刻を入れると，「あす」になり，目立つ．
3. 「宣言する」は，Enter／Space／Tab で届かない．マウスで押すと，「宣言しました」と出て，ボタンが「…まで」に変わる．「やめる」と Esc で閉じる．
4. 窓を開いたまま，打った時刻を過ぎてから「宣言する」を押すと，閉じずに「あす」の文になる．
5. ゲームを多く選んだとき，名前の一覧だけが送れて，窓が画面からはみ出ない．
6. 宣言のあと，選んだゲームを起動すると，すぐ終了して，知らせが出る．選んでいないゲームは，起動できる．
7. 選んだゲームを動かしたまま宣言すると，止まって，ダイアログ（宣言のロックの見出し）が出る．「1 分」でセーブして終了できる．
8. 宣言の回の間，設定の節に，非常口のボタンが出ない．「出発ロックを使う」を切ろうとすると，「宣言のロックが終わるまで，切れません」と出る．「いまの宣言」の残りが，5 秒ごとに減る．
9. 宣言の回の間に，止める役をタスクマネージャーで終わらせると，1 分以内に戻り，回が続いている（選んだゲームは，起動できない）．PC を再起動しても，続いている．
10. 回の終わりの時刻を過ぎると，ボタンが「今日は出発する」に戻り，下の「宣言しました」が消え，止めたゲームに「再開する」が出る．
11. 曜日の回と重なる日: 曜日の回の非常口で外しても，選んだゲームは止まったまま．選んでいないゲームは戻る．非常口の窓と結果に，「宣言のロックが止めているゲームは，戻りません」と出る．ダイアログに，「再開する」のある行と，ない行が混ざったときの見た目．
12. 5 つの言語と，4 つのテーマで，ボタン（幅 132 のナビでの折り返し．押せない間の薄さ），押せない理由のツールチップ，下の結果の文，窓が読める．
13. 宣言の回だけが続く間（1 秒ごとの見張り）の，止める役の CPU の使い方．

## 実装のときに変えたこと

- **`LedgerEntry` の比べ方**: `Holders`（持ち主の ID の一覧）を，順も含めて，中身で比べる（record の既定では，一覧が参照の比較になるため）．
- **持ち主をそろえる所**: もう台帳にある行に持ち主を足す処理は，命令（非常口・「再開する」・「1 分」）の前に行う．
- **止めたあとの「調べられない」**: すでに止めた行を持つ回は，あとの印の調べ直しが失敗しても，その組を手放さない（作り替えの前と同じく，回の最中に「再開する」が効かない）．計画の「持ち主」の定義どおりに作ると，曜日の回の抜け道になったため．
- **`LockView.MinuteUsesLeft`**: 「1 分」で戻せる行の持ち主のうち，残りがいちばん少ない回の残り（戻せる行がなければ 0）．計画の「出す行の持ち主」だと，押せるのに「残り 0 回」と出るため．
- **止める役の周期**: 触らないゲームとエミュレータの判断は，曜日の回（`CurrentWeekly`）で行う．宣言を受け取る周期は，回がまだなくても，選んだゲームの集合を対象の決めに渡し，排他の全画面も調べる．周期の間隔は，決めたあとの状態で決め直す．
- **`TakeOver`**（止める役が応えないときに，非常口が代わりに戻す道）: 「曜日の回を外す」と「全部戻す」の 2 つの命令を送る．成功には，台帳が空であることも要る．
- **状態を失ったあとの戻し道**（レビュー 1 回目）: 台帳を読めなかった印がある間は，回がなくても，選んだゲームの集合を対象の決めに渡し，曜日の回から見て「触らない」でも，選んだゲームなら，止まっているプロセスを戻す相手に入れる．
- **止める役の文言**: 宣言の回だけのときの見出しを，場面で 2 つに分けた（`lock.dialog.declared.stopping` を足した）．非常口の窓と結果に，終わっていない宣言の回があるときだけ，1 行足す（`lock.release.declaredNote`）．
- **`LockEditPreview`**: `NotForToday` は，終わっていない曜日の回があるときだけ（宣言の回だけのときに，誤って出ていた）．宣言のあとに足して止まったゲームを外すときも，`NotForDeclared`．
- **画面の窓口**: `LockStoreRead` に `EmulatorKinds`，`DeclaredGameCandidates.From` に `customKinds`（足した種類の名前を引く）．種類が分からないエミュレータの登録は，候補に出さない（選んでも止まらないため）．選んだものの名前は，Core の `DeclaredGameCandidates.SelectedNames` で作る．
- **確認の窓**: 窓を開いている間に，打った時刻が過ぎて，出発が翌日に替わったら，1 回目の「宣言する」では閉じずに，新しい終わりを見せる．終わりの日付は，いまある書式（`format.date`）で出す．長さは，分を切り上げる．
- **ボタン**: データベースを読めないときも，押せない（理由は，状態を読めないときと同じ文）．窓を出す前に読み直す．「宣言しました」は，その回が終わったら消す．打ち切りのあとに回が現れたら，結果の文を替える．宣言を消せなかったときは，「届いたか，分かりませんでした」と出す（`viewer.declare.uncertain`）．
- **切れないときの文言**: 宣言の回だけが続いているときは，`viewer.settings.lock.cannot_turn_off_declared`．
- **主の窓**: ボタンは，5 秒ごとに加えて，窓が表示されたとき・前に出たとき・裏側が入れ替わったときにも読み直す．

## 直していない所（知っている限界）

- アンチチートの印がある選んだゲームは，止めない・覆わない（知らせるだけ）．それでも，確認の窓の「始められません」の一覧には，名前が並ぶ．覆いは，計画 2．
- ゲームごとの扱い（止める／画面を覆う）は，一覧にも，確認の窓にも出ない．計画 2 で足す．
- 設定の節の「いまの宣言」は，終わりの時刻と残りだけを出す（設計書 11 章は，相手のゲームも出すと書いている）．宣言のあとに一覧から外したゲームは，その回では止まり続けるが，画面には出ない．
- 先の段の限界（設計書 14 章の 4）: タスクスケジューラ，状態のファイル，時計，記録の設定の変更で，宣言の回は外れる．状態のファイルを読めなくなると，宣言の回も失う．
- 宣言の置き場には，ほかのプログラムも宣言を置ける（設計書 14 章）．
- 印の調べが「調べられない」の間は，「1 分」や外からの操作で戻ったプロセスを，止め直さない（「止めると決めたプロセスだけを開く」決まりのため．作り替えの前から同じ）．「1 分」の最中に調べが失敗に変わると，失敗が続く間は遊べる．
- 宣言の回が止めているゲームを，あとから始まった曜日の回が「調べられない」で手放すと，宣言の回が終わったあと，曜日の回の最中に「再開する」が効く．
- 宣言のあとに「選んだゲーム」から外して，AI 用の印を付けたゲームは，さらに状態のファイルを失うと，非常口でも戻らない（回の写しは，状態にしかない）．起きたら，そのプロセスを，タスクマネージャーで終了する．
- 台帳を読めなかった印が立ったまま宣言すると，非常口は正しく戻しても，結果が「戻せませんでした」と出ることがある（印が，宣言の回が終わるまで下りないため）．
- 非常口は，印の調べが済んでいない間で，まだ持ち主に足せていない，宣言の回の相手の行を戻す（次の周期から，止め直す）．
- 止める役が応えないときに，非常口が代わりに戻す周期でも，作られて 30 秒以内の選んだゲームは，終了させる．
- 戻し終わりの待ち（7 秒）の間に，宣言の回が終わると，非常口の結果が「戻せませんでした」と出る．
- 状態を 10 秒より長く書けないと，画面は「宣言できませんでした」と出すのに，あとで回が保存されることがある（次の読み直しで，文は替わる）．
- 結果を待つ 10 秒の間に，言語・テーマを替えると，結果の文が出ない（ボタンの表示は合っている）．
- 選んだあとで種類を消したエミュレータは，止まらないのに，確認の窓と設定の節に，exe の場所で出る．
- 夏時間が戻る日は，次の日の同じ時刻が 25 時間先になり，宣言が断られる（夏時間のない地域では起きない）．
- `Validate` の，エミュレータの重なりの確かめは，文字列の比較（区切りの文字が違う同じ場所は，通る．画面は，正規化してから保存する）．
