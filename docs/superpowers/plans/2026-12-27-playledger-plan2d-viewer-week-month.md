# PlayLedger 計画 2d: 期間の集計と，「週・月」の画面 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 週と月の単位で，遊んだ時間を見返せるようにする（合計，1 日あたり，遊んだ日，起動，日ごとの積み上げ棒，ゲームの順位）．棒を選ぶと，その日の「日」の画面に移る．数字は，日の画面と合う．

**Architecture:** 集計は，Core の，入力と結果だけの部品（`PeriodReportBuilder`）が，「日 × ゲーム」の時間の表を作って，そこから全部の数字を出す．セッションをどこまで数えるか，統合のたどり方，割合の端数は，日の集計と同じコード（`SessionCounting`）を使う．画面は，読むたびにデータベースを読み取り専用で開いて閉じる読み元（`DatabasePeriodReportSource`）から読み，裏側（`PeriodViewModel`）が「基準の日」と単位を持つ．積み上げ棒は，棒 1 本を描く部品（`StackedBar`）と，それを並べる図（`StackedBarChart`）に分け，年間ハイライト（計画 2e）でも使う．画面から画面へ移る頼みは，枠を組み立てる役（`ViewerComposer`）を通す．

**Tech Stack:** C# / .NET 11（`net11.0`，`net11.0-windows`），WPF，Microsoft.Data.Sqlite（既存），xUnit v3 + Microsoft.Testing.Platform + coverlet，Microsoft.Extensions.TimeProvider.Testing．

**Spec:** `docs/superpowers/specs/2026-12-27-playledger-viewer-periods-design.md`（以下「設計書」）．土台は `docs/superpowers/specs/2026-12-23-playledger-viewer-day-design.md`（以下「日の設計書」）と `docs/superpowers/specs/2026-12-24-playledger-viewer-settings-design.md`（以下「設定の設計書」）．実装する人は，設計書の 5.2，5.4〜5.8，6 章，7 章，9 章を読む．

issue: #19．ブランチ: `feature/19-viewer-periods`（`dev` から．切ってある）．最初のコミット（設計書，親の設計書と順番表の直し，この計画）は，済んでいる．

この計画は，設計書を 2 本に分けた 1 本目．作るのは，設計書の 5.1（ナビの「週・月」），5.2，5.4（週・月 → 日），5.5（週・月の色），5.6〜5.8（週・月の分），6 章のうち週・月に要るもの，7 章（週・月の行），9 章．2 本目（計画 2e．この計画が dev に入ってから書く）に回すもの: 年間ハイライトの画面（5.3），通算，連続日数，新しいゲーム，月ごと・年ごとの区分と色，月の棒から「週・月」へ移る口．

**計画で決めたこと（設計書が，ビルダーに任せた所と，書いていない所）**

1. グラフの高さ 170 は，「棒の上の数字の余地 20」と「棒の領域 150」に分ける．目盛りの線は，棒の領域を等分する．
2. 目盛りの間隔は，「線が 5 本以下になる，いちばん細かい間隔」．候補は，1・2・5・10・15・30 分，1・2・3・4・6・8・12・24・48 時間，そこから先は 100・200・500 時間の 10 倍ごと（Task 6）．
3. 週の棒の上の数字は，時間が 0 の日には「0:00」を出し，今日より先の日には出さない．
4. 「この期間の記録はありません．」は，時間が 0 で，起動も 0 のときに出す（日の画面の「セッションが 1 つもない」に合わせる）．そのときも，日付の列は出す（列を選べば，その日に移れる）．
5. データベースがない・版が違う・読めない，の知らせは，日の画面と同じ文言を使う（キーも同じ `viewer.day.*`）．見出しの「ゲーム」「時間」「割合」「起動」と，「N 回」も，日の画面のキーを使う．
6. 表の行の間に，罫線は引かない．設計書 5.8 は「日の画面の表と同じ見た目（見出しは文字（補助），行の間は罫線）」と書くが，いまの日の画面の表は，行の間を 10 空けるだけで，罫線を引いていない．2 つの画面の表をそろえるほうを取る．
7. 棒にマウスを載せたときの文言は 2 行（1 行目: 日付と，その日の合計．2 行目: 名前と時間）．
8. 英語の書き方: 週は `Mon, Dec 21 – Sun, Dec 27, 2026`，月は `December 2026`，棒の下は `Mon 21`．
9. 共通の部分を，3 か所，分ける（どれも，動きは変えない．いまあるテストが，そのまま通ること）: 日の読み元の「開いて，読んで，閉じる」（Task 5），帯の部品のツールチップ（Task 6），日の画面の文字の見た目と，名前の横の札（Task 7，8）．
10. 月を見ていて，基準の日が今月の過ぎた日のとき（週で前へ戻ってから，月に切り替えた），60 秒ごとの読み直しは行うが，日付が変わっても追いかけない（設計書 5.2 の「基準の日が今日の間は，今日を追いかける」のとおり）．
11. 回数に，桁の区切りは入れない（週・月では，4 桁にならない．入れるかどうかは，年間ハイライトの計画で決める）．

## Global Constraints

- namespace は `YuukaDev.PlayLedger.*`．public リポジトリ，GPLv3．個人のパス，ユーザー名，実際に遊んだゲームの名前を，コード・テスト・文書に書かない（テストのゲームの名前は `A`，`B`，`C` のような作りものにする）．
- **名前空間に `Period` という区切りを作らない．** 型 `Period`（Core）と当たって，`Period` と書いた所が名前空間に解決され，ビルドできなくなる．画面のフォルダと名前空間は `Periods`（`YuukaDev.PlayLedger.Viewer.Periods`）．
- **NuGet の依存を `src` に足さない**（`Core` の `Microsoft.Data.Sqlite` だけのまま）．テストのプロジェクトは，既存のテストと同じパッケージと版を使う．
- `Core` は `net11.0`．WPF，Windows Forms，`Microsoft.Win32`，P/Invoke を参照しない．集計の部品は，データベースにも，時計にも，タイムゾーンにも，直接は触らない（呼ぶ側が，日の区間の列と「今日」を渡す）．
- **スキーマは変えない**（`PlayLedgerDatabase.SchemaVersion` は 1 のまま）．**足す画面は，データベースを読むだけ**（`PlayLedgerDatabase.OpenReadOnly`．読むたびに開いて，読んで，閉じる．ファイルもフォルダも作らない）．
- **日の集計の結果は変えない．** 数え方を共有できる形に分けるだけ．`DayReportBuilderTests`，`DayReportReaderTests`，`DatabaseDayReportSourceTests`，`DayViewModelTests`，`DayViewTests`，`TimelineTrackTests` は，中身を変えずに通ること．
- **遅い処理は，UI のスレッドの外で行う**（`Task.Run`）: データベースを読んで集計するまで．結び付けに効く値の書き換えと通知は，呼んだ側の文脈で行う（`ConfigureAwait(false)` を付けない）．前の番の読み直しが終わっていなければ，その番は飛ばす．見本は `DayViewModel.RefreshAsync`．
- 文言はコードに直接書かず，`Core` の 5 つの言語ファイル（`ja`，`ja-kansai`，`en`，`ja-inmu`，`ja-menhera`）に同じキーで足す．差し込み（`{0}`）は，5 言語で同じ番号を使う．フォントは Meiryo UI（ウィンドウの指定を引き継ぐ）．
- 色の値を書いてよいのは，`Themes/{テーマ}.xaml` の中だけ（テストの期待値は別）．画面は `{DynamicResource 名前}` で引き，自分で描く部品は `TryFindResource(名前)` で引く．色を，値や，作ったときの写しで持つ部品を作らない．**色の名前は足さない**（いまある 21 個で足りる．棒は `Series1Brush`〜`Series7Brush` と `OtherBrush`，線は `GridBrush` と `AxisBrush`）．
- 画面を足すときは，`MainWindow.xaml` の `DataTemplate` に `x:Shared="False"` を付ける．画面をまたいで使う部品の見た目は，`Themes/` の下の辞書に置き，使う画面が，自分の `Resources` の `MergedDictionaries` に `Source` で取り込む（見本は `Day/DayView.xaml`）．
- 設計書の値:

  | もの | 値 |
  |---|---|
  | 週 | 月曜から日曜．月は，1 日から末日 |
  | 色を持つゲーム | 期間の順位の上から 7 本（`ViewerDefaults.SeriesCount`）．8 本目からは「その他」 |
  | 読み直し | 今日を含む期間だけ，60 秒ごと．枠の知らせは，5 秒ごと（`ViewerDefaults.RefreshInterval`） |
  | 確認が途切れたとみなす間隔 | 90 秒（`TrackerOptions.Default.SleepGap`） |
  | グラフ | 高さ 170（余地 20 + 棒の領域 150）．棒の幅の上限 44．区分の間 2．いちばん上の区分の上の角丸 4．区分の最小の高さ 2 |
  | 色の印 | 10×10，角丸 2 |
  | 文字の大きさ | 合計 34（太字），ほかの数字 18（太め），ラベル 12，棒の上の数字・日付・凡例・表の見出し 11〜12，期間の名前 16（太め） |

- **テストから，本物に触らない．** この PC では，本物の記録係と止める役が動いていて，本物のデータベースがある．テストは，一時フォルダのデータベース（`TestDb`，`TempFolder`）と，代役（`FakePeriodReportSource`，`FakeTimeProvider`）だけを使う．
- WPF のテストの決まり: WPF の部品を作るテストは `Sta.Run` の中で動かす．**`Sta.Run` の中から `Sta.Run` を呼ばない**（止まる）．`Texts.Current` は，読むのも書くのも `Sta.Run` の中．画面を組むテストは，`BindingErrorWatch` で，結び付けの失敗がないことを確かめる（見本は `DayViewTests.BuildAll`）．
- `Directory.Build.props` が全プロジェクトに効く: `Nullable=enable`，`ImplicitUsings=enable`，`TreatWarningsAsErrors=true`．ビルドは警告 0 で通す．`UseWPF=true` のプロジェクト（`Viewer`，`Viewer.Tests`）では，`System.IO` が暗黙の using から外れる．
- コメントと docstring は日本語．句読点は「，」「．」．public な型とメンバーには `<summary>` を書く．テストは `対象_条件_期待` の名前にし，上に意図を日本語で 1 行書く．検証は xUnit の `Assert`．コメントに，リポジトリに入っていない文書（作業用のメモ，モックアップ）を指す言葉を書かない．
- **Task の重さ**: 見出しに【重】【軽】を付ける．【重】は，テストを先に書き（境界値と，起こりうる競合を含める），実装のエージェントの effort を high にする．【軽】は，テストを後から書いてよい（正常系と，主な異常系）．製品のコードを壊して落ちるのを見る確認は，【重】で，最初から通ってしまったテストのうち，重要な不変条件だけ（1 Task 2 か所まで）．
- コミットメッセージは日本語で `<型>(スコープ): タイトル`．本文の最後に `refs #19`．`Co-Authored-By` などの付記は入れない．PR と issue にも，生成ツールの付記を入れない．コミットは Task ごとに分ける．push，PR は，依頼者がユーザーに断ってから行う．
- 実装のエージェントは，exe を起動しない（画面も，記録係も，止める役も）．手で動かす確認（末尾）は，ユーザーに断ってから，依頼者が行う．
- テストの実行: `dotnet test --project <テストのプロジェクト> --filter-class "*<クラス名>"`．全体は `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build`．Core の行カバレッジは 80% 以上（CI が確かめる）．

**進め方**

| まとまり | Task | 備考 |
|---|---|---|
| 1 | Task 1 | |
| 2 | Task 2，3，4 | Core の集計．続けて 1 体に任せる |
| 3 | Task 5 | ここまでで，レビュー 1 回目（数字の土台） |
| 4 | Task 6 | Task 2〜5 と，触るファイルが重ならない |
| 5 | Task 7，8 | 続けて 1 体に任せる |
| 6 | Task 9，10 | 終わったら，レビュー 2 回目（ブランチ全体） |

## Review Focus

設計書が暗に求めているが，放っておくとどのテストも踏まない入力．各行のテストは，担当の Task に入れてある．

1. **読んでいる間に，期間や単位を切り替える**（「◀」を続けて押す，読み込みが遅い）: 古い期間の内容が，新しい期間の名前の下に出ない．終わったあと，いま見ている期間を読み直す．→ Task 7（`RefreshAsync_WhenThePeriodChangesWhileLoading_…`）
2. **画面を開いたまま，日付が変わる**（日曜から月曜，月末から翌月）: 今日を追いかけている間は，新しい期間に移る．前の期間を見ているときは，動かない．今日になった日の列が，選べるようになる．→ Task 7（`TickAsync_WhenTheDateChanges_…` の 2 つ）
3. **読み直しの最中に，データベースが読めない**（記録係が書いている，ファイルが差し替わった，版が違う）: 同じ期間の内容は残して，読めなかったことを出す．落ちない．ログは，同じ失敗が続く間は 1 回だけ．→ Task 5，Task 7（`RefreshAsync_FailedAfterLoaded_…`）
4. **UTC ではない PC（日本は UTC+9）と，夏時間のある地域**: 日の区切りが，現地の 0:00 になる．23 時間の日，25 時間の日を含む週でも，その日の長さで数える．→ Task 3（夏時間），Task 4（UTC+9），Task 5（タイムゾーンを読み元へ渡す）
5. **8 本より多いゲーム，とても長い名前，1 日の合計が 24 時間を超える日**（同時に動いたゲームは，別々に数える）: 8 本目からは「その他」の 1 区分．名前は末尾を省略する．目盛りが，24 時間を超えても選べる．→ Task 3（色の番号），Task 6（目盛り），Task 7（「その他」の区分），Task 8（長い名前，31 本の棒が幅に収まる）

## File Structure

```
src/YuukaDev.PlayLedger.Core/
  Localization/Strings/*.json            新しいキーを足す（5 言語．22 個）
  Localization/DisplayFormat.cs          WeekRange，Month，DayWithWeekday，DayNumber
  Reports/Period.cs                      新規．PeriodUnit，Period（週・月を日の列にする）
  Reports/SessionCounting.cs             新規．日の集計と期間の集計が共有する数え方
  Reports/DayReportBuilder.cs            数え方を SessionCounting から使う（結果は変えない）
  Reports/PeriodReport.cs                新規．PeriodReport，PeriodGameRow，PeriodDay
  Reports/PeriodReportBuilder.cs         新規．期間の集計
  Reports/PeriodReportReader.cs          新規．1 回の読み取りで読んで，集計する
  Storage/SessionRepository.cs           GetEarliestStart
src/YuukaDev.PlayLedger.Viewer/
  DatabaseReportLoader.cs                新規．開いて，読んで，閉じる（日と，週・月の読み元が使う）
  GameTag.cs                             新規．名前の横の札（日と，週・月の画面が使う）
  ViewerDefaults.cs                      PeriodRefreshInterval
  ViewerComposer.cs                      週・月の画面を並べる．日へ移る口．引き継ぐ状態
  MainWindow.xaml                        PeriodViewModel の DataTemplate
  App.xaml.cs                            週・月の読み元を渡す
  Day/DatabaseDayReportSource.cs         DatabaseReportLoader を使う（動きは変えない）
  Day/DayViewModel.cs                    Show（日を指して開く入口）．GameTag を使う
  Day/DayView.xaml                       文字の見た目を Themes/ReportStyles.xaml から引く
  Day/TimelineTrack.cs                   ツールチップの開け閉めを HoverToolTip に任せる
  Charts/HoverToolTip.cs                 新規．自分で持つツールチップ
  Charts/SeriesBrushes.cs                新規．色の番号から，テーマの色の名前
  Charts/StackedBarModel.cs              新規．StackedBarSegment，StackedBarColumn，StackedBarChartModel
  Charts/DurationAxis.cs                 新規．時間の軸の目盛り
  Charts/StackedBar.cs                   新規．棒 1 本を描く
  Charts/SeriesChip.cs                   新規．色の印
  Charts/StackedBarChart.xaml(.cs)       新規．目盛り，棒，列の名前を並べる
  Periods/IPeriodReportSource.cs  PeriodLoadResult.cs  DatabasePeriodReportSource.cs   新規
  Periods/PeriodViewState.cs  PeriodRows.cs  PeriodChart.cs  PeriodViewModel.cs        新規
  Periods/PeriodView.xaml(.cs)           新規
  Themes/Controls.xaml                   ColumnButton
  Themes/ReportStyles.xaml               新規．日と，週・月の画面が使う，文字の見た目
tests/YuukaDev.PlayLedger.Core.Tests/
  Reports/PeriodTests.cs  PeriodReportBuilderTests.cs  PeriodReportReaderTests.cs      新規
  （足す: DisplayFormatTests，SessionRepositoryTests．夏時間のタイムゾーンを，共有の補助へ移す）
tests/YuukaDev.PlayLedger.Viewer.Tests/
  FakePeriodReportSource.cs              新規（代役）
  DatabasePeriodReportSourceTests.cs  DurationAxisTests.cs  StackedBarTests.cs  SeriesChipTests.cs
  StackedBarChartTests.cs  PeriodChartTests.cs  PeriodViewModelTests.cs  PeriodViewTests.cs   新規
  （足す・直す: TestData，ThemeColorNamesTests，ControlsTests，DayViewModelTests，ViewerComposerTests，ViewerDefaultsTests）
README.md  docs/superpowers/plans/2026-12-22-playledger-roadmap.md
```

---

### Task 1: 文言と，期間の書き方（Core）【軽】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/Strings/ja.json`，`ja-kansai.json`，`en.json`，`ja-inmu.json`，`ja-menhera.json`
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/DisplayFormat.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Localization/DisplayFormatTests.cs`（足す）

**Interfaces:**
- Consumes: `DisplayFormat` の private な `Format(key, values)` と `WeekdayKey(DayOfWeek)`，`Localizer` の添字．5 言語のキーと，差し込みの番号がそろっていることは，いまある `LocalizerTests` が見る．
- Produces: 下の表のキー（5 言語）と，

```csharp
// DisplayFormat に足す
/// <summary>週の期間．「2026-12-21（月）〜 12-27（日）」．年をまたぐ週は，後ろにも年を付ける．</summary>
public string WeekRange(DateOnly first, DateOnly last);
/// <summary>月．「2026 年 12 月」．英語は「December 2026」．</summary>
public string Month(DateOnly dayInTheMonth);
/// <summary>曜日つきの，日の数字．「21（月）」．英語は「Mon 21」．</summary>
public string DayWithWeekday(DateOnly date);
/// <summary>日の数字．「21」．どの言語でも同じなので，文言のファイルには置かない．</summary>
public string DayNumber(DateOnly date);
```

| キー | 日本語（`ja`） | 英語（`en`） |
|---|---|---|
| `format.week_range` | `{0:yyyy-MM-dd}（{1}）〜 {2:MM-dd}（{3}）` | `{1}, {0:MMM d} – {3}, {2:MMM d, yyyy}` |
| `format.week_range_across_years` | `{0:yyyy-MM-dd}（{1}）〜 {2:yyyy-MM-dd}（{3}）` | `{1}, {0:MMM d, yyyy} – {3}, {2:MMM d, yyyy}` |
| `format.month` | `{0:yyyy} 年 {0:%M} 月` | `{0:MMMM yyyy}` |
| `format.day_with_weekday` | `{0:%d}（{1}）` | `{1} {0:%d}` |
| `viewer.nav.period` | 週・月 | Week / Month |
| `viewer.period.unit.week` | 週 | Week |
| `viewer.period.unit.month` | 月 | Month |
| `viewer.period.previous.week` | 前の週 | Previous week |
| `viewer.period.next.week` | 次の週 | Next week |
| `viewer.period.previous.month` | 前の月 | Previous month |
| `viewer.period.next.month` | 次の月 | Next month |
| `viewer.period.current.week` | 今週 | This week |
| `viewer.period.current.month` | 今月 | This month |
| `viewer.period.total` | 合計 | Total |
| `viewer.period.per_day` | 1 日あたり | Per day |
| `viewer.period.days_played` | 遊んだ日 | Days played |
| `viewer.period.days_of` | `{0} / {1} 日` | `{0} / {1}` |
| `viewer.period.day_count` | `{0} 日` | `{0}` |
| `viewer.period.chart_caption` | 日ごとのプレイ時間．棒を選ぶと，その日に移る | Play time per day. Select a bar to open that day. |
| `viewer.period.other` | その他 | Other |
| `viewer.period.segment` | `{0}  合計 {1}\n{2}  {3}` | `{0}  Total {1}\n{2}  {3}` |
| `viewer.period.no_sessions` | この期間の記録はありません． | No records in this period. |

**決まり**

- `{0}` と `{2}` は `DateOnly`，`{1}` と `{3}` は曜日の文言（`format.weekday.N`）．月と日に 0 を付けない所は，`%M`，`%d` と書く（`{0:M}` と `{0:d}` は，別の書式（月日，短い日付）になる）．
- `WeekRange` は，`first.Year == last.Year` なら `format.week_range`，違えば `format.week_range_across_years`．
- 関西弁，淫夢語録，メンヘラ: `format.*` の 4 つは，日本語と同じ値（いまある `format.date` と同じ扱い）．ほかは，意味を日本語と同じに保ち，その言語のファイルにいまある，同じ役目の文言（`viewer.day.previous`，`viewer.day.no_sessions` など）の書きぶりに合わせる．メンヘラは，自分を傷つけることや，死を思わせる言い回しを使わない．
- `viewer.period.segment` の `\n` は，JSON の改行（ツールチップが 2 行になる）．

- [ ] **Step 1: 5 つの言語ファイルにキーを足し，`DisplayFormat` に 4 つのメソッドを足す**

- [ ] **Step 2: テストを書く**（`DisplayFormatTests` に足す）

```csharp
    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    // 週の期間．同じ年なら，後ろは月日だけ．年をまたぐ週は，後ろにも年を付ける
    [Theory]
    [InlineData("ja", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("ja", "2026-12-28", "2027-01-03", "2026-12-28（月）〜 2027-01-03（日）")]
    [InlineData("ja-kansai", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("ja-inmu", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("ja-menhera", "2026-12-21", "2026-12-27", "2026-12-21（月）〜 12-27（日）")]
    [InlineData("en", "2026-12-21", "2026-12-27", "Mon, Dec 21 – Sun, Dec 27, 2026")]
    [InlineData("en", "2026-12-28", "2027-01-03", "Mon, Dec 28, 2026 – Sun, Jan 3, 2027")]
    public void WeekRange_NamesBothEnds(string language, string first, string last, string expected) =>
        Assert.Equal(expected, Format(language).WeekRange(Day(first), Day(last)));

    // 月．日本語は，月の数字に 0 を付けない
    [Theory]
    [InlineData("ja", "2026-12-05", "2026 年 12 月")]
    [InlineData("ja", "2027-01-31", "2027 年 1 月")]
    [InlineData("ja-kansai", "2026-12-05", "2026 年 12 月")]
    [InlineData("ja-inmu", "2026-12-05", "2026 年 12 月")]
    [InlineData("ja-menhera", "2026-12-05", "2026 年 12 月")]
    [InlineData("en", "2026-12-05", "December 2026")]
    public void Month_NamesTheYearAndTheMonth(string language, string day, string expected) =>
        Assert.Equal(expected, Format(language).Month(Day(day)));

    // 棒の下の日付．日の数字に 0 を付けない
    [Theory]
    [InlineData("ja", "2026-12-21", "21（月）")]
    [InlineData("ja", "2026-12-05", "5（土）")]
    [InlineData("ja-kansai", "2026-12-21", "21（月）")]
    [InlineData("ja-inmu", "2026-12-21", "21（月）")]
    [InlineData("ja-menhera", "2026-12-21", "21（月）")]
    [InlineData("en", "2026-12-21", "Mon 21")]
    public void DayWithWeekday_IsTheDayNumberAndTheWeekday(string language, string day, string expected) =>
        Assert.Equal(expected, Format(language).DayWithWeekday(Day(day)));

    [Fact]
    public void DayNumber_IsTheDayOfTheMonth() => Assert.Equal("5", Format("en").DayNumber(Day("2026-12-05")));
```

- [ ] **Step 3: 通ることを確かめる**

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*DisplayFormatTests"` と `--filter-class "*LocalizerTests"`
Expected: PASS（キーの過不足と，差し込みの番号のずれがない）

- [ ] **Step 4: コミット**（`feat(core): 期間の書き方と，週・月の画面の文言を足す`）

---

### Task 2: 期間を，日の列にする（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Reports/Period.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Reports/PeriodTests.cs`（新規）

**Interfaces:**
- Consumes: なし（`DateOnly` だけ）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>週・月の画面の，期間の単位．</summary>
public enum PeriodUnit { Week = 0, Month = 1 }

/// <summary>見る期間．<paramref name="First"/> から <paramref name="Last"/> までの日（両端を含む）．</summary>
public readonly record struct Period(PeriodUnit Unit, DateOnly First, DateOnly Last)
{
    /// <summary><paramref name="anchor"/> を含む期間．週は月曜から日曜，月は 1 日から末日．</summary>
    public static Period Containing(PeriodUnit unit, DateOnly anchor);

    /// <summary>基準の日を，<paramref name="steps"/> だけ動かす（週は 7 日ずつ，月は 1 か月ずつ．負なら前へ）．1 か月動かした先に同じ日がなければ，その月の末日．</summary>
    public static DateOnly Shift(PeriodUnit unit, DateOnly anchor, int steps);

    /// <summary>その日が，この期間に入るか（両端を含む）．</summary>
    public bool Contains(DateOnly date);

    /// <summary>期間の日を，早い順に並べる．</summary>
    public IReadOnlyList<DateOnly> Dates();
}
```

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class PeriodTests
{
    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    // 週は，月曜から日曜．年をまたぐ週も，1 つの週
    [Theory]
    [InlineData("2026-12-21", "2026-12-21", "2026-12-27")]     // 月曜
    [InlineData("2026-12-23", "2026-12-21", "2026-12-27")]     // 水曜
    [InlineData("2026-12-27", "2026-12-21", "2026-12-27")]     // 日曜
    [InlineData("2026-12-28", "2026-12-28", "2027-01-03")]
    [InlineData("2027-01-01", "2026-12-28", "2027-01-03")]     // 年をまたぐ週の，新しい年の側
    public void Containing_Week_IsMondayThroughSunday(string anchor, string first, string last) =>
        Assert.Equal(new Period(PeriodUnit.Week, Day(first), Day(last)), Period.Containing(PeriodUnit.Week, Day(anchor)));

    // 月は，1 日から末日（28，29，30，31 日）
    [Theory]
    [InlineData("2026-02-10", "2026-02-01", "2026-02-28")]
    [InlineData("2028-02-29", "2028-02-01", "2028-02-29")]     // うるう年
    [InlineData("2026-04-30", "2026-04-01", "2026-04-30")]
    [InlineData("2026-12-01", "2026-12-01", "2026-12-31")]
    public void Containing_Month_IsTheFirstThroughTheLastDay(string anchor, string first, string last) =>
        Assert.Equal(new Period(PeriodUnit.Month, Day(first), Day(last)), Period.Containing(PeriodUnit.Month, Day(anchor)));

    // 基準の日を動かす．1 か月動かした先に同じ日がなければ，その月の末日
    [Theory]
    [InlineData(PeriodUnit.Week, "2026-12-23", 1, "2026-12-30")]
    [InlineData(PeriodUnit.Week, "2026-12-23", -1, "2026-12-16")]
    [InlineData(PeriodUnit.Month, "2026-12-15", 1, "2027-01-15")]
    [InlineData(PeriodUnit.Month, "2026-01-31", 1, "2026-02-28")]
    [InlineData(PeriodUnit.Month, "2028-01-31", 1, "2028-02-29")]
    [InlineData(PeriodUnit.Month, "2026-03-31", -1, "2026-02-28")]
    public void Shift_MovesTheAnchorByOneUnit(PeriodUnit unit, string anchor, int steps, string expected) =>
        Assert.Equal(Day(expected), Period.Shift(unit, Day(anchor), steps));
}
```

同じファイルに，次も書く:

- `Contains_BothEnds_AreInside`（`First` と `Last` は入り，その前の日と次の日は入らない）
- `Dates_Week_HasSevenDaysInOrder`／`Dates_Month_HasAsManyDaysAsTheMonth`（Theory: 28，29，30，31）

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*PeriodTests"`．Expected: FAIL（`Period` がなく，ビルドが通らない）
- [ ] **Step 3: `Period.cs` を実装する**
- [ ] **Step 4: 通ることを確かめる** — 同じコマンドで PASS
- [ ] **Step 5: コミット**（`feat(core): 週と月を，日の列にする`）

---

### Task 3: 期間の集計（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Reports/SessionCounting.cs`，`PeriodReport.cs`，`PeriodReportBuilder.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/Reports/DayReportBuilder.cs`（数え方を `SessionCounting` から使う）
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Reports/PeriodReportBuilderTests.cs`（新規）．`DayRangeTests` の夏時間のタイムゾーン（`Minus8WithDst`）を，共有の補助（`TestZones`）へ移す

**Interfaces:**
- Consumes: `Period`，`Period.Dates()`（Task 2），`DayRange`，`Session`，`Game`，`GameMerge.Follow`，`SessionState`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>セッションの数え方．日の集計と，期間の集計が，同じものを使う．</summary>
internal static class SessionCounting
{
    /// <summary>セッションの状態と，数える終わり（いまの DayReportBuilder.StateAndEnd を，そのまま移す）．</summary>
    internal static (SessionState State, DateTimeOffset End) StateAndEnd(Session session, DateTimeOffset nowUtc, TimeSpan stalledAfter);

    /// <summary>各行の割合（整数の %．足して 100）（いまの DayReportBuilder.Shares を，そのまま移す）．</summary>
    internal static int[] Shares(IReadOnlyList<TimeSpan> times, TimeSpan total);

    /// <summary>数える先のゲーム（統合先をたどったあと）．一覧にないゲームのセッションは null．</summary>
    internal static Game? TargetOf(Session session, IReadOnlyDictionary<long, Game> gamesById);

    /// <summary>[startUtc, endUtc) のうち，その日の区間に入る部分．入る部分がなければ，Start と End が同じ．</summary>
    internal static (DateTimeOffset Start, DateTimeOffset End) PartIn(DayRange range, DateTimeOffset startUtc, DateTimeOffset endUtc);

    /// <summary>セッションが，その日の区間の中で始まったか（始まりは入り，終わりは入らない）．</summary>
    internal static bool StartsIn(DayRange range, Session session);
}

/// <summary>期間の集計．</summary>
/// <param name="Period">集計した期間．</param>
/// <param name="Today">集計に使った「今日」．これより先の日は，集計に入っていない．</param>
/// <param name="Total">期間の合計．</param>
/// <param name="PerDay">1 日あたり（合計 ÷ 数える日．秒に満たない端は切り捨て）．数える日が 0 なら null．</param>
/// <param name="DaysPlayed">合計が 0 より大きい日の数．</param>
/// <param name="CountedDays">数える日（期間の日のうち，記録のいちばん古い日から，今日まで）の数．</param>
/// <param name="Launches">期間の中（今日まで）で始まったセッションの数．</param>
/// <param name="Games">時間が 0 より大きいゲーム．順位の順．</param>
/// <param name="Days">期間の全部の日（今日より先の日も入る）．早い順．</param>
public sealed record PeriodReport(
    Period Period, DateOnly Today, TimeSpan Total, TimeSpan? PerDay, int DaysPlayed, int CountedDays, int Launches,
    IReadOnlyList<PeriodGameRow> Games, IReadOnlyList<PeriodDay> Days);

/// <param name="SeriesIndex">色の番号（0 から）．色を持たない（「その他」にまとめる）なら null．</param>
public sealed record PeriodGameRow(Game Game, TimeSpan Time, int SharePercent, int Launches, int DaysPlayed, int? SeriesIndex);

/// <param name="IsFuture">今日より先の日か．先の日は，Total も Launches も 0．</param>
/// <param name="Times">ゲームごとの，その日の時間．<see cref="PeriodReport.Games"/> と同じ並び，同じ長さ．</param>
public sealed record PeriodDay(DateOnly Date, bool IsFuture, TimeSpan Total, int Launches, IReadOnlyList<TimeSpan> Times);

public static class PeriodReportBuilder
{
    /// <param name="days">期間の全部の日の区間．<c>period.Dates()</c> と同じ並び．</param>
    /// <param name="firstRecordedDay">記録のいちばん古い日．記録が 1 つもなければ null．</param>
    /// <param name="seriesCount">色を持つゲームの数の上限．</param>
    public static PeriodReport Build(
        Period period, IReadOnlyList<DayRange> days, DateOnly today, DateOnly? firstRecordedDay,
        IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount);
}
```

**決まり（設計書 6 章）**

- `DayReportBuilder` は，`StateAndEnd`，`Shares`，統合のたどり方，その日に入る部分，その日に始まったか，の 5 つを，`SessionCounting` から使う形に直す（private の 2 つは消す）．結果は変えない．
- 集計に入れるのは，`days` のうち，`Date <= today` の日だけ（以下「数える範囲の日」）．
- セッションごとに: `TargetOf` が null なら捨てる．終わりは `StateAndEnd`．数える範囲の日ごとに，`PartIn` の長さを，その日・そのゲーム（統合先）に足す．`StartsIn` なら，その日の起動と，そのゲームの起動に 1 を足す（長さ 0 のセッションも数える）．
- `Games` は，期間の時間が 0 より大きいゲームだけ．並びは，時間の多い順 → その期間で最初に入った部分の始まり（`PartIn` の `Start` のうち，長さが 0 より大きいものの，いちばん早いもの）が早い順 → ID の小さい順．
- `SharePercent` は `Shares`．`SeriesIndex` は，並びの位置が `seriesCount` より小さければその位置，そうでなければ null．
- 行の `DaysPlayed` は，そのゲームの時間が 0 より大きい日の数．集計の `DaysPlayed` は，合計が 0 より大きい日の数．
- `Launches`（集計）は，数える範囲の日の起動の足し算（`Games` に出ないゲームの分も入る）．
- `CountedDays` は，期間の日のうち，`firstRecordedDay <= 日 <= today` の日の数．`firstRecordedDay` が null なら 0．
- `PerDay` は，`CountedDays` が 0 なら null．それ以外は，`Total ÷ CountedDays` の，秒に満たない端を切り捨てたもの．
- `Days` は，`days` と同じ数，同じ順．今日より先の日は，`IsFuture` が真で，時間も起動も 0．`Times` は，どの日も `Games` と同じ長さ．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
public class PeriodReportBuilderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    /// <summary>2026-12-21（月）〜 12-27（日）．</summary>
    private static readonly Period Week = Period.Containing(PeriodUnit.Week, new DateOnly(2026, 12, 22));

    private static DateOnly Dec(int day) => new(2026, 12, day);

    /// <summary>2026 年 12 月の，その日の UTC の時刻．</summary>
    private static DateTimeOffset At(int day, string time) =>
        new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    private static Game G(long id, string name, long? mergedInto = null) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, false, mergedInto, null);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    private static Session Open(long id, long gameId, DateTimeOffset start, DateTimeOffset lastSeen) =>
        new(id, gameId, start, null, lastSeen, SessionOrigin.Recorded);

    /// <summary>週（UTC）を集計する．「いま」は，今日の 23:00．</summary>
    private static PeriodReport Build(DateOnly today, DateOnly? firstRecordedDay, int seriesCount, IReadOnlyList<Game> games, params Session[] sessions) =>
        PeriodReportBuilder.Build(
            Week, [.. Week.Dates().Select(date => DayRange.For(date, TimeZoneInfo.Utc))], today, firstRecordedDay,
            sessions, games, new DateTimeOffset(today.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), StalledAfter, seriesCount);

    /// <summary>今日は 12-27，記録のいちばん古い日は 12-01，色は 7 つ．</summary>
    private static PeriodReport Build(IReadOnlyList<Game> games, params Session[] sessions) => Build(Dec(27), Dec(1), 7, games, sessions);

    // 日をまたぐセッションは，両方の日に，その日に入る分が入る．起動は，始まった日に 1 回
    [Fact]
    public void Build_SessionAcrossMidnight_CountsOnBothDays()
    {
        var report = Build([G(1, "A")], Closed(1, 1, At(22, "23:00:00"), At(23, "01:30:00")));

        Assert.Equal(TimeSpan.FromHours(1), report.Days[1].Total);              // 12-22
        Assert.Equal(TimeSpan.FromMinutes(90), report.Days[2].Total);           // 12-23
        Assert.Equal((1, 0), (report.Days[1].Launches, report.Days[2].Launches));
        Assert.Equal(TimeSpan.FromMinutes(150), report.Total);
        Assert.Equal((2, 1), (report.DaysPlayed, report.Launches));
        Assert.Equal(2, Assert.Single(report.Games).DaysPlayed);
    }

    // 今日より先の日は，記録があっても，集計に入れない（時間にも，起動にも）．その日の列は残る
    [Fact]
    public void Build_DaysAfterToday_AreNotCounted()
    {
        var report = Build(Dec(23), Dec(1), 7, [G(1, "A")],
            Closed(1, 1, At(22, "10:00:00"), At(22, "11:00:00")),
            Closed(2, 1, At(25, "10:00:00"), At(25, "12:00:00")));      // 時計が進んでいたときの記録

        Assert.Equal(TimeSpan.FromHours(1), report.Total);
        Assert.Equal(1, report.Launches);
        Assert.Equal(3, report.CountedDays);                             // 12-21，22，23
        Assert.Equal([false, false, false, true, true, true, true], report.Days.Select(day => day.IsFuture));
        Assert.Equal(TimeSpan.Zero, report.Days[4].Total);
    }

    // 日の集計と合う: 同じ入力で，どの日も，合計・起動・ゲームごとの時間が，1 日ぶんの集計と同じ
    [Fact]
    public void Build_EachDay_MatchesTheDayReport()
    {
        Game[] games = [G(1, "A"), G(2, "B", mergedInto: 1), G(3, "C")];
        Session[] sessions =
        [
            Closed(1, 1, At(20, "22:00:00"), At(21, "02:00:00")),     // 期間の前から続く
            Closed(2, 2, At(22, "23:30:00"), At(23, "00:45:00")),     // 日をまたぐ．統合元
            Closed(3, 3, At(23, "00:10:00"), At(23, "00:40:00")),     // 同時に動く
            Closed(4, 3, At(24, "09:00:00"), At(24, "09:00:00")),     // 長さ 0
            Closed(5, 9, At(24, "10:00:00"), At(24, "11:00:00")),     // 一覧にないゲーム
            Open(6, 3, At(26, "20:00:00"), At(26, "20:30:00")),       // 確認が途切れている
            Open(7, 1, At(27, "22:00:00"), At(27, "22:59:30")),       // 記録中
        ];

        var report = Build(games, sessions);

        foreach (var (day, index) in Week.Dates().Select((date, index) => (DayRange.For(date, TimeZoneInfo.Utc), index)))
        {
            var expected = DayReportBuilder.Build(day, sessions, games, At(27, "23:00:00"), StalledAfter);

            Assert.Equal(expected.Total, report.Days[index].Total);
            Assert.Equal(expected.Launches, report.Days[index].Launches);
            Assert.Equal(expected.Total, report.Days[index].Times.Aggregate(TimeSpan.Zero, (sum, time) => sum + time));
            foreach (var row in expected.Games.Where(played => played.Time > TimeSpan.Zero))
            {
                var position = report.Games.ToList().FindIndex(game => game.Game.Id == row.Game.Id);
                Assert.Equal(row.Time, report.Days[index].Times[position]);
            }
        }

        // 7 日ぶんを足すと，週の合計と起動になる
        Assert.Equal(report.Total, report.Days.Aggregate(TimeSpan.Zero, (sum, counted) => sum + counted.Total));
        Assert.Equal(report.Launches, report.Days.Sum(counted => counted.Launches));
    }
}
```

同じファイルに，次も書く（名前と，確かめること）:

- `Build_SessionAcrossThePeriodEdges_IsCut`: 12-20 22:00〜12-21 02:00 は，2 時間だけ入り，起動は 0（期間の前に始まった）．12-27 23:00〜12-28 03:00 は，1 時間だけ入り，起動は 1．
- `Build_OpenSession_RunsToNowOrStopsAtLastSeen`（Theory）: 最後の確認が 90 秒以内（ちょうど 90 秒を含む）なら「いま」まで，91 秒前なら，最後の確認まで．
- `Build_MergedGame_IsCountedAsTheTarget`: 統合元のセッションの時間と起動が，統合先の行に入る．行は 1 つ．統合先が輪になっていても止まらない．
- `Build_ConcurrentGames_AreCountedSeparately`: 同じ 1 時間に 2 本 → 合計 2 時間．
- `Build_ZeroLengthSession_CountsAsALaunchButHasNoRow`（Theory: 終わりが始まりと同じ／終わりが始まりより前＝時計が戻った）: `Launches` は 1，`Games` は空，`Total` は 0．
- `Build_UnknownGame_IsDropped`: 時間にも，起動にも入らない．
- `Build_Ranking_OrdersByTimeThenFirstStartThenId`: 時間が同じ 2 本は，早く始まったほうが上．それも同じなら，ID の小さいほう．
- `Build_Shares_AddUpTo100`: 1 時間ずつの 3 本 → 34，33，33．
- `Build_SeriesIndex_GoesToTheTopGamesOnly`: `seriesCount` が 2 で，3 本 → `[0, 1, null]`．9 本で 7 → 上の 7 本が 0〜6，残りは null．
- `Build_DaysPlayed_CountsDaysPerGameAndOverall`: A が 2 日，B が，そのうちの 1 日と，別の 1 日 → 行は 2 と 2，集計は 3．
- `Build_CountedDays_RunFromTheFirstRecordedDayToToday`（Theory）: いちばん古い日が 12-23・今日が 12-25 → 3．いちばん古い日が null → 0 で，`PerDay` は null．いちばん古い日が 12-28（期間のあと）→ 0．いちばん古い日が 12-01・今日が 12-27 → 7．
- `Build_PerDay_DropsTheFractionOfASecond`: 合計 10 秒，数える日 3 → 3 秒．
- `Build_Times_HaveTheSameOrderAndLengthAsGames`: どの日（今日より先の日も）の `Times` も，`Games` と同じ長さ．
- `Build_DayWithDaylightSavingChange_UsesTheLengthOfThatDay`（Theory）: `TestZones.Minus8WithDst` で，その日の区間いっぱいのセッション．2026-03-02〜03-08 の週の 03-08 → その日の合計が 23 時間．2026-10-26〜11-01 の週の 11-01 → 25 時間．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*PeriodReportBuilderTests"`．Expected: FAIL（型がない）
- [ ] **Step 3: `SessionCounting` を作り，`DayReportBuilder` を，それを使う形に直す** — Run: `--filter-class "*DayReportBuilderTests"` と `--filter-class "*DayReportReaderTests"`．Expected: PASS（テストは変えていない）
- [ ] **Step 4: `PeriodReport.cs` と `PeriodReportBuilder.cs` を実装する**
- [ ] **Step 5: 通ることを確かめる** — `--filter-class "*PeriodReportBuilderTests"` と `--filter-class "*DayRangeTests"` で PASS
- [ ] **Step 6: コミット**（`feat(core): 期間の集計を足す（数え方は，日の集計と同じ部品）`）

---

### Task 4: 読む入口（Core）【重】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Storage/SessionRepository.cs`
- Create: `src/YuukaDev.PlayLedger.Core/Reports/PeriodReportReader.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Reports/PeriodReportReaderTests.cs`（新規），`Storage/SessionRepositoryTests.cs`（足す）

**Interfaces:**
- Consumes: `PeriodReportBuilder.Build`（Task 3），`Period.Dates()`，`DayRange.For`，`DayRange.DateOf`，`SessionRepository.GetOverlapping`，`GameRepository.GetAll`，`PlayLedgerDatabase.Connection`．
- Produces:

```csharp
// SessionRepository に足す
/// <summary>いちばん早く始まったセッションの，始まりの時刻．セッションが 1 つもなければ null．</summary>
public DateTimeOffset? GetEarliestStart();

namespace YuukaDev.PlayLedger.Core.Reports;

public static class PeriodReportReader
{
    /// <summary>期間に重なるセッション，ゲーム，いちばん早い始まりを，1 つの読み取りのトランザクションで読んで，集計する．</summary>
    public static PeriodReport Read(
        PlayLedgerDatabase db, Period period, TimeZoneInfo zone, DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount);
}
```

**決まり**

- 日の区間は，`period.Dates()` の各日を `DayRange.For(日, zone)` にしたもの．「今日」は `DayRange.DateOf(nowUtc, zone)`．記録のいちばん古い日は，`GetEarliestStart()` を `DayRange.DateOf(…, zone)` にしたもの（なければ null）．
- 読むセッションは，`GetOverlapping(最初の日の StartUtc, 最後の日の EndUtc)`．
- 3 つの読み取りを，`db.Connection.BeginTransaction(deferred: true)` の中で行う（同じ時点の内容で集計する．見本は `DayReportReader`）．
- `GetEarliestStart` は，`SELECT MIN(start_utc_ms) FROM sessions`（開いたままのセッションも入る）．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
    // 日の区切りと，記録のいちばん古い日は，渡したタイムゾーンで決まる．数える日は，いちばん古い日から今日まで
    [Fact]
    public void Read_ZoneAheadOfUtc_UsesTheLocalDays()
    {
        using var t = TestDb.Create();
        var game = new GameRepository(t.Db).GetOrCreate(new GameKey(GameKind.Steam, "1"), "A", null, T("10:00:00"));
        var sessions = new SessionRepository(t.Db);
        sessions.Close(sessions.Insert(game.Id, T("16:00:00"), T("16:00:00"), SessionOrigin.Recorded).Id, T("17:00:00"));   // 現地（UTC+9）では 12-23 の 01:00〜02:00

        using var reader = PlayLedgerDatabase.OpenReadOnly(t.Path)!;
        var week = Period.Containing(PeriodUnit.Week, new DateOnly(2026, 12, 23));
        var report = PeriodReportReader.Read(reader, week, Plus9, T("23:00:00").AddDays(4), StalledAfter, seriesCount: 7);       // いまは，現地の 12-27 08:00

        Assert.Equal(TimeSpan.Zero, report.Days[1].Total);              // 12-22 には出ない
        Assert.Equal(TimeSpan.FromHours(1), report.Days[2].Total);      // 12-23
        Assert.Equal(new DateOnly(2026, 12, 27), report.Today);
        Assert.Equal(5, report.CountedDays);                            // 12-23 〜 12-27
    }
```

（`Plus9`，`StalledAfter`，`T` は，`DayReportReaderTests` と同じもの．）同じファイルに，次も書く:

- `Read_ThroughAReadOnlyConnection_ReturnsThePeriod`: 読み取り専用の接続から，合計と行が取れる．
- `Read_NoSessions_HasNoCountedDays`: セッションがなければ，`CountedDays` は 0，`PerDay` は null，`Days` は 7 個．
- `Read_SessionBeforeThePeriod_StillSetsTheFirstRecordedDay`: 期間より前のセッションしかなくても，数える日は 7（期間の全部の日が，いちばん古い日より後）．
- `Read_WhileWriterHasAnUncommittedSession_ShowsOnlyCommittedOnes`（`DayReportReaderTests` の同じ名前のテストと，同じ形）．
- `Read_SeriesCount_IsPassedToTheBuilder`: 3 本で `seriesCount: 2` → 3 本目の `SeriesIndex` が null．

`SessionRepositoryTests` に: `GetEarliestStart_NoSessions_IsNull`／`GetEarliestStart_PicksTheEarliestWhateverTheInsertOrder`（遅い → 早い → 開いたまま，の順に入れて，いちばん早い始まりが返る）．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*PeriodReportReaderTests"`．Expected: FAIL
- [ ] **Step 3: `GetEarliestStart` と `PeriodReportReader` を実装する**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*PeriodReportReaderTests"`，`--filter-class "*SessionRepositoryTests"` で PASS．続けて，Core の全体と，行カバレッジを確かめる（CI の `ci.yml` と同じ指定）:
  `dotnet build PlayLedger.slnx -c Release` → `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests -c Release --no-build --coverlet --coverlet-include "[YuukaDev.PlayLedger.Core]*" --coverlet-threshold 80 --coverlet-threshold-type line`
- [ ] **Step 5: コミット**（`feat(core): 期間の集計を，1 回の読み取りで読む入口を足す`）

---

### Task 5: 週・月の読み元（Viewer）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/DatabaseReportLoader.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Day/DatabaseDayReportSource.cs`
- Create: `src/YuukaDev.PlayLedger.Viewer/Periods/IPeriodReportSource.cs`，`PeriodLoadResult.cs`，`DatabasePeriodReportSource.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/DatabasePeriodReportSourceTests.cs`，`FakePeriodReportSource.cs`（新規）．`TestData.cs`（足す）

**Interfaces:**
- Consumes: `PeriodReportReader.Read`（Task 4），`PlayLedgerDatabase.OpenReadOnly`，`DatabaseVersionMismatchException`，`ReadFailure.Is`／`Describe`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer;

internal enum DatabaseReadStatus { Loaded, NoDatabase, VersionMismatch, Failed }

/// <summary>
/// 呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．読めなかったことは，例外ではなく，結果で返す．
/// ログには，同じ内容の失敗が続く間は最初の 1 回だけ書き，読めるようになったら，そのことを 1 回書く．
/// </summary>
/// <param name="logName">ログの行の頭に付ける名前（<c>error {logName}: …</c>，<c>{logName}: readable again</c>）．</param>
internal sealed class DatabaseReportLoader(string databasePath, string logName, Action<string> log)
{
    /// <returns>読めたら Loaded と，その値．読めなければ，値は null．</returns>
    public (DatabaseReadStatus Status, T? Value) Read<T>(Func<PlayLedgerDatabase, T> read) where T : class;
}

namespace YuukaDev.PlayLedger.Viewer.Periods;

public interface IPeriodReportSource
{
    /// <summary>期間の集計を読む．UI のスレッドの外から呼ばれる．</summary>
    PeriodLoadResult Load(Period period, DateTimeOffset nowUtc);
}

/// <summary>期間を読んだ結果（<c>DayLoadResult</c> と同じ 4 つ）．</summary>
public abstract record PeriodLoadResult
{
    public sealed record Loaded(PeriodReport Report) : PeriodLoadResult;
    public sealed record NoDatabase : PeriodLoadResult;
    public sealed record VersionMismatch : PeriodLoadResult;
    public sealed record Failed : PeriodLoadResult;
}

public sealed class DatabasePeriodReportSource(
    string databasePath, TimeZoneInfo zone, TimeSpan stalledAfter, int seriesCount, Action<string> log) : IPeriodReportSource;
```

テストの補助:

```csharp
// FakePeriodReportSource.cs
public sealed class FakePeriodReportSource : IPeriodReportSource
{
    /// <summary>読むときに呼ぶ関数．何も決めなければ「データベースがない」を返す．</summary>
    public Func<Period, DateTimeOffset, PeriodLoadResult> OnLoad { get; set; } = (_, _) => new PeriodLoadResult.NoDatabase();
    /// <summary>呼ばれた期間と「いま」．呼ばれた順．</summary>
    public List<(Period Period, DateTimeOffset NowUtc)> Calls { get; } = [];
}

// TestData.cs に足す
/// <summary>期間の集計（UTC）．ゲームは，1（A）から 9（I）の 9 本（どれも Steam）．記録のいちばん古い日は 2026-12-01．</summary>
public static PeriodReport PeriodReportOf(Period period, DateTimeOffset nowUtc, int seriesCount, params Session[] sessions);
```

**決まり**

- `DatabaseReportLoader` は，いまの `DatabaseDayReportSource` の，開いて閉じる所と，例外の受け方と，ログの書き方（`LogFailure`，`LogReadableAgain`）を，そのまま移したもの．`DatabaseDayReportSource` は，`new DatabaseReportLoader(databasePath, "day", log)` を持って，結果を `DayLoadResult` に直すだけにする．**日の読み元のログの行（`error day: …`，`day: readable again`）は，変えない．**
- `DatabasePeriodReportSource` のログの名前は `period`．

- [ ] **Step 1: 失敗するテストを書く**

`DatabasePeriodReportSourceTests`（`DatabaseDayReportSourceTests` と同じ形．一時フォルダのデータベースを使う）:

- `Load_NoDatabase_IsNoDatabase`
- `Load_DatabaseWithASession_IsLoadedWithTheReport`: 1 時間のセッション → `Report.Total` が 1 時間．
- `Load_ZoneAheadOfUtc_PutsTheSessionOnTheLocalDay`: UTC+9 を渡すと，12-22 16:00Z のセッションが，12-23 の列に出る（タイムゾーンを渡し忘れると，12-22 に出る）．
- `Load_SeriesCount_IsPassedThrough`: 3 本で 2 を渡す → 3 本目の `SeriesIndex` が null．
- `Load_OtherSchemaVersion_IsVersionMismatchAndLogsIt`: ログの行が `error period:` で始まる．
- `Load_FileThatIsNotADatabase_IsFailedAndLogsItOnce`: 2 回続けて読んでも，ログは 1 行．
- `Load_FailedThenReadable_LogsReadableAgainOnce`: `period: readable again` が 1 行．
- `Load_AfterReturning_DoesNotKeepTheFileOpen`: 読んだあと，ファイルを消せる．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DatabasePeriodReportSourceTests"`．Expected: FAIL
- [ ] **Step 3: `DatabaseReportLoader` を作り，`DatabaseDayReportSource` を，それを使う形に直す** — Run: `--filter-class "*DatabaseDayReportSourceTests"`．Expected: PASS（テストは変えていない）
- [ ] **Step 4: `Periods/` の 3 つと，テストの補助を実装する**
- [ ] **Step 5: 通ることを確かめる** — `--filter-class "*DatabasePeriodReportSourceTests"` で PASS
- [ ] **Step 6: コミット**（`feat(viewer): 週・月の読み元を足す（開いて閉じる所は，日の読み元と同じ部品）`）

---

### Task 6: 積み上げ棒の部品（Viewer）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Charts/HoverToolTip.cs`，`SeriesBrushes.cs`，`StackedBarModel.cs`，`DurationAxis.cs`，`StackedBar.cs`，`SeriesChip.cs`，`StackedBarChart.xaml`，`StackedBarChart.xaml.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Day/TimelineTrack.cs`（ツールチップを `HoverToolTip` に任せる），`Themes/Controls.xaml`（`ColumnButton`）
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/DurationAxisTests.cs`，`StackedBarTests.cs`，`SeriesChipTests.cs`，`StackedBarChartTests.cs`（新規）．`ThemeColorNamesTests.cs`，`ControlsTests.cs`（足す）

**Interfaces:**
- Consumes: `ViewerDefaults.SeriesCount`，テーマの色の名前，`TimelineTrack` のツールチップの作り．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer.Charts;

/// <summary>部品が自分で持つツールチップ（いまの TimelineTrack の，OpenToolTip・HideToolTip・ApplyToolTipLook を移したもの）．</summary>
internal sealed class HoverToolTip(FrameworkElement owner)
{
    /// <summary>テーマから引く色の名前（背景，文字，枠）．</summary>
    public static IReadOnlyList<string> ThemeBrushKeys { get; }
    /// <summary>いま出している文言．出していなければ null（ウィンドウのない部品でも，出すことにした文言は残る）．</summary>
    public string? CurrentText { get; }
    public void Show(string text, Point mouse);
    public void Hide();
    internal void ApplyLook(ToolTip toolTip);
}

/// <summary>色の番号から，テーマの色の名前．</summary>
internal static class SeriesBrushes
{
    /// <summary>色の番号（0 から．<c>ViewerDefaults.SeriesCount</c> で割った余りに収める）の色の名前．null は「その他」（<c>OtherBrush</c>）．</summary>
    public static string KeyOf(int? seriesIndex);
    /// <summary>引きうる名前の全部（<c>Series1Brush</c>〜<c>Series7Brush</c>，<c>OtherBrush</c>）．</summary>
    public static IReadOnlyList<string> AllKeys { get; }
}

/// <param name="SeriesIndex">色の番号（0 から）．null は「その他」の色．</param>
/// <param name="Value">大きさ．0 より大きい．同じ図の中では，同じ単位（週・月の画面は，秒）．</param>
/// <param name="ToolTip">マウスを載せたときの文言．</param>
public sealed record StackedBarSegment(int? SeriesIndex, double Value, string ToolTip);

/// <param name="Label">棒の下に出す名前．</param>
/// <param name="TopText">棒の上に出す数字．出さないなら null．</param>
/// <param name="Segments">区分．下から積む順．棒がなければ空．</param>
/// <param name="Command">列を選んだときの命令．選べない列は null．</param>
public sealed record StackedBarColumn(string Label, string? TopText, IReadOnlyList<StackedBarSegment> Segments, ICommand? Command);

/// <param name="TickLabels">目盛りの値．上の線から順（いちばん上が Maximum）．線は，棒の領域を等分する．</param>
/// <param name="Maximum">図のいちばん上の値．0 より大きい．</param>
public sealed record StackedBarChartModel(IReadOnlyList<string> TickLabels, double Maximum, IReadOnlyList<StackedBarColumn> Columns);

internal static class DurationAxis
{
    /// <summary>いちばん高い棒 <paramref name="max"/> が収まる目盛り．図のいちばん上は，Step × Lines．</summary>
    public static (TimeSpan Step, int Lines) For(TimeSpan max);
}

/// <summary>棒 1 本を描く部品．高さは，自分で決める（合計 ÷ Maximum × PlotHeight）．</summary>
public sealed class StackedBar : FrameworkElement
{
    public IReadOnlyList<StackedBarSegment>? Segments { get; set; }   // 依存関係プロパティ
    public double Maximum { get; set; }                               // 依存関係プロパティ．既定 1
    public double PlotHeight { get; set; }                            // 依存関係プロパティ．既定 150

    internal static IReadOnlyList<string> ThemeBrushKeys { get; }
    internal static double BarHeight(IReadOnlyList<double> values, double maximum, double plotHeight);
    internal static IReadOnlyList<Rect> SegmentRects(IReadOnlyList<double> values, double width, double barHeight);
    internal static int SegmentAt(IReadOnlyList<double> values, double barHeight, double y);
    internal string? CurrentToolTipText { get; }
    internal void UpdateToolTip(Point mouse);
    internal void HideToolTip();
}

/// <summary>色の印（10×10，角丸 2）．</summary>
public sealed class SeriesChip : FrameworkElement
{
    public int? SeriesIndex { get; set; }                             // 依存関係プロパティ．null は「その他」の色
}

/// <summary>積み上げ棒の図．<c>DataContext</c> は <see cref="StackedBarChartModel"/>．</summary>
public partial class StackedBarChart : UserControl
{
    public double PlotHeight { get; set; }      // 依存関係プロパティ．棒の領域の高さ．既定 150
    public double MaxBarWidth { get; set; }     // 依存関係プロパティ．棒の幅の上限．既定 44
}
```

**決まり**

- **`HoverToolTip`**: `TimelineTrack` の internal の入口（`UpdateToolTip`，`HideToolTip`，`ApplyToolTipLook`，`CurrentToolTipText`，`ThemeBrushKeys`）と動きは，変えない（中で `HoverToolTip` を呼ぶだけにする）．`TimelineTrack` の，色の番号から色の名前を作る所も，`SeriesBrushes.KeyOf` を使う（同じ決まりを 2 か所に書かない）．
- **`DurationAxis.For`**: 候補（細かい順）は，1・2・5・10・15・30 分，1・2・3・4・6・8・12・24・48 時間，100・200・500・1000・2000・5000・10000・20000・50000・100000 時間．`Step` は，`ceil(max ÷ 候補) <= 5` になる，いちばん細かい候補．`Lines` は，その `ceil`（1 以上）．`max` が 0 以下なら（1 分，1）．
- **`StackedBar` の高さ**: `BarHeight` は，値の合計が 0 以下なら 0．それ以外は，`合計 ÷ maximum × plotHeight` と，2 の大きいほう．`MeasureOverride` は，幅は渡された幅（無限なら 0），高さは `BarHeight`．
- **区分の場所**（`SegmentRects`．部品の左上が原点）: 下から積む．境目は，値に比例する（下から `barHeight × 累計 ÷ 合計`）．区分の間は 2 空ける（上の区分の，下の端を削る）．削った高さが 2 に満たない区分は，高さ 2 で描く．幅は，部品の幅いっぱい．
- **マウスの下の区分**（`SegmentAt`）: 比例の境目で分けた帯で決める（すき間は，上の区分）．棒の外は −1．
- **描き方**: 部品の全体を透明で塗る（マウスを受ける）．区分は，`SeriesBrushes.KeyOf` の名前を `TryFindResource` で引いた色．いちばん上の区分だけ，上の角を丸める（半径 4．高さや幅が足りなければ，その半分まで）．色が見つからない区分は，描かない．
- **`StackedBarChart` の並べ方**: 左に目盛りの値（幅は，中身に合わせる），右に棒．高さは，上から，余地 20，棒の領域（`PlotHeight`），列の名前の行 20．目盛りの線（`GridBrush`）は，`TickLabels` の数だけ，棒の領域を等分する位置に引き，その左に値（11，`MutedBrush`）を出す．棒の領域の下の端に，軸の線（`AxisBrush`）．列は，同じ幅で横に並べる．列ごとに，`ColumnButton` の見た目の `Button`（`Command` は列の命令．命令が null の列は `IsEnabled` が偽）を置き，その中に，下から，列の名前（11，`MutedBrush`，中央），棒（`StackedBar`．左右に 2 の余白．幅の上限は `MaxBarWidth`．中央），棒のすぐ上に，棒の上の数字（11，`Ink2Brush`．下に 3 の余白）．
- **`ColumnButton`**（`Controls.xaml`）: 背景は透明，枠なし，余白なし，中身は引き伸ばす．`Focusable` は偽（Tab で止まらない．設計書 11 章の 9）．マウスを載せている間は，背景を `NavSelectedBrush` にし，カーソルを手の形にする．使えないとき（`IsEnabled` が偽）は，見た目を変えず，カーソルも変えない．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
// DurationAxisTests
    // 線が 5 本以下になる，いちばん細かい間隔を選ぶ
    [Theory]
    [InlineData("08:30:00", "02:00:00", 5)]
    [InlineData("03:30:00", "01:00:00", 4)]
    [InlineData("05:00:00", "01:00:00", 5)]
    [InlineData("05:00:01", "02:00:00", 3)]
    [InlineData("00:45:00", "00:10:00", 5)]
    [InlineData("00:00:30", "00:01:00", 1)]
    [InlineData("1.02:00:00", "06:00:00", 5)]       // 26 時間（同時に動いたゲームがあると，1 日でも 24 時間を超える）
    [InlineData("2.13:00:00", "1.00:00:00", 3)]     // 61 時間 → 24 時間ごと
    [InlineData("12.12:00:00", "4.04:00:00", 3)]    // 300 時間 → 100 時間ごと
    [InlineData("00:00:00", "00:01:00", 1)]
    public void For_PicksTheFinestStepWithAtMostFiveLines(string max, string step, int lines) =>
        Assert.Equal(
            (TimeSpan.Parse(step, CultureInfo.InvariantCulture), lines),
            DurationAxis.For(TimeSpan.Parse(max, CultureInfo.InvariantCulture)));

// StackedBarTests
    // 区分は，下から積む．高さは値に比例し，区分の間は 2 空ける（上の区分の，下の端を削る）
    [Fact]
    public void SegmentRects_StackFromTheBottomInProportion()
    {
        var barHeight = StackedBar.BarHeight([1, 3], maximum: 8, plotHeight: 160);
        var rects = StackedBar.SegmentRects([1, 3], width: 40, barHeight);

        Assert.Equal(80, barHeight);
        Assert.Equal(new Rect(0, 60, 40, 20), rects[0]);      // 下の区分（下から 20）
        Assert.Equal(new Rect(0, 0, 40, 58), rects[1]);       // 上の区分（すき間 2 の上から，棒のいちばん上まで）
    }

    // どんなに小さい区分も，高さ 2 は描く．値のない棒は，高さ 0 で，区分もない
    [Fact]
    public void SegmentRects_TinySegment_IsAtLeast2High()
    {
        var barHeight = StackedBar.BarHeight([1000, 1], maximum: 2000, plotHeight: 100);

        Assert.True(StackedBar.SegmentRects([1000, 1], width: 40, barHeight)[1].Height >= 2);
        Assert.Equal(2, StackedBar.BarHeight([1], maximum: 100000, plotHeight: 100));
        Assert.Equal(0, StackedBar.BarHeight([], maximum: 2000, plotHeight: 100));
        Assert.Empty(StackedBar.SegmentRects([], width: 40, barHeight: 0));
    }

    // マウスの下の区分．すき間は，上の区分に入る．棒の外は −1
    [Theory]
    [InlineData(79, 0)]
    [InlineData(61, 0)]
    [InlineData(59, 1)]
    [InlineData(0, 1)]
    [InlineData(-1, -1)]
    [InlineData(81, -1)]
    public void SegmentAt_FindsTheSliceUnderThePoint(double y, int expected) =>
        Assert.Equal(expected, StackedBar.SegmentAt([1, 3], barHeight: 80, y));
```

同じ形で，次も書く:

- `StackedBarTests`: `Measure_Height_IsTheBarHeight`（並べたあとの `ActualHeight` が 80）／`Render_PaintsEachSegmentInItsThemeColor`（`TimelineTrackTests` の `Render` と `PixelAt` と同じやり方で，下の区分の中の点が，その番号の系列の色，番号が null の区分が `OtherBrush` の色）／`Render_AfterTheThemeIsReplaced_PaintsInTheNewColors`（色の辞書を替えて描き直すと，新しいテーマの色）／`UpdateToolTip_OverASegment_ShowsItsText`／`UpdateToolTip_OutsideTheBar_HidesIt`／`Segments_ReplacedWhileTheToolTipIsShown_UpdatesTheText`．
- `SeriesChipTests`: `Measure_Is10By10`／`Render_PaintsTheSeriesColor`（番号 2 → `Series3Brush`）／`Render_NullIndex_PaintsTheOtherColor`．
- `StackedBarChartTests`（`Sta.Run` の中で，テーマを入れたウィンドウに載せて並べる．`BindingErrorWatch` で，結び付けの失敗がないこと）:
  - `Layout_Columns_HaveTheSameWidthAndOneBarEach`
  - `Layout_Bars_StandOnTheSameBaselineAndTheTallestIsAsHighAsItsShareOfThePlot`（合計が `Maximum` の半分の棒は，高さが `PlotHeight` の半分）
  - `Layout_TopText_SitsRightAboveItsBar`／`Layout_ColumnWithoutTopText_ShowsNone`
  - `Layout_TickLabels_AreOnePerLineFromTheTop`（値の数だけ線があり，上から順）
  - `Layout_SevenColumnsInAWideChart_CapsTheBarWidthAt44`
  - `Layout_31Columns_FitEveryLabelInItsColumn`（幅 640 で，31 列．どの列の名前も，列の幅に収まる）
  - `Click_ColumnWithACommand_RunsIt`（`VisualTree.Click`）／`Column_WithoutACommand_IsDisabled`／`Columns_AreNotFocusable`
- `ThemeColorNamesTests` に: `ChartParts_EveryThemeName_IsABrushInEveryTheme`（`StackedBar.ThemeBrushKeys`，`SeriesBrushes.AllKeys`，`HoverToolTip.ThemeBrushKeys` が，全部のテーマにある）．
- `ControlsTests` に: `Load_HasTheStyleForTheTarget` の一覧に，`ColumnButton`（`Button`）を足す．`ColumnButton_IsNotFocusableAndHasNoBorder`．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DurationAxisTests"`．Expected: FAIL
- [ ] **Step 3: `HoverToolTip` を作り，`TimelineTrack` を，それを使う形に直す** — Run: `--filter-class "*TimelineTrackTests"` と `--filter-class "*DayViewTests"`．Expected: PASS（テストは変えていない）
- [ ] **Step 4: 残りの部品と，`ColumnButton` を実装する**
- [ ] **Step 5: 通ることを確かめる** — `--filter-class "*DurationAxisTests"`，`"*StackedBarTests"`，`"*SeriesChipTests"`，`"*StackedBarChartTests"`，`"*ThemeColorNamesTests"`，`"*ControlsTests"` で PASS
- [ ] **Step 6: コミット**（`feat(viewer): 積み上げ棒の部品を足す`）

---

### Task 7: 「週・月」の画面の裏側（Viewer）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Periods/PeriodViewState.cs`，`PeriodRows.cs`，`PeriodChart.cs`，`PeriodViewModel.cs`，`src/YuukaDev.PlayLedger.Viewer/GameTag.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/ViewerDefaults.cs`，`Day/DayViewModel.cs`（`TagOf` を `GameTag.Of` に替える）
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/PeriodChartTests.cs`，`PeriodViewModelTests.cs`（新規）．`ViewerDefaultsTests.cs`（足す）

**Interfaces:**
- Consumes: `IPeriodReportSource`，`PeriodLoadResult`，`FakePeriodReportSource`，`TestData.PeriodReportOf`（Task 5），`Period`，`PeriodReport`（Task 2，3），`DisplayFormat.WeekRange`／`Month`／`DayWithWeekday`／`DayNumber`（Task 1），`StackedBarChartModel`，`StackedBarColumn`，`StackedBarSegment`，`DurationAxis.For`（Task 6），`ObservableObject`，`RelayCommand`，`IRefreshable`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer;

// ViewerDefaults に足す
/// <summary>週・月の画面が，今日を含む期間を読み直す間隔．</summary>
public static TimeSpan PeriodRefreshInterval { get; } = TimeSpan.FromSeconds(60);

/// <summary>名前の横に出す札．Steam は「Steam」，エミュレータは機種，フォルダ置きは null（いまの DayViewModel.TagOf を移したもの）．</summary>
internal static class GameTag
{
    public static string? Of(Game game, Localizer text);
}

namespace YuukaDev.PlayLedger.Viewer.Periods;

/// <summary>作り直すときに，次の画面へ渡す状態．</summary>
public sealed record PeriodViewState(PeriodUnit Unit, DateOnly Anchor, bool IsFollowingToday);

/// <summary>表の 1 行．</summary>
public sealed record PeriodGameRowViewModel(
    string Name, string? Tag, int? SeriesIndex, string TimeText, string ShareText, string LaunchesText, string DaysPlayedText);

/// <summary>凡例の 1 つ．</summary>
public sealed record PeriodLegendItem(int? SeriesIndex, string Name);

/// <summary>集計から，図と凡例を作る（入力と結果だけ）．</summary>
internal static class PeriodChart
{
    /// <param name="commandOf">その日の列を選んだときの命令を作る関数（今日より先の日には，呼ばない）．</param>
    public static StackedBarChartModel Build(PeriodReport report, DisplayFormat format, Localizer text, Func<DateOnly, ICommand> commandOf);
    public static IReadOnlyList<PeriodLegendItem> Legend(PeriodReport report, Localizer text);
}

public sealed class PeriodViewModel : ObservableObject, IRefreshable
{
    /// <param name="openDay">日の棒を選んだときに呼ぶ（その日の「日」の画面へ移る頼み）．</param>
    /// <param name="initial">作り直す前の状態．null なら，週で，今日を見て，追いかける．</param>
    public PeriodViewModel(
        IPeriodReportSource source, DisplayFormat format, Localizer text, TimeProvider time, TimeZoneInfo zone,
        Action<DateOnly> openDay, PeriodViewState? initial = null);

    public PeriodUnit Unit { get; }
    public DateOnly Anchor { get; }                 // 基準の日
    public bool IsFollowingToday { get; }
    public Period Period { get; }                   // Period.Containing(Unit, Anchor)
    public PeriodViewState State { get; }

    public bool IsWeek { get; }
    public bool IsMonth { get; }
    public string PeriodText { get; }               // 「2026-12-21（月）〜 12-27（日）」「2026 年 12 月」
    public string PreviousToolTip { get; }          // 「前の週」「前の月」
    public string NextToolTip { get; }
    public string CurrentText { get; }              // 「今週」「今月」
    public string TotalText { get; }
    public string PerDayText { get; }
    public string DaysPlayedText { get; }
    public string LaunchesText { get; }
    public IReadOnlyList<PeriodLegendItem> Legend { get; }
    public StackedBarChartModel? Chart { get; }     // 読めた集計を出している間だけ．それ以外は null
    public IReadOnlyList<PeriodGameRowViewModel> Games { get; }
    public string? Message { get; }

    public RelayCommand WeekCommand { get; }
    public RelayCommand MonthCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }        // 今日を含む期間を見ている間は，実行できない
    public RelayCommand CurrentCommand { get; }

    public Task SelectUnitAsync(PeriodUnit unit);
    public Task GoPreviousAsync();
    public Task GoNextAsync();
    public Task GoCurrentAsync();
    public Task RefreshAsync();
    public Task TickAsync();
    public Task ActivatedAsync();
}
```

**決まり（設計書 5.2，5.4，5.6，9 章）**

- **最初の状態**: `initial` が「追いかけていない」で，基準の日が今日以前なら，そのまま引き継ぐ．それ以外は，単位だけを引き継いで（`initial` が null なら週），基準の日は今日，追いかける．作るときは，何も読まない．
- **動かす**: 「◀」「▶」は，`Period.Shift` で基準の日を 1 つ動かす．動かした先の期間が今日を含むなら，基準の日を今日にして，追いかける．含まなければ，追いかけない．`GoNextAsync` は，見ている期間の最後の日が今日以後なら，何もしない．`GoCurrentAsync` は，基準の日を今日にして，追いかける．`SelectUnitAsync` は，単位だけを替える（基準の日も，追いかけているかも，変えない．同じ単位なら，何もしない）．どれも，動かしたあと `RefreshAsync` を呼ぶ．
- 「▶」が使えるかどうかが変わりうるとき（単位か基準の日が変わったとき．5 秒ごとの知らせで，今日が変わっていたとき）は，`NextCommand.RaiseCanExecuteChanged()` を呼ぶ（呼ばないと，ボタンが前の状態のまま残る）．
- **読み直し**（`RefreshAsync`）: 読んでいる途中なら，新しく読み始めない．単位と基準の日を覚えて，`Task.Run` で `source.Load(期間, いま)` を呼ぶ．戻ったとき，単位と基準の日が変わっていたら，その結果は出さずに，いまの期間を読み直す（`DayViewModel.RefreshAsync` と同じ形）．
- **5 秒ごとの知らせ**（`TickAsync`）: 追いかけていて，今日が基準の日と違えば，基準の日を今日にして，読み直す．そうでなければ，見ている期間が今日を含み，前に読み始めてから `ViewerDefaults.PeriodRefreshInterval` 以上たっていれば，読み直す．どちらでもなければ，何もしない（読まない）．
- **`ActivatedAsync`** は，どの期間でも，読み直す．
- **読んだ結果**:

  | 結果 | 出すもの |
  |---|---|
  | `Loaded` | 数字，凡例，図，行．知らせは，`Games` が空で `Launches` が 0 なら `viewer.period.no_sessions`，それ以外は null |
  | `Failed` で，同じ期間の集計を出している | 内容は残す．知らせは `viewer.day.read_failed` |
  | `Failed`（それ以外） | 何も出さない．知らせは `viewer.day.cannot_open` |
  | `NoDatabase` | 何も出さない．知らせは `viewer.day.no_database` |
  | `VersionMismatch` | 何も出さない．知らせは `viewer.day.version_mismatch` |

  「何も出さない」は，合計「0 分」，1 日あたりと遊んだ日「—」，起動「0 回」，凡例と行は空，`Chart` は null．作った直後も，この形（知らせは null）．
- **数字**: 合計は `DurationLong`．1 日あたりは，`PerDay` があれば `DurationLong`，なければ「—」．遊んだ日は，`CountedDays` が 0 なら「—」，それ以外は `viewer.period.days_of`（遊んだ日，数える日）．起動は `viewer.day.launch_count`．「—」は，どの言語でも同じなので，文言のファイルには置かない．
- **行**: 名前，`GameTag.Of`，`SeriesIndex`，時間（`DurationShort`），割合（`Percent`），起動（`viewer.day.launch_count`），遊んだ日（`viewer.period.day_count`）．
- **図**（`PeriodChart.Build`）:
  - 列は，`report.Days` の 1 日に 1 つ．名前は，週なら `DayWithWeekday`，月なら `DayNumber`．
  - 棒の上の数字は，週だけ．今日より先の日は null，それ以外は，その日の合計の `DurationShort`（0 の日は「0:00」）．月は，どの日も null．
  - 区分は，下から，色を持つゲームを順位の順に（その日の時間が 0 のゲームは入れない）．色を持たないゲームの，その日の時間の足し算が 0 より大きければ，最後に「その他」（`SeriesIndex` は null）を 1 つ．`Value` は秒．
  - 文言は `viewer.period.segment`（`format.Date(その日)`，その日の合計の `DurationShort`，名前，その区分の時間の `DurationShort`）．「その他」の名前は `viewer.period.other`．
  - 命令は，今日より先の日は null．それ以外は `commandOf(日)`．`PeriodViewModel` は，`openDay(日)` を呼ぶ `RelayCommand` を渡す．
  - 目盛り: いちばん高い日の合計を `DurationAxis.For` に渡す．`Maximum` は `Step × Lines` の秒．`TickLabels` は，上から `Step × Lines`，…，`Step × 1` の `DurationShort`．どの日も 0 なら，`TickLabels` は空で，`Maximum` は 1．
- **凡例**（`PeriodChart.Legend`）: 色を持つゲームを順位の順に．色を持たないゲームが 1 本でもあれば，最後に「その他」．
- 文言の引き方は，`_text["キー"]`，`text["キー"]`，`Format("キー", …)` の形にする（`TextKeysTests` が，キーが日本語にあることを確かめる）．単位で文言を切り替える所も，`Unit == PeriodUnit.Week ? _text["viewer.period.current.week"] : _text["viewer.period.current.month"]` のように，キーを添字に直接書く．

- [ ] **Step 1: 失敗するテストを書く**

```csharp
// PeriodChartTests（using static TestData）
    // 列は 1 日に 1 つ．区分は，順位の順に下から積み，色を持たないゲームは「その他」にまとめて，いちばん上
    [Fact]
    public void Build_Week_MakesOneColumnPerDayWithTheSegmentsInRankOrderAndOtherOnTop()
    {
        var week = Period.Containing(PeriodUnit.Week, Dec22);       // 12-21（月）〜 12-27（日）．いまは 12-22 の 23:00
        var report = PeriodReportOf(week, Now, seriesCount: 2,
            Closed(1, 1, At("10:00:00"), At("13:00:00")), Closed(2, 2, At("14:00:00"), At("16:00:00")), Closed(3, 3, At("17:00:00"), At("18:00:00")));
        var text = Localizer.Load(Languages.Japanese);
        var opened = new List<DateOnly>();

        var chart = PeriodChart.Build(report, new DisplayFormat(text), text, date => new RelayCommand(() => opened.Add(date)));

        Assert.Equal(["6:00", "4:00", "2:00"], chart.TickLabels);
        Assert.Equal(21600, chart.Maximum);
        Assert.Equal(["21（月）", "22（火）", "23（水）", "24（木）", "25（金）", "26（土）", "27（日）"], chart.Columns.Select(column => column.Label));

        var tuesday = chart.Columns[1];
        Assert.Equal("6:00", tuesday.TopText);
        Assert.Equal(new (int?, double)[] { (0, 10800), (1, 7200), (null, 3600) }, tuesday.Segments.Select(segment => (segment.SeriesIndex, segment.Value)));
        Assert.Equal("2026-12-22（火）  合計 6:00\nA  3:00", tuesday.Segments[0].ToolTip);
        Assert.Equal("2026-12-22（火）  合計 6:00\nその他  1:00", tuesday.Segments[2].ToolTip);

        Assert.Equal("0:00", chart.Columns[0].TopText);             // 時間が 0 の日: 棒はないが，選べる
        Assert.Empty(chart.Columns[0].Segments);
        chart.Columns[0].Command!.Execute(null);
        Assert.Equal([new DateOnly(2026, 12, 21)], opened);

        Assert.Null(chart.Columns[2].TopText);                      // 今日より先の日: 数字も棒もなく，選べない
        Assert.Null(chart.Columns[2].Command);
    }

// PeriodViewModelTests（using static TestData）
    private sealed record Harness(PeriodViewModel ViewModel, FakePeriodReportSource Source, FakeTimeProvider Clock, List<DateOnly> Opened);

    /// <summary>画面の裏側を作る．日本語，UTC，時計は 2026-12-22（火）の 23:00．読み元は，頼まれた期間の集計（色は 7 つ）を返す．</summary>
    private static Harness Make(PeriodViewState? initial = null, params Session[] sessions)
    {
        var clock = new FakeTimeProvider(Now);
        var source = new FakePeriodReportSource
        {
            OnLoad = (period, nowUtc) => new PeriodLoadResult.Loaded(PeriodReportOf(period, nowUtc, ViewerDefaults.SeriesCount, sessions)),
        };
        var opened = new List<DateOnly>();
        var text = Localizer.Load(Languages.Japanese);
        return new Harness(
            new PeriodViewModel(source, new DisplayFormat(text), text, clock, TimeZoneInfo.Utc, opened.Add, initial), source, clock, opened);
    }

    // 読めたら，期間の名前，上の数字，凡例，行を出す
    [Fact]
    public async Task RefreshAsync_Loaded_ShowsTheNumbersTheLegendAndTheRows()
    {
        var x = Make(null,
            Closed(1, 1, At("10:00:00"), At("13:00:00")), Closed(2, 2, At("14:00:00"), At("15:00:00")), Closed(3, 1, At("20:00:00"), At("20:30:00")));

        await x.ViewModel.RefreshAsync();

        Assert.Equal("2026-12-21（月）〜 12-27（日）", x.ViewModel.PeriodText);
        Assert.Equal("4 時間 30 分", x.ViewModel.TotalText);
        Assert.Equal("2 時間 15 分", x.ViewModel.PerDayText);              // 数える日は，12-21 と 12-22 の 2 日
        Assert.Equal("1 / 2 日", x.ViewModel.DaysPlayedText);
        Assert.Equal("3 回", x.ViewModel.LaunchesText);
        Assert.Equal(new (int?, string)[] { (0, "A"), (1, "B") }, x.ViewModel.Legend.Select(item => (item.SeriesIndex, item.Name)));
        Assert.Equal(
            [
                new PeriodGameRowViewModel("A", "Steam", 0, "3:30", "78%", "2 回", "1 日"),
                new PeriodGameRowViewModel("B", "Steam", 1, "1:00", "22%", "1 回", "1 日"),
            ],
            x.ViewModel.Games);
        Assert.Null(x.ViewModel.Message);
        Assert.Equal(7, x.ViewModel.Chart!.Columns.Count);
    }

    // 月 → 週 → 月と切り替えても，基準の日は変わらず，同じ月に戻る
    [Fact]
    public async Task SelectUnitAsync_BackAndForth_KeepsTheAnchor()
    {
        var x = Make();
        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);
        await x.ViewModel.GoPreviousAsync();                        // 11 月．基準の日は 11-22

        await x.ViewModel.SelectUnitAsync(PeriodUnit.Week);
        await x.ViewModel.SelectUnitAsync(PeriodUnit.Month);

        Assert.Equal(new DateOnly(2026, 11, 22), x.ViewModel.Anchor);
        Assert.Equal("2026 年 11 月", x.ViewModel.PeriodText);
        Assert.False(x.ViewModel.IsFollowingToday);
    }

    // 今日を含む期間より先へは，進めない．前の期間から進んで，今日を含む期間に着いたら，基準の日は今日に戻り，また追いかける
    [Fact]
    public async Task GoNextAsync_StopsAtThePeriodThatContainsToday()
    {
        var x = Make();
        Assert.False(x.ViewModel.NextCommand.CanExecute(null));

        await x.ViewModel.GoPreviousAsync();                        // 12-14 〜 12-20．基準の日は 12-15
        Assert.True(x.ViewModel.NextCommand.CanExecute(null));
        Assert.Equal((new DateOnly(2026, 12, 15), false), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));

        await x.ViewModel.GoNextAsync();
        Assert.Equal((Dec22, true), (x.ViewModel.Anchor, x.ViewModel.IsFollowingToday));

        await x.ViewModel.GoNextAsync();                            // これ以上は進まない
        Assert.Equal(Dec22, x.ViewModel.Anchor);
    }

    // 今日を含む期間は，60 秒ごとに読み直す（5 秒ごとの知らせでは，60 秒たつまで読まない）．今日を含まない期間は，定期的には読まない
    [Fact]
    public async Task TickAsync_ReadsAgainOnlyAfter60SecondsAndOnlyForThePeriodWithToday()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromSeconds(55));
        await x.ViewModel.TickAsync();
        Assert.Single(x.Source.Calls);                              // まだ 60 秒たっていない

        x.Clock.Advance(TimeSpan.FromSeconds(5));
        await x.ViewModel.TickAsync();
        Assert.Equal(2, x.Source.Calls.Count);

        await x.ViewModel.GoPreviousAsync();                        // 今日を含まない週
        var calls = x.Source.Calls.Count;
        x.Clock.Advance(TimeSpan.FromMinutes(5));
        await x.ViewModel.TickAsync();
        Assert.Equal(calls, x.Source.Calls.Count);
    }

    // 今日を追いかけている間に日付が変わったら，基準の日も新しい今日になり，週が替われば，新しい週を読む
    [Fact]
    public async Task TickAsync_WhenTheDateChangesWhileFollowing_MovesToTheNewWeek()
    {
        var x = Make();
        await x.ViewModel.RefreshAsync();

        x.Clock.Advance(TimeSpan.FromDays(6));                      // 12-28（月）の 23:00．次の週
        await x.ViewModel.TickAsync();

        Assert.Equal(new DateOnly(2026, 12, 28), x.ViewModel.Anchor);
        Assert.Equal("2026-12-28（月）〜 2027-01-03（日）", x.ViewModel.PeriodText);
        Assert.Equal(new DateOnly(2026, 12, 28), x.Source.Calls[^1].Period.First);
    }
```

同じ形で，次も書く:

- `PeriodChartTests`: `Build_Month_HasPlainDayNumbersAndNoTopText`（12 月 → 31 列，名前は「1」〜「31」，`TopText` は全部 null）／`Build_NoTimeAtAll_HasNoTickLabels`（`TickLabels` が空，`Maximum` が 1）／`Build_GameWithNoTimeOnTheDay_HasNoSegment`／`Legend_ColoredGamesInRankOrderThenOther`（9 本 → 7 本と「その他」．7 本以下なら「その他」はない）．
- `PeriodViewModelTests`:
  - 最初の状態: `Constructor_StartsOnThisWeekAndFollowsToday`／`Constructor_InitialStateOnAPastPeriod_KeepsIt`／`Constructor_InitialStateFollowing_KeepsOnlyTheUnit`（月で追いかけていた → 月で，基準の日は今日）／`Constructor_InitialAnchorAfterToday_StartsOnToday`／`Constructor_ReadsNothing`．
  - 動かす: `GoPreviousAsync_Month_FallsBackToTheLastDay`（時計を 2026-03-31 にして，月で前へ → 基準の日が 02-28）／`GoCurrentAsync_ReturnsToTodayAndFollows`／`SelectUnitAsync_SameUnit_DoesNothing`（読まない）／`SelectUnitAsync_ChangesTheTextsAndRaisesNotifications`（`IsWeek`，`IsMonth`，`PeriodText`，`CurrentText`，`PreviousToolTip`，`NextToolTip` の変更の通知が出る．「今月」「前の月」になる）／`WeekCommand`，`MonthCommand`，`PreviousCommand`，`NextCommand`，`CurrentCommand` が，同じ動きをする（1 つのテストで，順に実行して確かめる）／`GoPreviousAsync_RaisesCanExecuteChangedOfTheNextCommand`／`TickAsync_WhenTodayLeavesTheViewedPeriod_EnablesNext`（最初の状態を「月，基準の日 12-15，追いかけない」にして，時計を 2027-01-01 に進めて知らせ → 「▶」が実行できるようになり，`CanExecuteChanged` が出る．読み元は呼ばれない）．
  - 知らせ: `RefreshAsync_NoRecords_ShowsTheNoSessionsMessageAndStillTheColumns`（知らせが出て，`Chart` の列は 7 つ）／`RefreshAsync_OnlyAZeroLengthSession_ShowsNoMessage`（起動「1 回」）／`RefreshAsync_BeforeTheFirstRecordedDay_ShowsDashes`（2026-11 の週 → 1 日あたりと遊んだ日が「—」）／`RefreshAsync_NoDatabase_ShowsTheNoDatabaseMessage`／`RefreshAsync_VersionMismatch_ShowsTheVersionMessage`／`RefreshAsync_FailedFirst_ShowsCannotOpen`／`RefreshAsync_FailedAfterLoaded_KeepsTheContentAndSaysSo`／`RefreshAsync_FailedOnAnotherPeriod_ClearsTheContent`．
  - 行: `RefreshAsync_MoreThanSevenGames_GivesTheRestNoSeriesIndex`（9 本 → 8，9 行目の `SeriesIndex` が null．凡例の最後が「その他」）．
  - 棒を選ぶ: `Column_Selected_AsksToOpenThatDay`（`Chart.Columns[0].Command` を実行 → `Opened` が 12-21）．
  - 読み直し: `TickAsync_WhenTheDateChangesWithinTheWeek_EnablesTheColumnOfTheNewToday`（時計を 1 日進めて知らせ → 基準の日は 12-23 になり，読み直して，12-23 の列に命令が付く）／`TickAsync_WhenTheDateChangesWhileOnAPastPeriod_Stays`／`TickAsync_NotFollowingButThePeriodContainsToday_StillReadsEvery60Seconds`（週で前へ戻ってから，月に切り替える → 12 月を見ていて，追いかけていない．60 秒後の知らせで読む．日付が変わっても，基準の日は変わらない）／`ActivatedAsync_OnAPastPeriod_Reads`／`TickAsync_WhileALoadIsRunning_DoesNotStartAnother`．
  - 競合: `RefreshAsync_WhenThePeriodChangesWhileLoading_ShowsOnlyTheNewPeriod`（読み元の中で読みを待たせ，その間に `GoPreviousAsync` を呼んでから放す．読み元は，今週，前の週の順に呼ばれ，出ている期間の名前は前の週．待たせ方は，`DayViewModelTests` の `Gate` と同じ）／`RefreshAsync_SourceThrows_ThrowsAndCanRefreshAgain`．
- `ViewerDefaultsTests` に: `PeriodRefreshInterval_Is60Seconds`．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*PeriodViewModelTests"`．Expected: FAIL
- [ ] **Step 3: `GameTag` を作って `DayViewModel` から使い，`ViewerDefaults.PeriodRefreshInterval`，`PeriodViewState`，`PeriodRows`，`PeriodChart`，`PeriodViewModel` を実装する**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*PeriodChartTests"`，`"*PeriodViewModelTests"`，`"*DayViewModelTests"`，`"*ViewerDefaultsTests"`，`"*TextKeysTests"` で PASS
- [ ] **Step 5: コミット**（`feat(viewer): 「週・月」の画面の裏側を足す`）

---

### Task 8: 「週・月」の画面の見た目（Viewer）【軽】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Themes/ReportStyles.xaml`，`Periods/PeriodView.xaml`，`Periods/PeriodView.xaml.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Day/DayView.xaml`（移したスタイルを消して，`ReportStyles.xaml` を取り込む）
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/PeriodViewTests.cs`（新規）

**Interfaces:**
- Consumes: `PeriodViewModel` の公開メンバー（Task 7），`StackedBarChart`，`SeriesChip`（Task 6），`Controls.xaml` の `BarButton`，`ChoiceButton`，Task 1 のキー．
- Produces: `PeriodView`（`UserControl`．`DataContext` は `PeriodViewModel`）．`Themes/ReportStyles.xaml` の `MutedText`，`HeaderText`，`CaptionText`，`TagText`，`GameNameText`，`MessageTextStyle`，ツールチップの見た目（名前と中身は，いまの `DayView.xaml` のまま）．

**決まり（設計書 5.2，5.8）**

- `ReportStyles.xaml` へ移すのは，上の 7 つだけ．`DayView.xaml` には，`TickText`，`SessionEndText`，`BooleanToVisibility` を残す．日の画面の見た目は変えない（`DayViewTests` が，そのまま通る）．
- 画面の外側は，`DayView.xaml` と同じ（縦にスクロールする．中身の余白は `20,16,20,20`．数字は桁をそろえる）．上から，
  1. **操作の行**: 「週」「月」（`RadioButton`．`ChoiceButton` の見た目．`Command` は `WeekCommand`／`MonthCommand`，`IsChecked` は `IsWeek`／`IsMonth` を `Mode=OneWay` で．見本は `Settings/DisplaySectionView.xaml`）．8 空けて，「◀」（`BarButton`．`PreviousCommand`．ツールチップは `PreviousToolTip`），期間の名前（16，太め），「▶」（`NextCommand`．`NextToolTip`），8 空けて，`CurrentText` のボタン（`CurrentCommand`）．
  2. **数字の行**: 4 つの組（ラベル 12 の下に数字）を，下の端をそろえて，28 ずつ空けて並べる．合計（34，太字），1 日あたり，遊んだ日，起動（18，太め）．ラベルは `viewer.period.total`，`viewer.period.per_day`，`viewer.period.days_played`，`viewer.day.launches`．
  3. **知らせ**（あるときだけ）．
  4. **図の部分**（`Chart` が null なら，まるごと出さない）: 説明（`viewer.period.chart_caption`．12，補助の色），凡例（色の印と名前を，12 ずつ空けて並べ，入りきらなければ折り返す．名前は 12，`Ink2Brush`），図（`StackedBarChart`．`DataContext` は `Chart`．`PlotHeight` は 150，`MaxBarWidth` は 44）．
  5. **表**（行がなければ，見出しも出さない）: 列は，名前（中身に合わせて広がる．下限 190），時間 64，割合 56，起動 72，遊んだ日 72．見出しは `viewer.day.column.game`／`time`／`share`，`viewer.day.launches`，`viewer.period.days_played`．行は，色の印（`SeriesChip`．右に 6 空ける），名前（`GameNameText`．360 まで），札（`TagText`），数字は右寄せ．行の間は 10．
- 出す・出さないの切り替え（知らせ，図の部分，表の見出し）は，`DataTrigger` で行う（`Message` が null，`Chart` が null，`Games.Count` が 0）．変換器（`IValueConverter`）は足さない．
- コードビハインド（`PeriodView.xaml.cs`）は，`InitializeComponent()` だけ．

- [ ] **Step 1: `ReportStyles.xaml` を作り，`DayView.xaml` を直す** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DayViewTests"`．Expected: PASS（テストは変えていない）
- [ ] **Step 2: `PeriodView.xaml` を作る**
- [ ] **Step 3: テストを書く**（`PeriodViewTests`．`DayViewTests.BuildAll` と同じ形の補助で，読み終えた裏側から画面を作って，960×700 に並べる．`BindingErrorWatch` で，結び付けの失敗がないことを確かめる）

  - `Layout_WithAWeek_ShowsTheNumbersTheLegendTheBarsAndTheRows`: 4 つの数字の文字が出ている．凡例の印の数が，凡例の数と合う．`StackedBar` が 7 つ．表の行の数が合う．
  - `Layout_WithNoDatabase_ShowsTheMessageAndNeitherTheChartNorTheTable`
  - `Layout_WithNoRecords_ShowsTheMessageAndTheEmptyColumnsButNoTableHeader`
  - `Layout_Buttons_AreBoundToTheCommands`（5 つ）／`Layout_UnitButtons_ShowWhichUnitIsSelected`（月に切り替えると，「月」が選ばれた状態になる）
  - `Layout_WithNineGames_GivesTheLastTwoRowsTheOtherChip`（8，9 行目の印の `SeriesIndex` が null）
  - `Layout_WithAVeryLongName_TrimsTheNameAt360AndKeepsTheNumbersInTheirColumns`
  - `Layout_Month_At860WindowWidth_FitsAll31Columns`（画面の幅を 728（ウィンドウの最小の幅 860 から，ナビの 132 を引いた幅）にして，31 個の `StackedBar` の幅が，どれも 4 以上）
  - `Click_OnADayColumn_AsksToOpenThatDay`（列のボタンを `VisualTree.Click` → 裏側に渡した `openDay` が，その日で呼ばれる）

- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*PeriodViewTests"`，`"*ThemeColorNamesTests"`，`"*TextKeysTests"` で PASS
- [ ] **Step 5: コミット**（`feat(viewer): 「週・月」の画面の見た目を足す`）

---

### Task 9: 画面から画面へ移る口と，枠の配線（Viewer）【重】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/Day/DayViewModel.cs`，`ViewerComposer.cs`，`MainWindow.xaml`，`App.xaml.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/DayViewModelTests.cs`，`ViewerComposerTests.cs`，`MainWindowTests.cs`（足す・直す）

**Interfaces:**
- Consumes: `PeriodViewModel`，`PeriodViewState`（Task 7），`PeriodView`（Task 8），`IPeriodReportSource`，`DatabasePeriodReportSource`，`FakePeriodReportSource`（Task 5），`ShellViewModel.Screens`／`Selected`．
- Produces:

```csharp
// DayViewModel に足す
/// <summary>
/// ほかの画面から，日を指して開く入口．その日を見せる．今日なら，今日を追いかける．今日より先を指されたら，今日にする．
/// ここでは読まない（枠が，この画面を選んだときの読み直しで読む）．
/// </summary>
public void Show(DateOnly date);

// ViewerComposer: コンストラクターの daySource の次に，引数を足す
public ViewerComposer(
    ResourceDictionary resources, Action<Localizer> setCurrentText, IDayReportSource daySource, IPeriodReportSource periodSource,
    IDisplaySettingsStore store, /* 以下は，いまのまま */ …);
```

**決まり（設計書 5.1，5.4，5.7）**

- ナビの並びは，上から「日」，「週・月」（`viewer.nav.period`），「設定」（年間ハイライトは，計画 2e で，「設定」の前に入れる）．
- `ViewerComposer` は，週・月の画面の裏側を作るとき，「日を開く」頼みの受け口（自分の private なメソッド）を渡す．受け口は，**いま並べている**日の画面の `Show(日)` を呼び，枠の選択を，日の画面の項目にする（画面の裏側どうしは，互いを知らない）．
- 作り直し（言語，テーマ）で，週・月の画面の `State`（単位，基準の日，追いかけているか）を，新しい裏側へ渡す．
- `MainWindow.xaml` に，`PeriodViewModel` の `DataTemplate`（`x:Shared="False"`）を足す．
- `App.xaml.cs` は，`new DatabasePeriodReportSource(databasePath, zone, TrackerOptions.Default.SleepGap, ViewerDefaults.SeriesCount, log.Write)` を渡す．

- [ ] **Step 1: 失敗するテストを書く**

`ViewerComposerTests` の補助を直す: `Compose`，`Make`，`Open` に，時計（`TimeProvider`．既定は，いまと同じ `TimeProvider.System`）と，週・月の読み元（`FakePeriodReportSource`．既定は，何も決めていないもの）を渡せるようにする．画面を，位置の数字で指している所（`Screens[0]`，`Screens[1]`，`SelectedIndex` の 1，`Open(screenIndex: …)`）は，型で引く形に替える（計画 2e で，また 1 つ増えるため）:

```csharp
    /// <summary>並んでいる画面のうち，その型の裏側．</summary>
    private static T ScreenOf<T>(ViewerComposer composer) =>
        Assert.IsType<T>(composer.Shell.Screens.Single(screen => screen.ViewModel is T).ViewModel);

    // 週・月の画面で日の棒を選ぶと，日の画面がその日を見せ，ナビの選択も「日」に移る
    [Fact]
    public void PeriodColumn_Selected_ShowsThatDayOnTheDayScreen() => Sta.Run(() =>
    {
        var source = new FakePeriodReportSource
        {
            OnLoad = (period, nowUtc) => new PeriodLoadResult.Loaded(TestData.PeriodReportOf(period, nowUtc, ViewerDefaults.SeriesCount)),
        };
        var x = Make(clock: new FakeTimeProvider(TestData.Now), periodSource: source);      // 2026-12-22（火）
        var period = ScreenOf<PeriodViewModel>(x.Composer);
        x.Composer.Shell.Selected = x.Composer.Shell.Screens.Single(screen => ReferenceEquals(screen.ViewModel, period));
        // 読み終わるのを待つのは，このスレッドの外で行う（いまあるテストと同じ．このスレッドで続きを待つと，止まることがあるため）
        Task.Run(period.RefreshAsync).GetAwaiter().GetResult();

        period.Chart!.Columns[0].Command!.Execute(null);                                     // 12-21（月）の列

        var day = ScreenOf<DayViewModel>(x.Composer);
        Assert.Same(day, x.Composer.Shell.Selected.ViewModel);
        Assert.Equal((new DateOnly(2026, 12, 21), false), (day.Date, day.IsFollowingToday));
    });
```

同じ形で，次も書く:

- `ViewerComposerTests`:
  - `Constructor_BuildsTheScreensInTheLanguageAndLoadsTheTheme`（直す）: 並びが `["Day", "Week / Month", "Settings"]`，型が `DayViewModel`，`PeriodViewModel`，`SettingsViewModel`．
  - `PeriodColumn_OfToday_MakesTheDayScreenFollowToday`（12-22 の列 → 日の画面は，今日を追いかける）．
  - `ApplyLanguage_KeepsThePeriodUnitAndAnchor`（月にして，前へ → 言語を替える → 新しい裏側の `State` が同じ．期間の名前は，新しい言語）／`ApplyTheme_KeepsThePeriodUnitAndAnchor`．
  - `PeriodColumn_SelectedAfterARebuild_UsesTheNewDayScreen`（言語を替えたあとの週・月の画面で棒を選ぶ → 新しい日の画面が，その日を見せる．古い日の画面は，変わらない）．
  - `PeriodColumn_ClickedInTheWindow_SwitchesToTheDayViewOfThatDay`（`Open` で，週・月の画面を選んだウィンドウを作り，読み終わるまで待つ．12-21 の列のボタンを `VisualTree.Click` → ウィンドウの中身が `DayView` に替わり，ナビの選択が「日」，日付の文字が「2026-12-21（月）」）．
  - いまあるテストのうち，並びや位置を確かめているもの（ナビの項目の数，`SelectedIndex`）を，3 つの画面に合わせて直す．
- `MainWindowTests`: `Layout_WithThePeriodScreen_ShowsThePeriodView`（`Layout_WithTheSettingsScreen_ShowsTheSettingsView` と同じ形）．足した `DataTemplate` に `x:Shared="False"` があることは，いまある `ScreenTemplates_AreAllNotShared` が見る．作り直したあと，古い画面に知らせが届かないことは，いまある `Replace_AfterLoaded_ShowsAndFollowsOnlyTheNewScreens` が，画面の種類によらずに見ている（足さない）．
- `DayViewModelTests`:
  - `Show_PastDay_ShowsItWithoutFollowing`／`Show_Today_FollowsToday`／`Show_DayAfterToday_ShowsToday`／`Show_ReadsNothing`（読み元は呼ばれない）／`Show_ChangesTheDateTextAndTheNextCommand`（日付の文字が替わり，「次の日」が実行できるようになる）．
  - `Show_WhileALoadIsRunning_EndsUpShowingTheShownDay`（`GoPreviousAsync_WhileALoadIsRunning_EndsUpShowingTheNewDay` と同じ形: 読んでいる間に `Show` し，そのあと `RefreshAsync` を呼ぶ → 出ている内容は，指した日のもの）．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ViewerComposerTests"`．Expected: FAIL
- [ ] **Step 3: `DayViewModel.Show`，`ViewerComposer`，`MainWindow.xaml`，`App.xaml.cs` を実装する**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*ViewerComposerTests"`，`"*DayViewModelTests"`，`"*MainWindowTests"`，`"*ScreenTemplateSelectorTests"` で PASS
- [ ] **Step 5: コミット**（`feat(viewer): 「週・月」の画面を枠に並べ，棒から日の画面へ移れるようにする`）

---

### Task 10: 文書と，全体の確認【軽】

**Files:**
- Modify: `README.md`，`docs/superpowers/plans/2026-12-22-playledger-roadmap.md`

- [ ] **Step 1: README を直す**
  - 「主な機能」の頭の「いま使えるのは，…」に，「週・月」の画面を足す．
  - 「日」の画面の行の次に，行を足す: 「「週・月」の画面: 週（月曜から日曜）か月を選んで，合計，1 日あたり，遊んだ日，起動の回数，日ごとの積み上げ棒（ゲーム別），ゲームごとの時間・割合・起動・遊んだ日を見られます．「◀」「▶」「今週」（「今月」）で期間を移ります．棒を選ぶと，その日の「日」の画面に移ります．今日を含む期間を見ている間は，60 秒ごとに読み直します．」
  - 「残りの画面（…）は，まだありません．」から，「週・月」を外す．
  - ほかに，画面の一覧を書いている所があれば，同じように直す．
- [ ] **Step 2: 順番表の，計画 2 の行に，計画 2d の状態を書く**（実装が済んだこと．dev に入れた PR の番号は，入れたあとに，依頼者が書く）
- [ ] **Step 3: 全体を確かめる**
  - Run: `dotnet build PlayLedger.slnx -c Release` → Expected: 警告 0，エラー 0
  - Run: `dotnet test --solution PlayLedger.slnx -c Release --no-build` → Expected: 全部 PASS
  - Core の行カバレッジ（Task 4 の Step 4 と同じコマンド）→ Expected: 80% 以上
- [ ] **Step 4: コミット**（`docs: README と順番表に，「週・月」の画面を書く`）

---

## 手で動かす確認（ユーザーに断ってから，依頼者が行う．途中では止めず，最後にまとめて渡す）

実機に入れるときは，記録係，画面，止める役を，同じ版に入れ替える（README の手順．画面を閉じてもらい，記録係は，トレイの「記録を止めて終了」で，ユーザーに止めてもらう）．

1. 本物の記録で，「日」の画面の合計と，「週・月」の棒のその日の数字（週の棒の上の数字，マウスを載せたときの合計）が合う．週の 7 日ぶんを足すと，上の合計になる．
2. 週と月を切り替える．月 → 週 → 月と切り替えても，同じ月に戻る．「▶」は，今日を含む期間では押せない．
3. 棒を選ぶと，その日の「日」の画面に移り，ナビの選択も「日」になる．時間が 0 の日の列でも移る．今日より先の日の列は，選べない．
4. 8 本より多いゲームを遊んだ月で，8 本目からが「その他」にまとまる（棒の区分と，表の印）．
5. 4 つのテーマで，棒の色の見分けと，目盛りの線と値が読める．言語を切り替えても，見ている単位と期間が残る．英語で，期間の名前と，棒の下の日付が，英語の形になる．
6. 記録中に，今週の今日の棒が，1 分ごとに伸びる．
7. `--database` で，何もないフォルダを指して開く → 「まだ記録がありません．…」が出て，落ちない．

## 設計書との対応

| 設計書 | Task |
|---|---|
| 5.1 ナビ（「週・月」まで） | 9 |
| 5.2 単位と期間の操作 | 2，7 |
| 5.2 上の 4 つの数字 | 3，7 |
| 5.2 棒 | 6，7，8 |
| 5.2 ゲームの表，何もないとき | 7，8 |
| 5.4 週・月 → 日 | 7，9 |
| 5.5 週・月の色 | 3 |
| 5.6 読み直し（週・月） | 7 |
| 5.7 引き継ぐ状態（週・月） | 9 |
| 5.8 大きさ | 6，8 |
| 6.1〜6.5（週・月に要るもの） | 2，3，4 |
| 7 章（週・月の行） | 1 |
| 9 章 | 5，7 |
| 10 章 | 各 Task．実機は「手で動かす確認」 |
| 計画 2e に回す | 5.3，5.4 の残り，5.5 の年間ハイライト，6.3 の連続日数・新しいゲーム，通算，7 章の残り，見本のデータベースでの重さの確認（6.6） |

---

## 実装のときに変えたこと

計画の手順のうち，実装のときに変えた所と，足した所．計画の本文は，書いたときのまま残してある．実際の形は，コードと，ここを正とする．

### 計画の手順を変えた所

1. **Task 6（列の並び）**: 図の列を並べる入れ物（`Charts/StackedBarChart.xaml` の `ItemsControl`）は，レイアウトの丸め（`UseLayoutRounding`）を外す．理由: 丸めがあると，列の幅の端数（月の画面で約 19.6）が切り上がって積み上がり，右端の列が図からはみ出した（31 日の「31」が「3」になる）．棒の左右の縁は，`SnapsToDevicePixels` でそろえる．
2. **Task 6（`BarHeight` の守り）**: `maximum` が 0 より大きくないとき（0 以下，数でない）は，0 を返す．理由: 式のままだと，高さが無限や NaN になり，並べるときに例外になる．
3. **Task 6（ツールチップを出し直すときの位置）**: マウスの位置は，棒の下の端からの高さで覚える．理由: 区分が入れ替わると，並べ直す前の棒の高さは古い．新しい区分の高さを計算して，その高さで見直す．
4. **Task 7（60 秒の数え方）**: 前に読み始めてからの時間は，単調な時計（`TimeProvider.GetTimestamp`，`GetElapsedTime`）で数える．まだ一度も読んでいないときの知らせは，読む番とみなす．理由: PC の時刻が戻っても，読み直しが止まらない．
5. **Task 8（凡例の名前）**: 凡例の名前にも，表の名前と同じ，幅の上限 360，末尾の省略，マウスを載せたときの全文を付けた．理由: 長い名前が，画面の外へ切れて，読めなくなる．
6. **Task 9（日へ移る順）**: 棒を選んだときは，先に日の画面へ日を渡してから（`DayViewModel.Show`），ナビの選択を替える．計画は，順を決めていなかった．理由: 枠は，選んでいる画面が替わるとすぐ読み直すので，逆だと，移る前の日を読む．

### 計画に足した所

- **Task 2**: `Period` は，知らない単位（`PeriodUnit` にない値）を例外にする．
- **Task 3**: 夏時間のあるタイムゾーンの，テスト用の補助（`tests/YuukaDev.PlayLedger.Core.Tests/TestZones.cs`．`DayRangeTests` と共有）．順位の同点を，期間で切ったあとの始まりで比べることのテスト．数える日と，1 日あたりの，境界の行．
- **Task 5**: 1 回目の失敗をログに書いている最中に，別の読みが同じ失敗をしても，2 回書かないことのテスト（ログの関数を，合図で待たせる）．
- **Task 6**: 月の列（28〜31 本）が，いろいろな幅で図に収まることのテスト．目盛りは，いちばん粗い間隔（100000 時間）でも 5 本に収まらない値には，その間隔のまま，線を増やして返す．色の印（`SeriesChip`）は，引き伸ばして置かれても，10×10 のまま．
- **Task 7**: 「その他」の足し算，今日より先の日に命令を付けないこと，タイムゾーンでの今日，60 秒ちょうどと 1 ミリ秒手前，読んでいる間の単位の切り替えと日付の変わり目，のテスト．
- **Task 9**: 作り直す前の画面から頼みが来たとき，日を渡す順，日付の変わり目，のテスト．`ViewerComposerTests` の，画面の位置を数字で引いていた所は，裏側の型で引く形に直した（確かめる中身は同じ）．

### ブランチ全体の確認のあとに直した所

ブランチ全体の確認（図の部品と見た目，裏側・配線・文書，の 2 つに分けて行った）のあと，まとめて直した．

1. **小さい区分の描き方と，マウスの下の区分**（`Charts/StackedBar.cs`）: 計画（Task 6）は，「境目は，値に比例する．削った高さが 2 に満たない区分は，高さ 2 で描く」「マウスの下の区分は，比例の境目で分けた帯で決める」「`BarHeight` は，比例の高さと，2 の大きいほう」としていた．実装は，次の形にした．
   - 値が 0 より大きい区分は，どれも高さ 2 以上で，重ならずに，間を 2 空けて，下から積む．値が 0 以下の区分は，場所を取らない．
   - 2 に広げて増えたぶんは，2 より高い区分から，余り（高さ − 2）に比例して削る．棒の高さは変えない．
   - それでも入りきらない棒は，伸ばす．`BarHeight` の下限は，値が 0 より大きい区分が n 本のとき，4n − 2（高さ 2 が n 本と，間の 2 が n − 1 か所）．
   - マウスの下の区分（`SegmentAt`）は，描いた場所（`SegmentRects`）で決める．すき間は，上の区分のまま．

   理由: 計画のままだと，高さ 2 に広げた小さい区分が，隣の小さい区分を覆い，マウスを載せたときに，見えている色とは別のゲームが出た（設計書 5.8 の「どんなに小さい区分も，高さ 2 は描く」と，5.2 の「その区分のゲームの名前と時間」）．小さい区分のない棒は，計画の形と同じ結果になる．
2. **テストを 2 件足した**: 読めなくなったあと，また読めたら，知らせが消える（`PeriodViewModelTests`）．日の画面を開いてから，ナビで「週・月」に戻ると，前に見ていた単位と期間のまま（`ViewerComposerTests`．設計書 5.4）．
3. **説明を直した**: `ViewerDefaults.SeriesCount`（日の画面では，色の番号を割る数．週・月の画面では，色を持つゲームの数の上限），`ReadFailure`（週・月の読み元も使う）．

### 確認で挙がって，直していない所

見た目

- 短いゲームをいくつも遊んだ日は，棒が，時間のわりに高く描かれる（上の 1 の帰結）．棒の高さの下限 4n − 2 は，区分が 8 本（7 色と「その他」）のとき 30 で，棒の領域 150 の 2 割になる．目盛りの上が 8 時間なら，下限が効くのは，2 本で計 19 分未満，3 本で計 32 分未満，8 本で計 96 分未満の日．その日だけ，設計書 5.2 の「棒の高さは，その日の合計に比例する」と食い違い，棒の高さの順が，時間の順と逆になることがある．2026-12-28 に，実機で見て，このままにすると決めた（設計書 5.2 に書いた）．
- 列にマウスを載せたときの背景（`NavSelectedBrush`）が，その列の目盛りの線と軸の線を隠す．メンヘラピンクでは，「その他」の区分の色が，背景に溶ける．2026-12-28 に，実機で見て，このままにすると決めた．
- 今日を含む期間は，60 秒ごとに，図と表を作り直す．棒にマウスを載せていると，ツールチップと列の強調が，いったん消える見込み（実機では，まだ確かめていない）．

動き（そのままにしたもの）

- 表の行の間に，罫線は引かない（計画で決めたこと 6 のとおり．設計書 5.8 の括弧書きとは違う）．
- 今日より先の日の列は，命令がなく（`IsEnabled` が偽），棒があっても，ツールチップは出ない．週・月の画面では，その日に棒がないので，困らない．年間ハイライト（計画 2e）で図を使い回すときに，確かめる．
- 期間を移ってから読み終わるまでは，新しい期間の名前の下に，前の期間の数字・図・表が出る（日の画面の「◀」と同じ形）．棒から日の画面へ移った直後も，読み終わるまでは，日付だけが新しい．
- 週・月を見ていない間に，週や月が替わると，戻った直後は，次の 5 秒の知らせまで，前の期間が出る（日の画面と同じ）．追いかけていない「今日を含む期間」で日付が変わると，新しい今日の列が選べるまで，最大 60 秒かかる（計画で決めたこと 10）．
- いちばん高い日が 2 分以下の期間は，目盛りの線が 1〜2 本になる（設計書は 3〜5 本．間隔の候補の最小が，1 分のため）．
- 最小の幅で，縦スクロールバーが出ているとき，長い名前と，長い種別の札があると，ゲームの表の右端の列が切れる見込み（日の画面の表と同じ作り）．
- 列のボタンに，読み上げ用の名前がない（設計書 11 章の 9: 棒を選ぶのは，マウスだけ）．長い名前のツールチップは，折り返さない（帯の部品と同じ作り）．

コードとテスト

- 順位の決まり（時間 → 早い始まり → ID）が，`DayReportBuilder` と `PeriodReportBuilder` の 2 か所にある．読み直しのループと，読んだ結果の分岐も，`DayViewModel` と `PeriodViewModel` の 2 か所にある．計画 2e で 3 つ目を書く前に，1 つに寄せる．
- テストがない所: `Period` の，知らない単位を例外にする枝．`DatabasePeriodReportSource` が，確認が途切れたとみなす間隔を渡していること．`PeriodReportReader` が，1 つのトランザクションで読むこと（日の読み元と同じ形）．
- 全体のテストで，この計画が触っていない `StartupSectionViewTests.Switch_InstallFails_TurnsBackOff` が，1 回だけ，待ちの上限（10 秒）で落ちた．原因は分かっていない．そのあとの実行では，出ていない．

### 手で動かす確認に足すもの

上の「手で動かす確認」の 7 つに足して，確かめる．

- 棒の区分をまたぐと，ツールチップが，その区分のゲームに替わる．とても短い区分（高さ 2）も，重ならずに 1 つずつ見えて，見えている色のゲームが出る．
- 短いゲームをいくつも遊んだ日の棒が，時間のわりに高く見えすぎないか（とくに，棒の上に数字が出ない，月の画面）．
- 列にマウスを載せたときの背景と，手の形．
- 今週の今日の棒にマウスを載せたまま，60 秒の読み直しをまたぐ．ツールチップと列の強調が，消えたままにならないか．
- 月の画面の右端の列（31 日）が，切れていない．列の名前と棒の縁が，にじんでいない（拡大率 100%，125%，150%）．
- ウィンドウを最小の幅まで縮めたときの，月の 31 列，英語の表の見出し，ゲームの表の右端の列（長い名前と，長い種別の札があるとき）．
- 長い名前のゲームがあるときの，表と凡例（末尾の省略と，マウスを載せたときの全文）．
- 「週」「月」「◀」「▶」「今週／今月」の，4 つのテーマでの見え方（選ばれた単位，使えない「▶」の薄さ，凡例と表の色の印）．
- 棒を選んだ直後，日の画面に，前に見ていた日の数字や帯が，一瞬見えないか．
- 棒から日に移ったあと，ナビで「週・月」に戻ると，前に見ていた単位と期間のまま．
- 記録中の今日の棒から日の画面に移ると，帯が 5 秒ごとに伸びる．
