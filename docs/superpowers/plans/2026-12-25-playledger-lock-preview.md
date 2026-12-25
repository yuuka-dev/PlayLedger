# 出発ロック 先行版（止める役） Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 出発の時刻に，動いているゲームを一時停止し，そこから 1 時間は起動したゲームを終了させる常駐（止める役）を，通常の権限で動く版として出す．止めたゲームは，必ず戻せること．

**Architecture:** 判断は，Core の純粋な部品（設定 → 回 → 確定 → 対象 → 「次にすること」）に全部置く．Windows に触るのは Platform.Windows の薄い部品（止める・戻す・終了，スレッドの状態，排他の全画面，印の調べ）だけ．新しい exe（`YuukaDev.PlayLedger.Lock.exe`．WinForms）が，周期ごとに Core の決定を実行し，窓を出す．設定はデータベースの `settings` 表，状態（台帳）は利用者のフォルダのファイルに置く．

**Tech Stack:** C# / .NET 11（`net11.0`，`net11.0-windows`），WinForms（止める役），WPF（画面の節），Microsoft.Data.Sqlite，xUnit v3 + Microsoft.Testing.Platform + coverlet．製品のコードに NuGet は足さない．

**Spec:** `docs/superpowers/specs/2026-12-25-playledger-departure-lock-preview-design.md`（以下「設計書」）．設計書が「本編のとおり」と書く所は，`docs/superpowers/specs/2026-12-24-playledger-departure-lock-design.md`（以下「本編」）の 9〜12 章と 14 章．実装する人は，両方を読む．

issue: #17．ブランチ: `feature/17-departure-lock-preview`（dev から）．

## Global Constraints

**名前**

- 名前空間に `Lock` という区切りを作らない．既存のコード（`FileLog`，`RecordingService`，画面）が `System.Threading.Lock` を `Lock` とだけ書いていて，名前空間 `…Core.Lock` があると，そちらに解決されてビルドできなくなる．Core は `YuukaDev.PlayLedger.Core.DepartureLock`（フォルダ `DepartureLock/`），Platform.Windows は `YuukaDev.PlayLedger.Platform.Windows.DepartureLock`，exe は，アセンブリ名 `YuukaDev.PlayLedger.Lock`・`<RootNamespace>YuukaDev.PlayLedger.DepartureLock</RootNamespace>`．型の名前に `Lock` を含めるのは構わない（`LockState` など）．`Lock` という名前の型は作らない．新しいテストのプロジェクト（`YuukaDev.PlayLedger.Lock.Tests`，`YuukaDev.PlayLedger.Lock.TestTarget`）も，`<RootNamespace>` を `YuukaDev.PlayLedger.DepartureLock.Tests`／`YuukaDev.PlayLedger.DepartureLock.TestTarget` にする（プロジェクトの名前のままだと，名前空間 `…PlayLedger.Lock` ができて，それを参照するプロジェクトまで巻き込む）．
- 多重起動の印: `Local\YuukaDev.PlayLedger.Lock`．タスクの名前: `PlayLedger Lock`．ログの名前: `lock`（`lock-yyyyMMdd.log`）．設定のキー: `lock`．状態: `%LOCALAPPDATA%\PlayLedger\lock-state.json`．依頼: `%LOCALAPPDATA%\PlayLedger\lock-request.json`．

**決まった値（設計書と本編から．コードでは `LockDefaults` の定数にする）**

| もの | 値 |
|---|---|
| ロックの長さ | 既定 60 分．15〜180 分 |
| 締め切り | 既定 180 分（始まりの 3 時間前）．60〜1440 分（範囲は，設計書にないので，計画で決めた） |
| 「1 分」 | 60 秒．1 つの回につき 3 回 |
| 知らせ | 始まりの 30 分前，10 分前 |
| ロックの間の起動として終了させる条件 | 作られたのが回の始まり以後で，作られてから 30 秒以内で，その組がそれまで動いていなかった |
| 排他の全画面 | 外れるのを 5 秒待つ．外れなければ止めず，30 秒ごとに音 |
| 見張りの間隔 | 始まりの 1 分前〜終わり: 0.5 秒．31 分前〜1 分前: 2 秒．回の外で台帳が空でない: 5 秒．それ以外: 5 秒（一覧は取らない） |
| 全スレッドが止まっているかの調べ | 台帳のプロセスだけに，2 秒ごと |
| ほかのアプリも止めているかの確かめ | 戻して 1 秒後 |
| 自分の見張り | 主ループが 30 秒進まなければ，自分で異常終了する |
| 非常口 | 確定した回が終わっていなければ 30 秒待つ．依頼を置いて 10 秒応えがなければ，自分で戻す |
| 依頼の期限 | 作られてから 60 秒を超えた依頼は，取り込まずに消す（計画で決めた．Review Focus 2） |
| 止め直しの上限 | 台帳の回数が 16 に達したプロセスは，それ以上，止め直さない（計画で決めた） |
| PC の終了の合図のあと | 60 秒は，止めない（計画で決めた） |
| 自動起動 | 1 分ごとに起こし直す（記録係と同じタスクの形） |
| アンチチートの印 | `EasyAntiCheat*`，`BattlEye*`，`GameGuard*`，`xigncode*`，`mhyprot*`，`ACE-*`，`AntiCheatExpert*`，`vgc*`，`nProtect*`．名前だけを見る．根のフォルダの 3 階層まで．リンク（再解析点）の先へは進まない |

**してはいけないこと**

- アンチチートの印がある組・調べが済んでいない組・触らないゲームの組のプロセスを，止める・終了させる権限で開かない．止める・終了させる権限で開くのは，「止める」と決めたプロセスだけ．権限は，止める・戻すが `PROCESS_SUSPEND_RESUME (0x0800) | PROCESS_QUERY_LIMITED_INFORMATION (0x1000)`，終了が `PROCESS_TERMINATE (0x0001) | 0x1000`．メモリやスレッドの権限では開かない．`SeDebugPrivilege` は使わない．
- 台帳に書く前に止めない．台帳に書けなければ，止めない．戻すのは，自分が止めた回数だけ．
- 記録係に，出発ロックの知識を入れない（Task 14 で足すのは，「誰が止めたかを問わない」一般の規則だけ）．記録係・画面と止める役は，互いを直接呼ばない（画面が exe を起こすのは可）．
- 判断を，Platform.Windows や exe に書かない（Core に置き，テストで通す）．
- public リポジトリ: 個人のパス，ユーザー名，実際のゲームのフォルダ名，利用者の PC の観測を，コード・テスト・文書・コミットに書かない．例は `D:\Games`，`E:\Emu\pcsx2-qt.exe` のような作りもの．

**テストから，本物に触らない**

- `schtasks` を起こさない．記録係・止める役・画面の exe を起こさない．本物の多重起動の印（`RecorderInstance.MutexName`，`Local\YuukaDev.PlayLedger.Lock`）を作らない・開かない．`%LOCALAPPDATA%\PlayLedger` を読み書きしない（一時フォルダを使う）．
- プロセスを止める・戻す・終了させるテストは，テストが自分で起こした試験用のプロセス（`YuukaDev.PlayLedger.Lock.TestTarget.exe`）だけに行い，頭で `RealProcess.Require()` を呼ぶ（環境変数 `PLAYLEDGER_REAL_PROCESS` が `1` でなければ，飛ばす）．**実装のエージェントは，この環境変数を立てない．** 立てて動かすのは，本体が，利用者に断ってから．
- PowerShell の `Add-Type` などで，Win32／NT の API を直接呼ぶ実験をしない．確かめは，リポジトリの中のテストで行う．

**書き方**

- コメント，docstring，コミットのメッセージは日本語．句読点は「，」「．」．コミットは `<型>(スコープ): タイトル`．`Co-Authored-By` の行は付けない．
- `Nullable`，`TreatWarningsAsErrors` は，いまのまま．文言は 5 言語（`ja`，`ja-kansai`，`en`，`ja-inmu`，`ja-menhera`）に，同じキーで入れる（`LocalizerTests` の「どの言語にも，日本語のキーが全部ある」「`{0}` の数が同じ」が通ること）．
- CI: `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build` → Core の行カバレッジ 80%．

**Task の重さ**: 各 Task の見出しに【重】【軽】を付ける．【重】は，テストを先に書き，実装のエージェントの effort を high にする．

## Review Focus

設計書が黙っているが，使う人が踏みそうな入力．どれも，持ち主の Task にテストを足してある．

1. 画面の時刻・日付の欄に，全角で打つ（IME が入ったまま `１７：３０`）→ 半角にそろえて，17:30 として受け取る（Task 12）．
2. 止める役が動いていない間に置かれた，古い依頼のファイルが残っている（「出発ロックを使う」を切った直後に，もう一度入れる）→ 作られてから 60 秒を超えた依頼は，取り込まずに消す．入れた直後に終わってしまわない（Task 8）．
3. 出発の時刻が 0:00〜2:59（締め切りが前の日になる）→ 前の日の，締め切りの時刻に確定する（Task 2）．
4. PC を起動し直したあと，台帳の PID が，別のプロセスに使い回されている → 作成時刻が違えば「もうない」として台帳から消し，新しいプロセスには触らない（Task 5，Task 7）．
5. 知らせの時刻に，主モニターを取れない・画面がロックされている（Win+L，リモート接続が切れた）→ 窓を出せなくても落ちない．音は鳴らす（Task 9）．

---

## File Structure

```
src/YuukaDev.PlayLedger.Core/
  AppPaths.cs                         （直す）LockStatePath，LockRequestPath を足す
  Games/GameKeyComparer.cs            （新）鍵の比べ方（値は大文字小文字を区別しない）
  Detection/ISuspensionProbe.cs       （新）全スレッドが止まっているか，の窓口（記録係も使う）
  Detection/ProcessClassifier.cs      （直す）ClassifyWithRoot を足す
  Detection/ActiveGameResolver.cs     （直す）LoadedEmulatorGameKey（Task 4），止まっているゲームの分け（Task 14）
  Steam/SteamLibraryIndex.cs          （直す）インストール先も返す TryResolve
  Storage/SettingsRepository.cs       （直す）出発ロックの設定の読み書き
  Storage/SuspendedGameStore.cs       （新．Task 14）「止まっているのを見て閉じた」の覚え
  Sessions/SessionTracker.cs          （直す．Task 14）
  Recording/RecordingService.cs       （直す．Task 14）
  Localization/Strings/*.json         （直す）lock.*，viewer.settings.lock.*
  DepartureLock/
    LockDefaults.cs                   決まった値
    LockSettings.cs                   設定の形
    LockSettingsJson.cs               設定の JSON と検証
    LockSchedule.cs                   予定から回へ（LockRound）
    UntouchedSet.cs                   触らないゲームの集合
    LockState.cs                      状態の形（確定した回，台帳，…）
    LockConfirmation.cs               締め切りの確定
    LockStateFile.cs                  状態のファイル（一時ファイル → 改名）
    LockRequestFile.cs                依頼のファイル
    Boundaries.cs                     IProcessController，IFullscreenProbe，IAntiCheatMarkSource，OperationOutcome，MarkState
    AntiCheatMarks.cs                 印の一覧と，名前の照らし方
    LockTargetResolver.cs             対象の決め方（LockTarget）
    LockEngine.cs                     次にすることの決定（Decide，Apply）．長くなったら partial で LockEngine.Ledger.cs，LockEngine.Commands.cs，LockEngine.Launch.cs に分ける
    LockEngineTypes.cs                LockInput，LockCommand，LockOperation，OperationResult，LockNotice，LockView，LockDecision
    LockCadence.cs                    見張りの間隔
    LoopWatchdog.cs                   自分の見張り
    LockService.cs                    1 周期ぶんの実行（読む → 決める → 書く → 実行する）
    LockArguments.cs                  exe の引数
    LockInstance.cs                   多重起動の印とタスクの名前
    ReleasePlan.cs                    非常口がすること
    LockEditPreview.cs                画面: 変更が今日の回に効くか
    LockOverview.cs                   画面: 次の回，切れるか，非常口を出すか
    AiGameCandidates.cs               画面: 過去に遊んだゲームから選べるもの

src/YuukaDev.PlayLedger.Platform.Windows/
  NativeMethods.cs                    （直す）止める・戻す・終了，前面の状態
  ProcessReader.cs                    （新）ハンドルから exe の場所と作成時刻を読む（Win32ProcessSource から切り出す）
  Win32ProcessSource.cs               （直す）ProcessReader を使う
  ThreadStateProbe.cs                 （新）ISuspensionProbe
  AutostartRegistrar.cs               （直す）説明の文を替えられるようにする
  DepartureLock/
    Win32ProcessController.cs         IProcessController
    IncrementalProcessSource.cs       IProcessSource（新しく現れたプロセスだけを開く）
    FullscreenProbe.cs                IFullscreenProbe
    AntiCheatFolderScanner.cs         IAntiCheatMarkSource

src/YuukaDev.PlayLedger.Lock/         （新しいプロジェクト）
  YuukaDev.PlayLedger.Lock.csproj
  Program.cs                          役の振り分け，多重起動の防止
  LockApplicationContext.cs           周期，終了の合図，自分の見張り，窓への橋渡し
  LockCommands.cs                     --apply-settings，自動起動
  LockDialogModel.cs                  ダイアログに出す中身（LockView → 文と押せるもの）
  LockDialog.cs                       ダイアログ
  NoticeWindow.cs                     知らせ（上の端．十数秒）
  MessageWindow.cs                    閉じられる小さな窓（終了の知らせ，印の知らせ，D7 の知らせ）
  NoticePlacement.cs                  知らせの置き場所（主モニターを取れないときは出さない）
  ReleaseFlow.cs                      非常口の流れ（待つ → 依頼 → 応えを待つ → 自分で戻す）
  ReleaseWindow.cs                    非常口の窓（30 秒）

src/YuukaDev.PlayLedger.Viewer/
  ViewerDefaults.cs                   （直す）LockExeName
  ViewerComposer.cs，App.xaml.cs      （直す）節と窓口を足す
  Settings/SettingsViewModel.cs，SettingsView.xaml   （直す）LockKey，DataTemplate
  Settings/ILockControl.cs，WindowsLockControl.cs     止める役に触る窓口
  Settings/ILockStore.cs，DatabaseLockStore.cs        設定・状態・ゲームの一覧を読む，設定を保存する
  Settings/LockSectionViewModel.cs，LockSectionView.xaml(.cs)
  Settings/TimeText.cs                時刻・日付の欄の読み方（全角をそろえる）

tests/
  YuukaDev.PlayLedger.Core.Tests/DepartureLock/*Tests.cs，LockFakes.cs
  YuukaDev.PlayLedger.Platform.Windows.Tests/DepartureLock/*Tests.cs，RealProcess.cs
  YuukaDev.PlayLedger.Lock.TestTarget/        （新）試験用のプロセス（何もしないで動き続ける exe）
  YuukaDev.PlayLedger.Lock.Tests/             （新）exe のテスト
  YuukaDev.PlayLedger.Viewer.Tests/           LockSectionViewModelTests.cs，FakeLockStore.cs，FakeLockControl.cs
docs/examples/lock-settings.example.json      （新）
```

## 進め方

| まとまり | Task | 任せ方 |
|---|---|---|
| A1 | 1，2，3 | 1 体（sonnet．high）．コミットは Task ごと |
| A2 | 4，5 | 1 体（sonnet．high） |
| A3 | 6 | 1 体（sonnet．high） |
| P | 7 | 1 体（sonnet．high）．Task 3 のあとなら，A2・A3 と同時に進めてよい（触るのは Platform.Windows とそのテストだけ．別の worktree で） |
| — | **レビュー 1**（土台: Task 1〜7） | シェルのない種別（`feature-dev:code-reviewer`）で 1 回 |
| S | 8 | 1 体（sonnet．high） |
| W | 9，10 | 1 体（sonnet．high） |
| — | **実機の確認**（下の「実機の確認」） | 本体が，利用者に 1 つずつ断ってから |
| V1 | 11，12 | 1 体（sonnet．high） |
| V2 | 13 | 1 体（sonnet） |
| R | 14 | 1 体（sonnet．high） |
| — | 15 | 本体 |
| — | **レビュー 2**（ブランチ全体） | シェルのない種別で 1 回 |

Task 10 と，そのあとの実機の確認が済めば，画面の節がなくても，`--apply-settings` と `--install-autostart` で使い始められる（画面の節と，記録係の手当ては，そのあと）．

テストで共通に使う「たとえの設定」（**設定 W**）: タイムゾーン `Tokyo Standard Time`，水曜 20:00，ロック 60 分，締め切り 180 分．2026-12-23（水）の回は，始まり `2026-12-23T11:00:00Z`，終わり `12:00:00Z`，締め切り `08:00:00Z`，回の ID `20261223T1100Z`．

---

### Task 1: 設定の形と，保存（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockDefaults.cs`，`LockSettings.cs`，`LockSettingsJson.cs`，`src/YuukaDev.PlayLedger.Core/Games/GameKeyComparer.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/Storage/SettingsRepository.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockSettingsJsonTests.cs`，`tests/YuukaDev.PlayLedger.Core.Tests/Storage/SettingsRepositoryLockTests.cs`，`tests/YuukaDev.PlayLedger.Core.Tests/Games/GameKeyComparerTests.cs`

**Interfaces:**
- Consumes: `GameKey(GameKind Kind, string Value)`，`SettingsRepository`（`db.BeginWrite()`，private の `Get`／`Set`／`BumpRevision`．`UpdateRecorderSettings` と同じ型で書く）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Games;
/// 種別が同じで，値が大文字小文字を区別せずに同じなら，同じ鍵（games.key と同じ扱い）．
public sealed class GameKeyComparer : IEqualityComparer<GameKey> { public static GameKeyComparer Instance { get; } }

namespace YuukaDev.PlayLedger.Core.DepartureLock;
public static class LockDefaults   // Global Constraints の表の値を，全部ここに置く
{
    public const int LockMinutes = 60, MinLockMinutes = 15, MaxLockMinutes = 180;
    public const int CutoffMinutes = 180, MinCutoffMinutes = 60, MaxCutoffMinutes = 1440;
    public const int MinuteCount = 3;
    public static readonly TimeSpan MinuteLength = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan FreshLimit = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan ExclusiveWait = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan BeepInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan OtherHolderDelay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ThreadCheckInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan WatchdogLimit = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan ReleaseWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan RequestMaxAge = TimeSpan.FromSeconds(60);
    public const int MaxSuspendCount = 16;
    public static readonly TimeSpan SessionEndingHold = TimeSpan.FromSeconds(60);
}
public sealed record DateOverride(DateOnly Date, TimeOnly? Departure);   // Departure が null なら，その日は休み
public sealed record LockSettings(
    string TimeZoneId,
    IReadOnlyDictionary<DayOfWeek, TimeOnly> Weekly,     // ない曜日は「なし」
    IReadOnlyList<DateOverride> Overrides,                // 日付は重ならない
    int LockMinutes, int CutoffMinutes,
    IReadOnlyList<GameKey> AiGames)
{
    public static LockSettings Empty(string timeZoneId);  // 時刻なし，60 分，180 分，印なし
    public TimeSpan LockLength { get; }
    public TimeSpan Cutoff { get; }
}
public abstract record LockSettingsRead
{
    public sealed record Loaded(LockSettings Settings) : LockSettingsRead;
    public sealed record Missing : LockSettingsRead;              // まだ保存されていない
    public sealed record Broken(string Reason) : LockSettingsRead; // JSON でない，版が違う，知らない項目，値が範囲の外
}
public static class LockSettingsJson
{
    public const int Version = 1;
    public static string Serialize(LockSettings settings);        // 曜日の順，日付の順に並べる（同じ設定は，同じ文字列になる）
    public static LockSettingsRead Parse(string? json);           // null は Missing
    public static IReadOnlyList<string> Validate(LockSettings settings);   // 問題の説明（ログ用の短い文）．空なら正しい
}

// SettingsRepository に足す
public LockSettingsRead LoadLockSettings();
/// 1 回の書き込みの中で，読んで，変えて，保存する（版の番号を 1 つ進める）．いまの設定（ない・壊れているときは null）を渡す．
/// null を返したら保存しない．返した設定が正しくなければ ArgumentException（何も保存しない）．
public bool UpdateLockSettings(Func<LockSettings?, LockSettings?> change, DateTimeOffset nowUtc);
/// JSON の設定を取り込む．読めない・正しくないときは FormatException（いまの設定は変えない）．
public void ImportLockSettings(string json, DateTimeOffset nowUtc);
```

JSON の形（`settings` 表のキー `lock`）:

```json
{ "Version": 1, "TimeZoneId": "Tokyo Standard Time",
  "Weekly": { "Wednesday": "20:00" },
  "Overrides": [ { "Date": "2026-12-27", "Departure": null }, { "Date": "2026-12-28", "Departure": "18:00" } ],
  "LockMinutes": 60, "CutoffMinutes": 180,
  "AiGames": [ { "Kind": "Steam", "Value": "730" } ] }
```

検証の決まり: `TimeZoneId` が `TimeZoneInfo.FindSystemTimeZoneById` で引ける．`LockMinutes` は 15〜180．`CutoffMinutes` は 60〜1440．`Overrides` の日付が重ならない．`AiGames` の値が空でなく，重ならない（`GameKeyComparer`）．読み方は，`SettingsRepository` の `ImportOptions` と同じにする（コメントと末尾のカンマを許す．項目の名前の大文字小文字を区別しない．知らない項目と，同じ項目の重なりは，読めないものとして扱う）．

- [ ] **Step 1: 失敗するテストを書く**

| テスト | 与えるもの | 確かめること |
|---|---|---|
| `Serialize_ThenParse_RoundTrips` | 設定 W に，上書き 2 つと AI 用の印 1 つ | `Parse` が `Loaded`．もう一度 `Serialize` した文字列が同じ |
| `Parse_Null_IsMissing` | `null` | `Missing` |
| `Parse_NotJson_IsBroken`／`Parse_OtherVersion_IsBroken`／`Parse_UnknownMember_IsBroken` | `"{"`／`"Version": 2`／`"Extra": 1` | `Broken` |
| `Validate_LockMinutes`（Theory） | 14，15，180，181 | 問題あり，なし，なし，あり |
| `Validate_CutoffMinutes`（Theory） | 59，60，1440，1441 | 問題あり，なし，なし，あり |
| `Validate_UnknownTimeZone_IsProblem` | `"No/Such_Zone"` | 問題あり |
| `Validate_DuplicateOverrideDate_IsProblem` | 同じ日付の上書き 2 つ | 問題あり |
| `Validate_DuplicateAiGame_IgnoringCase_IsProblem` | `(Folder,"Game")` と `(Folder,"game")` | 問題あり |
| `LoadLockSettings_NothingSaved_IsMissing` | 空のデータベース | `Missing` |
| `UpdateLockSettings_Saves_AndBumpsRevision` | 設定 W を返す関数 | `true`．`LoadLockSettings` が `Loaded`．`GetRevision()` が 1 増える |
| `UpdateLockSettings_ReturningNull_SavesNothing` | `null` を返す関数 | `false`．版は変わらない |
| `UpdateLockSettings_InvalidResult_Throws_AndSavesNothing` | `LockMinutes = 5` を返す関数 | `ArgumentException`．`Missing` のまま．版は変わらない |
| `UpdateLockSettings_PassesCurrentSettings` | 保存のあと，もう一度呼ぶ | 関数に，保存した設定が渡る |
| `UpdateLockSettings_BrokenStored_PassesNull` | キー `lock` に `"x"` を直接入れる | 関数に `null` が渡る |
| `ImportLockSettings_BrokenJson_ThrowsFormatException_AndKeepsCurrent` | 保存のあと `"{"` | `FormatException`．前の設定のまま |
| `LockAndRecorderSettings_DoNotOverwriteEachOther` | 記録の設定を保存 → 出発ロックを保存 → 記録の設定を読む | 記録の設定が変わっていない．逆も同じ |
| `GameKeyComparer_IgnoresCaseOfValue_ButNotKind` | `(Folder,"A")`／`(Folder,"a")`／`(Steam,"a")` | 1 つ目と 2 つ目は同じ．3 つ目は別．ハッシュも合う |

- [ ] **Step 2: 落ちるのを見る** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests -c Release` ／ Expected: 型がなくて，ビルドが通らない．
- [ ] **Step 3: 実装する．** JSON は `System.Text.Json`．`TimeOnly` は `"HH:mm"`，`DateOnly` は `"yyyy-MM-dd"`，`GameKind` と `DayOfWeek` は名前の文字列で書く．保存の形は，`SettingsRepository` の `StoredRecorderSettings` と同じく，読み取り用の private な record（全部 null を許す）を置いて，そこから作る．
- [ ] **Step 4: 通るのを見る** — Run: 同じ ／ Expected: 全部通る．
- [ ] **Step 5: コミット** — `feat(core): 出発ロックの設定の形と，保存を足す`

---

### Task 2: 予定から回へ，触らないゲーム，締め切りの確定（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockSchedule.cs`，`UntouchedSet.cs`，`LockState.cs`，`LockConfirmation.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockScheduleTests.cs`，`UntouchedSetTests.cs`，`LockConfirmationTests.cs`

**Interfaces:**
- Consumes: Task 1 の `LockSettings`，`GameKeyComparer`．`Game(Id, Key, DisplayName, Platform, Ignored, MergedIntoId, CoverPath)`．
- Produces:

```csharp
public sealed record LockRound(string Id, DateOnly LocalDate, DateTimeOffset StartUtc, DateTimeOffset EndUtc);
public static class LockSchedule
{
    /// その日（設定のタイムゾーンでの日付）の回．上書きが曜日より先．休みの上書き・時刻なしなら null．
    public static LockRound? RoundOn(LockSettings settings, DateOnly localDate);
    /// まだ終わっていない回を，始まりの早い順に（設定のタイムゾーンで，きのうから days 日先まで）．
    public static IReadOnlyList<LockRound> Upcoming(LockSettings settings, DateTimeOffset nowUtc, int days = 8);
    public static string RoundId(DateTimeOffset startUtc);   // UTC の "yyyyMMdd'T'HHmm'Z'"
}

public sealed record UntouchedSet(IReadOnlyList<GameKey> AiKeys, IReadOnlyList<GameKey> IgnoredKeys)
{
    public static UntouchedSet Empty { get; }
    /// 設定の AI 用の印と，games 表から作る．統合は，統合先をたどった先で見る（統合先に印があれば，統合元の鍵も入る）．
    public static UntouchedSet Build(IReadOnlyList<GameKey> aiGames, IReadOnlyList<Game> allGames);
    public bool Contains(GameKey key);   // Steam・監視フォルダの組に使う（AI 用の印，または「今後記録しない」）
    public bool HasAi(GameKey key);      // エミュレータに使う（AI 用の印だけ）
    public UntouchedSet Intersect(UntouchedSet other);
}

public readonly record struct ProcessIdentity(int Pid, DateTimeOffset StartUtc);
public enum LedgerStage { BeforeSuspend, Suspended, MinuteGrace, BeforeResume }   // 止める前，止めた，1 分の最中，戻す前
/// SuspendCount は，自分が止めて，まだ戻していない回数．
public sealed record LedgerEntry(ProcessIdentity Process, string ExePath, GameKey Group, string DisplayName, int SuspendCount, LedgerStage Stage);
public enum HandsOffReason { AntiCheat, ScanFailed, OpenFailed }   // 印がある，印を調べられない，開けない・止められない
public sealed record HandsOffGroup(GameKey Group, HandsOffReason Reason);
public sealed record EmulatorDecision(ProcessIdentity Process, bool Exempt);
public sealed record ResumeCheck(ProcessIdentity Process, string DisplayName, DateTimeOffset CheckAtUtc);
public sealed record ConfirmedRound(
    string Id, DateOnly LocalDate, DateTimeOffset StartUtc, DateTimeOffset EndUtc,
    UntouchedSet Untouched,                         // 確定したときの写し
    IReadOnlyList<EmulatorDecision> EmulatorDecisions,
    IReadOnlyList<HandsOffGroup> HandsOff,          // この回は触らない組
    IReadOnlyList<ProcessIdentity> Dead,            // 終了させた・もう終わっていた，と分かったプロセス（一覧に残っていても数えない）
    int MinutesUsed, DateTimeOffset? MinuteEndsUtc,
    DateTimeOffset? BlockedSinceUtc, DateTimeOffset? LastBeepUtc,   // 排他の全画面で，止められないでいる
    IReadOnlyList<string> NoticesShown,             // 出した知らせ: "30"，"10"
    bool Released);                                 // 非常口で外した
public sealed record LockState(
    IReadOnlyList<ConfirmedRound> Rounds, IReadOnlyList<LedgerEntry> Ledger, bool LedgerUnreadable,
    LockSettings? LastGoodSettings, UntouchedSet LastGoodUntouched,
    IReadOnlyList<ResumeCheck> ResumeChecks, IReadOnlyList<string> HandledRequests, DateTimeOffset HeartbeatUtc)
{
    public static LockState Empty { get; }
}

public static class LockConfirmation
{
    /// 締め切りを過ぎた回を確定して足す．終わって 2 日を過ぎた回を捨てる．変わらなければ，同じものを返す．
    public static LockState Apply(LockState state, LockSettings settings, UntouchedSet untouched, DateTimeOffset nowUtc);
    /// いまの回: 確定していて，外していなくて，終わっていない回のうち，始まりがいちばん早いもの（始まる前を含む）．
    public static ConfirmedRound? Current(LockState state, DateTimeOffset nowUtc);
    /// その回で触らないゲーム = 確定したときの写し ∩ いまの集合．
    public static UntouchedSet EffectiveUntouched(ConfirmedRound round, UntouchedSet current);
}
```

決まり（シグネチャとテストだけでは決まらない所）:

- 時刻の計算は，UTC と `settings.TimeZoneId` だけで行う（PC のタイムゾーンは使わない）．夏時間で「無い時刻」は，あとへ 1 分ずつ送って，最初に在る時刻にする．「2 回ある時刻」は，早いほう．
- `LockConfirmation.Apply`: `LockSchedule.Upcoming` の回 r のうち，`nowUtc >= r.StartUtc - settings.Cutoff` で，同じ `LocalDate` の回が状態にまだないものを，`Untouched = untouched` で足す．同じ日付の回が，もうある（終わった・外した，を含む）なら，足さない（回は 1 日に 1 つまで）．
- 日をまたいで重なる 2 つの回（23:30 と，翌日の 0:15）は，まとめない．別の回のまま，続けて効く（設計書は「1 日に 1 つまで」とだけ書く．計画で決めた）．

- [ ] **Step 1: 失敗するテストを書く**

`LockScheduleTests`（設定 W を使う）:

| テスト | 確かめること |
|---|---|
| `RoundOn_WeekdayWithTime` | 2026-12-23 → 始まり `11:00Z`，終わり `12:00Z`，ID `20261223T1100Z`，`LocalDate` 2026-12-23 |
| `RoundOn_WeekdayWithoutTime_IsNull` | 2026-12-24（木）→ null |
| `RoundOn_OverrideHoliday_IsNull` | 12-23 に休みの上書き → null |
| `RoundOn_OverrideTime_WinsOverWeekly` | 12-23 に 18:00 の上書き → 始まり `09:00Z` |
| `RoundOn_OverrideTime_OnDayWithoutWeekly` | 12-24 に 19:00 の上書き → 始まり `2026-12-24T10:00Z` |
| `RoundOn_CrossingMidnight_EndsNextDay` | 23:30 → 終わりは，翌日の 0:30（`15:30Z`） |
| `RoundOn_UsesSettingsTimeZone` | `Eastern Standard Time`，20:00，2026-12-23 → 始まり `2026-12-24T01:00Z` |
| `RoundOn_TimeInSpringGap_MovesToFirstValidTime` | `Eastern Standard Time`，2026-03-08 の 2:30 → 始まり `2026-03-08T07:00Z` |
| `RoundOn_AmbiguousTime_TakesTheEarlier` | `Eastern Standard Time`，2026-11-01 の 1:30 → 始まり `2026-11-01T05:30Z` |
| `Upcoming_IncludesRoundThatStartedYesterdayAndStillRuns` | 23:30 の回．いまが翌日の 0:10 → 入る |
| `Upcoming_SkipsEndedRounds_AndIsOrderedByStart` | いまが水曜 21:00 ちょうど → 12-23 の回は入らず，12-30 の回が先頭 |

`UntouchedSetTests`: `Build_AiGame_IsContained_AndHasAi`／`Build_IgnoredGame_IsContained_ButHasNoAi`／`Build_MergedSource_FollowsTargetAiMark`（統合元の鍵も `Contains` と `HasAi` が true）／`Build_MergedSource_FollowsTargetIgnored`／`Build_AiMarkOnSource_CoversTheSource`／`Build_MergeCycle_DoesNotHang`（A→B→A）／`Build_AiGameWithoutRow_IsContained`／`Contains_IgnoresCaseOfValue`／`Intersect_KeepsOnlyKeysInBoth`．

`LockConfirmationTests`（設定 W．時刻は JST で書き，テストでは UTC に直す）:

| テスト | 与えるもの | 確かめること |
|---|---|---|
| `BeforeCutoff_DoesNotConfirm` | 水曜 16:59 | 回は足されない |
| `AtCutoff_Confirms` | 水曜 17:00 | 回が 1 つ．始まり 20:00，終わり 21:00，`Untouched` は渡した集合 |
| `Confirmed_IsKept_WhenTheDayBecomesHoliday` | 17:00 に確定 → 18:00 に，休みの上書きを入れた設定で呼ぶ | 回は，そのまま |
| `Confirmed_IsKept_WhenTheTimeChanges` | 確定 → 18:00 に，20:30 に変えた設定で呼ぶ | 20:00〜21:00 のまま．回は 1 つ |
| `AfterCutoff_NewTimeOnDayWithoutRound_ConfirmsAtOnce` | 木曜 18:00 に，木曜 19:00 の上書きを入れた設定で呼ぶ | 木曜 19:00〜20:00 が確定 |
| `AfterRoundEnded_SameDay_NoSecondRound` | 水曜 21:30 に，水曜 22:00 の上書きを入れた設定で呼ぶ | 回は足されない |
| `ReleasedRound_SameDay_IsNotConfirmedAgain` | 確定した回を `Released = true` にして，19:00 に呼ぶ | 回は 1 つのまま（`Released` のまま） |
| `StopperWasDown_ConfirmsWithSettingsAtWakeTime` | 16:00 から呼ばれず，19:30 に，20:30 に変えた設定で初めて呼ぶ | 20:30〜21:30 が確定 |
| `RoundAlreadyOver_IsNotConfirmed` | 21:00 ちょうどに初めて呼ぶ | 回は足されない |
| `MidRound_NotYetConfirmed_ConfirmsNow` | 20:20 に初めて呼ぶ | 20:00〜21:00 が確定 |
| `EarlyMorningRound_IsConfirmedOnThePreviousEvening`（Review Focus 3） | 木曜 1:00 の上書き．水曜 21:59／22:00 | 21:59 は足されない．22:00 に確定（`LocalDate` は木曜） |
| `OverlappingRoundsAcrossMidnight_StayTwoRounds` | 水曜 23:30 と，木曜 0:15 の上書き．水曜 23:40 | 回は 2 つ．`Current` は水曜の回 |
| `EffectiveUntouched_AddedAfterConfirmation_DoesNotApply` | 写しに A．いまの集合に A と B | A だけ |
| `EffectiveUntouched_RemovedAfterConfirmation_AppliesAtOnce` | 写しに A と B．いまの集合に A | A だけ |
| `Apply_PrunesRoundsEndedMoreThanTwoDaysAgo` | 終わって 2 日と 1 分たった回 | 消える．2 日ちょうどは残る |
| `Current_SkipsReleasedAndEnded` | 外した回，終わった回，これからの回 | これからの回 |
| `Apply_NothingToDo_ReturnsSameInstance` | 変化なし | `ReferenceEquals` |

- [ ] **Step 2: 落ちるのを見る** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests -c Release` ／ Expected: ビルドが通らない．
- [ ] **Step 3: 実装する．**
- [ ] **Step 4: 通るのを見る．**
- [ ] **Step 5: コミット** — `feat(core): 出発ロックの，予定から回への計算と，締め切りの確定を足す`

---

### Task 3: 状態・依頼のファイルと，Windows との境界の型（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockStateFile.cs`，`LockRequestFile.cs`，`Boundaries.cs`，`AntiCheatMarks.cs`，`LockInstance.cs`，`src/YuukaDev.PlayLedger.Core/Detection/ISuspensionProbe.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/AppPaths.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockStateFileTests.cs`，`LockRequestFileTests.cs`，`AntiCheatMarksTests.cs`

**Interfaces:**
- Consumes: Task 2 の `LockState` と，その中の型．
- Produces:

```csharp
// AppPaths に足す
public static string LockStatePath { get; }     // DataDirectory\lock-state.json
public static string LockRequestPath { get; }   // DataDirectory\lock-request.json

public static class LockInstance
{
    public const string MutexName = @"Local\YuukaDev.PlayLedger.Lock";
    public const string TaskName = "PlayLedger Lock";
    public const string LogName = "lock";
}

public abstract record LockStateRead
{
    public sealed record Loaded(LockState State) : LockStateRead;
    public sealed record Missing : LockStateRead;
    public sealed record Broken(string Reason) : LockStateRead;   // 空，途中で切れている，版が違う，形が違う
}
public sealed class LockStateFile(string path)
{
    public const int Version = 1;
    public LockStateRead Load();                 // 例外は投げない
    /// 同じフォルダの一時ファイル（<名前>.tmp）に書き切ってから，置き換える．書けなければ false（例外は投げない）．
    public bool TrySave(LockState state);
}
public enum LockRequestKind { Release, Quit }
public sealed record LockRequest(string Id, LockRequestKind Kind, DateTimeOffset CreatedUtc);
public sealed class LockRequestFile(string path)
{
    public LockRequest? TryRead();               // ない → null．読めない・形が違う → 消して null
    public bool TryWrite(LockRequest request);   // 一時ファイル → 改名
    public bool TryDelete();
}

// Boundaries.cs（Platform.Windows が実装する窓口）
public enum OperationOutcome { Done, Gone, Failed }   // Gone: もうない（PID がない，作成時刻が違う，終わっている）．Failed: 開けない・拒まれた
public interface IProcessController
{
    OperationOutcome Suspend(ProcessIdentity process);
    OperationOutcome Resume(ProcessIdentity process, int count);
    OperationOutcome Terminate(ProcessIdentity process);
}
public interface IFullscreenProbe { bool IsExclusiveFullscreen(); }
public enum MarkState { Unknown, Clean, Marked, Failed }   // Unknown: 調べが，まだ済んでいない．Failed: 調べられなかった（根がない・読めない・時間切れ）
public interface IAntiCheatMarkSource
{
    /// 根のフォルダの調べの結果を，待たずに返す．まだなら Unknown を返し，裏で調べ始める．
    MarkState Check(string rootPath);
}
public static class AntiCheatMarks
{
    public const int MaxDepth = 3;
    public static IReadOnlyList<string> Patterns { get; }     // Global Constraints の 9 つ
    public static bool Matches(string fileOrFolderName);      // 名前の頭から照らす．大文字小文字は区別しない
}

namespace YuukaDev.PlayLedger.Core.Detection;
public interface ISuspensionProbe
{
    /// 渡した PID のうち，スレッドが 1 本以上あって，全スレッドが「待ち・一時停止」のものを返す．プロセスは開かない．
    IReadOnlySet<int> FullySuspended(IReadOnlyCollection<int> pids);
}
```

- 状態の JSON は，`{ "Version": 1, …LockState の項目… }`．時刻は ISO 8601（UTC）．`HandledRequests` は，直近 32 件だけを残して書く．
- 置き換えは `File.Move(tmp, path, overwrite: true)`．一時ファイルは，`FileStream` に書いて `Flush(flushToDisk: true)` してから閉じる．

- [ ] **Step 1: 失敗するテストを書く**

| テスト | 与えるもの | 確かめること |
|---|---|---|
| `Save_ThenLoad_RoundTrips` | 全部の項目を埋めた状態（回 2 つ，台帳 2 件，印，写し，`ResumeChecks`，依頼の ID） | `Loaded`．もう一度保存したファイルの中身が同じ |
| `Load_NoFile_IsMissing` | ファイルなし | `Missing` |
| `Load_EmptyFile_IsBroken`／`Load_TruncatedJson_IsBroken`／`Load_OtherVersion_IsBroken`／`Load_WrongShape_IsBroken` | 0 バイト／保存した中身の前半だけ／`"Version": 2`／`[]` | `Broken` |
| `TrySave_CreatesTheFolder` | まだないフォルダの下の場所 | `true`．読める |
| `TrySave_LeavesNoTempFile` | 保存 | フォルダに `.tmp` が残らない |
| `TrySave_TargetLocked_ReturnsFalse_AndKeepsOldContent` | 前の状態を保存 → ファイルを `FileShare.None` で開いたまま，別の状態を保存 | `false`．閉じてから読むと，前の状態 |
| `TrySave_KeepsOnlyLast32HandledRequests` | 依頼の ID を 40 件 | 読むと，あとの 32 件 |
| `Request_Write_ThenRead_RoundTrips` | `Release` の依頼 | 同じものが読める |
| `Request_TryRead_NoFile_IsNull` | — | null |
| `Request_TryRead_Garbage_IsNull_AndDeletesTheFile` | `"x"` | null．ファイルが消える |
| `AntiCheatMarks_Matches`（Theory） | `EasyAntiCheat`，`easyanticheat_eos.sys`，`BattlEye`，`GameGuard.des`，`ACE-BASE.sys`，`vgc.exe`，`nProtect`／`Game.exe`，`MyEasyAntiCheat`，`ACE.dll` | 前の 7 つは true．あとの 3 つは false |
| `AntiCheatMarks_Patterns_AreTheNine` | — | Global Constraints の 9 つと，同じ並び |

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．** `Matches` は `System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true)`（`ProcessClassifier` と同じ）．
- [ ] **Step 4: 通るのを見る．**
- [ ] **Step 5: コミット** — `feat(core): 出発ロックの状態と依頼のファイル，Windows との境界の型を足す`

---

### Task 4: 対象の決め方（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockTargetResolver.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/Detection/ProcessClassifier.cs`，`ActiveGameResolver.cs`，`src/YuukaDev.PlayLedger.Core/Steam/SteamLibraryIndex.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockTargetResolverTests.cs`，`LockFakes.cs`（`FakeMarks`），`Detection/ProcessClassifierTests.cs`（足す），`Steam/SteamLibraryIndexTests.cs`（足す），`Detection/ActiveGameResolverTests.cs`（足す）

**Interfaces:**
- Consumes: `ProcessClassifier`，`Classification`，`IWindowTitleSource`，`EmulatorTitleParser.Parse(kind, titles)`，`SteamDefaults.IgnoredAppIds`，`ProcessInfo(Pid, ExePath, StartUtc)`．Task 2 の `UntouchedSet`，`EmulatorDecision`，`ProcessIdentity`．Task 3 の `IAntiCheatMarkSource`，`AntiCheatMarks`．テストは，既存の `FakeProcesses`，`FakeTitles`，`SteamFixture` を使う．
- Produces:

```csharp
// ProcessClassifier に足す（Classify は，これの Classification を返すだけにする）
/// 分類と，組の根．Steam はインストール先のフォルダ，監視フォルダは直下のフォルダ（直下に置いた exe は，その exe），エミュレータは exe．対象外は null．
public (Classification Classification, string? RootPath) ClassifyWithRoot(string exePath);

// SteamLibraryIndex に足す（いまの TryResolve は，これを呼ぶ）
public bool TryResolve(string exePath, [MaybeNullWhen(false)] out SteamApp app, [MaybeNullWhen(false)] out string installPath);

// ActiveGameResolver に足す（いまの ToEmulatorGame も，鍵はこれで作る．中の private な KeyComparer は，Task 1 の GameKeyComparer に置き換える）
/// エミュレータが読み込んでいるゲームの鍵．タイトルから読めたときだけ返す（読み込んでいないときは null）．
public static GameKey? LoadedEmulatorGameKey(EmulatorKind kind, IReadOnlyList<string> windowTitles);

namespace YuukaDev.PlayLedger.Core.DepartureLock;
public enum TargetVerdict { Untouched, AntiCheat, MarkFailed, MarkPending, Stop }
/// ゲームのプロセス 1 つ．対象外（記録係がゲームと見ないもの，自分たちの exe，Steam のランタイム）は，一覧に入らない．
public sealed record LockTarget(ProcessInfo Process, GameKey Group, string DisplayName, TargetVerdict Verdict)
{
    public ProcessIdentity Identity { get; }
}
public sealed record ResolvedTargets(IReadOnlyList<LockTarget> Targets, IReadOnlyList<EmulatorDecision> NewDecisions);
public sealed class LockTargetResolver(ProcessClassifier classifier, IWindowTitleSource titles, IAntiCheatMarkSource marks)
{
    public ResolvedTargets Resolve(
        IReadOnlyList<ProcessInfo> snapshot, UntouchedSet untouched,
        IReadOnlyList<EmulatorDecision> decisions, bool decideEmulators);
}
```

決まり（設計書 7 章の順番）:

0. 対象外（一覧に入れない）: `ClassifyWithRoot` が `Ignored` を返すもの．Steam で，AppId が `SteamDefaults.IgnoredAppIds` にあるもの（`ActiveGameResolver` と同じ扱い）．
1. 組の鍵と名前: Steam は `(Steam, AppId)` と `app.Name`．監視フォルダは `(Folder, GameName)` と `GameName`．エミュレータは `(Emulator, そろえた exe のパス)` と `kind.DisplayName`．
2. 触らないゲーム（`Untouched`）: Steam・監視フォルダは，`untouched.Contains(組の鍵)`．エミュレータは，プロセスごとに決める — `decisions` に同じ `ProcessIdentity` があれば，その決め．なくて `decideEmulators` が true なら，いま決める（`titles.GetTitles(pid)` が null でなく，`LoadedEmulatorGameKey` が返した鍵が `untouched.HasAi` なら Exempt）．決めた分は `NewDecisions` に返す．`decideEmulators` が false なら，決めずに，3 へ進む．
3. 印: 触らないゲームでない組について，組のどれかのプロセスの exe の名前が `AntiCheatMarks.Matches` に合うか，根がフォルダで `marks.Check(根)` が `Marked` なら，組の全部のプロセスが `AntiCheat`．どちらでもなく，`Failed` なら `MarkFailed`，`Unknown` なら `MarkPending`（どちらも，組の全部）．根が exe（直下の exe，エミュレータ）のときは，フォルダは調べない．
4. 残りは `Stop`．
- 触らないゲームの組については，`marks.Check` を呼ばない（何もしない）．

- [ ] **Step 1: 失敗するテストを書く**

| テスト | 確かめること |
|---|---|
| `ClassifyWithRoot_Steam_ReturnsInstallFolder` | `D:\Steam\steamapps\common\Game A\bin\a.exe` → 根 `D:\Steam\steamapps\common\Game A` |
| `ClassifyWithRoot_Folder_ReturnsFolderUnderWatchFolder` | 監視 `D:\Games`．`D:\Games\Foo\bin\foo.exe` → `D:\Games\Foo` |
| `ClassifyWithRoot_ExeDirectlyUnderWatchFolder_ReturnsTheExe` | `D:\Games\solo.exe` → `D:\Games\solo.exe` |
| `ClassifyWithRoot_NestedWatchFolders_InnerWins` | 監視 `D:\Games` と `D:\Games\Series`．`D:\Games\Series\Two\t.exe` → `D:\Games\Series\Two` |
| `ClassifyWithRoot_Emulator_ReturnsTheExe`／`_Ignored_ReturnsNull` | — |
| `Classify_StillReturnsTheSameAsBefore` | 既存の `ProcessClassifierTests` が，そのまま通る |
| `TryResolve_WithInstallPath_ReturnsFolderUnderCommon` | `SteamFixture` のゲーム → インストール先 |
| `LoadedEmulatorGameKey_LoadedTitle_ReturnsKey`／`_NothingLoaded_ReturnsNull` | 鍵は，いま記録係が作るものと同じ（`{Platform}|{Id ?? Title}`） |
| `SteamGame_IsStop_WithGroupAndName` | 組 `(Steam, AppId)`，名前は `app.Name` |
| `SteamRuntime_IsNotATarget` | AppId `228980` → 一覧に入らない |
| `TwoProcessesOfOneFolderGame_ShareTheGroup` | 組が同じ |
| `ExcludedExePattern`／`ExcludedFolder`／`OwnExe`／`Unclassified` `_IsNotATarget` | 一覧に入らない |
| `AiMarkedGame_IsUntouched`／`IgnoredGame_IsUntouched` | `Untouched` |
| `Untouched_DoesNotAskTheMarkSource` | `FakeMarks` が呼ばれない |
| `RootWithMark_IsAntiCheat_ForEveryProcessOfTheGroup` | 2 つとも `AntiCheat` |
| `ProcessNameWithMark_IsAntiCheat_EvenIfRootIsClean` | 組に `EasyAntiCheat_launcher.exe` → 組の全部が `AntiCheat` |
| `RootScanUnknown_IsMarkPending` | `MarkPending` |
| `RootScanFailed_IsMarkFailed` | `MarkFailed`（組の全部） |
| `ExeDirectlyUnderWatchFolder_DoesNotScanAFolder` | `FakeMarks` が呼ばれない．`Stop` |
| `Emulator_FirstSight_AiGameLoaded_IsUntouched_AndReturnsDecision` | `NewDecisions` に `(pid, start, Exempt: true)` |
| `Emulator_FirstSight_NothingLoaded_IsStop_AndReturnsDecision` | `Exempt: false` |
| `Emulator_TitlesUnreadable_IsStop` | `FakeTitles.Unreadable` → `Exempt: false` |
| `Emulator_IgnoredGameLoaded_IsStillStop` | 「今後記録しない」のゲームを読み込んでいる → `Stop`（AI 用の印だけで見る） |
| `Emulator_DecisionIsKept_WhenTheTitleChanges` | `decisions` に Exempt: true．タイトルは別のゲーム → `Untouched`．`NewDecisions` は空 |
| `Emulator_DecisionOfAnotherStartTime_IsNotReused` | 同じ PID で，開始時刻が違う決め → 使わず，決め直す |
| `Emulator_NotDeciding_IsStop_WithoutDecision` | `decideEmulators: false` → `Stop`．`NewDecisions` は空 |

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．** `ClassifyWithRoot` は，いまの `Classify` の中身を移して作る（監視フォルダの根は，当たったフォルダと `GameName` から作る）．
- [ ] **Step 4: 通るのを見る**（既存の `ProcessClassifierTests`，`ActiveGameResolverTests`，`SteamLibraryIndexTests` も通ること）．
- [ ] **Step 5: コミット** — `feat(core): 出発ロックの対象の決め方を足す`

---

### Task 5: 次にすることの決定 その 1 — 止める，台帳，操作（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockEngineTypes.cs`，`LockEngine.cs`（＋ partial）
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockEngineStopTests.cs`，`LockEngineLedgerTests.cs`，`LockEngineCommandTests.cs`，`LockEngineFixture.cs`（状態・一覧・入力を短く作る補助）

**Interfaces:**
- Consumes: Task 2 の状態の型と `LockConfirmation.Current`．Task 3 の `OperationOutcome`．Task 4 の `LockTarget`，`TargetVerdict`．
- Produces:

```csharp
public sealed record LockInput(
    DateTimeOffset NowUtc,
    IReadOnlySet<ProcessIdentity>? Alive,            // 一覧にあった全部のプロセス．一覧を取らなかった周期は null
    IReadOnlyList<LockTarget>? Targets,              // その分類．Alive と同じ周期にだけ入る
    IReadOnlySet<ProcessIdentity>? FullySuspended,   // 調べた中で，全スレッドが止まっていたもの．調べなかった周期は null
    bool ExclusiveFullscreen,
    bool SuspendPaused,                              // PC の終了の合図のあと，60 秒の間．true の周期は，Suspend を 1 つも出さない
    IReadOnlyList<LockCommand> Commands);
public abstract record LockCommand
{
    public sealed record Minute : LockCommand;                      // 「1 分以内にセーブして終了する」
    public sealed record ResumeGame(GameKey Group) : LockCommand;   // 「再開する」
    public sealed record Release(string RequestId) : LockCommand;   // 非常口
    public sealed record Quit(string RequestId) : LockCommand;      // 「出発ロックを使う」を切った
    public sealed record SessionEnding : LockCommand;               // PC の終了・サインアウト
}
public abstract record LockOperation(ProcessIdentity Process, GameKey Group, string DisplayName)
{
    public sealed record Suspend(ProcessIdentity Process, GameKey Group, string DisplayName) : LockOperation(Process, Group, DisplayName);
    public sealed record Resume(ProcessIdentity Process, GameKey Group, string DisplayName, int Count) : LockOperation(Process, Group, DisplayName);
    public sealed record Terminate(ProcessIdentity Process, GameKey Group, string DisplayName) : LockOperation(Process, Group, DisplayName);
}
public sealed record OperationResult(LockOperation Operation, OperationOutcome Outcome);
public abstract record LockNotice
{
    public sealed record Departure(bool Final, int MinutesLeft, DateTimeOffset StartUtc, bool SoundOnly) : LockNotice;
    public sealed record Terminated(string GameName, DateTimeOffset EndUtc) : LockNotice;
    public sealed record Skipped(string GameName, HandsOffReason Reason) : LockNotice;   // この回は触らない，と決めた（印がある，印を調べられない，止められない）
    public sealed record OtherHolder(string GameName) : LockNotice;   // ほかのアプリも止めている（D7）
    public sealed record Beep : LockNotice;                           // 排他の全画面で止められない間の音
}
public enum DialogMode { None, Locked, MinuteGrace, Ended }
public sealed record StoppedGame(GameKey Group, string DisplayName);
public enum FullscreenWait { None, Waiting, Blocked }   // 排他の全画面: なし，外れるのを待っている（5 秒まで），止められないでいる
public sealed record LockView(
    DialogMode Mode, IReadOnlyList<StoppedGame> Games, DateTimeOffset? RoundEndUtc,
    int MinuteUsesLeft, bool CanUseMinute, DateTimeOffset? MinuteEndsUtc, FullscreenWait Fullscreen);
public sealed record LockDecision(
    LockState State, IReadOnlyList<LockOperation> Operations, IReadOnlyList<LockNotice> Notices, LockView View, bool Exit);
public static class LockEngine
{
    /// 1 周期ぶんの決定．状態は，操作の「前」の形（止める前・戻す前）で返す．呼ぶ側は，状態を保存してから，操作を行う．
    public static LockDecision Decide(LockState state, LockInput input);
    /// 操作の結果を，状態に反映する．巻き戻しの操作を返すことがある（呼ぶ側は，空になるまで，実行と Apply を繰り返す）．
    public static LockDecision Apply(LockState state, IReadOnlyList<OperationResult> results, DateTimeOffset nowUtc);
}
```

`Decide` の順番（この Task で作る分．「回」は `LockConfirmation.Current`．「回の最中」は，回があって，外していなくて，`StartUtc <= NowUtc`）:

1. **命令**．
   - `SessionEnding`: 台帳の全部を戻す（`SuspendCount > 0` のものを「戻す前」にして `Resume(count)`．0 のものは消す）．この周期は，ここで終わる（止めない）．
   - `Release(id)`: `HandledRequests` にあれば，何もしない．なければ，ID を足す．回（始まる前を含む）があれば `Released = true`．台帳の全部を戻す．`LedgerUnreadable` が立っていて，`Targets` と `FullySuspended` が入っていれば，`Stop` のプロセスのうち，全スレッドが止まっていて台帳にないものに，`Resume(count: 1)` を出し，印を下ろす．
   - `Quit(id)`: 回（外していなくて，終わっていない．始まる前を含む）があれば，ID を足すだけで断る．なければ，台帳の全部を戻して，`Exit = true`．
   - `ResumeGame(group)`: 回の最中なら，何もしない．そうでなければ，その組の台帳を戻し，`ResumeChecks` に「1 秒後に確かめる」を足す．
2. **台帳の突き合わせ**（本編 11 章の表．`Alive` が null なら「もうない」は判定しない．`FullySuspended` が null なら，止まっているか・動いているかは判定しない）．

   | 台帳の段階 | 実際 | すること |
   |---|---|---|
   | どれでも | `Alive` にない（PID と作成時刻が合わない） | 台帳から消す |
   | 止める前 | 全スレッドが止まっている | 「止めた」にして，回数を 1 足す |
   | 止める前 | 動いている | 回の最中なら `Suspend`．回の外なら消す |
   | 止めた | 動いている | 回の最中（「1 分」の最中を除く）なら，「止める前」にして `Suspend`（回数は，結果を受けてから足す）．ただし，回数が 16（`MaxSuspendCount`）に達していれば，何もしない．回の外なら消す |
   | 1 分の最中 | — | `MinuteEndsUtc` を過ぎていなければ，そのまま（Task 6 で，終わりの扱いを足す） |
   | 戻す前 | 全スレッドが止まっている | もう一度 `Resume(count)` |
   | 戻す前 | 動いている | 消す |

   - 台帳にあって，生きているが，いまの分類（`Targets`）にない・`Stop` でないプロセスは，台帳から消さない（設定が変わっても，止めたものは戻せるようにする）．ただし，その組が `AntiCheat` と分かったら，組ごと戻して（「戻す前」→ `Resume`），その回の `HandsOff` に足し，`Skipped(名前, AntiCheat)` を出す．
   - `SuspendPaused` の周期は，この表の `Suspend` も出さない（段階は，そのままにする）．
3. **回の最中の，新しく止めるもの**（`Targets` が入っている周期だけ）．`Stop` のプロセスを組にまとめ，`Dead` のプロセスと，`HandsOff` の組を除く．組のうち，台帳にないプロセス（これから止めるもの）について:
   - `ExclusiveFullscreen` なら，止めない（本編 10.1: 先にダイアログを出して，排他が外れるのを待つ）．`BlockedSinceUtc` が空なら，いまを入れる．見え方は，5 秒までは `Fullscreen = Waiting`，5 秒を過ぎたら `Blocked`．`Blocked` の間，`LastBeepUtc` が空か 30 秒たっていれば `Beep` を出して，いまを入れる．
   - 排他でなくても，`SuspendPaused` なら，止めない（何も出さない）．
   - どちらでもなければ，台帳に「止める前」（回数 0）で足し，`Suspend` を出す．
   - これから止めるものがない周期と，排他でない周期は，`BlockedSinceUtc` と `LastBeepUtc` を空にする．
   - `AntiCheat`・`MarkFailed` の組で，まだ `HandsOff` にないものは，`HandsOff` に足し（理由は `AntiCheat`／`ScanFailed`），`Skipped(名前, 理由)` を出す（`HandsOff` に入るときの 1 回だけ）．`MarkPending` と `Untouched` は，何もしない．
   - （ロックの間の起動を終了させる分は，Task 6 で，ここの前に足す．）
4. **`ResumeChecks`**: `CheckAtUtc` を過ぎたものは，`FullySuspended` が入っている周期に，止まったままなら `OtherHolder` を出して，消す（入っていない周期は，持ち越す）．
5. **見え方**: `Games` は，台帳の組（「戻す前」を除く）と，排他の全画面で止めるのを待っている組．回の最中: `MinuteEndsUtc` があれば `MinuteGrace`．なくて，`Games` があれば `Locked`．どちらでもなければ `None`．回の外: `Games` があれば `Ended`，なければ `None`．`MinuteUsesLeft` は `3 - MinutesUsed`（回がなければ 0）．`CanUseMinute` は，Task 6 で入れる（この Task では，いつも false）．

`Apply` の決まり:

- `Suspend` が `Done`: 回数を 1 足して「止めた」．`Gone`: 台帳から消し，回の `Dead` に足す．`Failed`: **組は，全部か，なしか** — その組の台帳のうち，回数が 1 以上のものを「戻す前」にして `Resume(count)` を返し，0 のものは消し，回の `HandsOff` に `(組, OpenFailed)` を足して，`Skipped(名前, OpenFailed)` を出す．同じまとまりの中の `Done` と `Gone` を先に反映してから，`Failed` の組を巻き戻す．
- `Resume` が `Done`: 回数を 0 にする．段階が「戻す前」なら，台帳から消す（「1 分の最中」は，残す）．`Gone`: 台帳から消す．`Failed`: そのまま残す（次の突き合わせで，やり直す）．台帳にない `Resume`（`LedgerUnreadable` の分）の結果は，捨てる．
- `Terminate` は Task 6．

- [ ] **Step 1: 失敗するテストを書く**（回は設定 W の `20261223T1100Z`．ゲームは `(Folder,"Foo")`，プロセスは `pid 100`・開始 `10:00Z`）

`LockEngineStopTests`:

| テスト | 与えるもの | 確かめること |
|---|---|---|
| `BeforeStart_DoesNothing` | 10:59:59Z．`Stop` のゲーム | 操作なし．台帳は空．`Mode = None` |
| `AtStart_WritesBeforeSuspend_AndSuspendsEveryProcessOfTheGroup` | 11:00:00Z．同じ組に 2 プロセス | 台帳に「止める前」が 2 件（回数 0）．`Suspend` が 2 つ |
| `Apply_SuspendDone_BecomesSuspended_WithCountOne` | 上の結果が `Done` | 「止めた」．回数 1．`Mode = Locked`．`Games` に Foo |
| `AtStart_Untouched_IsLeftAlone_WithoutNotice` | `Untouched` | 操作なし．知らせなし．`HandsOff` は空 |
| `AtStart_AntiCheat_NoticeOnce_AndHandsOff` | `AntiCheat`．2 周期 | 1 周期目に `Skipped("Foo", AntiCheat)`．2 周期目は出ない．どちらも操作なし |
| `AtStart_MarkFailed_NoticeOnce_AndHandsOff` | `MarkFailed`．2 周期 | 1 周期目に `Skipped("Foo", ScanFailed)`．2 周期目は出ない．どちらも操作なし |
| `AtStart_MarkPending_Waits_ThenStopsWhenClean` | 1 周期目 `MarkPending`，2 周期目 `Stop` | 1 周期目は何もしない（知らせもなし）．2 周期目に `Suspend` |
| `Apply_OneSuspendFails_RollsBackTheGroup_AndHandsOff` | 2 プロセス．結果が `Done` と `Failed` | `Resume(count: 1)` が，`Done` だった方に出る．もう一方は台帳から消える．`HandsOff` に `(Foo, OpenFailed)`．`Skipped("Foo", OpenFailed)` |
| `HandsOffGroup_IsNotStoppedAgain_InTheSameRound` | 上のあと，次の周期 | 操作なし |
| `HandsOffGroup_IsStoppedAgain_InTheNextRound` | 次の週の回 | `Suspend` |
| `Apply_SuspendGone_DropsOnlyThatProcess` | 結果が `Done` と `Gone` | `Gone` は台帳から消えて `Dead` に入る．もう一方は「止めた」．`HandsOff` は空 |
| `ExclusiveFullscreen_ShowsTheDialogFirst_ThenStopsWhenCleared` | 排他 true を 2 周期，false を 1 周期 | 1 周期目から `Mode = Locked`，`Fullscreen = Waiting`，`Games` に Foo（台帳は空）．3 周期目に `Suspend`，`Fullscreen = None` |
| `ExclusiveFullscreen_After5Seconds_IsBlocked_AndBeepsEvery30Seconds` | 排他 true のまま 0，4.5，5，20，35 秒 | `Fullscreen` は 4.5 秒まで `Waiting`，5 秒から `Blocked`．`Beep` は 5 秒と 35 秒だけ |
| `SuspendPaused_DoesNotSuspend` | 回の最中．`SuspendPaused`．止めるゲームが 1 つと，台帳の「止めた」で動いているものが 1 つ | `Suspend` なし．台帳は変わらない．次の周期（`SuspendPaused` が false）で，両方に `Suspend` |
| `ReleasedRound_DoesNotStop` | `Released = true` | 操作なし |
| `MidRound_FirstTick_StopsRunningGames` | 11:20Z に初めての周期 | `Suspend` |
| `NoListingThisTick_DoesNotStop` | `Alive` と `Targets` が null | 操作なし |

`LockEngineLedgerTests`（台帳に 1 件ある状態から）:

| テスト | 段階／実際／いつ | 確かめること |
|---|---|---|
| `ProcessGone_IsRemoved`（Theory．4 つの段階） | `Alive` にない | 台帳から消える．操作なし |
| `PidReusedByAnotherProcess_IsRemoved_AndTheNewProcessIsNotTouched`（Review Focus 4） | 同じ PID で，開始時刻が違うプロセスが `Alive` にあり，対象外 | 台帳から消える．操作なし |
| `BeforeSuspend_FoundSuspended_BecomesSuspended` | 止める前／止まっている | 「止めた」．回数 1．操作なし |
| `BeforeSuspend_Running_InRound_IsSuspended` | 止める前／動いている／回の最中 | `Suspend` |
| `BeforeSuspend_Running_OutsideRound_IsRemoved` | 同／回の外 | 消える |
| `Suspended_Running_InRound_IsSuspendedAgain_AndCountGrows` | 止めた（回数 1）／動いている／回の最中 → `Done` | `Suspend`．`Apply` のあと，回数 2 |
| `Suspended_Running_OutsideRound_IsRemoved` | 同／回の外 | 消える．操作なし |
| `Suspended_Running_AtMaxCount_IsNotSuspendedAgain` | 止めた（回数 16）／動いている／回の最中 | 操作なし．台帳に残る |
| `Suspended_StillSuspended_IsLeftAlone` | 止めた／止まっている | 変わらない |
| `BeforeResume_StillSuspended_IsResumedAgain` | 戻す前（回数 2）／止まっている | `Resume(count: 2)` |
| `BeforeResume_Running_IsRemoved` | 戻す前／動いている | 消える |
| `NoThreadCheckThisTick_LeavesStagesAlone` | `FullySuspended` が null | 段階は変わらない．操作なし |
| `AliveButNoLongerATarget_IsKept` | `Alive` にあるが，`Targets` にない | 台帳に残る |
| `GroupTurnsAntiCheat_IsResumed_AndHandsOff` | 台帳の組が，`AntiCheat` で一覧に来る | `Resume(count)`．`HandsOff` に `(Foo, AntiCheat)`．`Skipped("Foo", AntiCheat)` |
| `AfterRoundEnd_StaysSuspended_AndViewIsEnded` | 12:00:00Z．止めた／止まっている | 台帳に残る．操作なし．`Mode = Ended` |

`LockEngineCommandTests`:

| テスト | 確かめること |
|---|---|
| `ResumeGame_AfterEnd_ResumesTheGroupByCount_ThenRemovesIt` | `Resume(count: 回数)`．`Apply(Done)` で台帳から消える．ほかの組は残る |
| `ResumeGame_DuringRound_IsIgnored` | 操作なし |
| `ResumeGame_StillSuspendedOneSecondLater_NoticesOtherHolder` | 1 秒後の周期で，止まったまま → `OtherHolder("Foo")`．動いていれば，出ない．どちらも `ResumeChecks` は空になる |
| `ResumeCheck_WithoutThreadCheck_IsCarriedOver` | `FullySuspended` が null の周期 → 残る |
| `SessionEnding_ResumesEverythingByCount` | 2 つの組．全部に `Resume`．`Suspend` は出ない |
| `SessionEnding_ThenCancelled_InRound_StopsAgain` | 戻したあと，`SuspendPaused` が false の周期（回の最中．プロセスは，回の始まりより前から動いている）→ `Suspend` |
| `Release_DuringRound_ResumesAll_AndMarksReleased` | `Resume`．`Released = true`．`HandledRequests` に ID |
| `Release_BeforeStart_MarksReleased_SoTheRoundNeverStops` | 10:30Z に外す → 11:00Z の周期は操作なし |
| `Release_SameRequestTwice_IsAppliedOnce` | 2 回目は，状態が変わらない |
| `Release_WithoutUnfinishedRound_JustResumesAll` | 回の外．台帳あり → `Resume` |
| `Release_WhenLedgerWasUnreadable_ResumesEveryFullySuspendedStopTarget_Once` | 印が立っている．`Stop` のうち 1 つが止まっていて，1 つが動いている．`Untouched` も止まっている → 止まっている `Stop` にだけ `Resume(count: 1)`．印が下りる |
| `Quit_WithUnfinishedRound_IsRefused` | 始まる前の回がある → `Exit = false`．操作なし．ID は足される |
| `Quit_WithoutUnfinishedRound_ResumesAll_AndExits` | `Resume`．`Exit = true` |
| `Apply_ResumeFailed_KeepsTheEntry` | 「戻す前」のまま残る |

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．** 状態は，作り直して返す（引数を書き換えない）．一覧の順番は，入ってきた順を保つ（テストが順番に頼らないよう，テスト側は集合で比べる）．
- [ ] **Step 4: 通るのを見る．**
- [ ] **Step 5: 重要な不変条件を，壊して確かめる**（最初から通ってしまったテストがあれば，その中から 2 つまで）．候補: 「`Failed` のとき，`Done` だった分を戻す」「`Untouched`・`AntiCheat`・`MarkFailed`・`MarkPending` に操作を出さない」．
- [ ] **Step 6: コミット** — `feat(core): 出発ロックの，止める・台帳・操作の決定を足す`

---

### Task 6: 次にすることの決定 その 2 — 起動の終了，「1 分」，知らせ，間隔，見張り（Core）【重】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockEngine.cs`（＋ partial）
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockCadence.cs`，`LoopWatchdog.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockEngineLaunchTests.cs`，`LockEngineMinuteTests.cs`，`LockEngineNoticeTests.cs`，`LockCadenceTests.cs`，`LoopWatchdogTests.cs`

**Interfaces:**
- Consumes: Task 5 の全部．
- Produces:

```csharp
public sealed record Cadence(TimeSpan Interval, bool ListProcesses, bool CheckThreads);
public static class LockCadence
{
    public static Cadence For(LockState state, DateTimeOffset nowUtc, DateTimeOffset? lastThreadCheckUtc);
}
public sealed class LoopWatchdog(TimeSpan limit, TimeSpan checkInterval)
{
    public void Beat(long nowMs);          // 主ループが，周期ごとに呼ぶ
    /// 見張りの側が，checkInterval ごとに呼ぶ．主ループが limit を超えて進んでいなければ true．
    /// 見張り自身が，checkInterval の 2 倍を超えて呼ばれなかったあと（スリープからの復帰）は，基準を取り直して false．
    public bool IsStuck(long nowMs);
}
```

`Decide` に足す分:

- **ロックの間の起動**（Task 5 の 3 の前に置く．本編 10.3）．回の最中，`Stop` の組（`Dead`・`HandsOff` を除く）ごとに:
  - プロセスが「新しい」= `StartUtc >= 回の StartUtc` かつ `NowUtc - StartUtc <= 30 秒`．
  - 組が「もう動いている」= その組が台帳にある，または，その組に「新しい」でない生きたプロセスがある．
  - 「もう動いている」でない組は，プロセスが全部「新しい」ので，全部に `Terminate` を出し，`Terminated(名前, 回の EndUtc)` を，その組について 1 つ出す．`ExclusiveFullscreen` でも，「1 分」の最中でも，行う．
  - 「もう動いている」組の，台帳にないプロセスは，Task 5 の 3 のとおり止める．ただし，**「1 分」の最中（`MinuteEndsUtc` があり，まだ過ぎていない）は，新しく止めない**（終わりに，まとめて止める）．
- **`Apply` の `Terminate`**: `Done`・`Gone` は，回の `Dead` に足す．`Failed` は，回の `HandsOff` に `(組, OpenFailed)` を足して，`Skipped(名前, OpenFailed)` を出す．
- **「1 分」**（本編 10.4）．
  - `Minute` の命令: 回の最中で，`MinutesUsed < 3` で，`MinuteEndsUtc` が空で，台帳に「止めた」があるときだけ効く（`View.CanUseMinute` は，この条件）．`MinutesUsed` を 1 足し，`MinuteEndsUtc = NowUtc + 60 秒`，「止めた」を全部「1 分の最中」にして `Resume(count)` を出す．
  - 終わり: `MinuteEndsUtc <= NowUtc` になったら，`MinuteEndsUtc` を空にする．回の最中なら，「1 分の最中」のうち生きているものを「止める前」にして `Suspend`（この周期から，Task 5 の 3 も，また止める）．回の外なら，「1 分の最中」を台帳から消す（回が終わったあとは，止め直さない）．`SuspendPaused` の周期は，終わりの扱いを，次の周期へ送る．
  - ほかのアプリも止めている（D7）: 「1 分」を始めて 1 秒以上・3 秒未満の周期で，`FullySuspended` が入っていて，「1 分の最中」のどれかが止まったままなら，`OtherHolder(名前)` を出し，`MinutesUsed` を 1 戻し，`MinuteEndsUtc` を空にして，「1 分の最中」を全部「止める前」にして `Suspend`．
- **知らせ**: 回（外していない．始まる前）について，30 分前を過ぎていて `NoticesShown` に `"30"` がなければ，`Departure(Final: false, …)`．10 分前を過ぎていて `"10"` がなければ，`Departure(Final: true, …)`．両方が同じ周期に当たるときは，`Final` だけを出し，両方を `NoticesShown` に入れる．`MinutesLeft` は，始まりまでの分（切り上げ）．`SoundOnly` は `ExclusiveFullscreen`．

`LockCadence.For`:

| いつ | 間隔 | 一覧 |
|---|---|---|
| 回（外していない）の，始まりの 1 分前〜終わり | 0.5 秒 | 取る |
| 始まりの 31 分前〜1 分前 | 2 秒 | 取る |
| それ以外で，台帳か `ResumeChecks` が空でない | 5 秒 | 取る |
| それ以外 | 5 秒 | 取らない |

`CheckThreads` は，台帳か `ResumeChecks` が空でなく，`lastThreadCheckUtc` が空か 2 秒たっているとき．「1 分」を始めて 3 秒未満の間と，`CheckAtUtc` を過ぎた `ResumeChecks` がある間は，毎周期．

- [ ] **Step 1: 失敗するテストを書く**

`LockEngineLaunchTests`（回の最中．11:10:00Z）:

| テスト | 与えるもの | 確かめること |
|---|---|---|
| `FreshProcess_OfGameNotRunning_IsTerminated_AndNoticed` | 開始 11:09:50Z の `Stop` | `Terminate`．`Terminated("Foo", 12:00Z)`．台帳は空 |
| `FreshProcesses_OfOneNewGroup_AreAllTerminated_WithOneNotice` | 同じ組に，新しいプロセス 2 つ | `Terminate` 2 つ．知らせ 1 つ |
| `FreshProcess_OfStoppedGame_IsSuspended` | 組が台帳にある | `Suspend`．`Terminate` なし |
| `ProcessOlderThan30Seconds_IsSuspended` | 開始 11:09:29Z | `Suspend` |
| `ProcessStartedBeforeTheRound_IsSuspended` | 11:00:05Z の周期．開始 10:59:55Z | `Suspend` |
| `Fresh_AntiCheat_IsNotTerminated`／`Fresh_Untouched_IsNotTerminated`／`Fresh_MarkPending_IsNotTerminated_UntilClean` | — | `Terminate` なし．`MarkPending` が `Stop` に変わった周期（まだ 30 秒以内）で `Terminate` |
| `Fresh_DuringExclusiveFullscreen_IsStillTerminated` | 排他 true | `Terminate` |
| `Apply_TerminateFailed_HandsOffTheGroup` | 結果 `Failed` | `HandsOff` に `(Foo, OpenFailed)`．`Skipped("Foo", OpenFailed)`．次の周期は操作なし |
| `Apply_TerminateDone_ProcessStillListed_IsIgnored_AndDoesNotCountAsRunning` | `Done` のあと，同じプロセスが一覧に残り，同じ組に新しいプロセスが来る | 残った方には何もしない．新しい方は `Terminate` |

`LockEngineMinuteTests`（Foo と Bar を止めている．11:10:00Z）:

| テスト | 確かめること |
|---|---|
| `Minute_CountsFirst_ThenResumesAll` | `Decide` の状態で `MinutesUsed = 1`，`MinuteEndsUtc = 11:11:00Z`，段階は「1 分の最中」．`Resume` が 2 つ．`Mode = MinuteGrace` |
| `Apply_ResumeDone_DuringMinute_KeepsTheEntry_WithCountZero` | 台帳に残る．回数 0 |
| `Minute_After60Seconds_SuspendsWhatStillRuns_AndClearsTheTimer` | 11:11:00Z．Foo は生きていて，Bar は `Alive` にない → Foo に `Suspend`．Bar は消える．`MinuteEndsUtc` は空．`MinutesUsed` は 1 のまま |
| `Minute_At59Seconds_DoesNotSuspend` | 11:10:59Z → 操作なし |
| `Minute_FourthPress_IsIgnored` | `MinutesUsed = 3` → 変わらない．操作なし |
| `Minute_WhileOneIsRunning_IsIgnored` | `MinuteEndsUtc` がある → 変わらない |
| `Minute_NothingStopped_IsIgnored`／`Minute_OutsideRound_IsIgnored` | 変わらない |
| `Minute_OtherHolder_Refunds_Notices_AndSuspendsAgain` | 押して 1.5 秒後，Foo が止まったまま → `OtherHolder("Foo")`．`MinutesUsed` が 0 に戻る．`MinuteEndsUtc` は空．Foo と Bar に `Suspend` |
| `Minute_OtherHolderCheck_OnlyBetween1And3Seconds` | 0.5 秒後と 10 秒後は，止まっていても，何もしない |
| `Minute_HelperSpawnedDuringGrace_IsNotTouched_ThenSuspendedAtTheEnd` | 「1 分」の最中に，Foo の組に新しいプロセス → その周期は操作なし．11:11:00Z に `Suspend` |
| `Minute_NewGameLaunchedDuringGrace_IsTerminated` | 別の組の新しいプロセス → `Terminate` |
| `Minute_RoundEndsDuringGrace_GamesAreFree` | 11:59:30Z に押す → 12:00:30Z の周期で，台帳から消える．`Suspend` なし |
| `MinutesUsed_IsPerRound` | 次の週の回は 0 から |
| `View_CanUseMinute_FollowsTheConditions` | 止めたゲームがあって，残りが 1 回以上で，「1 分」の最中でないときだけ true．回の外，使い切ったあと，「1 分」の最中，止めたゲームがないときは false |

`LockEngineNoticeTests`: `Notice_30MinutesBefore_Once`（10:30:00Z に `Departure(false, 30, 11:00Z, false)`．次の周期は出ない）／`Notice_10MinutesBefore_IsFinal_Once`／`Notice_At29MinutesBefore_StillShowsTheFirst`（`MinutesLeft = 29`）／`Notice_WakeAt5MinutesBefore_ShowsOnlyTheFinal`（`"30"` と `"10"` の両方が入る）／`Notice_NotBeforeTheRoundIsConfirmed`／`Notice_ReleasedRound_None`／`Notice_AfterStart_None`／`Notice_DuringExclusiveFullscreen_IsSoundOnly`．

`LockCadenceTests`: `Idle_Is5Seconds_WithoutListing`／`From31To1MinutesBefore_Is2Seconds_WithListing`（10:29:00Z と 10:58:59Z）／`From1MinuteBefore_ToEnd_IsHalfSecond`（10:59:00Z と 11:59:59Z．12:00:00Z は違う）／`OutsideRound_WithLedger_Is5Seconds_WithListing`／`ReleasedRound_IsIdle`／`ThreadCheck_Every2Seconds_WhenLedgerIsNotEmpty`（1.9 秒は false，2 秒は true，空なら false）／`ThreadCheck_EveryTick_InFirst3SecondsOfMinute`／`ThreadCheck_EveryTick_WhenResumeCheckIsDue`．

`LoopWatchdogTests`: `LoopBeating_IsNotStuck`／`LoopStalledOver30Seconds_IsStuck`（見張りは 5 秒ごとに呼ばれ続け，主ループが 30 秒を超えて止まる）／`AfterWatcherGap_IsNotStuck_AndRebases`（見張りの呼び出しが 60 秒あく → false．そのあと主ループが 30 秒を超えて止まれば true）．

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．**
- [ ] **Step 4: 通るのを見る**（Task 5 のテストも，そのまま通ること）．
- [ ] **Step 5: 行カバレッジを見る** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests -c Release --coverlet --coverlet-include "[YuukaDev.PlayLedger.Core]*" --coverlet-threshold 80 --coverlet-threshold-type line` ／ Expected: 通る．
- [ ] **Step 6: コミット** — `feat(core): 出発ロックの，起動の終了・「1 分」・知らせ・見張りの間隔を足す`

---

### Task 7: Windows の部品 — 止める・戻す・終了，スレッドの状態，一覧，前面，印の調べ（Platform.Windows）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Platform.Windows/ProcessReader.cs`，`ThreadStateProbe.cs`，`DepartureLock/Win32ProcessController.cs`，`DepartureLock/IncrementalProcessSource.cs`，`DepartureLock/FullscreenProbe.cs`，`DepartureLock/AntiCheatFolderScanner.cs`
- Create: `tests/YuukaDev.PlayLedger.Lock.TestTarget/YuukaDev.PlayLedger.Lock.TestTarget.csproj`，`Program.cs`
- Modify: `src/YuukaDev.PlayLedger.Platform.Windows/NativeMethods.cs`，`Win32ProcessSource.cs`，`AutostartRegistrar.cs`，`PlayLedger.slnx`，`tests/YuukaDev.PlayLedger.Platform.Windows.Tests/YuukaDev.PlayLedger.Platform.Windows.Tests.csproj`
- Test: `tests/YuukaDev.PlayLedger.Platform.Windows.Tests/DepartureLock/AntiCheatFolderScannerTests.cs`，`RealProcessTests.cs`，`RealProcess.cs`，`AutostartRegistrarTests.cs`（足す）

**Interfaces:**
- Consumes: Task 3 の `IProcessController`，`IFullscreenProbe`，`IAntiCheatMarkSource`，`MarkState`，`AntiCheatMarks`，`OperationOutcome`，`ISuspensionProbe`．Task 2 の `ProcessIdentity`．既存の `IProcessSource`，`NativeMethods`（`LibraryImport` の書き方）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Platform.Windows;
internal static class ProcessReader   // Win32ProcessSource の中身を，ここへ切り出す
{
    internal static bool TryRead(nint handle, ref char[] buffer, out string exePath, out DateTimeOffset startUtc);
    internal static bool TryReadStart(nint handle, out DateTimeOffset startUtc);
}
public sealed class ThreadStateProbe : ISuspensionProbe;     // 記録係も使うので，DepartureLock の名前空間には置かない
// AutostartRegistrar: 説明の文を替えられるようにする（省いたときは，いまの記録係の文）
public sealed class AutostartRegistrar(string taskName = AutostartRegistrar.TaskName, string? description = null);
public static string BuildTaskXml(string recorderExePath, string userSid, bool includeLogonTrigger, string? description = null);

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;
public sealed class Win32ProcessController : IProcessController;
public sealed class IncrementalProcessSource(TimeProvider time) : IProcessSource;
public sealed class FullscreenProbe : IFullscreenProbe;
public sealed class AntiCheatFolderScanner(TimeSpan rescanInterval, TimeSpan scanTimeout, TimeProvider time, Action<string> log) : IAntiCheatMarkSource
{
    public static MarkState Scan(string rootPath, CancellationToken cancel);   // 同期の調べ．Clean，Marked，Failed のどれかを返す
}
```

`NativeMethods` に足すもの（頭のコメントの「サスペンドに当たる API は置かない」は，「止める・戻す・終了は，出発ロックの `Win32ProcessController` だけが使う」に直す）:

```csharp
internal const uint ProcessTerminate = 0x0001;
internal const uint ProcessSuspendResume = 0x0800;
internal const uint StillActive = 259;
internal const int ErrorInvalidParameter = 87;
internal const int StatusProcessIsTerminating = unchecked((int)0xC000010A);
internal const int QunsRunningD3dFullScreen = 3;
[LibraryImport("ntdll.dll")] internal static partial int NtSuspendProcess(nint process);
[LibraryImport("ntdll.dll")] internal static partial int NtResumeProcess(nint process);
[LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
internal static partial bool TerminateProcess(nint process, uint exitCode);
[LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
internal static partial bool GetExitCodeProcess(nint process, out uint exitCode);
[LibraryImport("shell32.dll")] internal static partial int SHQueryUserNotificationState(out int state);
```

決まり:

- **`Win32ProcessController`**: どの操作も，(1) 決まった権限で開く（`Suspend`・`Resume` は `ProcessSuspendResume | ProcessQueryLimitedInformation`．`Terminate` は `ProcessTerminate | ProcessQueryLimitedInformation`）．開けず，エラーが `ErrorInvalidParameter` なら `Gone`，ほかは `Failed`．(2) `ProcessReader.TryReadStart` の作成時刻が，渡された `StartUtc` と同じかを確かめる．違えば `Gone`（何もしない）．(3) `GetExitCodeProcess` が `StillActive` でなければ `Gone`．(4) 操作する．`NtSuspendProcess`・`NtResumeProcess` は，戻り値が 0 以上で `Done`，`StatusProcessIsTerminating` で `Gone`，ほかは `Failed`．`Resume` は，`count` 回呼ぶ．`TerminateProcess` は終了コード 1．(5) かならず `CloseHandle`．
- **`ThreadStateProbe`**: `System.Diagnostics.Process.GetProcesses()` を 1 回呼び，渡された PID だけを見る（PID ごとに `GetProcessById` を呼ばない．呼ぶたびに，全プロセスの一覧を取り直すため）．全スレッドが `ThreadState.Wait` かつ `ThreadWaitReason.Suspended` で，1 本以上あれば，止まっている．途中で終わったプロセスの例外は，「止まっていない」として握る．全部の `Process` を `Dispose` する．渡された PID が空なら，`GetProcesses` を呼ばずに，空を返す．
- **`IncrementalProcessSource`**: `EnumProcesses` で PID を取り，前の周期になかった PID だけを開いて読む（`ProcessReader.TryRead`）．読めた結果を覚え，一覧から消えた PID は，覚えから外す．読めなかった PID は，5 秒たったら，もう一度開く（それまでは開かない）．
- **`FullscreenProbe`**: `SHQueryUserNotificationState` が成功して，値が `QunsRunningD3dFullScreen` なら true．失敗したら false．
- **`AntiCheatFolderScanner`**: `Check` は，覚えがあれば，それを返す．覚えがない・`rescanInterval` を過ぎた根は，裏（`Task.Run`）で `Scan` を始める（同じ根を，同時に 2 つ調べない）．`scanTimeout` を過ぎたら，やめて `Failed` を覚え，ログに残す（根のフォルダの名前だけ）．調べ直しの間は，前の結果を返す．調べ直しが失敗したときは，前の結果（`Clean`・`Marked`）を残す．`Scan` は，根の直下を 1 階層目として，3 階層目までの，ファイルとフォルダの名前を `AntiCheatMarks.Matches` に照らす．再解析点（`FileAttributes.ReparsePoint`）のフォルダには，入らない（名前は照らす）．根がない・読めないときは `Failed`．読めない下位のフォルダは，飛ばして先を見るが，印が見つからなければ `Failed`（中に印があるかもしれないので，`Clean` と言わない．はじめは「飛ばす」だけで `Clean` になっていた．PR のレビューで挙がって，直した）．
- **試験用のプロセス**（`YuukaDev.PlayLedger.Lock.TestTarget`．`net11.0`，`OutputType` は `Exe`）: スレッドを 2 本足して，全部が `Thread.Sleep(200)` を繰り返すだけ．引数なし．Platform.Windows のテストのプロジェクトから `ProjectReference` で参照し，テストは `Path.Combine(AppContext.BaseDirectory, "YuukaDev.PlayLedger.Lock.TestTarget.exe")` を起こす（出力先に exe が来ないときは，csproj にコピーの指定を足す）．
- テストのプロジェクトに `Microsoft.Extensions.TimeProvider.Testing` がなければ，Core のテストと同じ版で足す（調べ直しの間隔のテストに使う）．
- **`RealProcess`**（テストの補助）: `Require()` は `Assert.SkipUnless(Environment.GetEnvironmentVariable("PLAYLEDGER_REAL_PROCESS") == "1", "本物のプロセスを止めるテスト．本体が，利用者に断ってから動かす")`．`Start()` は，試験用のプロセスを起こして，`ProcessIdentity` と，後始末（`Kill` して待つ）を返す．

- [ ] **Step 1: 失敗するテストを書く**

ふだんも動くもの:

| テスト | 与えるもの | 確かめること |
|---|---|---|
| `Scan_CleanFolder_IsClean` | 一時フォルダに，ふつうのファイルとフォルダ | `Clean` |
| `Scan_MarkAtLevel1_IsMarked`／`_Level3_IsMarked` | `EasyAntiCheat` というフォルダ／`a\b\GameGuard.des` | `Marked` |
| `Scan_MarkAtLevel4_IsClean` | `a\b\c\BattlEye` | `Clean` |
| `Scan_MissingFolder_IsFailed` | ない場所 | `Failed` |
| `Scan_DoesNotEnterJunction` | 根の下に，外のフォルダ（中に `EasyAntiCheat`）を指すジャンクション `link`（`cmd /c mklink /J`．作れなければ飛ばす） | `Clean` |
| `Scan_Cancelled_Throws_OperationCanceled` | 取り消し済みの印 | `OperationCanceledException` |
| `Check_FirstCall_IsUnknown_ThenBecomesClean` | ふつうのフォルダ | 1 回目は `Unknown`．5 秒以内に `Clean` になる |
| `Check_ScanTimeout_BecomesFailed_AndLogs` | `scanTimeout` を 0 にする | 5 秒以内に `Failed` になる．ログに 1 行 |
| `Check_RescanFailure_KeepsThePreviousResult` | `Clean` を覚えたあと，フォルダを消して，`rescanInterval` を過ぎてから `Check` | 5 秒たっても `Clean` のまま |
| `ThreadStateProbe_NoPids_ReturnsEmpty`／`_OwnProcess_IsNotSuspended` | 空／自分の PID | 空 |
| `FullscreenProbe_DoesNotThrow` | — | 例外が出ない（値は問わない） |
| `BuildTaskXml_Description_CanBeReplaced`／`_DefaultDescription_IsTheRecorderOne` | 説明を渡す／省く | XML の `Description` |
| `Win32ProcessSource_StillListsThisProcess` | — | 既存の `Win32SourcesTests` が通る（切り出しのあとも） |

本物のプロセスに触るもの（頭で `RealProcess.Require()`．実装のエージェントは，飛ばされるのを見るだけ）:

| テスト | 確かめること |
|---|---|
| `Suspend_ThenProbe_SeesFullySuspended_ThenResume_Runs` | `Suspend` が `Done`．`ThreadStateProbe` が，その PID を返す（止めてから，最長 2 秒，0.1 秒ごとに見る）．`Resume(1)` のあとは返さない |
| `SuspendTwice_ResumeOnce_StaysSuspended_ThenResumeOnceMore_Runs` | 止めた回数だけ，戻すのが要る |
| `Resume_WithCount2_UndoesTwoSuspends` | `Resume(2)` 1 回で動く |
| `Suspend_WrongStartTime_IsGone_AndDoesNotSuspend`（Review Focus 4） | 開始時刻を 1 秒ずらした `ProcessIdentity` → `Gone`．プロセスは動いたまま |
| `Terminate_EndsTheProcess`／`Terminate_AlreadyExited_IsGone`／`Suspend_UnknownPid_IsGone` | — |
| `IncrementalSource_SeesNewProcess_AndForgetsExited` | 起こした次の `Snapshot` に入り，終わった次の `Snapshot` から消える．開始時刻は `Win32ProcessSource` と同じ値 |

- [ ] **Step 2: 落ちるのを見る** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Platform.Windows.Tests -c Release` ／ Expected: ビルドが通らない．
- [ ] **Step 3: 実装する．**
- [ ] **Step 4: 通るのを見る** — Expected: ふだんのテストは通り，本物のプロセスに触る 8 つは「飛ばした」と出る．`dotnet build PlayLedger.slnx -c Release` も通る．
- [ ] **Step 5: コミット** — `feat(platform): 出発ロックの，止める・戻す・終了と，調べの部品を足す`

---

### Task 8: 1 周期ぶんの実行と，exe の殻（Core，Lock）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockService.cs`，`LockArguments.cs`
- Create: `src/YuukaDev.PlayLedger.Lock/YuukaDev.PlayLedger.Lock.csproj`，`Program.cs`，`LockApplicationContext.cs`，`LockCommands.cs`
- Create: `tests/YuukaDev.PlayLedger.Lock.Tests/YuukaDev.PlayLedger.Lock.Tests.csproj`，`LockCommandsTests.cs`
- Create: `tests/YuukaDev.PlayLedger.Platform.Windows.Tests/DepartureLock/LockServiceRealProcessTests.cs`（`RealProcess` の補助が，そこにあるため）
- Modify: `PlayLedger.slnx`，`src/YuukaDev.PlayLedger.Core/Localization/Strings/*.json`（`lock.cli.*`）
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockServiceTests.cs`，`LockArgumentsTests.cs`，`LockFakes.cs`（`FakeController`，`FakeProbe`，`FakeFullscreen` を足す）

**Interfaces:**
- Consumes: Task 1〜7 の全部．`PlayLedgerDatabase.OpenReadOnly(path)`，`SettingsRepository`（`GetRevision`，`GetLanguage`，`LoadRecorderSettings`，`LoadLockSettings`），`GameRepository.GetAll`，`SteamLibraryIndex`，`RecorderDefaults.SteamReloadInterval`，`FileLog(directory, time, name)`，`AutostartRegistrar`，`SteamPathLocator.TryGetSteamPath`，`Win32WindowTitleSource`，`RecorderCommands`（書き方の見本）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.DepartureLock;
public enum LockMode { Invalid, Run, InstallAutostart, UninstallAutostart, Release, ApplySettings }
public sealed record LockArguments(LockMode Mode, IReadOnlyList<string> Values, bool Quiet)
{
    /// 引数なしと --scheduled は Run．--install-autostart，--uninstall-autostart，--release，--apply-settings <JSON のファイル>，--quiet．
    /// 打ち間違いと，値の数の違いは Invalid．
    public static LockArguments Parse(IReadOnlyList<string> args);
}
public sealed record LockServiceOptions(string StatePath, string RequestPath, IReadOnlyList<string> OwnExePaths);
public sealed record TickResult(IReadOnlyList<LockNotice> Notices, LockView View, TimeSpan NextInterval, bool Exit, string? TimeZoneId);
public sealed class LockService(
    IProcessSource processes, IWindowTitleSource titles, IProcessController controller,
    ISuspensionProbe probe, IFullscreenProbe fullscreen, IAntiCheatMarkSource marks,
    Func<PlayLedgerDatabase?> openDatabase,     // 読み取り専用で開く．開けなければ null（例外でもよい．握る）
    Func<SteamLibraryIndex> loadSteam,
    LockServiceOptions options, TimeProvider time, Action<string> log)
{
    public string? LanguageId { get; }
    public TickResult Tick();
    public void RequestMinute();                    // 窓のボタンから．次の Tick で効く
    public void RequestResume(GameKey group);
    public TickResult SessionEnding();              // その場で，止めた分を全部戻す．そのあと 60 秒は，止めない
    public TickResult ReleaseNow(string requestId); // 非常口が，自分で戻すとき（Task 10 が使う）．Release の命令を入れた 1 周期を，その場で回す
}

namespace YuukaDev.PlayLedger.DepartureLock;   // exe
internal static class LockCommands
{
    public static CommandResult ApplySettings(string databasePath, string json, DateTimeOffset nowUtc, Localizer text);
    public static CommandResult InstallAutostart(string exePath, Action<string> register, Localizer text);
}
```

`Tick` の順番（`Tick`，`SessionEnding`，`ReleaseNow`，`Request…` は，1 つの錠で守る）:

1. 最初の周期だけ: 状態のファイルを読む．`Missing` は空．`Broken` は，空に `LedgerUnreadable = true` を立てて，保存し，ログに残す．
2. 5 秒ごと（と最初）: データベースを読み取り専用で開いて，版の番号を読む．変わっていたら，出発ロックの設定・記録の設定・表示言語を読む．`games` 表は，版が変わったときと 60 秒ごとに読み，`UntouchedSet.Build` する．Steam の索引は，`RecorderDefaults.SteamReloadInterval` ごとに読み直す．読めたら，状態の `LastGoodSettings`／`LastGoodUntouched` を置き換える．読めない・`Broken` のときは，状態の写しを使う．出発ロックの設定が `Missing` で，写しもなければ，新しい回は確定しない（3 を飛ばす）．
3. `LockConfirmation.Apply`．
4. 依頼のファイルを読む．作られてから 60 秒を超えたものは，取り込まずに消す（Review Focus 2）．ほかは，命令（`Release`／`Quit`）にして，ファイルを消す．
5. `LockCadence.For`．最初の周期，依頼・窓からの命令がある周期は，一覧とスレッドの調べを，両方とも行う．
6. 一覧を取る周期: `processes.Snapshot()` → `Alive`．`LockTargetResolver.Resolve`（`untouched` は `EffectiveUntouched`，`decideEmulators` は回の最中）．`NewDecisions` を，回の `EmulatorDecisions` に足す．分類の部品（`ProcessClassifier`）は，記録の設定か Steam の索引が変わったときだけ作り直す．`OwnExePaths` を渡す．
7. スレッドを調べる周期: 台帳と `ResumeChecks` の PID を `probe.FullySuspended` に渡す（`LedgerUnreadable` が立っていて `Release` があるときは，`Stop` のプロセスの PID も渡す）．
8. 回（外していない）があって，始まりの 31 分前を過ぎていれば，`fullscreen.IsExclusiveFullscreen()` を読む．ほかは false．`SuspendPaused` は，`SessionEnding()` が呼ばれてから 60 秒（`SessionEndingHold`）の間，true（シャットダウンの途中で，戻したゲームを止め直さないため．取り消されたら，60 秒後に止め直す）．
9. `LockEngine.Decide` → **状態を保存** → 操作を行う → `LockEngine.Apply` → 保存 → 操作が空になるまで繰り返す（4 回まで）．**保存できなかったまとまりでは，`Suspend` を行わない**（`Resume` と `Terminate` は行う）．ログに残す．
10. ほかに変化がなく，`HeartbeatUtc` から 30 秒たっていれば，心拍だけを書く．
11. `TickResult` を返す（知らせは，繰り返しの分も合わせる）．

- 例外は，`Tick` の中で握ってログに残し，次の周期でやり直す（止める役は，落とさない）．握ったときの `NextInterval` は 5 秒．
- exe の殻: `Program` は，記録係の `Program` と同じ型（`FileLog`（名前は `LockInstance.LogName`），未処理の例外をログに残す，`Application.SetUnhandledExceptionMode(ThrowException)`，役の振り分け，終了コード）．`Run` は，`LockInstance.MutexName` を新しく作れなければ，すぐ 0 で終わる．トレイのアイコンは置かない．`LockApplicationContext` は，別のスレッドで `Tick` を回し（`NextInterval` 待つ．`SystemEvents.PowerModeChanged` の復帰で，待ちを切り上げる），周期ごとに `LoopWatchdog.Beat`．見張りは `System.Threading.Timer` で 5 秒ごとに `IsStuck` を見て，true ならログに残して `Environment.FailFast`．`SystemEvents.SessionEnding` で `service.SessionEnding()` を，その場で呼ぶ．`Exit` が true なら，`ExitThread`．窓への橋渡し（知らせと見え方を，UI のスレッドへ渡す所）は，この Task では，ログに 1 行書くだけにする（窓は Task 9）．
- `OwnExePaths`: 自分の exe と，同じフォルダの `YuukaDev.PlayLedger.Recorder.exe`，`YuukaDev.PlayLedger.Viewer.exe`．
- 自動起動: `new AutostartRegistrar(LockInstance.TaskName, "PlayLedger の出発ロックを起動する．落ちても 1 分以内に戻す．")`．`InstallAutostart` は，ビルドの出力先の exe なら注意を返す（`RecorderCommands.InstallAutostart` と同じ）．
- 文言（日本語．ほかの 4 言語は，同じ意味で，その言語の既存の文言の調子に合わせる）: `lock.cli.settings_applied`「出発ロックの設定を入れました．」，`lock.cli.autostart_installed`「出発ロックの自動起動を登録しました．」，`lock.cli.autostart_uninstalled`「出発ロックの自動起動を解除しました．」．失敗と引数の誤りは，既存の `cli.failed`，`cli.invalid_arguments`，`cli.warnings` を使う．

- [ ] **Step 1: 失敗するテストを書く**

`LockArgumentsTests`: `NoArguments_IsRun`／`Scheduled_IsRun`／`Release_IsRelease`／`ApplySettings_TakesOneValue`／`ApplySettings_WithoutValue_IsInvalid`／`Unknown_IsInvalid`／`Quiet_IsReadAnywhere`／`CaseIsIgnored`．

`LockServiceTests`（一時フォルダ，`TestDb`，`FakeTimeProvider`，にせの部品．データベースには，監視フォルダ `D:\Games` の記録の設定と，設定 W を入れる．ゲームは `D:\Games\Foo\foo.exe`）:

| テスト | 確かめること |
|---|---|
| `Tick_AtStart_SuspendsTheGame_AndTheStateFileHasTheLedger` | 11:00:00Z の `Tick` で，にせの操作役に `Suspend`．ファイルを読むと，台帳に「止めた」 |
| `Tick_StateCannotBeSaved_DoesNotSuspend_ThenSuspendsWhenItCan` | 状態のファイルを `FileShare.None` でつかんだまま `Tick` → `Suspend` が呼ばれない．離して，次の `Tick`（2 秒後）→ 呼ばれる |
| `Tick_BrokenStateFile_StartsEmpty_AndMarksLedgerUnreadable` | ファイルに `"x"` → 保存された状態の `LedgerUnreadable` が true |
| `Tick_DatabaseUnreadable_UsesLastGoodSettings` | 1 回 `Tick` して写しを作る → `openDatabase` が null を返すようにして，別の `LockService` で 11:00:00Z → 止まる |
| `Tick_NoSettingsEver_DoesNothing` | 出発ロックの設定なし → 操作なし．回なし |
| `Tick_SettingsChanged_IsReadWithin5Seconds` | 水曜を 21:00 に変える（締め切りの前）→ 5 秒後の `Tick` のあと，確定する回は 21:00 |
| `Tick_GameIgnoredInGamesTable_IsNotStopped` | `GameRepository.SetIgnored` → 操作なし |
| `Tick_AiGame_AddedAfterConfirmation_IsStillStopped` | 確定のあとに，AI 用の印を足す → 11:00:00Z に止まる |
| `Tick_OwnExe_IsNeverATarget` | `OwnExePaths` の exe が，監視フォルダの下にある → 操作なし |
| `Tick_ReleaseRequestFile_IsApplied_AndDeleted` | 依頼のファイル（いま作った `Release`）→ `Resume`．ファイルが消える．状態の `HandledRequests` に ID |
| `Tick_StaleQuitRequest_IsDiscarded`（Review Focus 2） | 作られて 61 秒の `Quit` → `Exit = false`．ファイルが消える．60 秒ちょうどは，効く |
| `Tick_QuitRequest_OutsideRound_ReturnsExit` | `Exit = true` |
| `Tick_Restart_ReconcilesTheLedger` | 止めたあと，新しい `LockService` を同じファイルで作る．プロセスが消えていれば台帳から消え，止まったままなら残る |
| `Tick_EmulatorDecision_IsSaved_AndKeptAfterRestart` | 回の最中に，AI 用の印のゲームを読み込んだエミュレータ → 触らない．新しい `LockService` で，タイトルを別のゲームにしても，触らない |
| `Tick_ControllerThrows_IsLogged_AndNextTickStillRuns` | にせの操作役が例外 → `Tick` は例外を出さない．ログに 1 行．次の `Tick` が動く |
| `Tick_IdleInterval_Is5Seconds_AndRoundInterval_IsHalfSecond` | `NextInterval` |
| `Tick_WritesHeartbeat_Every30Seconds_WhenIdle` | 29 秒は書かない．30 秒で書く |
| `SessionEnding_ResumesAll_AtOnce` | `Tick` を待たずに，`Resume` が呼ばれる |
| `SessionEnding_ThenTick_DoesNotSuspendFor60Seconds` | 回の最中に `SessionEnding()`．59 秒後の `Tick` は `Suspend` を呼ばない．60 秒後の `Tick` で呼ぶ |
| `RequestMinute_ThenTick_ResumesAll_AndCounts` | 状態の `MinutesUsed` が 1 |
| `ReleaseNow_ResumesAll_AndMarksTheRoundReleased` | — |
| `ReleaseNow_LedgerUnreadable_ResumesFullySuspendedStopTargets` | にせの調べ役が「止まっている」と返す `Stop` のプロセスに，`Resume(count: 1)` |

`LockCommandsTests`: `ApplySettings_SavesTheSettings`（一時のデータベース）／`ApplySettings_BrokenJson_Throws_AndKeepsCurrent`／`InstallAutostart_CallsRegister_WithTheExePath`（にせの `register`）／`InstallAutostart_BuildOutput_ReturnsWarning`．

`LockServiceRealProcessTests`（`RealProcess.Require()`．本物の `Win32ProcessController`，`ThreadStateProbe`，`IncrementalProcessSource`．一時フォルダに `Games\TestGame\` を作って試験用のプロセスの exe 一式を写し，一時のデータベースに，その監視フォルダだけを入れる．`loadSteam` は `SteamLibraryIndex.Empty`．回は，「その日だけ」の時刻に，時計の 2 分前を入れて作る（すぐ確定して，もう始まっている）．実機の 9）:

| テスト | 確かめること |
|---|---|
| `Round_SuspendsTheRunningTestGame_AndReleaseResumesIt` | 時計は，本物より 60 秒進んだ `TimeProvider`（テストの中に，小さな派生クラスを置く．試験用のプロセスが，作られて 30 秒を超えたことになる）→ `Tick` → 全スレッドが止まる → `ReleaseNow` → 動く |
| `ExternalResume_IsSeen_AndSuspendedAgain` | 同じ時計で止めたあと，別の `Win32ProcessController` で `Resume(1)` → 2 秒待った `Tick` で，また止まる．台帳の回数は 2．`ReleaseNow` で動く |
| `GameLaunchedDuringTheRound_IsTerminated` | 時計は本物．回を置く → `Tick`（何も動いていない）→ 試験用のプロセスを起こす → `Tick` → 終わっている |

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．** Lock の csproj は，記録係の csproj と同じ形に，`<RootNamespace>YuukaDev.PlayLedger.DepartureLock</RootNamespace>` と，`InternalsVisibleTo`（`YuukaDev.PlayLedger.Lock.Tests`）を足す．テストのプロジェクトは，記録係のテストと同じパッケージの版．
- [ ] **Step 4: 通るのを見る** — Run: `dotnet build PlayLedger.slnx -c Release` と `dotnet test --solution PlayLedger.slnx -c Release --no-build` ／ Expected: 通る（本物のプロセスに触る 3 つは「飛ばした」）．
- [ ] **Step 5: コミット** — `feat(lock): 出発ロックの 1 周期ぶんの実行と，常駐の殻を足す`

---

### Task 9: 窓 — ダイアログと知らせ（Lock）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Lock/LockDialogModel.cs`，`LockDialog.cs`，`NoticeWindow.cs`，`MessageWindow.cs`，`NoticePlacement.cs`
- Modify: `src/YuukaDev.PlayLedger.Lock/LockApplicationContext.cs`，`src/YuukaDev.PlayLedger.Core/Localization/Strings/*.json`
- Test: `tests/YuukaDev.PlayLedger.Lock.Tests/LockDialogModelTests.cs`，`NoticePlacementTests.cs`，`LockDialogTests.cs`

**Interfaces:**
- Consumes: Task 5 の `LockView`，`LockNotice`，`DialogMode`，`StoppedGame`．Task 8 の `LockService`（`RequestMinute`，`RequestResume`），`TickResult`．`Localizer`，`LanguageSwitch`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.DepartureLock;
internal sealed record DialogContent(
    bool Visible, bool TopMost, string Heading, IReadOnlyList<string> GameNames, string? RemainingText,
    string? MinuteButtonText,        // null なら，ボタンを出さない（出すのは，LockView.CanUseMinute のときだけ）
    string? MinuteNote,              // 「ロックが終わるまで止めたままです」「あと n 秒で，もう一度止めます」
    IReadOnlyList<(GameKey Group, string Text)> ResumeButtons,
    IReadOnlyList<string> Notes);
internal static class LockDialogModel
{
    public const int MaxNameLength = 40;      // これより長いゲームの名前は，切って「…」を付ける
    public static DialogContent For(LockView view, DateTimeOffset nowUtc, Localizer text);
    public static string NoticeText(LockNotice notice, TimeZoneInfo zone, Localizer text);   // Beep は空文字
}
internal static class NoticePlacement
{
    /// 知らせの窓の場所（主モニターの，作業領域の上の端の中央）．主モニターを取れないときは null（窓を出さない）．
    public static Rectangle? For(Rectangle? primaryWorkingArea, Size windowSize);
}
```

決まり（本編 12.5，設計書 10 章）:

- **ダイアログ**: 最前面の小さな窓．タスクバーに出さない．既定のボタン（`AcceptButton`，`CancelButton`）を置かない．出してから，と，中身のモードが変わってから，1 秒は，ボタンを押せない．ボタンは，マウスで押したときだけ効く（キーでは押せない．フォーカスの移動でも選べない）．利用者の閉じる操作（×，Alt+F4）は受け付けない（`CloseReason.UserClosing` だけを取り消す．Windows の終了・サインアウトは妨げない）．`Locked` になったときに，前面に出す（`Activate`）．排他の全画面が外れるのを待っている間も `Locked` なので，ここで前面に出る（これが，排他を外すきっかけになる）．`Ended` では，最前面をやめる．残り時間は，1 秒ごとに書き直す．
- **知らせ**（`Departure`）: 主モニターの上の端．フォーカスを取らない（`ShowWithoutActivation`，`WS_EX_NOACTIVATE`）．12 秒で消える．通知音（`System.Media.SystemSounds.Exclamation`）．`SoundOnly` なら，音だけ．置き場所が null なら，音だけ（Review Focus 5）．
- **閉じられる窓**（`Terminated`，`Skipped`，`OtherHolder`）: 小さな窓に，文と「閉じる」．フォーカスを取らない．同じ文の窓が出ていれば，増やさない．`Beep` は，音だけ．
- 窓を出す・書き換えるのは，UI のスレッド（`LockApplicationContext` が `SynchronizationContext.Post` で渡す）．窓の例外は握って，ログに残す（周期を止めない）．表示言語は，`LockService.LanguageId` が変わったら，`LanguageSwitch.Next` で替える．
- 時刻は，`TickResult.TimeZoneId`（設定のタイムゾーン）で `HH:mm` にする．引けないときは，PC のタイムゾーン．

文言（日本語）:

| キー | 文 |
|---|---|
| `lock.title` | 出発ロック |
| `lock.notice.departure` | 出発まで {0} 分．{1} にゲームが止まります |
| `lock.notice.final` | 最終警告．出発まで {0} 分です |
| `lock.dialog.stopped` | 出発の時刻です．ゲームを止めました． |
| `lock.dialog.stopping` | 出発の時刻です．ゲームを止めます． |
| `lock.dialog.blocked` | ゲームを止められませんでした．全画面を抜けると，止まります． |
| `lock.dialog.remaining` | ロックの残り {0} |
| `lock.dialog.minute` | 1 分以内にセーブして終了する（残り {0} 回） |
| `lock.dialog.minute_used_up` | ロックが終わるまで止めたままです |
| `lock.dialog.minute_running` | あと {0} 秒で，もう一度止めます |
| `lock.dialog.shutdown_note` | PC を終了するときは，いったん戻して，ふつうに終われるようにします． |
| `lock.dialog.save_note` | 書き込みの途中だったセーブは，壊れることがあります． |
| `lock.dialog.ended` | ロックは終わりました |
| `lock.dialog.resume` | 再開する |
| `lock.message.terminated` | ロック中のため，{0} を終了しました．{1} まで，ゲームを起動できません |
| `lock.message.anticheat` | {0} は，アンチチートの印があるため，止めません |
| `lock.message.scan_failed` | {0} は，フォルダを調べられないため，止めません |
| `lock.message.open_failed` | {0} を止められませんでした（管理者権限で動いているゲームは，止められません） |
| `lock.message.other_holder` | ほかのアプリも，{0} を止めています．そちらを解除してから，もう一度押してください |
| `lock.message.close` | 閉じる |

- [ ] **Step 1: 失敗するテストを書く**

| テスト | 確かめること |
|---|---|
| `Model_None_IsNotVisible` | `Visible = false` |
| `Model_Locked_ShowsGames_Remaining_AndMinuteButton` | 見出しは `lock.dialog.stopped`．`RemainingText` は「ロックの残り 52:10」（終わりまで 52 分 10 秒のとき）．ボタンは「…（残り 3 回）」．`TopMost = true`．注意書き 2 つ |
| `Model_Locked_NoMinutesLeft_HasNoButton_ButTheNote` | `MinuteUsesLeft = 0` → `MinuteButtonText` が null．`MinuteNote` は `lock.dialog.minute_used_up` |
| `Model_FullscreenWaiting_ShowsStoppingHeading` | `Fullscreen = Waiting` → 見出しは `lock.dialog.stopping`．ゲームの名前が出る．ボタンなし |
| `Model_FullscreenBlocked_ShowsBlockedHeading` | `Fullscreen = Blocked` → 見出しは `lock.dialog.blocked`．ボタンなし |
| `Model_MinuteGrace_ShowsCountdown_WithoutButton` | `MinuteNote` は「あと 42 秒で，もう一度止めます」 |
| `Model_Ended_HasResumeButtonPerGame_AndIsNotTopMost` | 「再開する」が，ゲームの数だけ．`TopMost = false`．「1 分」のボタンなし |
| `Model_LongGameName_IsCutTo40_WithEllipsis` | 60 文字の名前 → 40 文字 +「…」 |
| `Model_GameNameWithBraces_IsShownAsIs` | 名前が `{0}` → そのまま出る（書式として読まない） |
| `NoticeText_Departure_UsesSettingsTimeZone` | `Departure(false, 30, 11:00Z)`，`Tokyo Standard Time` →「出発まで 30 分．20:00 にゲームが止まります」 |
| `NoticeText_Final`／`_Terminated`／`_Skipped`（Theory．理由 3 つ）／`_OtherHolder` | 表の文のとおり（`Terminated` の時刻は `HH:mm`） |
| `Placement_NoPrimaryMonitor_IsNull`（Review Focus 5） | null → null |
| `Placement_IsTopCenterOfWorkingArea` | 作業領域 `(0,0,1920,1040)`，窓 `(600,80)` → `(660,0,600,80)` |
| `Dialog_HasNoDefaultButtons`（`[STAThread]` の補助で，窓を作るだけ．出さない） | `AcceptButton` と `CancelButton` が null |
| `Dialog_ButtonsAreDisabled_ForOneSecond_AfterContentModeChanges` | 窓に，にせの時計を渡す．0.9 秒は押せない．1 秒で押せる |
| `Dialog_UserClose_IsCancelled_ButShutdownIsNot` | `FormClosingEventArgs(UserClosing)` は取り消す．`WindowsShutDown` は取り消さない |
| `Dialog_KeyPress_DoesNotPressTheButton` | ボタンに Enter・Space を送っても，`RequestMinute` が呼ばれない |

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．** 5 言語に文言を足す（ほかの 4 言語は，同じ意味で，その言語の既存の文言の調子に合わせる．`{0}` の数と順番は，日本語と同じ）．窓の大きさ・色・置き方は，実装する人が決める（記録係のトレイのメニューと同じ字体）．
- [ ] **Step 4: 通るのを見る** — Run: `dotnet test --solution PlayLedger.slnx -c Release` ／ Expected: 通る（`LocalizerTests` の，言語のそろいのテストも）．
- [ ] **Step 5: コミット** — `feat(lock): 出発ロックのダイアログと，知らせの窓を足す`

---

### Task 10: 非常口（Core，Lock）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/ReleasePlan.cs`，`src/YuukaDev.PlayLedger.Lock/ReleaseFlow.cs`，`ReleaseWindow.cs`
- Modify: `src/YuukaDev.PlayLedger.Lock/Program.cs`，`src/YuukaDev.PlayLedger.Core/Localization/Strings/*.json`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/ReleasePlanTests.cs`，`tests/YuukaDev.PlayLedger.Lock.Tests/ReleaseFlowTests.cs`

**Interfaces:**
- Consumes: Task 3 の `LockStateFile`，`LockRequestFile`，`LockRequest`．Task 8 の `LockService.ReleaseNow`．`LockDefaults.ReleaseWait`，`RequestTimeout`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.DepartureLock;
public enum ReleaseStep { Nothing, WaitThenRelease, ReleaseNow }
public static class ReleasePlan
{
    /// 状態から，非常口がすることを決める．Round は，待つときに窓に出す回．
    public static (ReleaseStep Step, ConfirmedRound? Round) For(LockStateRead state, DateTimeOffset nowUtc);
}

namespace YuukaDev.PlayLedger.DepartureLock;   // exe
internal enum ReleaseOutcome { NothingToDo, Cancelled, HandledByStopper, TakenOver, Failed }
internal sealed class ReleaseFlow(
    Func<LockStateRead> loadState, Func<LockRequest, bool> writeRequest,
    Func<ConfirmedRound, bool> waitOrCancel,     // 30 秒の窓．やめたら false
    Func<TimeSpan, bool> waitForStopper,         // 依頼の ID が HandledRequests に入るのを待つ．入ったら true
    Func<string, bool> takeOver,                 // 自分で戻す．できたら true
    TimeProvider time)
{
    public ReleaseOutcome Run();
}
```

決まり（設計書 12 章）:

- `ReleasePlan.For`: 状態が `Missing` → `Nothing`．`Broken` → `ReleaseNow`．`Loaded` で，回（外していなくて，終わっていない．始まる前を含む）があれば `WaitThenRelease`．なくて，台帳が空でないか，`LedgerUnreadable` が立っていれば `ReleaseNow`．どれでもなければ `Nothing`．
- `ReleaseFlow.Run`: `WaitThenRelease` は，先に `waitOrCancel`（やめたら `Cancelled`．依頼は置かない）．依頼を置く（ID は `Guid.NewGuid().ToString("N")`．`CreatedUtc` はいま）→ `waitForStopper(10 秒)` → 応えがあれば `HandledByStopper`．なければ `takeOver(ID)` → `TakenOver`／`Failed`．依頼を置けなかったときも，`takeOver` に進む．
- `takeOver`（`Program` が渡す，本物の中身）: 自分と同じ exe のパスで動いている，ほかのプロセスを終わらせる（固まっている止める役．名前で探して，パスを確かめる）→ `LockInstance.MutexName` を，最長 5 秒待って取る（前の持ち主が落ちたあとの `AbandonedMutexException` は，取れたものとして扱う）→ 本物の部品で `LockService` を作って `ReleaseNow(ID)` → 依頼のファイルを消す → Mutex を離す．取れなければ false．
- 窓（`ReleaseWindow`）: 「（回の時刻）の回を外して，止めたゲームを全部戻します」と，残り秒数と，「やめる」．30 秒たったら，閉じて true．`--quiet` でも，この待ちは省かない．結果の知らせ（「止めたゲームを戻しました」など）だけ，`--quiet` で省く．
- 終了コード: `Failed` は 1，ほかは 0．

文言（日本語）: `lock.release.confirm`「{0} の回を外して，止めたゲームを全部戻します」（{0} は「12/23（水）20:00〜21:00」の形），`lock.release.countdown`「あと {0} 秒」，`lock.release.cancel`「やめる」，`lock.release.done`「止めたゲームを戻しました．」，`lock.release.nothing`「止めているゲームも，外す回も，ありません．」，`lock.release.cancelled`「やめました．」，`lock.release.failed`「戻せませんでした．ログを確かめてください．」．

- [ ] **Step 1: 失敗するテストを書く**

| テスト | 確かめること |
|---|---|
| `Plan_MissingState_IsNothing` | — |
| `Plan_BrokenState_IsReleaseNow` | — |
| `Plan_ConfirmedRound_BeforeStart_Waits`／`_InProgress_Waits` | `WaitThenRelease`．`Round` は，その回 |
| `Plan_RoundEnded_WithLedger_IsReleaseNow` | — |
| `Plan_ReleasedRound_WithLedger_IsReleaseNow` | 待たない |
| `Plan_NoRound_EmptyLedger_IsNothing`／`_LedgerUnreadable_IsReleaseNow` | — |
| `Flow_Nothing_WritesNoRequest` | `NothingToDo`．`writeRequest` が呼ばれない |
| `Flow_Cancelled_WritesNoRequest` | `waitOrCancel` が false → `Cancelled` |
| `Flow_ReleaseNow_DoesNotWait` | `waitOrCancel` が呼ばれない |
| `Flow_StopperAnswers_DoesNotTakeOver` | `HandledByStopper`．`takeOver` が呼ばれない．`waitForStopper` に 10 秒が渡る |
| `Flow_StopperSilent_TakesOver_WithTheSameRequestId` | `TakenOver`．`takeOver` に，置いた依頼と同じ ID |
| `Flow_RequestCannotBeWritten_TakesOver` | `writeRequest` が false → `takeOver` |
| `Flow_TakeOverFails_IsFailed` | — |

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．**
- [ ] **Step 4: 通るのを見る．**
- [ ] **Step 5: コミット** — `feat(lock): 出発ロックの非常口を足す`

---

### 実機の確認（Task 10 のあと．本体が，利用者に 1 つずつ断ってから）

実装のエージェントには任せない．順番は，設計書 15 章のとおり．

| 順 | すること | 見るもの |
|---|---|---|
| 9 | `PLAYLEDGER_REAL_PROCESS=1` で，Task 7 と Task 8 の，本物のプロセスに触るテスト（11 個）を動かす | 止める・戻すの回数，スレッドの状態，止め直し，起動の終了 |
| — | 止めたいゲームが，記録に出ているか（画面の「日」で見る） | 出ていなければ，監視フォルダかエミュレータの登録を足す |
| 11 | 止める役を，置き場所へ publish して，手で起こす．`--apply-settings` で，数分先の時刻を「今日だけ」に入れる（すぐ確定する）．アンチチートのないゲームを，窓の表示 → 全画面 の順で | ダイアログが前面を取れるか．排他の全画面が外れるか．止めると画面が固まるか．`SHQueryUserNotificationState` の値（ログに出す） |
| 12 | 30 秒止めて戻す．ロックの間に起動して終了させる．「1 分」とセーブ．非常口（30 秒）．止めたまま PC を終了する | 音，画面，入力．Steam の表示．ふつうに終われるか |
| 13 | （Task 14 のあと）止めたゲームを，記録が，止めていた間，数えていないこと | 再開のあと，セッションが 2 本になる |

排他の全画面のまま外れないと分かったら，「排他のままでも止める」か，覆いを前に持ってくるかを，利用者に聞く（設計書 15 章）．

結果（2026-12-26）: 9，11，12（PC の終了を除く），13 は通った．排他の全画面は，ダイアログを前に出すと外れた．詳しくは，設計書 15 章の「確かめた結果」．PC の終了と，回の自然な終わりは，手で動かす確認に回した．

---

### Task 11: 画面の下ごしらえ — 変更が今日の回に効くか，次の回，選べるゲーム（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/DepartureLock/LockEditPreview.cs`，`LockOverview.cs`，`AiGameCandidates.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/DepartureLock/LockEditPreviewTests.cs`，`LockOverviewTests.cs`，`AiGameCandidatesTests.cs`

**Interfaces:**
- Consumes: Task 1〜3 の `LockSettings`，`LockSchedule`，`LockState`，`LockStateRead`，`LockConfirmation.Current`，`StoppedGame`（Task 5）．
- Produces:

```csharp
public enum EditEffect { Normal, NotForToday, ConfirmsNow }
public static class LockEditPreview
{
    public static EditEffect For(LockSettings? before, LockSettings after, LockState state, DateTimeOffset nowUtc);
}
public sealed record LockOverview(
    LockRound? Next, bool NextIsConfirmed, DateTimeOffset? NextCutoffUtc,   // 締め切りは，まだ確定していない回にだけ入る
    bool CanTurnOff, bool ShowsRelease, int MinutesUsed, IReadOnlyList<StoppedGame> Stopped);
public static class LockOverviewBuilder
{
    public static LockOverview Build(LockSettings? settings, LockStateRead state, DateTimeOffset nowUtc);
}
public sealed record AiGameCandidate(GameKey Key, string DisplayName, string? Platform, bool IsEmulator);
public static class AiGameCandidates
{
    public static IReadOnlyList<AiGameCandidate> From(IReadOnlyList<Game> allGames, IReadOnlyList<GameKey> chosen);
}
```

決まり:

- `ConfirmsNow`: `after` のこれからの回 r のうち，締め切りを過ぎていて，同じ日付の回が状態になく，`before` の同じ日の回（`RoundOn`）と，始まりか終わりが違う（`before` が null・回なしを含む）ものがある．
- `NotForToday`: 状態に，いまの回（外していなくて，終わっていない）があって，その日付の回が `before` と `after` で違う，または，`after` の AI 用の印に，`before` にないものがある．
- 両方に当たるときは `ConfirmsNow`．AI 用の印を外すだけ・ほかの日を変えるだけなら `Normal`．
- `LockOverview`: `Next` は，確定した回（外していない・終わっていない）があれば，それ．なければ，設定のこれからの回のうち，同じ日付の回が状態にないもの（外した日・済んだ日を飛ばす）の先頭．`CanTurnOff` は，確定した回（外していない・終わっていない）がなければ true．`ShowsRelease` は，その回があるか，台帳が空でないか，`LedgerUnreadable` か，状態が `Broken` のとき．
- `AiGameCandidates.From`: 統合元（`MergedIntoId` がある）は出さない．「今後記録しない」は出さない．もう選んであるものは出さない．エミュレータの，タイトルを読めなかったときの仮のゲーム（値に `|?` を含む）は出さない．名前の順（`StringComparer.CurrentCulture`）．

- [ ] **Step 1: 失敗するテストを書く**（設定 W）

| テスト | 確かめること |
|---|---|
| `Holiday_AfterCutoff_IsNotForToday` | 17:00 に確定．18:00 に休みを入れる → `NotForToday` |
| `TimeChange_AfterCutoff_IsNotForToday` | 20:30 に変える → `NotForToday` |
| `Holiday_BeforeCutoff_IsNormal` | 16:00．回は未確定 → `Normal` |
| `AddAiGame_WhileRoundConfirmed_IsNotForToday`／`RemoveAiGame_IsNormal` | — |
| `ChangeAnotherDay_WhileRoundConfirmed_IsNormal` | 金曜を変える → `Normal` |
| `NewTimeToday_AfterItsCutoff_IsConfirmsNow` | 木曜 18:00 に，木曜 19:00 を入れる → `ConfirmsNow` |
| `NewTimeTomorrow_BeforeItsCutoff_IsNormal` | 木曜 18:00 に，金曜 22:00 を入れる → `Normal` |
| `FirstSettings_WithRoundInsideCutoff_IsConfirmsNow` | `before` が null．水曜 18:00 に設定 W → `ConfirmsNow` |
| `UnchangedRound_AlreadyPastCutoff_IsNormal` | 水曜 18:00．状態が空（止める役が動いていない）．水曜の時刻はそのままで，金曜だけ変える → `Normal` |
| `Overview_Next_PrefersConfirmedRound`／`_SkipsReleasedRound` | — |
| `Overview_NextCutoff_OnlyForUnconfirmed` | 未確定なら `08:00Z`．確定済みなら null |
| `Overview_CanTurnOff_FalseWhileConfirmedRoundIsUnfinished` | 始まる前も false．終わったあとは true |
| `Overview_ShowsRelease_BeforeStart`／`_WhenStoppedAfterEnd`／`_WhenLedgerUnreadable`／`_WhenStateIsBroken`／`_NotWhenIdle` | — |
| `Overview_NoSettings_HasNoNext` | — |
| `Candidates_HideMergedSource_Ignored_Chosen_AndEmulatorPlaceholder` | 5 本のうち，残るのは 1 本 |
| `Candidates_AreSortedByName_AndFlagEmulators` | — |

- [ ] **Step 2〜4: 落ちるのを見る → 実装する → 通るのを見る．**
- [ ] **Step 5: コミット** — `feat(core): 出発ロックの節のための，変更の効き方と，次の回の計算を足す`

---

### Task 12: 画面の節の裏側（Viewer）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/ILockControl.cs`，`ILockStore.cs`，`LockSectionViewModel.cs`，`TimeText.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/Strings/*.json`（`viewer.settings.section.lock`，`viewer.settings.lock.*`）
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/LockSectionViewModelTests.cs`，`TimeTextTests.cs`，`FakeLockStore.cs`，`FakeLockControl.cs`

**Interfaces:**
- Consumes: Task 11 の `LockEditPreview`，`LockOverviewBuilder`，`AiGameCandidates`．既存の `ObservableObject`，`RelayCommand`，`IRefreshable`，`ISectionMessage`，`ISettingsDialogs.Confirm(message)`，`SaveOutcome`，`DisplayFormat`，`StartupSectionViewModel`（処理中に押せなくする型・知らせの出し方の見本）．
- Produces:

```csharp
public interface ILockControl
{
    bool LockExeExists();
    bool? IsAutostartInstalled();   // 調べられないときは null
    bool TryInstallAutostart();
    bool TryUninstallAutostart();
    bool IsRunning();               // 多重起動の印で見る
    bool TryStart();                // 引数なしで起こす
    bool TryRequestQuit();          // 依頼のファイルを置く
    bool TryStartRelease();         // --release で起こす
}
public sealed record LockStoreRead(LockSettings? Settings, LockStateRead State, IReadOnlyList<Game> Games);
public interface ILockStore
{
    LockStoreRead? Read();          // 読めなければ null
    SaveOutcome TryUpdate(Func<LockSettings?, LockSettings?> edit);
}
internal static class TimeText
{
    /// 全角を半角にそろえて（NFKC），前後の空白を落としてから読む．空は「なし」．
    public static bool TryParseTime(string input, out TimeOnly? time);    // "H:mm"，"HH:mm"
    public static bool TryParseDate(string input, out DateOnly date);     // "yyyy-MM-dd"，"yyyy/M/d"
}
public sealed class LockSectionViewModel : ObservableObject, IRefreshable, ISectionMessage
{
    public LockSectionViewModel(ILockStore store, ILockControl control, ISettingsDialogs dialogs, Localizer text, DisplayFormat format, TimeProvider time);
    // 状態: IsOn，CanToggle，ToggleCommand，StateText，ShowsStart，StartCommand，ExeMissingNote，NextRoundText，MinutesUsedText，StoppedText，IsBusy，Message
    // 曜日: Weekdays（7 行．Label，TimeText，CommitCommand）
    // その日だけ: Overrides（行: DateText，KindText，RemoveCommand），NewDateText，NewIsHoliday，NewTimeText，AddOverrideCommand
    // AI: AiGames（行: Name，RemoveCommand），Candidates，SelectedCandidate，AddAiGameCommand，ShowsEmulatorNote
    // 非常口: ShowsRelease，ReleaseCommand
}
```

決まり（設計書 11 章）:

- 保存は，項目ごとに，その場で（`ILockStore.TryUpdate`）．保存のたびに，`TimeZoneId` を `TimeZoneInfo.Local.Id` にする．設定がまだなければ，`LockSettings.Empty` から作る．
- 保存の前に `LockEditPreview.For`: `NotForToday` は「今日の回には効きません（次の回から）．保存しますか？」，`ConfirmsNow` は「今日の回として，すぐ決まります．取り消すには，非常口を使います．保存しますか？」を `dialogs.Confirm` で確かめる．断られたら，保存せず，欄を元に戻す．
- 「その日だけ」: 過去の日付は足せない．同じ日付があれば，置き換える．休みにチェックがあれば，時刻は見ない．
- 「出発ロックを使う」を入れる: `TryInstallAutostart` → `TryStart`．切る: `LockOverview.CanTurnOff` が false なら，切らずに「今日の回が終わるまで，切れません」．true なら `TryUninstallAutostart` → `TryRequestQuit`．
- 止める役の exe がなければ，節の頭に「止める役が，画面と同じフォルダにありません．」を出し，スイッチと「起こす」を押せなくする（時刻と印の編集は，できる）．
- `ShowsEmulatorNote` は，選んだ候補がエミュレータのゲームのとき（「エミュレータのゲームは，出発の時刻の前に起動しておいてください．ロックの間に起動したエミュレータは，終了させます」）．
- 次の回の文: 「次の回: 12/26（土）17:30〜18:30（変更は 14:30 まで）」．確定済みなら，かっこの中は「確定」．時刻は，設定のタイムゾーン．
- 読み直し（`RefreshAsync`，`TickAsync`）で，状態（動いているか，次の回，使った回数，止めているゲーム，非常口を出すか）を更新する．編集中の欄は，上書きしない．

文言（日本語．主なもの．足りないものは，同じ調子で足す）: `viewer.settings.section.lock`「出発ロック」，`…lock.use`「出発ロックを使う」，`…lock.running`「動いています」，`…lock.stopped`「止まっています」，`…lock.start`「起こす」，`…lock.exe_missing`（上の文），`…lock.next`「次の回: {0} {1}〜{2}（変更は {3} まで）」，`…lock.next_confirmed`「次の回: {0} {1}〜{2}（確定）」，`…lock.next_none`「次の回は，ありません」，`…lock.weekly`「曜日ごとの出発の時刻」，`…lock.overrides`「その日だけ」，`…lock.holiday`「休み」，`…lock.add`「足す」，`…lock.remove`「消す」，`…lock.ai_games`「AI に遊ばせるゲーム（出発ロックで止めません）」，`…lock.ai_pick`「過去に遊んだゲームから選ぶ」，`…lock.ai_remove`「外す」，`…lock.emulator_note`（上の文），`…lock.release`「止めているゲームを戻す（非常口）」，`…lock.minutes_used`「「1 分」: {0} 回使いました（3 回まで）」，`…lock.stopped_games`「止めているゲーム: {0}」，`…lock.confirm_not_today`，`…lock.confirm_now`（上の 2 つの文），`…lock.cannot_turn_off`（上の文），`…lock.bad_time`「時刻は，17:30 のように書いてください．」，`…lock.bad_date`「日付は，2026-12-27 のように書いてください．」，`…lock.past_date`「過ぎた日付は，足せません．」，`…lock.save_failed`「保存できませんでした．もう一度，操作してください．」，`…lock.autostart_failed`「自動起動を変えられませんでした．ログを確かめてください．」，`…lock.start_failed`「止める役を起動できませんでした．ログを確かめてください．」，`…lock.release_failed`「非常口を起動できませんでした．ログを確かめてください．」．

- [ ] **Step 1: 失敗するテストを書く**

| テスト | 確かめること |
|---|---|
| `TimeText_FullWidth_IsAccepted`（Review Focus 1） | `１７：３０` → 17:30．`　9:05　` → 9:05 |
| `TimeText_Empty_IsNone`／`_Garbage_Fails`／`_25Hours_Fails` | 空は成功で null．`abc`，`25:00` は失敗 |
| `TimeText_Date_FullWidthAndSlashes` | `２０２６／１２／２７` → 2026-12-27．`2026-02-30` は失敗 |
| `Refresh_ShowsWeeklyTimes_Overrides_AndAiGames` | 設定 W ＋ 上書き ＋ 印 → 行に出る |
| `CommitWeekday_ValidTime_Saves_WithLocalTimeZone` | 月曜に `17:30` → 保存された設定の月曜が 17:30．`TimeZoneId` は PC の値 |
| `CommitWeekday_FullWidthTime_Saves`（Review Focus 1） | `１７：３０` → 17:30 |
| `CommitWeekday_Empty_RemovesTheTime` | — |
| `CommitWeekday_Garbage_ShowsMessage_SavesNothing_AndRestoresTheField` | — |
| `AddOverride_Holiday_Saves`／`_Time_Saves`／`_SameDate_Replaces`／`_PastDate_IsRejected`／`RemoveOverride_Saves` | — |
| `AddAiGame_Saves_AndLeavesTheCandidates`／`RemoveAiGame_Saves_WithoutAsking` | — |
| `EmulatorCandidate_ShowsTheNote` | — |
| `Edit_NotForToday_AsksFirst_SavesWhenAccepted`／`_Declined_SavesNothing` | にせの窓に渡った文が `…confirm_not_today` |
| `Edit_ConfirmsNow_AsksFirst` | 文が `…confirm_now` |
| `ToggleOn_InstallsAutostart_ThenStarts`／`ToggleOn_InstallFails_ShowsMessage_AndDoesNotStart` | 呼ばれた順 |
| `ToggleOff_WhileRoundUnfinished_IsRefused` | 何も呼ばれない．文は `…cannot_turn_off` |
| `ToggleOff_Uninstalls_ThenRequestsQuit` | 呼ばれた順 |
| `ExeMissing_DisablesToggleAndStart_ButEditingWorks` | — |
| `NotRunning_ButOn_ShowsStart`／`Start_CallsTryStart` | — |
| `Release_IsShown_WhileConfirmedRoundIsUnfinished`／`Release_CallsTryStartRelease` | — |
| `NextRoundText_Unconfirmed_ShowsCutoff`／`_Confirmed_SaysConfirmed`／`_None` | 設定 W．月曜の 12:00 →「次の回: 2026-12-23（水） 20:00〜21:00（変更は 17:00 まで）」（日付は `DisplayFormat.Date` の形） |
| `SaveFailed_ShowsMessage_AndRestores` | `SaveOutcome.Failed` |
| `StoreUnreadable_ShowsNothing_ButDoesNotThrow` | `Read()` が null |
| `Tick_DoesNotOverwriteAFieldBeingEdited` | 欄を書き換えたあと `TickAsync` → 欄は，そのまま |

- [ ] **Step 2〜4: 落ちるのを見る → 実装する → 通るのを見る**（`dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests -c Release`）．
- [ ] **Step 5: コミット** — `feat(viewer): 設定の，出発ロックの節の裏側を足す`

---

### Task 13: 画面の節の見た目と，配線（Viewer）【軽】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/LockSectionView.xaml`，`LockSectionView.xaml.cs`，`WindowsLockControl.cs`，`DatabaseLockStore.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Settings/SettingsViewModel.cs`（`LockKey = "lock"`），`SettingsView.xaml`（`DataTemplate`），`ViewerComposer.cs`，`App.xaml.cs`，`ViewerDefaults.cs`（`LockExeName = "YuukaDev.PlayLedger.Lock.exe"`）
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/LockSectionViewTests.cs`，既存の組み立てのテスト（節の並び）に足す

**Interfaces:**
- Consumes: Task 12 の `LockSectionViewModel`，`ILockControl`，`ILockStore`．Task 3 の `LockInstance`，`LockStateFile`，`LockRequestFile`，`AppPaths.LockStatePath`／`LockRequestPath`．`AutostartRegistrar`（Task 7 の形），`WindowsRecorderControl` と `DatabaseRecorderSettingsStore`（書き方の見本），`StartupSectionView.xaml`（見た目の見本: `Pane`，`Switch`，`BarButton`，`FieldLabelText`，`NoteText`，`WarningText`，`FocusRestorer`）．
- Produces: `WindowsLockControl(string lockExePath, AutostartRegistrar registrar, LockRequestFile requests, TimeProvider time, Action<string> log, string mutexName = LockInstance.MutexName) : ILockControl`．`DatabaseLockStore(string databasePath, string statePath, TimeProvider time, Action<string> log) : ILockStore`．

決まり:

- 節は，「起動」の次に置く．「起動」の節と同じく，確認用のデータベースを読む起動（`--database`）では出さない．
- 並びは，設計書 11 章の図のとおり（上から: 見出しの横に状態，「出発ロックを使う」，次の回，曜日ごと，その日だけ，AI に遊ばせるゲーム，非常口）．色は，テーマの名前で引く．文言は `{l:Text キー}`．
- 時刻の欄は，Enter と，フォーカスが外れたときに確定する（`CommitCommand`）．
- `WindowsLockControl`: 自動起動は，`new AutostartRegistrar(LockInstance.TaskName, 説明)`（Task 8 と同じ説明の文）．動いているかは，`Mutex.TryOpenExisting`．起こすのは `Process.Start`（引数なし／`--release`）．終わる依頼は，`LockRequest(Guid…, Quit, いま)` を置く．
- `DatabaseLockStore`: 読むのは読み取り専用の接続（設定，`GameRepository.GetAll`）と，状態のファイル（`LockStateFile.Load`）．保存は `SettingsRepository.UpdateLockSettings`（`DatabaseRecorderSettingsStore.TryUpdate` と同じ，失敗の握り方）．

- [ ] **Step 1: テストを書く** — `LockSectionView_BindsWithoutErrors`（`BindingErrorWatch` で，にせの窓口を入れた `LockSectionViewModel` を当てて，結び付けの誤りが 0）．`LockSection_IsAfterStartup_AndHiddenForCustomDatabase`（節の並びのテストに足す）．
- [ ] **Step 2: 実装する．**
- [ ] **Step 3: 通るのを見る** — Run: `dotnet build PlayLedger.slnx -c Release` と `dotnet test --solution PlayLedger.slnx -c Release --no-build`．
- [ ] **Step 4: コミット** — `feat(viewer): 設定に，出発ロックの節を足す`

---

### Task 14: 記録係 — 止まっているゲームを，プレイ時間に数えない（Core，Recorder）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Storage/SuspendedGameStore.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/Detection/ActiveGameResolver.cs`，`src/YuukaDev.PlayLedger.Core/Sessions/SessionTracker.cs`，`src/YuukaDev.PlayLedger.Core/Recording/RecordingService.cs`，`src/YuukaDev.PlayLedger.Recorder/RecorderApplicationContext.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Detection/ActiveGameResolverTests.cs`，`Sessions/SessionTrackerTests.cs`，`Recording/RecordingServiceTests.cs`（足す），`Storage/SuspendedGameStoreTests.cs`

**Interfaces:**
- Consumes: Task 3 の `ISuspensionProbe`．Task 7 の `ThreadStateProbe`．既存の `ActiveGameResolver`，`SessionTracker`（`Recover`，`Tick`，`ResolveActive`，`OpenOrReopen`），`RecordingService`．
- Produces:

```csharp
// ActiveGameResolver
public ActiveGameResolver(ProcessClassifier classifier, IWindowTitleSource titles, ISuspensionProbe? suspension = null);
public sealed record ResolvedGames(IReadOnlyList<ActiveGame> Active, IReadOnlyList<ActiveGame> Suspended);
/// ゲームごとに，プロセスが 1 つでも動いていれば Active（いまと同じ中身）．全部のプロセスの全スレッドが止まっていれば Suspended．
public ResolvedGames ResolveWithSuspension(IReadOnlyList<ProcessInfo> snapshot);
// Resolve(snapshot) は，いまのまま（ResolveWithSuspension の Active ではなく，止まっているものも含めた，これまでの結果を返す）

// SuspendedGameStore（settings 表のキー recorder.suspended_games．JSON の，ゲームの ID の配列．版の番号は進めない）
public sealed class SuspendedGameStore(PlayLedgerDatabase db)
{
    public IReadOnlySet<long> Load();     // ない・読めないときは空
    public void Save(IReadOnlySet<long> gameIds, DateTimeOffset nowUtc);
}

// SessionTracker
public SessionTracker(GameRepository games, SessionRepository sessions, TrackerOptions options, SuspendedGameStore? suspendedStore = null);
public IReadOnlyList<SessionChange> Recover(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc, IReadOnlyList<ActiveGame>? suspended = null);
public IReadOnlyList<SessionChange> Tick(IReadOnlyList<ActiveGame> active, DateTimeOffset nowUtc, IReadOnlyList<ActiveGame>? suspended = null);

// RecordingService（末尾に，省ける引数を足す）
… IReadOnlyList<string>? ownExePaths = null, ISuspensionProbe? suspension = null)
```

決まり（設計書 13 章．記録係は，誰が止めたかを知らない）:

- 調べるのは，ゲームと分類されたプロセスだけ．ゲームのプロセスがない周期は，`suspension` を呼ばない．
- 「覚え」= 直前の周期で，全部のプロセスが止まっていたゲーム（統合先をたどった先の ID．「今後記録しない」は除く．同じゲームに，動いているプロセスがあれば，入れない）．`Recover` と `Tick` の，同じトランザクションの中で読み書きする．
- 止まっているゲームは，動いている一覧にないので，いまの決まりどおり，その周期に，開いているセッションが「いま」で閉じる．
- 動いているゲームに，開いているセッションがなく，そのゲームが「覚え」にあれば，**つながず，プロセスの開始にも戻さず，「いま」を開始にした新しいセッションを作る**（`OpenOrReopen` を通さない）．そのあと，「覚え」から外す．
- 動いても止まってもいないゲーム（プロセスが終わった）は，「覚え」から外す（次の起動は，これまでどおり）．
- `suspended` を渡さない・`suspendedStore` がないときは，これまでと，まったく同じ動き．
- 記録係の配線: `RecorderApplicationContext` が，`RecordingService` に `new ThreadStateProbe()` を渡す．

- [ ] **Step 1: 失敗するテストを書く**

| テスト | 確かめること |
|---|---|
| `AllProcessesSuspended_GameIsInSuspended_NotActive` | にせの調べ役が，そのゲームの全 PID を返す |
| `OneOfTwoSuspended_GameIsActive` | `Suspended` は空 |
| `NoProbe_ResolveWithSuspension_HasNoSuspended`／`Resolve_IsUnchanged` | 既存のテストが，そのまま通る |
| `NoGameProcesses_ProbeIsNotCalled` | — |
| `SuspendedEmulator_WithLoadedTitle_IsInSuspended` | — |
| `Suspended_ClosesTheSession_AtTheTickItIsSeen` | 12:00:00 に開始，12:10:00 の周期で止まっている → 終了は 12:10:00 |
| `Resumed_OpensANewSession_FromNow_NotFromProcessStart` | 12:10:00 に止まり，13:00:00 に動く（プロセスの開始は 12:00:00 のまま）→ セッションは 2 本．2 本目の開始は 13:00:00．1 本目は 12:00:00〜12:10:00 のまま（`Reopened` ではなく `Opened`） |
| `Resumed_Within60Seconds_IsStillANewSession` | 12:10:00 に止まり，12:10:30 に動く → 2 本（つながない） |
| `SuspendedMark_SurvivesTrackerRestart` | 止まったあと，新しい `SessionTracker`（同じデータベース）で `Recover`（動いている）→ 開始は「いま」の新しいセッション |
| `TrackerStartsWhileSuspended_ThenResumed_OpensFromNow` | 記録係が，止まっている間に起動（開いたセッションなし）→ 動いたら，開始は「いま」 |
| `SuspendedThenExited_ThenRelaunched_StartsFromProcessStart` | 「覚え」が外れて，これまでどおり |
| `MergedGames_OneRunning_IsNotSuspended` | 統合先に，止まっている統合元と，動いている統合元 → セッションは閉じない |
| `SuspendedIgnoredGame_IsNotRemembered` | 「覚え」に入らない |
| `WithoutStore_BehavesAsBefore` | `suspendedStore` なしで `suspended` を渡しても，例外が出ず，止まっているゲームは閉じる |
| `Store_Save_ThenLoad`／`Store_Save_DoesNotBumpRevision`／`Store_Load_Garbage_IsEmpty` | — |
| `RecordingService_SuspendedGame_IsNotCounted` | にせの調べ役で，5 秒ごとに `TickOnce`．止まっていた 50 分が，どのセッションにも入らない |

- [ ] **Step 2: 落ちるのを見る．**
- [ ] **Step 3: 実装する．**
- [ ] **Step 4: 通るのを見る**（既存の `SessionTrackerTests`，`RecordingServiceTests`，`RecorderApplicationContextTests` も通ること）．
- [ ] **Step 5: 重要な不変条件を，壊して確かめる**（最初から通ってしまったものがあれば）．候補: 「`suspended` を渡さないとき，これまでと同じ」．
- [ ] **Step 6: コミット** — `feat(recorder): 全スレッドが止まっているゲームを，プレイ時間に数えない`

---

### Task 15: 文書と，全体の確認【軽】

**Files:**
- Create: `docs/examples/lock-settings.example.json`
- Modify: `README.md`，`docs/superpowers/plans/2026-12-22-playledger-roadmap.md`，この計画（「実装のときに変えたこと」）

- [ ] **Step 1: README に足す．** 「主な機能」に，出発ロック（先行版）の 1 行．「出発ロックを動かす」の節: publish の 3 行目（`dotnet publish src/YuukaDev.PlayLedger.Lock -c Release -r win-x64 --self-contained false -o …`．記録係・画面と同じフォルダ，同じ版），入れ方（画面の「設定」→「出発ロック」→「出発ロックを使う」），コマンドの表（`--install-autostart`，`--uninstall-autostart`，`--apply-settings`，`--release`），できること（設計書 2 章），限界（設計書 14 章の 1〜8 を，短く），状態とログの場所，入れ替えの手順（「出発ロックを使う」を切ってから上書きする．確定した回が終わっていない間は切れないので，その間は入れ替えない），登録の確認（`schtasks /Query /TN "PlayLedger Lock"`）．「設定の画面」の表に，節を 1 行．
- [ ] **Step 2: 設定の例を置く．** `docs/examples/lock-settings.example.json`（Task 1 の JSON の形．作りものの値）．
- [ ] **Step 3: 順番表を直す．** 第 2 段の行を，「先行版は dev に入れた（PR の番号）．本編の計画は未作成」へ．
- [ ] **Step 4: 全体を通す** — Run: `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build` → Core の行カバレッジ（Task 6 の Step 5 のコマンド）／ Expected: 全部通る．
- [ ] **Step 5: 個人の情報が入っていないかを見る** — 本体が行う．`git diff dev...HEAD --stat` で，入ったファイルを見る．差分を，ホームのフォルダのパス，Windows のユーザー名，実際のゲームのフォルダ名で探す（探す語は，ここには書かない）／ Expected: 当たらない．
- [ ] **Step 6: コミット** — `docs: 出発ロック（先行版）の使い方を，README に足す`

## 手で動かす確認（最後に，一覧で渡す）

実機の確認（上の表）で見たもののほかに，画面の節について:

1. 曜日の時刻を入れる・消す．全角で打つ．Enter と，フォーカスの移動で保存される．
2. 「その日だけ」を足す・消す．過ぎた日付が断られる．
3. AI に遊ばせるゲームを，過去に遊んだゲームから足す・外す．エミュレータのゲームで，注意が出る．
4. 締め切りのあとの変更で，「今日の回には効きません」「すぐ決まります」の確かめが出る．
5. 「出発ロックを使う」を入れると，タスクが登録されて，止める役が動く．切ると，タスクが消えて，止める役が終わる．確定した回が終わっていない間は，切れない．
6. 非常口のボタンが，確定した回が終わっていない間と，止めているゲームがある間に出る．押すと，30 秒の窓が出る．
7. 5 言語と 4 テーマで，節が読める．キーボードだけで，全部の欄に届く．
8. 実機の 13（上の表．Task 14 のあと）．

## 計画で決めたこと（設計書にないもの）

| 決めたこと | 理由 |
|---|---|
| Core の部品の名前を `Lock` ではなく `DepartureLock` にする | `System.Threading.Lock` と名前がぶつかって，既存のコードがビルドできなくなる（名前は，設計書 18 章で任されている） |
| 締め切りの長さの範囲は 60〜1440 分 | 設計書に範囲がない．0 にできると，直前に休みにできる |
| 日をまたいで重なる回は，まとめない | 設計書は「回は 1 日に 1 つまで」．先行版では，その日だけのロックを足せないので，重なるのは，深夜の時刻を 2 日続けて入れたときだけ |
| 止め直しでは，自分が止めた回数を足していく（戻すときは，その回数だけ戻す） | 外から一部のスレッドだけ戻されたあとに止め直すと，回数を 1 に戻す数え方では，残りのスレッドが止まったまま取り残される |
| 終了させた・もう終わっていたと分かったプロセスは，回の間，数えない（`Dead`） | 終わったあとも一覧に残ることがあり，残ったものを「もう動いているゲーム」と数えると，次の起動を終了させられなくなる |
| 「1 分」の最中は，新しく止めない（終了は行う） | 「1 分」の間にゲームが起こした補助のプロセスを，途中で止めない（本編 10.3） |
| 依頼は，作られてから 60 秒を超えたら，取り込まない | 止める役が動いていない間に置かれた「終わる」の依頼が残っていると，次に入れた直後に終わってしまう |
| 読めなかった PID は，5 秒ごとに開き直す | 設計書 7 章の「もう見たプロセスは開き直さない」を守りつつ，起動した直後に読めなかったゲームを，見逃し続けない |
| 印の調べは，時間を切る（30 秒）．切れたら，調べが済んでいないものとして扱い，ログに残す | 主ループを止めない（本編 6.1） |
| 心拍は，ほかに変化がないとき，30 秒ごとに書く | 0.5 秒ごとに，ファイルを書き換えない |
| ほかのアプリも止めているかは，「1 分」を始めて 1〜3 秒の間に 1 回だけ見る | そのあとで，ほかのアプリが止めたのを，「1 分」の取り消しと取り違えない |
| PC の終了の合図で戻したあと，60 秒は，止めない | 設計書は「取り消されたら，次の周期で止め直す」．0.5 秒後の周期で止め直すと，シャットダウンの途中のゲームを，また止めてしまう |
| 止め直しは，台帳の回数が 16 に達したら，やめる | スレッドの状態の調べが，止まっているのに「動いている」と答え続けるプロセスがあると，回数が Windows の上限（127）に当たって止められなくなり，組ごと戻してしまう |
| 印を調べられなかった組・開けなかった組にも，「止めません」「止められませんでした」と知らせる | 設計書は，印がある組の知らせだけを書く．黙って止まらないと，利用者が気づけない（本編 12.5 の「止められなかったとき」） |
| ゲームの名前は，記録係と同じ名前（Steam はアプリの名前，監視フォルダはフォルダの名前，エミュレータは種類の名前） | 本編 12.5 は「根のフォルダの名前」．先行版は，記録係と同じ見分け方なので，記録と同じ名前で出す |

## 実装のときに変えたこと

計画の文と違う作りにした所．設計書に関わるものは，設計書も直した（7・8・12・14 章）．

### 進め方

| 変えたこと | 理由 |
|---|---|
| 画面（Task 11〜13）と記録係（Task 14）を，実機の確認の前に，別の worktree で並行に実装した | 実機の確認は利用者を待つので，待たずに進められる分を先に済ませた．触るファイルは，止める役の列と重ならない |
| 土台のレビュー（1 回目）を，区分ごと（Core の土台，Windows の部品，対象の決め方，エンジン）に分けて，できた所から始めた | 並行の実装の戻りを待たずに，土台の指摘を早く返すため．回数（計画 1 本につき 2 回）は変えていない |

### 状態と保存（Task 1〜3）

| 変えたこと | 理由 |
|---|---|
| 状態のファイルを開けないときは，短く待って読み直す（10 回×100 ミリ秒）．保存の置き換えが拒まれたら，置き換え直す（5 回×20 ミリ秒） | 画面や非常口が読んでいる一瞬に当たると，「壊れている」と見て，空で上書きしてしまう |
| 状態の中の，設定の控えだけが読めない形のときは，控えを「なし」にして，台帳と確定した回は読む | 控えのために，台帳まで捨てない |
| 確定の写しと，いまの「触らないゲーム」の重なりは，「触らない」どうし・「AI 用の印」どうしで取る | 写しの側が「今後記録しない」，いまの側が「AI 用の印」のゲームを，触らないままにする |

### Windows の部品（Task 7）

| 変えたこと | 理由 |
|---|---|
| プロセスの一覧は，5 秒ごとに，全部を開き直す．そのとき読めなかったプロセスは，一覧にある間，前に読めた中身のまま扱う | PID が使い回されると，新しいプロセスが見えない．読めないことは，終了とは限らない（止めたゲームが，台帳から消えないように） |

### 決定（Task 4〜6）

| 変えたこと | 理由 |
|---|---|
| 排他の全画面の周期は，止め直しも含めて，`Suspend` を 1 つも出さない．待っている間は，毎周期，全スレッドを調べる | 止め直しだけが排他を見ていなかった．外れた周期に，すぐ止めるため |
| `Apply` に，直前の見え方を渡す | 排他の全画面で待っているゲームの名前を，ダイアログに出し続けるため |
| 起動の終了の「もう動いている組」は，「止める」に分類される生きたプロセスがいる組と，その周期の頭の台帳にある組 | AI に遊ばせているエミュレータが動いていても，ロックの間に起動したエミュレータは終了させる（設計書 8 章）．その周期に台帳から消えた組の子を，終了させない |
| 「1 分」の間に，止めていたゲームが終了しても，その行は，「1 分」の終わりまで台帳に残す（排他の全画面で待っている間は，その先も） | ゲームが終わりぎわに起こした，保存や同期のプロセスを，終了させない（本編 10.3） |
| 「1 分」の終わりと，ほかのアプリも止めていたと分かったときに，いま止め直せないもの（ほかのアプリが止めている）は，台帳から消す | 「止める前」で残すと，あとで，ほかのアプリの停止を，自分の分と数えて解いてしまう |
| 「1 分」の終わりの周期は，全スレッドを調べる | ほかのアプリも止めているかを，その周期に見分けるため |
| 台帳を読めなかったときの非常口は，台帳に「戻す前」と書いてから戻す．台帳にあるものは，全スレッドが止まっていれば，1 回多く戻す．印の調べが済んでいない・失敗した組に，止まったままのプロセスが残る間は，状態の印を下ろさない | 戻す途中で落ちても，やり直せるように．空の台帳で起きた止める役が，前から止まっていたゲームを，重ねて止めていることがある |

### 止める役（Task 8〜10）

| 変えたこと | 理由 |
|---|---|
| 状態の保存は，変わったときだけ．保存できなかった周期の `Suspend` は行わず，結果にも入れない（次の周期にやり直す） | 結果に「失敗」で入れると，その組を，その回は触らなくなる |
| 設定と，ゲームの一覧（games 表）の両方が読めるまで，回を確定しない | 確定のときの「触らないゲーム」の写しには，あとから足せない |
| 依頼のファイルは，その周期の操作が済んで，状態を保存できてから消す | 途中で例外になっても，保存できなくても，依頼を失わない（取り込み済みの依頼は，二度は効かない） |
| 台帳を読めなかった印が立っている間は，「止める」と「調べが済んでいない」に分類されるプロセスの，全スレッドの状態も調べる．非常口は，印の調べが済むのを，最長 5 秒待つ | 起きた直後は，印の調べが済んでいないので，1 つも戻さずに印を下ろしてしまう |
| 印の調べ直しは，10 分ごと | 設計書と計画に値がなかった |
| 記録の設定（監視フォルダ，エミュレータの登録）の写しは，状態に持たない | 状態の形を変えずに済ませた．データベースが読めないまま止める役が起こし直されると，監視フォルダとエミュレータのゲームは見分けられない（先行版の限界．設計書 12・14 章） |
| 記録の設定を，起きてから一度も読めていない間は，非常口のあとも，台帳を読めなかった印を下ろさない | 分類できないゲームが，止まったまま残りうる |
| 常駐は，起きたときに，PC の終了の知らせを，ゲームより先に受ける順位にする（`SetProcessShutdownParameters` の 0x3FF） | 止まったゲームが先に知らされると，応えられず，戻す前に「シャットダウンを妨げています」になりうる |
| 非常口の「戻しました」は，依頼が取り込まれたあと，台帳が空で，台帳を読めなかった印もないことを確かめてから出す（そうならなければ，「戻せませんでした」） | 取り込まれただけで，戻せていないことがある |
| Steam の索引が空で返ったとき，前の索引が空でなければ，前のものを使う | 読み取りの失敗が，例外でなく，空で返る．空に置き換わると，Steam のゲームを止めなくなる |
| 知らせの窓（起動したゲームを終了させた，など）も，フォーカスを取らない | AI に遊ばせているゲームから，フォーカスを奪わない |
| 排他の全画面の調べは，Windows が返した値を，変わったときだけ，ログに書く | どのゲームで，どの値になるかを，実機で確かめるため |

### 画面（Task 11〜13）

| 変えたこと | 理由 |
|---|---|
| データベースを読めなくても，状態のファイルが読めれば，非常口と，止めているゲームは出す（設定の欄は，前の表示のまま） | 止めたゲームを戻す道を，データベースの調子に左右させない |
| 「出発ロックを使う」が切のときは，「次の回」を出さない | 切ってあるのに，回があるように見える |
| 「次の回」は，366 日先まで探す | 探す範囲の決めが，計画になかった |
| 状態のファイルが，あるのに読めないときは，「出発ロックを使う」を切らない・設定を保存しない（非常口と「起こす」は出す）．ファイルがないときは，空として扱う | 読めなかった一瞬に，確定した回がないものとして，切れてしまう |
| 確定した回が 2 つあるとき（夜をまたぐ時刻，長い締め切り）は，その全部で，変更が効くかを確かめる | 後ろの回への変更が，効かないのに，効くように見える |
| 止める役が動いていないときは，「終わる」の依頼を置かない | 入れ直したとき，起きた止める役が，古い依頼で終わってしまう |

### 記録係（Task 14）

| 変えたこと | 理由 |
|---|---|
| 起動時の復帰（`Recover`）は，動いているゲームの「止まっていた」の覚えを消さない．覚えは，読むときに，統合先へたどる | 記録係の再起動や，止まっている間のゲームの統合で，止まっていた間を数えてしまわないように |
| 全スレッドが止まっているかを調べる役が例外を出したら，握って，「止まっているものはない」として記録を続ける（理由は，最初の 1 回だけ，ログに書く） | 記録を止めない |
| 記録係の「自分たちの exe」に，止める役を足す | 置き場所が監視フォルダの下だと，止める役を，ゲームとして記録してしまう |

## 直していない所（知っている限界と，小さな点）

自前のレビュー（土台ができた時点と，ブランチ全体の 2 回）で挙がって，小さいと見て直していないもの．本編で，同じ部品を載せ替えるときに，見直す．実機で，まだ確かめていないものは，設計書 15 章の「確かめた結果」にある．

### 止める・戻すの決定

1. 戻せないゲーム（戻す操作が失敗し続ける）は，ダイアログの「止めたゲーム」の一覧から消える．ログには，失敗が繰り返し出る．
2. 戻す操作が途中で失敗すると，何回戻せたかが分からない（次の周期は，同じ回数でやり直す）．
3. 動いている行（止め直せない行，止め直しの上限 16 回に達した行）が，「止めたゲーム」に出る．
4. 台帳に書く前のゲーム（排他の全画面で待っているもの．PC の終了を取り消したあとの 60 秒も同じ）が，セーブして終了し，同じフォルダの子を起こすと，その子は，ロックの間の起動として終了させられる．
5. 「1 分」の間に親が終わって，子だけ残ると，「1 分」の終わりまで，そのゲームの名前がダイアログに出ない．
6. 重ねて止めた状態（台帳が読めずに起きて，前から止まっていたゲームを，もう一度止めた）では，「1 分」が効かない（非常口で戻す）．

### 設定と状態

7. JSON の読み方の設定が，記録の設定の取り込みと，同じ中身で 2 か所にある．
8. タイムゾーンの ID は，引けるかどうかしか見ない．
9. 状態に，記録の設定（監視フォルダ，エミュレータの登録）の写しがない．データベースが読めないまま止める役が起こし直されると，その間，監視フォルダとエミュレータのゲームは止まらない（Steam のゲームを止めることと，止めたゲームを戻すことは，できる）．
10. 監視フォルダ直下の exe は，フォルダの中の，アンチチートの印を調べない（exe の名前だけを見る）．

### Windows の部品

11. PID が，開けない別のプロセス（管理者権限など）に使い回されると，古いゲームが一覧に残り，その回は，その組に触らない．

### 止める役（常駐と非常口）

12. 非常口を 2 つ同時に起こして，止める役が応えないと，後の方が，もう片方（や，実行中の `--apply-settings`）も終わらせる（どちらかは戻し切る）．
13. 「止める前・回数 0」の行が残った状態で起き直し，最初の周期より前に PC の終了の合図が来て，スレッドの調べが例外だと，その行が消える（条件が重なるので，まず起きない）．
14. 状態を保存できない間に「終わる」の依頼を取り込むと，止める役は終わるが，依頼が残る（60 秒以内に入れ直すと，起きた止める役が，すぐ終わる）．
15. PC の終了の合図は，実行中の周期が済むのを待つ．データベースが混んでいると，Windows の打ち切り（5 秒）に間に合わないことが，わずかに残る．
16. 常駐の主ループ（`LockApplicationContext`）そのもののテストがない（中身の `LockService` は，テストしてある）．

### 画面

17. 保存されている出発ロックの設定が壊れていると，知らせがないまま，最初の保存で置き換わる．
18. 「起こす」の直後（止める役が多重起動の印を作る前）に切ると，「終わる」の依頼を置かないので，止める役が残る．
19. 締め切りを過ぎた時刻を保存して，止める役が確定する前（約 5 秒）に切ると，切れる．
20. 回の時間帯にスイッチを入れると，確かめなしで，その場で止まる．切のときに時刻を変えても，「すぐ決まります」の確かめが出る．
21. 締め切りのあとに，AI に遊ばせるゲームを外して足し直すと，「今日の回には効きません」と出るが，実際は効く（確定のときの写しに，残っているため）．
22. 同じ名前のゲームは，候補の一覧で見分けられない．
23. `LockSectionViewModel.cs` が大きい（約 850 行）．分けるなら，その日だけ，AI のゲーム，次の回の文づくり．

### 記録係

24. ゲームが止まったまま記録係が止まり，その間にゲームが起動し直されると，「いま」から数える．
25. 記録の動きが，出発ロックに限らず変わる: 全スレッドが止まっているゲーム（タスク マネージャーの中断，最小化された UWP など）は，プレイ時間に数えない．再開で，起動 1 回（README に書いた）．
26. `RecordingService.SuspensionProbe` が，テストのために公開になっている．

### PR のレビューで挙がって，直していないもの（画面と止める役）

27. 切る操作と，回の確定が重なると（画面が状態を読んだ直後に，止める役が回を確定する．締め切りの時刻の前後の数秒），自動起動は解除されるが，止める役は「終わる」の依頼を断って，動き続ける（画面のスイッチは「切」になる）．その回は止まり，止める役は，サインアウトか PC の再起動まで残る．スイッチを入れ直して，回のあとに切れば，終わる（PR のレビューで挙がった．直すには，画面が，止める役の終了を確かめる仕組みが要る．本編で，切り方ごと作り直す）．
