# PlayLedger 計画 2e: 年間ハイライト Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 年と通算の単位で，遊んだ時間を見返せるようにする（合計，遊んだゲームと新しいゲーム，起動，最長連続，月ごとの積み上げ棒とその月の 1 位，ゲームの表）．月の棒を選ぶと，「週・月」の画面のその月に移る．数字は，日の画面，週・月の画面と合う．

**Architecture:** 期間の集計が中で作っている「日 × ゲーム」の時間の表を，Core の内部の部品（`PlayTable`）に取り出し，期間の集計と，年間ハイライトの集計（`HighlightReportBuilder`）が，同じ表から数字を出す．連続日数（`Streaks`）と色の番号（`HighlightColors`）は，入力と結果だけの小さい部品にする．読む入口（`HighlightReportReader`）は，1 回の読み取りで，範囲を決めて，読んで，集計する．画面は，読み元（`DatabaseHighlightReportSource`）から読み，裏側（`HighlightViewModel`）が「見ている年（か通算）」を持つ．図は，計画 2d の積み上げ棒（`StackedBarChart`）に，棒の下の 2 行目を足して使う．読み直しのループと，読めなかったときの分岐は，共通の下地（`ReloadLoop`，`LoadFailure`）に寄せて，日，週・月，年間ハイライトの 3 つの画面が使う．

**Tech Stack:** C# / .NET 11（`net11.0`，`net11.0-windows`），WPF，Microsoft.Data.Sqlite（既存），xUnit v3 + Microsoft.Testing.Platform + coverlet，Microsoft.Extensions.TimeProvider.Testing．

**Spec:** `docs/superpowers/specs/2026-12-27-playledger-viewer-periods-design.md`（以下「設計書」）．実装する人は，設計書の 5.3〜5.8，6 章，7 章，9 章を読む．1 本目の計画は `docs/superpowers/plans/2026-12-27-playledger-plan2d-viewer-week-month.md`（以下「計画 2d」．末尾の「実装のときに変えたこと」に，いまのコードの形がある）．

issue: #19．ブランチ: `feature/19-viewer-highlight`（`dev` から．切ってある）．

この計画は，設計書を 2 本に分けた 2 本目．作るのは，設計書の 5.1（ナビの「年間ハイライト」），5.3，5.4（年間ハイライト → 週・月，通算 → 年），5.5（年間ハイライトの色），5.6〜5.8（年間ハイライトの分），6.3 の連続日数・新しいゲーム，通算，7 章の残り，6.6（重さを測る）．計画 2d から持ち越した 2 つ（順位の決まりが 2 か所，読み直しのループが 2 か所）も，ここで 1 つに寄せる．

**計画で決めたこと（設計書が，ビルダーに任せた所と，書いていない所）**

1. 範囲は `int? year` で渡す．null は通算．
2. 「日 × ゲーム」の表は，セッションごとに，重なる日だけを回して作る（全部の日を回さない）．通算は，10 年で 3,650 日 × 数万件になるため（Task 2）．期間の集計の結果は，変えない．
3. 通算で，記録が 1 つもないとき（と，記録のいちばん古い日が今日より先のとき）は，範囲を，今日の 1 日だけにする．棒は，今年の 1 本（空）．
4. 図の高さ 190 は，「棒の上の数字の余地 20」と「棒の領域 170」に分ける．棒の下は 2 行（月の名前 20，その月の 1 位 18）．
5. 棒の上の数字は，過ぎた月（今月を含む）で記録のない月には「0:00」を出し，まだ来ていない月には出さない（週の棒と同じ）．記録のない過ぎた月も，選べる．
6. 棒の区分の割合は，その月（通算は，その年）の合計に対する割合．1 本の棒の区分を足すと 100（割合の端数の配り方は，表と同じ）．
7. その月の 1 位が，色を持たないゲームのとき，棒の下の印は，「その他」の色にする．最長連続の枠のゲームも同じ．
8. 桁の区切り（「1,204 回」）は，年間ハイライトの数（起動，遊んだゲーム，新しいゲーム，日数）にだけ入れる．日の画面と，週・月の画面は，変えない．
9. 最長連続の短い書き方（「3/2〜3/24」）は，通算のときは，年を付ける（「2025/12/30〜2026/1/3」）．
10. 表の上に，節の見出し「ゲーム」は出さない（列の見出しだけ．週・月の画面とそろえる）．
11. 「ほか N 本を表示」は，年を替えたとき（通算との行き来を含む）に閉じる．読み直しでは，変えない．
12. 通算を見ている間，年を選ぶ部品は，何も選んでいない表示にする（同じ年を選び直しても，その年に戻れるようにするため）．
13. 表の，色を持たないゲームの行は，印を出さず，その幅を空ける（名前の位置がずれないように）．
14. 知らせの文言は，日の画面のキーを使う（`viewer.day.*`）．足すのは，「この年の記録はありません．」と，通算の「記録はありません．」の 2 つ．
15. 読み直しの下地は，ループと，読めなかったときの分岐を寄せる．読んだ結果の型（`DayLoadResult`，`PeriodLoadResult`）は，画面ごとのまま残し，種類（`Kind`）を足すだけにする．いまあるテスト（約 1,750 行）が，この型の名前を使っていて，1 つにまとめると，「テストを変えずに通る」で確かめられなくなるため．
16. 命令のない列（まだ来ていない月）に，棒はない（今日より先の日は，集計に入らない）．計画 2d の「棒があるのに選べない列は，ツールチップが出ない」は，年間ハイライトでも起きないので，図の部品は，そのままにする．
17. 英語の書き方: 棒の下の月は `Dec`，最長連続の期間は `Mon, Mar 2, 2026 – Tue, Mar 24, 2026`（長い），`Mar 2 – Mar 24`（短い），`Dec 30, 2025 – Jan 3, 2026`（短い．年つき）．
18. 凡例と，最長連続の枠のゲームの並びは，週・月の画面の凡例の型（`PeriodLegendItem`）を使い回す．

## Global Constraints

- namespace は `YuukaDev.PlayLedger.*`．public リポジトリ，GPLv3．個人のパス，ユーザー名，実際に遊んだゲームの名前を，コード・テスト・文書に書かない（テストのゲームの名前は `A`，`B`，`C` や `Sample Game 01` のような作りものにする）．
- **型と同じ名前の，名前空間の区切りを作らない**（`Period`，`Streak` など．その名前を書いた所が名前空間に解決されて，ビルドできなくなる）．画面のフォルダと名前空間は `Highlights`（`YuukaDev.PlayLedger.Viewer.Highlights`）．
- **NuGet の依存を `src` に足さない**（`Core` の `Microsoft.Data.Sqlite` だけのまま）．テストのプロジェクトは，既存のテストと同じパッケージと版を使う．
- `Core` は `net11.0`．WPF，Windows Forms，`Microsoft.Win32`，P/Invoke を参照しない．集計の部品は，データベースにも，時計にも，タイムゾーンにも，直接は触らない（呼ぶ側が，日の区間の列と「今日」を渡す）．
- **スキーマは変えない**（`PlayLedgerDatabase.SchemaVersion` は 1 のまま）．**足す画面は，データベースを読むだけ**（`PlayLedgerDatabase.OpenReadOnly`．読むたびに開いて，読んで，閉じる．ファイルもフォルダも作らない）．
- **日の集計と，期間の集計の結果は変えない．** 数え方を共有できる形に分けるだけ．`DayReportBuilderTests`，`DayReportReaderTests`，`PeriodReportBuilderTests`，`PeriodReportReaderTests`，`DatabaseDayReportSourceTests`，`DatabasePeriodReportSourceTests`，`DayViewModelTests`，`PeriodViewModelTests`，`DayViewTests`，`PeriodViewTests`，`PeriodChartTests`，`StackedBarTests` は，中身を変えずに通ること（Task 10 が足す・直すと書いたものは別）．
- **遅い処理は，UI のスレッドの外で行う**（`Task.Run`）: データベースを読んで集計するまで．結び付けに効く値の書き換えと通知は，呼んだ側の文脈で行う（`ConfigureAwait(false)` を付けない）．前の番の読み直しが終わっていなければ，その番は飛ばす．
- 文言はコードに直接書かず，`Core` の 5 つの言語ファイル（`ja`，`ja-kansai`，`en`，`ja-inmu`，`ja-menhera`）に同じキーで足す．差し込み（`{0}`）は，5 言語で同じ番号を使う．フォントは Meiryo UI（ウィンドウの指定を引き継ぐ）．
- 色の値を書いてよいのは，`Themes/{テーマ}.xaml` の中だけ（テストの期待値は別）．画面は `{DynamicResource 名前}` で引き，自分で描く部品は `TryFindResource(名前)` で引く．色を，値や，作ったときの写しで持つ部品を作らない．**色の名前は足さない**（棒は `Series1Brush`〜`Series7Brush` と `OtherBrush`，線は `GridBrush` と `AxisBrush`，枠の線は `GridBrush`）．
- 画面を足すときは，`MainWindow.xaml` の `DataTemplate` に `x:Shared="False"` を付ける．画面をまたいで使う部品の見た目は，`Themes/` の下の辞書に置き，使う画面が，自分の `Resources` の `MergedDictionaries` に `Source` で取り込む（見本は `Periods/PeriodView.xaml`）．
- 設計書の値:

  | もの | 値 |
  |---|---|
  | 年 | 1 月 1 日から 12 月 31 日．通算は，記録のいちばん古い日から今日まで．どちらも，今日より先の日は，集計に入れない |
  | 色を持つゲーム | どこかの月（通算は年）で，上位 2 本に入ったゲーム．7 本（`ViewerDefaults.SeriesCount`）まで |
  | 読み直し | 今年と通算だけ，60 秒ごと（`ViewerDefaults.PeriodRefreshInterval`）．枠の知らせは，5 秒ごと |
  | 確認が途切れたとみなす間隔 | 90 秒（`TrackerOptions.Default.SleepGap`） |
  | 図 | 高さ 190（余地 20 + 棒の領域 170）．棒の幅の上限 30．棒の下に 2 行（20 と 18） |
  | 4 つの枠 | `GridBrush` の線（太さ 1），角丸 8．数字 24（太字），ラベル 12 |
  | 表 | 上位 6 本と「ほか N 本を表示」 |

- **テストから，本物に触らない．** この PC では，本物の記録係と止める役が動いていて，本物のデータベースがある．テストは，一時フォルダのデータベース（`TestDb`，`TempFolder`）と，代役（`FakeHighlightReportSource`，`FakeTimeProvider`）だけを使う．
- WPF のテストの決まり: WPF の部品を作るテストは `Sta.Run` の中で動かす．**`Sta.Run` の中から `Sta.Run` を呼ばない**（止まる）．`Texts.Current` は，読むのも書くのも `Sta.Run` の中．画面を組むテストは，`BindingErrorWatch` で，結び付けの失敗がないことを確かめる（見本は `PeriodViewTests`）．
- `Directory.Build.props` が全プロジェクトに効く: `Nullable=enable`，`ImplicitUsings=enable`，`TreatWarningsAsErrors=true`．ビルドは警告 0 で通す．`UseWPF=true` のプロジェクト（`Viewer`，`Viewer.Tests`）では，`System.IO` が暗黙の using から外れる．
- コメントと docstring は日本語．句読点は「，」「．」．public な型とメンバーには `<summary>` を書く．テストは `対象_条件_期待` の名前にし，上に意図を日本語で 1 行書く．検証は xUnit の `Assert`．コメントに，リポジトリに入っていない文書（作業用のメモ，モックアップ）を指す言葉を書かない．
- **Task の重さ**: 見出しに【重】【軽】を付ける．【重】は，テストを先に書き（境界値と，起こりうる競合を含める），実装のエージェントの effort を high にする（指定できる環境で）．【軽】は，テストを後から書いてよい（正常系と，主な異常系）．製品のコードを壊して落ちるのを見る確認は，【重】で，最初から通ってしまったテストのうち，重要な不変条件だけ（1 Task 2 か所まで）．時間のかかり方で合否を決めるテストは，書かない．
- コミットメッセージは日本語で `<型>(スコープ): タイトル`．本文の最後に `refs #19`．`Co-Authored-By` などの付記は入れない．PR と issue にも，生成ツールの付記を入れない．コミットは Task ごとに分ける．push，PR は，依頼者がユーザーに断ってから行う．
- 実装のエージェントは，exe を起動しない（画面も，記録係も，止める役も）．手で動かす確認（末尾）は，ユーザーに断ってから，依頼者が行う．
- テストの実行: `dotnet test --project <テストのプロジェクト> --filter-class "*<クラス名>"`．全体は `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build`．Core の行カバレッジは 80% 以上（CI が確かめる）．

**進め方**

| まとまり | Task | 備考 |
|---|---|---|
| 1 | Task 1 | |
| 2 | Task 2，3，4 | Core の集計．続けて 1 体に任せる |
| 3 | Task 5，6 | ここまでで，レビュー 1 回目（数字の土台と，読み直しの下地） |
| 4 | Task 7 | |
| 5 | Task 8，9 | 続けて 1 体に任せる |
| 6 | Task 10，11 | 終わったら，レビュー 2 回目（ブランチ全体） |

同じチェックアウトで，1 体ずつ進める（画面のテストに，プロセスをまたぐ名前付きの資源を使うものがあり，2 つのテスト実行がぶつかるため）．

## Review Focus

設計書が暗に求めているが，放っておくとどのテストも踏まない入力．各行のテストは，担当の Task に入れてある．

1. **画面を開いたまま，年が変わる**（12 月 31 日から 1 月 1 日）: 今年を追いかけている間は，新しい年に移り，年の選択肢に，新しい年が足される．過去の年や通算を見ているときは，動かない．→ Task 8（`TickAsync_WhenTheYearChanges_…` の 3 つ）
2. **読んでいる間に，年を切り替える・通算と行き来する**（通算は，読むのに時間がかかる）: 古い年の内容が，新しい年の下に出ない．終わったあと，いま見ているものを読み直す．読む関数が例外を出しても，次の読み直しが動く．→ Task 5（`ReloadLoopTests`），Task 8（`SelectYearAsync_WhileALoadIsRunning_…`）
3. **記録がない・時計が進んでいた記録しかない・データベースがない**: 年の選択肢は，今年だけ．通算は，今日の 1 日だけの範囲で集計して，落ちない．→ Task 4（`Read_AllTimeWithoutRecords_…`，`Read_EarliestDayAfterToday_…`），Task 8（`Years_…` の 3 つ）
4. **UTC ではない PC（日本は UTC+9）と，長い期間**: 年の境目が，現地の 1 月 1 日 0:00 になる．10 年ぶんの日の列でも，日ごとの数字が，1 日ぶんの集計と合う．日をまたぐ長いセッション，ちょうど日の境目に始まるセッションを，取りこぼさない．→ Task 2（`Build_SessionStartingExactlyAtADayBoundary_…`，`Build_TenYearsOfDays_…`），Task 4（`Read_ZoneAheadOfUtc_…`）
5. **統合したゲーム，候補がちょうど 7 本と 8 本，とても長い名前**: 統合元が前の年にあるゲームは，新しいゲームにならない．候補が 8 本になると，色を持たないゲームが，その月の 1 位でも「その他」に入る．長い名前は，棒の下，最長連続の枠，表で，末尾を省略する．→ Task 3（`Build_MergedSourcePlayedEarlier_…`，`Assign_EightCandidates_…`，`Build_UncoloredTopGame_…`），Task 7，Task 9（長い名前）

## File Structure

```
src/YuukaDev.PlayLedger.Core/
  Localization/Strings/*.json            新しいキーを足す（5 言語．21 個）
  Localization/DisplayFormat.cs          MonthShort，Year，DateRange，DateRangeShort，Count
  Reports/SessionCounting.cs             Rank（順位の決まり．1 か所にする）
  Reports/PlayTable.cs                   新規．「日 × ゲーム」の時間の表（内部の部品）
  Reports/DayReportBuilder.cs            順位を Rank から使う（結果は変えない）
  Reports/PeriodReportBuilder.cs         PlayTable から作る（結果は変えない）
  Reports/Streaks.cs                     新規．いちばん長い連続
  Reports/HighlightColors.cs             新規．年間ハイライトの色の番号
  Reports/HighlightReport.cs             新規．HighlightReport，HighlightGameRow，HighlightBucket，HighlightSegment，Streak
  Reports/HighlightReportBuilder.cs      新規．年間ハイライトの集計
  Reports/HighlightReportReader.cs       新規．1 回の読み取りで，範囲を決めて，読んで，集計する
  Storage/SessionRepository.cs           GetFirstStartsByGame
src/YuukaDev.PlayLedger.Viewer/
  LoadKind.cs  ReloadLoop.cs  LoadFailure.cs      新規．読み直しの下地（3 つの画面が使う）
  ViewerDefaults.cs                      HighlightTopGames
  ViewerComposer.cs                      年間ハイライトを並べる．月へ移る口．引き継ぐ状態
  MainWindow.xaml                        HighlightViewModel の DataTemplate
  App.xaml.cs                            年間ハイライトの読み元を渡す
  Day/DayLoadResult.cs  Periods/PeriodLoadResult.cs       Kind を足す
  Day/DayViewModel.cs  Periods/PeriodViewModel.cs         下地を使う（動きは変えない）．PeriodViewModel に ShowMonth
  Charts/StackedBarModel.cs              StackedBarCaption．StackedBarColumn.Caption
  Charts/StackedBarChart.xaml(.cs)       CaptionHeight．棒の下の 2 行目
  Highlights/IHighlightReportSource.cs  HighlightLoadResult.cs  DatabaseHighlightReportSource.cs   新規
  Highlights/HighlightViewState.cs  HighlightRows.cs  HighlightChart.cs  HighlightViewModel.cs     新規
  Highlights/HighlightView.xaml(.cs)     新規
tests/YuukaDev.PlayLedger.Core.Tests/
  Reports/PlayTableTests.cs  SessionCountingTests.cs  StreaksTests.cs  HighlightColorsTests.cs
  Reports/HighlightReportBuilderTests.cs  HighlightReportReaderTests.cs                             新規
  （足す: DisplayFormatTests，SessionRepositoryTests）
tests/YuukaDev.PlayLedger.Viewer.Tests/
  FakeHighlightReportSource.cs  SampleDatabase.cs                                                   新規（代役，見本）
  ReloadLoopTests.cs  LoadFailureTests.cs  DatabaseHighlightReportSourceTests.cs  HighlightChartTests.cs
  HighlightViewModelTests.cs  HighlightViewTests.cs  SampleDatabaseTests.cs                         新規
  （足す・直す: TestData，StackedBarChartTests，PeriodViewModelTests，ViewerComposerTests，MainWindowTests，ViewerDefaultsTests）
README.md  docs/superpowers/plans/2026-12-22-playledger-roadmap.md
```

---

### Task 1: 文言と，期間の書き方（Core）【軽】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/Strings/ja.json`，`ja-kansai.json`，`en.json`，`ja-inmu.json`，`ja-menhera.json`
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/DisplayFormat.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Localization/DisplayFormatTests.cs`（足す）

**Interfaces:**
- Consumes: `DisplayFormat`（いまの `Format`，`WeekdayKey`）．
- Produces（`DisplayFormat` に足す）:

```csharp
/// <summary>棒の下の月．「12月」．英語は「Dec」．</summary>
public string MonthShort(DateOnly dayInTheMonth);

/// <summary>年．「2026」．どの言語でも同じなので，文言のファイルには置かない．</summary>
public string Year(int year);

/// <summary>曜日つきの日付の，始まりと終わり．「2026-03-02（月）〜 2026-03-24（火）」．</summary>
public string DateRange(DateOnly first, DateOnly last);

/// <summary>月と日だけの，始まりと終わり．「3/2〜3/24」．<paramref name="withYear"/> が真なら「2025/12/30〜2026/1/3」．</summary>
public string DateRangeShort(DateOnly first, DateOnly last, bool withYear);

/// <summary>桁の区切りを入れた数．「1,204」．どの言語でも同じなので，文言のファイルには置かない．</summary>
public string Count(int value);
```

**足すキー（21 個．`format.*` が 4，`viewer.*` が 17）**．`ja` と `en` は，この値．ほかの 3 言語は，いまある文言の書きぶりに合わせる（`format.*` の 4 つは，`ja` と同じ値）．

| キー | ja | en |
|---|---|---|
| `format.month_short` | `{0:%M}月` | `{0:MMM}` |
| `format.date_range` | `{0:yyyy-MM-dd}（{1}）〜 {2:yyyy-MM-dd}（{3}）` | `{1}, {0:MMM d, yyyy} – {3}, {2:MMM d, yyyy}` |
| `format.date_range_short` | `{0:%M}/{0:%d}〜{1:%M}/{1:%d}` | `{0:MMM d} – {1:MMM d}` |
| `format.date_range_short_with_year` | `{0:yyyy}/{0:%M}/{0:%d}〜{1:yyyy}/{1:%M}/{1:%d}` | `{0:MMM d, yyyy} – {1:MMM d, yyyy}` |
| `viewer.nav.highlight` | `年間ハイライト` | `Highlights` |
| `viewer.highlight.all_time` | `通算` | `All time` |
| `viewer.highlight.year_tooltip` | `年を選ぶ` | `Choose a year` |
| `viewer.highlight.new_games` | `うち新しいゲーム {0}` | `{0} new` |
| `viewer.highlight.longest_streak` | `最長連続` | `Longest streak` |
| `viewer.highlight.chart_title.months` | `月ごとの移り変わり` | `Month by month` |
| `viewer.highlight.chart_title.years` | `年ごとの移り変わり` | `Year by year` |
| `viewer.highlight.chart_caption.months` | `棒は，その月のプレイ時間．色は，その月によく遊んだ上位 2 本．残りは，その他．棒を選ぶと，その月に移る` | `Play time per month. Colors show the top two games of the month; the rest is Other. Select a bar to open that month.` |
| `viewer.highlight.chart_caption.years` | `棒は，その年のプレイ時間．色は，その年によく遊んだ上位 2 本．残りは，その他．棒を選ぶと，その年に移る` | `Play time per year. Colors show the top two games of the year; the rest is Other. Select a bar to open that year.` |
| `viewer.highlight.segment` | `{0}  合計 {1}\n{2}  {3}（{4}）` | `{0}  Total {1}\n{2}  {3} ({4})` |
| `viewer.highlight.streak_title` | `最長連続 {0}` | `Longest streak: {0}` |
| `viewer.highlight.streak_games` | `この期間に遊んだゲーム {0} 本` | `Games played in this streak: {0}` |
| `viewer.highlight.new_tag` | `新しいゲーム` | `New` |
| `viewer.highlight.show_more` | `ほか {0} 本を表示` | `Show {0} more` |
| `viewer.highlight.show_less` | `上位だけを表示` | `Show top only` |
| `viewer.highlight.no_sessions` | `この年の記録はありません．` | `No records in this year.` |
| `viewer.highlight.no_sessions_all` | `記録はありません．` | `No records.` |

（キーを置く場所は，`format.*` は `format.day_with_weekday` の次，`viewer.nav.highlight` は `viewer.nav.period` の次，`viewer.highlight.*` は `viewer.period.*` の次．）

使い回すキー: 「合計」は `viewer.period.total`，「遊んだゲーム」は `viewer.day.games_played`，「起動」は `viewer.day.launches`，「N 回」は `viewer.day.launch_count`，「N 日」は `viewer.period.day_count`，「その他」は `viewer.period.other`，表の見出しは `viewer.day.column.*`．

- [ ] **Step 1: 5 つのファイルに，キーを足す**
- [ ] **Step 2: `DisplayFormat` に，5 つを実装する**（`Count` は `value.ToString("N0", CultureInfo.InvariantCulture)`．`DateRange` の引数の並びは，`WeekRange` と同じ）
- [ ] **Step 3: テストを足す**（`DisplayFormatTests`．日本語と英語で）

  - `MonthShort_Japanese_IsNumberAndMonth`（「12月」）／`MonthShort_English_IsAbbreviation`（「Dec」）
  - `DateRange_Japanese_HasTheYearOnBothEnds`（「2026-03-02（月）〜 2026-03-24（火）」）／`DateRange_English_…`
  - `DateRangeShort_WithoutYear_IsMonthAndDay`（「3/2〜3/24」）／`DateRangeShort_WithYear_HasTheYearOnBothEnds`（「2025/12/30〜2026/1/3」）／英語の 2 つ
  - `Count_FourDigits_HasASeparator`（1204 → 「1,204」．999 → 「999」）／`Year_IsTheNumber`
  - `AllLanguages_FormatTheNewTexts`（5 言語で，上の 5 つと，差し込みのある新しいキー（`new_games`，`segment`，`streak_title`，`streak_games`，`show_more`）が，例外なく書ける）

- [ ] **Step 4: 通ることを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*DisplayFormatTests"`，`dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*TextKeysTests"`．Expected: PASS（5 言語のキーがそろっていることは，いまある `TextKeysTests` が見る）
- [ ] **Step 5: コミット**（`feat(core): 年間ハイライトの文言と，期間の書き方を足す`）

---

### Task 2: 数え方を 1 か所にして，「日 × ゲーム」の表を取り出す（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Reports/PlayTable.cs`
- Modify: `src/YuukaDev.PlayLedger.Core/Reports/SessionCounting.cs`，`DayReportBuilder.cs`，`PeriodReportBuilder.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Reports/PlayTableTests.cs`，`SessionCountingTests.cs`（新規）

**Interfaces:**
- Consumes: `SessionCounting`（`StateAndEnd`，`TargetOf`，`PartIn`，`StartsIn`，`Shares`），`DayRange`，`Session`，`Game`．
- Produces:

```csharp
// SessionCounting に足す
/// <summary>順位の順に並べる: 時間の多い順．同じなら，始まりの早い順．それも同じなら，ゲームの ID の小さい順．</summary>
internal static T[] Rank<T>(IEnumerable<T> rows, Func<T, TimeSpan> time, Func<T, DateTimeOffset> firstStart, Func<T, long> gameId);

/// <summary>「日 × ゲーム」の表の，ゲーム 1 本ぶん．Game は，統合先をたどったあとのゲーム．</summary>
/// <param name="Time">全部の日の時間の合計．</param>
/// <param name="Launches">数える範囲の日の中で始まった，このゲームのセッションの数．</param>
/// <param name="FirstStart">日で切ったあとの，長さのある部分のうち，いちばん早い始まり．</param>
/// <param name="TimesByDay">日ごとの時間．渡した日の列と同じ並び，同じ長さ．</param>
internal sealed record PlayTableGame(Game Game, TimeSpan Time, int Launches, DateTimeOffset FirstStart, IReadOnlyList<TimeSpan> TimesByDay);

/// <summary>「日 × ゲーム」の時間の表．期間の集計と，年間ハイライトの集計が，ここから数字を出す．</summary>
/// <param name="Games">時間が 0 より大きいゲーム．順位の順．</param>
/// <param name="LaunchesByDay">日ごとの，始まったセッションの数（Games に出ないゲームの分も入る）．渡した日の列と同じ並び．</param>
internal sealed record PlayTable(IReadOnlyList<PlayTableGame> Games, IReadOnlyList<int> LaunchesByDay)
{
    /// <param name="days">日の区間．1 つ以上．早い順で，すき間なく続いていること（前の日の EndUtc が，次の日の StartUtc）．</param>
    /// <param name="today">今日．これより先の日は，時間にも起動にも入れない．</param>
    public static PlayTable Build(
        IReadOnlyList<DayRange> days, DateOnly today, IReadOnlyList<Session> sessions, IReadOnlyList<Game> games,
        DateTimeOffset nowUtc, TimeSpan stalledAfter);
}
```

**決まり（設計書 4.1，6.2，6.4）**

- `PlayTable.Build` の中身は，いまの `PeriodReportBuilder.Build` の前半（セッションを日に配る所，起動を数える所，順位）を移したもの．`PeriodReportBuilder.Build` は，`PlayTable.Build` の結果から `PeriodReport` を作るだけにする（署名も結果も，変えない）．
- 順位は `SessionCounting.Rank` の 1 か所にする．`DayReportBuilder` の帯の表も，これを使う（始まりは，最初の帯の始まり `Segments[0].StartUtc`）．
- **セッションごとに，全部の日を回さない．** 日の列はすき間なく続くので，セッションの始まりが入る日を二分探索で見つけ（始まりが最初の日より前なら，最初の日から），数える終わり（`StateAndEnd`）を過ぎるか，`today` より先の日に着いたら，止める．起動は，始まりが入る日が列の中にあって，その日が `today` 以前のときだけ，その日と，そのゲームに 1 を足す（長さ 0 のセッションも数える）．
- 一覧にないゲームのセッションは捨てる．統合は `TargetOf` でたどる（いまと同じ）．

- [ ] **Step 1: 失敗するテストを書く**

`tests/YuukaDev.PlayLedger.Core.Tests/Reports/PlayTableTests.cs`:

```csharp
namespace YuukaDev.PlayLedger.Core.Tests;

public class PlayTableTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    private static DateOnly Dec(int day) => new(2026, 12, day);

    /// <summary>2026 年 12 月の，その日の UTC の時刻．</summary>
    private static DateTimeOffset At(int day, string time) =>
        new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    private static Game G(long id, string name) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, false, null, null);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    /// <summary>12-21 から 12-27 までの 7 日（UTC）の表．今日は 12-27，「いま」は 23:00．</summary>
    private static PlayTable Build(IReadOnlyList<Game> games, params Session[] sessions) =>
        PlayTable.Build(
            [.. Enumerable.Range(21, 7).Select(day => DayRange.For(Dec(day), TimeZoneInfo.Utc))], Dec(27),
            sessions, games, At(27, "23:00:00"), StalledAfter);

    // ちょうど日の境目（0:00:00）に始まったセッションは，後の日のもの．時間も起動も，後の日に入る
    [Fact]
    public void Build_SessionStartingExactlyAtADayBoundary_BelongsToTheLaterDay()
    {
        var table = Build([G(1, "A")], Closed(1, 1, At(23, "00:00:00"), At(23, "01:00:00")));

        var game = Assert.Single(table.Games);
        Assert.Equal(TimeSpan.Zero, game.TimesByDay[1]);                  // 12-22
        Assert.Equal(TimeSpan.FromHours(1), game.TimesByDay[2]);          // 12-23
        Assert.Equal([0, 0, 1, 0, 0, 0, 0], table.LaunchesByDay);
    }
}
```

同じ形で，次も書く:

- `PlayTableTests`:
  - `Build_SessionAcrossThreeDays_FillsEachDay`（12-22 22:00 〜 12-24 02:00 → 2 時間，24 時間，2 時間．起動は 12-22 に 1）
  - `Build_SessionsOutsideTheDays_AreIgnored`（最初の日より前に終わる，最後の日より後に始まる → `Games` は空，起動は全部 0）
  - `Build_SessionStartingBeforeTheDays_CountsTheTimeButNotTheLaunch`（12-20 22:00 〜 12-21 02:00 → 12-21 に 2 時間，起動 0）
  - `Build_ZeroLengthSessionOnTheFirstInstant_IsALaunch`（12-21 00:00:00 に始まって，同じ瞬間に終わる → `Games` は空，`LaunchesByDay[0]` は 1）
  - `Build_DaysAfterToday_AreNotCounted`（今日を 12-23 にして，12-25 のセッション → 時間にも起動にも入らない．12-23 から 12-25 にまたがるセッションは，12-23 の分だけ）
  - `Build_OpenSession_RunsUntilNowOrLastSeen`（確認が 90 秒以内 → 「いま」まで．90 秒より古い → 最後の確認まで）
  - `Build_MergedGame_CountsOnTheTarget`／`Build_SessionOfUnknownGame_IsDropped`
  - `Build_ShortDayOfDaylightSaving_UsesItsLength`（`TestZones.Minus8WithDst` の 2026-03-08 を含む 3 日．その日は 23 時間）
  - `Build_TenYearsOfDays_MatchesTheDayReportOfEachDay`（2017-01-01 から 2026-12-27 までの日の列．決まった規則で作った 200 件ほどのセッション（日をまたぐもの，同時に動くものを含む）．その中の 20 日ほどを選んで，その日の合計・起動・ゲームごとの時間が，`DayReportBuilder.Build` の値と同じ）
- `SessionCountingTests`:
  - `Rank_OrdersByTimeThenEarlierStartThenId`（時間が違う／時間が同じで始まりが違う／どちらも同じで ID が違う，の 3 組）

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*PlayTableTests"`．Expected: FAIL（`PlayTable` がない）
- [ ] **Step 3: `Rank`，`PlayTable` を実装し，`DayReportBuilder` と `PeriodReportBuilder` を，それを使う形に直す**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*PlayTableTests"`，`"*SessionCountingTests"`，`"*PeriodReportBuilderTests"`，`"*PeriodReportReaderTests"`，`"*DayReportBuilderTests"`，`"*DayReportReaderTests"` で PASS（後ろの 4 つは，中身を変えずに）
- [ ] **Step 5: 壊して，落ちるのを見る（1 か所）** — 始まりが入る日を探す所の比べ方を，1 つずらす（境目ちょうどを，前の日に入れる）→ `Build_SessionStartingExactlyAtADayBoundary_…` が落ちる．戻す．
- [ ] **Step 6: コミット**（`refactor(core): 順位の決まりを 1 か所にして，「日 × ゲーム」の表を取り出す`）

---

### Task 3: 年間ハイライトの集計（Core）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Reports/Streaks.cs`，`HighlightColors.cs`，`HighlightReport.cs`，`HighlightReportBuilder.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Reports/StreaksTests.cs`，`HighlightColorsTests.cs`，`HighlightReportBuilderTests.cs`（新規）

**Interfaces:**
- Consumes: `PlayTable`，`SessionCounting.Shares`（Task 2），`GameMerge.Follow`，`DayRange`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>いちばん長い連続を探す．</summary>
internal static class Streaks
{
    /// <summary>真が続く，いちばん長い並びの長さと，始まりの位置．同じ長さなら，先のもの．真が 1 つもなければ（0，0）．</summary>
    internal static (int Length, int Start) Longest(IReadOnlyList<bool> played);
}

/// <summary>年間ハイライトの，色の番号の割り当て．</summary>
internal static class HighlightColors
{
    /// <param name="topsByBucket">月（通算は年）ごとの，上位のゲームの位置（順位の順の並びの中の位置）．その月の 1 位が先．</param>
    /// <param name="gameCount">ゲームの数．</param>
    /// <param name="seriesCount">色を持つゲームの数の上限．</param>
    /// <returns>ゲームの位置ごとの，色の番号（0 から）．色を持たないゲームは null．</returns>
    internal static int?[] Assign(IReadOnlyList<IReadOnlyList<int>> topsByBucket, int gameCount, int seriesCount);
}

/// <summary>連続した日．</summary>
public sealed record Streak(int Days, DateOnly First, DateOnly Last);

/// <summary>年間ハイライトの表の 1 行．Game は，統合先をたどったあとのゲーム．</summary>
/// <param name="LongestStreak">このゲームの，いちばん長い連続日数．</param>
/// <param name="IsNew">新しいゲームか．通算では，いつも偽．</param>
/// <param name="SeriesIndex">色の番号（0 から）．色を持たないなら null．</param>
public sealed record HighlightGameRow(
    Game Game, TimeSpan Time, int SharePercent, int Launches, int LongestStreak, bool IsNew, int? SeriesIndex);

/// <summary>棒の区分 1 つ．</summary>
/// <param name="GameIndex"><see cref="HighlightReport.Games"/> の中の位置．null は「その他」．</param>
/// <param name="SharePercent">その棒の合計に対する割合（整数の %）．1 本の棒の区分を足すと 100．</param>
public sealed record HighlightSegment(int? GameIndex, TimeSpan Time, int SharePercent);

/// <summary>棒 1 本ぶん（年の集計は月，通算は年）．</summary>
/// <param name="First">その月の 1 日（通算は，その年の 1 月 1 日）．</param>
/// <param name="IsFuture">まだ来ていないか（First が，今日より先）．</param>
/// <param name="TopGameIndex">その月の 1 位（<see cref="HighlightReport.Games"/> の中の位置）．時間が 0 なら null．</param>
/// <param name="Segments">区分．下から積む順．時間が 0 なら空．</param>
public sealed record HighlightBucket(
    DateOnly First, bool IsFuture, TimeSpan Total, int? TopGameIndex, IReadOnlyList<HighlightSegment> Segments);

/// <summary>年間ハイライトの集計．</summary>
/// <param name="Year">集計した年．通算は null．</param>
/// <param name="FirstRecordedDay">記録のいちばん古い日．記録が 1 つもなければ null．</param>
/// <param name="NewGames">新しいゲームの数．通算は null．</param>
/// <param name="Launches">期間の中（今日まで）で始まったセッションの数．</param>
/// <param name="LongestStreak">いちばん長い連続．0 日なら null．</param>
/// <param name="StreakGames">いちばん長い連続の間に遊んだゲーム（Games の中の位置）．その間の時間の多い順．</param>
/// <param name="Games">時間が 0 より大きいゲーム．順位の順．</param>
/// <param name="Buckets">棒．早い順．年の集計は 12 本．通算は，日の列に出てくる年の数．</param>
public sealed record HighlightReport(
    int? Year, DateOnly Today, DateOnly? FirstRecordedDay, TimeSpan Total, int? NewGames, int Launches,
    Streak? LongestStreak, IReadOnlyList<int> StreakGames,
    IReadOnlyList<HighlightGameRow> Games, IReadOnlyList<HighlightBucket> Buckets);

public static class HighlightReportBuilder
{
    /// <param name="year">集計する年．通算は null．</param>
    /// <param name="days">集計する日の区間．年の集計は，その年の 1 月 1 日から 12 月 31 日まで．通算は，最初の日から今日まで．条件は <see cref="PlayTable.Build"/> と同じ．</param>
    /// <param name="firstStartByGame">ゲーム（記録されたままの ID）ごとの，最初のセッションの始まり．通算では使わない．</param>
    public static HighlightReport Build(
        int? year, IReadOnlyList<DayRange> days, DateOnly today, DateOnly? firstRecordedDay,
        IReadOnlyList<Session> sessions, IReadOnlyList<Game> games, IReadOnlyDictionary<long, DateTimeOffset> firstStartByGame,
        DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount);
}
```

**決まり（設計書 5.5，6.3，6.4）**

- 数字は，全部 `PlayTable.Build(days, today, …)` の結果から出す．`Games` は表の `Games`（順位の順）．`Total` は足し算．`Launches` は `LaunchesByDay` の足し算．割合は `SessionCounting.Shares`．
- **連続**: 全体は，「その日の合計が 0 より大きい」の並びを `Streaks.Longest` に渡す．長さが 0 なら `LongestStreak` は null，`StreakGames` は空．ゲームごとの `LongestStreak` は，「そのゲームの，その日の時間が 0 より大きい」の並びから．年をまたいで続いていても，渡された日の列の中だけで数える（年の集計は，年の端で切れる．通算は，全部の期間で数える）．
- **`StreakGames`**: いちばん長い連続の日に，時間が 0 より大きいゲーム．その間の時間の多い順（同じなら，`Games` の位置の小さい順）．
- **新しいゲーム**（`year` が null でないとき）: ゲームごとに，そのゲームへ統合をたどって着く，全部のゲーム（自分を含む）の「最初の始まり」のうち，いちばん早いものを取る．それが，最初の日の始まり（`days[0].StartUtc`）以後なら，新しい．`NewGames` は，`Games` の中の新しいゲームの数（その年の時間が 0 のゲームは，`Games` に出ないので，数えない）．`year` が null なら，`IsNew` は全部偽，`NewGames` は null．
- **棒**: 日の列を，`year` が null でなければ月ごと，null なら年ごとに，まとめる（日の列に出てくる順）．`First` は，その月の 1 日（通算は，その年の 1 月 1 日．通算の最初の年は，日の列が年の途中から始まっていても，1 月 1 日）．`IsFuture` は `First > today`．
- **上位 2 本**: その棒の中の時間が 0 より大きいゲームを，時間の多い順（同じなら，`Games` の位置の小さい順）に並べた，上から 2 本まで．`TopGameIndex` は，その 1 本目．
- **色**: `HighlightColors.Assign(棒ごとの上位, Games.Count, seriesCount)`．
  - 候補は，どこかの棒の上位に入ったゲーム．候補が `seriesCount` 本以下なら，全部が色を持つ．それより多ければ，候補のうち，位置の小さい（順位の高い）`seriesCount` 本だけが色を持つ．
  - 番号は，色を持つゲームを，「最初に上位に入った棒」の早い順に並べて，0 から振る．同じ棒なら，その棒の中で上のほうが先．
- **区分**（下から積む順）: 上位 2 本のうち，色を持つもの（その棒の中の順）．残り（棒の合計から，それを引いた分）が 0 より大きければ，最後に「その他」（`GameIndex` は null）．`SharePercent` は，区分の時間と，棒の合計を `SessionCounting.Shares` に渡す．

- [ ] **Step 1: 失敗するテストを書く**

`HighlightReportBuilderTests.cs`:

```csharp
namespace YuukaDev.PlayLedger.Core.Tests;

public class HighlightReportBuilderTests
{
    private static readonly TimeSpan StalledAfter = TimeSpan.FromSeconds(90);

    /// <summary>その日の UTC の時刻．</summary>
    private static DateTimeOffset At(int year, int month, int day, string time) =>
        new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero) + TimeSpan.Parse(time, CultureInfo.InvariantCulture);

    private static Game G(long id, string name, long? mergedInto = null) =>
        new(id, new GameKey(GameKind.Steam, id.ToString(CultureInfo.InvariantCulture)), name, null, false, mergedInto, null);

    private static Session Closed(long id, long gameId, DateTimeOffset start, DateTimeOffset end) =>
        new(id, gameId, start, end, end, SessionOrigin.Recorded);

    private static DayRange[] Days(DateOnly first, DateOnly last) =>
        [.. Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(offset => DayRange.For(first.AddDays(offset), TimeZoneInfo.Utc))];

    /// <summary>
    /// その年（UTC）を集計する．「いま」は，今日の 23:00．色は 7 つ．
    /// セッションは，ほかの年のものを混ぜてよい（集計には入らず，ゲームごとの最初の始まりにだけ効く）．
    /// </summary>
    private static HighlightReport BuildYear(int year, DateOnly today, IReadOnlyList<Game> games, params Session[] sessions) =>
        HighlightReportBuilder.Build(
            year, Days(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)), today,
            sessions.Length == 0 ? null : DayRange.DateOf(sessions.Min(session => session.StartUtc), TimeZoneInfo.Utc),
            sessions, games,
            sessions.GroupBy(session => session.GameId).ToDictionary(group => group.Key, group => group.Min(session => session.StartUtc)),
            new DateTimeOffset(today.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), StalledAfter, seriesCount: 7);

    // 同じ長さの連続が 2 つあれば，先のもの．日をまたぐセッションは，両方の日に入って，つながる．前の年に遊んだゲームは，新しいゲームではない
    [Fact]
    public void Build_TwoStreaksOfTheSameLength_PicksTheEarlierOne()
    {
        var report = BuildYear(2026, new DateOnly(2026, 12, 31), [G(1, "A"), G(2, "B")],
            Closed(1, 1, At(2025, 6, 1, "10:00:00"), At(2025, 6, 1, "11:00:00")),       // 前の年
            Closed(2, 1, At(2026, 3, 2, "23:00:00"), At(2026, 3, 4, "01:00:00")),       // 3/2 〜 3/4（26 時間）
            Closed(3, 2, At(2026, 3, 10, "10:00:00"), At(2026, 3, 10, "11:00:00")),
            Closed(4, 2, At(2026, 3, 11, "10:00:00"), At(2026, 3, 11, "11:00:00")),
            Closed(5, 2, At(2026, 3, 12, "10:00:00"), At(2026, 3, 12, "11:00:00")));

        Assert.Equal(new Streak(3, new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 4)), report.LongestStreak);
        Assert.Equal([0], report.StreakGames);                                           // A だけ
        Assert.Equal(["A", "B"], report.Games.Select(row => row.Game.DisplayName));
        Assert.Equal((false, true), (report.Games[0].IsNew, report.Games[1].IsNew));
        Assert.Equal(1, report.NewGames);
        Assert.Equal((3, 3), (report.Games[0].LongestStreak, report.Games[1].LongestStreak));
    }
}
```

`HighlightColorsTests.cs`:

```csharp
    // 候補が 7 本以下: 最初に上位に入った月の早い順に，番号を振る．同じ月なら，その月の 1 位が先
    [Fact]
    public void Assign_SevenOrFewerCandidates_NumbersThemInOrderOfAppearance()
    {
        // 1 月の上位は（位置 2，位置 0），2 月は（位置 0，位置 1）．位置 3 は，どの月の上位にも入らない
        var colors = HighlightColors.Assign([[2, 0], [0, 1]], gameCount: 4, seriesCount: 7);

        Assert.Equal(new int?[] { 1, 2, 0, null }, colors);
    }
```

同じ形で，次も書く:

- `StreaksTests`: `Longest_Empty_IsZero`／`Longest_AllFalse_IsZero`／`Longest_SingleTrue_IsOne`／`Longest_TwoRunsOfTheSameLength_PicksTheEarlier`／`Longest_RunAtTheEnd_IsFound`
- `HighlightColorsTests`:
  - `Assign_AddingALaterBucket_KeepsTheEarlierNumbers`（2 か月ぶんの割り当てと，3 か月目を足した割り当てで，はじめの 2 か月のゲームの番号が同じ）
  - `Assign_SevenCandidates_ColorsAll`／`Assign_EightCandidates_ColorsTheSevenHighestRanked`（位置 0〜7 が候補 → 位置 7 だけ null．番号は，色を持つ 7 本の，登場した順）
  - `Assign_NoCandidates_ColorsNothing`
- `HighlightReportBuilderTests`:
  - 連続: `Build_NoSessions_HasNoStreak`／`Build_SingleDay_IsAStreakOfOne`／`Build_GapBetweenDays_BreaksTheStreak`／`Build_StreakAcrossNewYear_IsCutAtTheYearEnd`（12-30 から 1-2 まで毎日 → 2026 年の集計は，12-30 〜 12-31 の 2 日）／`Build_AllTime_CountsTheStreakAcrossYears`（同じ入力で，通算は 4 日）／`Build_GameStreak_CountsOnlyThatGame`／`Build_StreakGames_AreOrderedByTimeInTheStreak`
  - 新しいゲーム: `Build_FirstPlayedThisYear_IsNew`／`Build_MergedSourcePlayedEarlier_IsNotNew`（B は A に統合．B のセッションが前の年，A のセッションがその年 → A は新しくない）／`Build_MergeLoop_DoesNotHang`（A → B → A）／`Build_NewGameWithOnlyAZeroLengthSession_IsNotCounted`／`Build_AllTime_HasNoNewGames`
  - 数字: `Build_MonthTotals_MatchThePeriodReportOfThatMonth`（同じ入力で，3 つの月の棒の合計が，その月の `PeriodReportBuilder.Build` の `Total` と同じ．12 本を足すと，年の `Total`）／`Build_Launches_CountZeroLengthSessions`／`Build_Shares_AddUpToOneHundred`／`Build_DaysAfterToday_AreNotCounted`（今日が 6-15 → 7 月からは `IsFuture` で，合計 0．6 月は，15 日までの分）
  - 棒と色: `Build_Year_HasTwelveBuckets`／`Build_TopTwoOfTheMonth_AreTheSegmentsFromTheBottom`（3 本遊んだ月 → 区分は，1 位，2 位，「その他」．割合を足すと 100）／`Build_SameTimeInTheMonth_PrefersTheHigherRankOfTheYear`／`Build_UncoloredTopGame_GoesIntoOther`（8 本が，月を替えて 1 位になる年．色を持たない 1 本が 1 位の月は，`TopGameIndex` がそのゲームで，区分は「その他」だけ）／`Build_AllTime_HasOneBucketPerYear`（`First` は，どれも 1 月 1 日）／`Build_AllTimeOfASingleDay_HasOneBucket`

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*HighlightReportBuilderTests"`．Expected: FAIL
- [ ] **Step 3: `Streaks`，`HighlightColors`，`HighlightReport`，`HighlightReportBuilder` を実装する**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*StreaksTests"`，`"*HighlightColorsTests"`，`"*HighlightReportBuilderTests"` で PASS
- [ ] **Step 5: 壊して，落ちるのを見る（2 か所まで）** — 同じ長さの連続で，後のものを選ぶようにする → `…PicksTheEarlierOne` が落ちる．統合元の最初の始まりを見ないようにする → `Build_MergedSourcePlayedEarlier_IsNotNew` が落ちる．戻す．
- [ ] **Step 6: コミット**（`feat(core): 年間ハイライトの集計を足す`）

---

### Task 4: 読む入口（Core）【重】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Storage/SessionRepository.cs`
- Create: `src/YuukaDev.PlayLedger.Core/Reports/HighlightReportReader.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Storage/SessionRepositoryTests.cs`（足す），`Reports/HighlightReportReaderTests.cs`（新規）

**Interfaces:**
- Consumes: `HighlightReportBuilder.Build`（Task 3），`SessionRepository.GetOverlapping`／`GetEarliestStart`，`GameRepository.GetAll`，`DayRange.For`／`DateOf`．
- Produces:

```csharp
// SessionRepository に足す
/// <summary>ゲーム（記録されたままの ID．統合はたどらない）ごとの，いちばん早く始まったセッションの始まり．セッションのないゲームは，入らない．</summary>
public IReadOnlyDictionary<long, DateTimeOffset> GetFirstStartsByGame();

/// <summary>データベースから，年（か通算）ぶんを読んで，集計する．</summary>
public static class HighlightReportReader
{
    /// <summary>範囲を決めて，重なるセッション，ゲーム，ゲームごとの最初の始まりを，1 つの読み取りのトランザクションで読んで，集計する．</summary>
    /// <param name="year">集計する年（1〜9999）．通算は null．</param>
    public static HighlightReport Read(
        PlayLedgerDatabase db, int? year, TimeZoneInfo zone, DateTimeOffset nowUtc, TimeSpan stalledAfter, int seriesCount);
}
```

**決まり（設計書 6.1，6.5）**

- 今日は `DayRange.DateOf(nowUtc, zone)`．記録のいちばん古い日は，`GetEarliestStart()` を `zone` で日にしたもの（なければ null）．
- 範囲: 年の集計は，その年の 1 月 1 日から 12 月 31 日まで（今日より先の日も，列には入れる．数えないのは，集計の部品）．通算は，記録のいちばん古い日から今日まで．**記録がない，または，いちばん古い日が今日より先なら，今日の 1 日だけ．**
- 全部の読み取り（いちばん早い始まり，重なるセッション，ゲームの一覧，ゲームごとの最初の始まり）を，1 つの読み取りのトランザクション（`BeginTransaction(deferred: true)`．確定せず，破棄で終える）の中で行う．形は `PeriodReportReader.Read` と同じ．
- ゲームごとの最初の始まりは，年の集計のときだけ読む（通算では，空の辞書を渡す）．

- [ ] **Step 1: 失敗するテストを書く**（補助の形は `PeriodReportReaderTests` と同じ: `TestDb.Create()`，`GameRepository.GetOrCreate`，`SessionRepository.Insert`／`Close`，`PlayLedgerDatabase.OpenReadOnly`）

  - `SessionRepositoryTests`: `GetFirstStartsByGame_ReturnsTheEarliestStartOfEachGame`（2 本のゲームに，2 つずつ）／`GetFirstStartsByGame_NoSessions_IsEmpty`／`GetFirstStartsByGame_OpenSession_Counts`
  - `HighlightReportReaderTests`:
    - `Read_Year_ReturnsTheTotalsOfThatYear`（前の年，その年，次の年にセッション → その年の分だけ．`FirstRecordedDay` は，前の年の日）
    - `Read_ZoneAheadOfUtc_PutsTheNewYearAtLocalMidnight`（UTC+9．UTC の 2025-12-31 15:30 〜 16:30 のセッションは，現地の 2026-01-01 00:30 〜 01:30 → 2026 年に 1 時間，1 月の棒に入る．2025 年には入らない）
    - `Read_SessionAcrossNewYear_IsSplitBetweenTheYears`（12-31 23:00 〜 1-1 01:00 → 1 時間ずつ．起動は，前の年）
    - `Read_AllTime_RunsFromTheEarliestDayToToday`（棒は，いちばん古い年から今年まで）
    - `Read_AllTimeWithoutRecords_UsesTodayOnly`（ゲームもセッションもない → 棒は今年の 1 本，合計 0，落ちない）
    - `Read_EarliestDayAfterToday_UsesTodayOnly`（「いま」より先に始まるセッションしかない → 通算は，今日の 1 日だけ．合計 0）
    - `Read_YearWithoutRecords_IsEmpty`（記録のない年 → 12 本，合計 0，`LongestStreak` は null）
    - `Read_MergedSourcePlayedInAnEarlierYear_IsNotNew`（`GameRepository.SetMergedInto` で統合 → 新しいゲームにならない）
    - `Read_AllTime_HasNoNewGames`
    - `Read_WhileAnotherConnectionIsWriting_SeesOneSnapshot`（`PeriodReportReaderTests` の，同じ意図のテストと同じ形）

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*HighlightReportReaderTests"`．Expected: FAIL
- [ ] **Step 3: `GetFirstStartsByGame`（`SELECT game_id, MIN(start_utc_ms) FROM sessions GROUP BY game_id`）と，`HighlightReportReader` を実装する**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*HighlightReportReaderTests"`，`"*SessionRepositoryTests"` で PASS．Core の全部のテストも通す（`dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests`）
- [ ] **Step 5: コミット**（`feat(core): 年間ハイライトを，1 回の読み取りで読む入口を足す`）

---

### Task 5: 読み直しの下地（Viewer）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/LoadKind.cs`，`ReloadLoop.cs`，`LoadFailure.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Day/DayLoadResult.cs`，`Periods/PeriodLoadResult.cs`，`Day/DayViewModel.cs`，`Periods/PeriodViewModel.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/ReloadLoopTests.cs`，`LoadFailureTests.cs`（新規）

**Interfaces:**
- Consumes: `DayViewModel.RefreshAsync`／`ShowResult`，`PeriodViewModel.RefreshAsync`／`ShowResult`（いまの形）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer;

/// <summary>読んだ結果の種類．</summary>
public enum LoadKind
{
    /// <summary>読めた．</summary>
    Loaded,

    /// <summary>データベースがまだない．</summary>
    NoDatabase,

    /// <summary>データベースのスキーマの版が，この画面の扱える版と違う．</summary>
    VersionMismatch,

    /// <summary>読めなかった．</summary>
    Failed,
}

// DayLoadResult と PeriodLoadResult に足す（4 つの入れ子の型が，それぞれの種類を返す）
/// <summary>結果の種類．</summary>
public abstract LoadKind Kind { get; }

/// <summary>
/// 読み直しの番を 1 つにまとめる．読んでいる途中に呼ばれたら，新しく読み始めない．
/// 読んでいる間に，見ているもの（<typeparamref name="TKey"/>）が変わっていたら，その結果は出さずに，終わったあと，いまのものをもう一度読む．
/// UI のスレッドから使う．
/// </summary>
/// <param name="current">いま見ているもの．</param>
/// <param name="prepare">呼んだスレッドで呼ぶ．「いま」の時刻などを取って，読む関数を返す．返した関数は，別のスレッドで呼ぶ．</param>
/// <param name="show">読んだ結果を出す．呼んだスレッドで呼ぶ．</param>
internal sealed class ReloadLoop<TKey, TResult>(Func<TKey> current, Func<TKey, Func<TResult>> prepare, Action<TKey, TResult> show)
{
    /// <summary>読み直す．</summary>
    public Task RunAsync();
}

/// <summary>読めなかったときの扱い．日，週・月，年間ハイライトの画面が，同じ決まりを使う．</summary>
internal static class LoadFailure
{
    /// <summary>前に読めた内容を残すか．読めなかった（Failed）で，同じものの内容を出しているときだけ，残す．</summary>
    public static bool KeepsShown(LoadKind kind, bool isShowingSame);

    /// <summary>知らせの文言．<paramref name="kind"/> が Loaded なら例外．</summary>
    public static string MessageOf(LoadKind kind, bool keepsShown, Localizer text);
}
```

**決まり**

- 見ているものが同じかは，`EqualityComparer<TKey>.Default` で比べる．キーは，日の画面が `DateOnly`，週・月の画面が `(PeriodUnit Unit, DateOnly Anchor)`（いまと同じ比べ方．期間ではなく，単位と基準の日）．
- 読む関数が例外を出したら，そのまま呼んだ側へ流す．そのあとも，次の `RunAsync` は読み始める（「読んでいる途中」の印を戻す）．
- `MessageOf` の対応は，いまの 2 つの画面と同じ: 残すなら `viewer.day.read_failed`．残さない Failed は `viewer.day.cannot_open`．NoDatabase は `viewer.day.no_database`．VersionMismatch は `viewer.day.version_mismatch`．
- `DayViewModel` と `PeriodViewModel` は，自分のループと分岐を消して，下地を使う．**公開の形も，動きも，変えない．** 週・月の画面が，読み始めの時刻を覚える所（60 秒の数え方）は，`prepare` の中に置く．「いま出している内容は，どれを読めたものか」（`_shownDate`，`_shownPeriod`）は，画面の側に残す．

- [ ] **Step 1: 失敗するテストを書く**（読みを待たせる合図は，`PeriodViewModelTests` の `Gate` と同じ形．`Sta` は使わず，`DayViewModelTests` の読み直しのテストと同じやり方で待つ）

  - `ReloadLoopTests`:
    - `RunAsync_Loads_ShowsTheResultOfTheCurrentKey`
    - `RunAsync_WhileALoadIsRunning_DoesNotStartAnother`（1 回目が待っている間の 2 回目は，読まずに戻る．読む関数が呼ばれるのは 1 回）
    - `RunAsync_WhenTheKeyChangesWhileLoading_SkipsTheStaleResultAndLoadsAgain`（`show` に届くのは，新しいキーの結果だけ）
    - `RunAsync_PreparesOnTheCallingThreadAndLoadsOnAnother`（`prepare` と，読む関数の，スレッドの ID を比べる）
    - `RunAsync_WhenTheLoadThrows_CanRunAgain`（1 回目の例外が呼んだ側に届き，2 回目は読める）
    - `RunAsync_NullableKey_ComparesByValue`（キーが `int?`．null と null は，同じ）
  - `LoadFailureTests`: `KeepsShown_…` の 4 つ（種類 4 つ × 同じものを出しているか）／`MessageOf_…` の 4 つ（4 つの文言）／`MessageOf_Loaded_Throws`

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ReloadLoopTests"`．Expected: FAIL
- [ ] **Step 3: 下地を実装し，2 つの結果の型に `Kind` を足し，2 つの画面の裏側を，下地を使う形に直す**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*ReloadLoopTests"`，`"*LoadFailureTests"`，`"*DayViewModelTests"`，`"*PeriodViewModelTests"`，`"*ViewerComposerTests"` で PASS（後ろの 3 つは，中身を変えずに）
- [ ] **Step 5: 壊して，落ちるのを見る（1 か所）** — キーが変わっていても出すようにする → `RunAsync_WhenTheKeyChangesWhileLoading_…` と，いまある `RefreshAsync_WhenThePeriodChangesWhileLoading_…` が落ちる．戻す．
- [ ] **Step 6: コミット**（`refactor(viewer): 読み直しのループと，読めなかったときの分岐を，1 か所にする`）

---

### Task 6: 年間ハイライトの読み元（Viewer）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Highlights/IHighlightReportSource.cs`，`HighlightLoadResult.cs`，`DatabaseHighlightReportSource.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/FakeHighlightReportSource.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/DatabaseHighlightReportSourceTests.cs`（新規），`TestData.cs`（足す）

**Interfaces:**
- Consumes: `HighlightReportReader.Read`（Task 4），`DatabaseReportLoader`，`LoadKind`（Task 5）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>年間ハイライトの画面が使う，集計の読み元．</summary>
public interface IHighlightReportSource
{
    /// <summary>年（通算は null）の集計を読む．UI のスレッドの外から呼ばれる．読めなかったときは，例外ではなく結果として返す．</summary>
    HighlightLoadResult Load(int? year, DateTimeOffset nowUtc);
}

/// <summary>年間ハイライトを読んだ結果．Loaded(HighlightReport Report)，NoDatabase，VersionMismatch，Failed の 4 つ．それぞれ <see cref="LoadKind"/> を返す．</summary>
public abstract record HighlightLoadResult { /* PeriodLoadResult と同じ形 */ }

/// <summary>呼ばれるたびに，データベースを読み取り専用で開いて，読んで，閉じる．ログの行の名前は <c>highlight</c>．</summary>
public sealed class DatabaseHighlightReportSource(
    string databasePath, TimeZoneInfo zone, TimeSpan stalledAfter, int seriesCount, Action<string> log) : IHighlightReportSource;

// tests: FakePeriodReportSource と同じ形（OnLoad と Calls）
public sealed class FakeHighlightReportSource : IHighlightReportSource
{
    public Func<int?, DateTimeOffset, HighlightLoadResult> OnLoad { get; set; }     // 何も決めなければ NoDatabase
    public List<(int? Year, DateTimeOffset NowUtc)> Calls { get; }
}

// tests: TestData に足す
/// <summary>年（通算は null）の集計（UTC）．ゲームは，1（A）から 9（I）の 9 本．範囲の決め方と，最初の始まりの作り方は，読む入口と同じ．</summary>
public static HighlightReport HighlightReportOf(int? year, DateTimeOffset nowUtc, int seriesCount, params Session[] sessions);
```

**決まり（設計書 9 章）**

- 中身は `DatabasePeriodReportSource` と同じ形（`DatabaseReportLoader.Read` の結果を，4 つの結果に写す）．
- `TestData.HighlightReportOf` は，渡したセッションから，記録のいちばん古い日と，ゲームごとの最初の始まりを作り，範囲（年は 1 月 1 日から 12 月 31 日．通算は，いちばん古い日から今日．なければ今日だけ）を決めて，`HighlightReportBuilder.Build` を呼ぶ．

- [ ] **Step 1: 失敗するテストを書く**（`DatabasePeriodReportSourceTests` と同じ形で）

  - `Load_NoDatabase_IsNoDatabase`（ファイルを作らない．ログに書かない）
  - `Load_WithSessions_ReturnsTheReportOfTheYear`／`Load_AllTime_ReturnsTheReportOfAllTime`
  - `Load_PassesTheZone`（UTC+9 で，年の境目が変わる）
  - `Load_PassesTheStalledAfter`（開いたままで，確認が 90 秒より古いセッション → 最後の確認までの長さ）
  - `Load_PassesTheSeriesCount`（色を 2 つにすると，3 本目に色がない）
  - `Load_VersionMismatch_IsVersionMismatch`／`Load_BrokenFile_IsFailed`
  - `Load_SameFailureTwice_LogsOnce`／`Load_AfterAFailure_LogsReadableAgain`

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DatabaseHighlightReportSourceTests"`．Expected: FAIL
- [ ] **Step 3: 実装する**
- [ ] **Step 4: 通ることを確かめる** — PASS
- [ ] **Step 5: コミット**（`feat(viewer): 年間ハイライトの読み元を足す`）

---

### Task 7: 積み上げ棒の図に，棒の下の 2 行目を足す（Viewer）【軽】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/Charts/StackedBarModel.cs`，`StackedBarChart.xaml`，`StackedBarChart.xaml.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/StackedBarChartTests.cs`（足す）

**Interfaces:**
- Produces:

```csharp
/// <summary>列の名前の下に出す，色の印と名前（年間ハイライトの，その月の 1 位）．</summary>
/// <param name="SeriesIndex">色の番号（0 から）．null は「その他」の色．</param>
/// <param name="Name">名前．入りきらなければ，末尾を省略する．マウスを載せると，全部が出る．</param>
public sealed record StackedBarCaption(int? SeriesIndex, string Name);

// StackedBarColumn の最後に，既定値つきの引数を足す（いまある呼び出しは，変えない）
public sealed record StackedBarColumn(
    string Label, string? TopText, IReadOnlyList<StackedBarSegment> Segments, ICommand? Command, StackedBarCaption? Caption = null);

// StackedBarChart に足す
/// <summary>列の名前の下の行の高さ．0 なら，行を取らない（既定）．</summary>
public double CaptionHeight { get; set; }      // DependencyProperty．既定は 0
```

**決まり（設計書 5.3，5.8）**

- 図の行は，上から，余地 20，棒の領域，列の名前 20，その下に `CaptionHeight`．列のボタンの中も，同じ行にそろえる．
- `Caption` が null の列は，その行に何も出さない．あれば，色の印（`SeriesChip`）と名前（11．`MutedBrush`）を，列の中央に置く．名前は，列の幅に収まらなければ，末尾を省略し（`TextTrimming="CharacterEllipsis"`），ツールチップに全部を出す．
- `CaptionHeight` が 0 のとき，図の高さと，中の並びは，いまと同じ（週・月の画面は，変わらない）．

- [ ] **Step 1: 実装する**
- [ ] **Step 2: テストを足す**（`StackedBarChartTests` の，いまある組み立ての補助を使う）

  - `Layout_WithoutCaptions_HasTheSameHeightAsBefore`（`CaptionHeight` が 0 → 高さは 20 + 棒の領域 + 20）
  - `Layout_WithCaptionHeight_AddsTheRow`（18 → 高さが 18 増える．棒の下の端の位置は，変わらない）
  - `Caption_Present_ShowsTheChipAndTheName`（印の `SeriesIndex` と，名前の文字）
  - `Caption_Null_ShowsNothingInTheRow`
  - `Caption_LongName_IsTrimmedAndHasTheFullNameAsToolTip`（12 列，幅 600 で，40 文字の名前）
  - `Columns_TwelveWithCaptions_FitInTheWidth`（幅 500，600，900 で，右端の列が，図の中に収まる）

- [ ] **Step 3: 通ることを確かめる** — `--filter-class "*StackedBarChartTests"`，`"*PeriodViewTests"`，`"*PeriodChartTests"` で PASS
- [ ] **Step 4: コミット**（`feat(viewer): 積み上げ棒の図に，棒の下の 2 行目を足す`）

---

### Task 8: 「年間ハイライト」の画面の裏側（Viewer）【重】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Highlights/HighlightViewState.cs`，`HighlightRows.cs`，`HighlightChart.cs`，`HighlightViewModel.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/ViewerDefaults.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/HighlightChartTests.cs`，`HighlightViewModelTests.cs`（新規），`ViewerDefaultsTests.cs`（足す）

**Interfaces:**
- Consumes: `IHighlightReportSource`，`HighlightLoadResult`，`FakeHighlightReportSource`，`TestData.HighlightReportOf`（Task 6），`ReloadLoop`，`LoadFailure`（Task 5），`StackedBarChartModel`，`StackedBarColumn`，`StackedBarCaption`（Task 7），`DurationAxis`，`PeriodLegendItem`，`GameTag`，`DisplayFormat`（Task 1）．
- Produces:

```csharp
// ViewerDefaults に足す
/// <summary>年間ハイライトの表が，最初に出すゲームの数．それより多ければ，「ほか N 本を表示」を出す．</summary>
public const int HighlightTopGames = 6;

namespace YuukaDev.PlayLedger.Viewer.Highlights;

/// <summary>年間ハイライトの画面を作り直すときに，次の画面へ渡す状態．</summary>
/// <param name="Year">見ている年．通算は null．</param>
/// <param name="IsFollowingThisYear">今年を追いかけているか．</param>
public sealed record HighlightViewState(int? Year, bool IsFollowingThisYear);

/// <summary>表の 1 行．</summary>
/// <param name="IsNew">「新しいゲーム」の札を出すか．</param>
/// <param name="HasChip">色の印を出すか（色を持つゲームだけ）．</param>
public sealed record HighlightGameRowViewModel(
    string Name, string? Tag, bool IsNew, bool HasChip, int? SeriesIndex,
    string TimeText, string ShareText, string LaunchesText, string StreakText);

/// <summary>最長連続の枠．</summary>
/// <param name="TitleText">「最長連続 23 日」．</param>
/// <param name="RangeText">「2026-03-02（月）〜 2026-03-24（火）」．</param>
/// <param name="GamesText">「この期間に遊んだゲーム 5 本」．</param>
/// <param name="Games">その間に遊んだゲーム（色の番号と名前）．色を持たないゲームは，「その他」の色．</param>
public sealed record HighlightStreakViewModel(string TitleText, string RangeText, string GamesText, IReadOnlyList<PeriodLegendItem> Games);

/// <summary>年間ハイライトの集計から，積み上げ棒の図と凡例のデータを作る（入力と結果だけ）．</summary>
internal static class HighlightChart
{
    /// <param name="commandOf">その棒（月の 1 日．通算は，年の 1 月 1 日）を選んだときの命令を作る関数（まだ来ていない棒には，呼ばない）．</param>
    public static StackedBarChartModel Build(HighlightReport report, DisplayFormat format, Localizer text, Func<DateOnly, ICommand> commandOf);

    /// <summary>凡例．色を持つゲームを，色の番号の順に．色を持たないゲームが 1 本でもあれば，最後に「その他」．</summary>
    public static IReadOnlyList<PeriodLegendItem> Legend(HighlightReport report, Localizer text);
}

public sealed class HighlightViewModel : ObservableObject, IRefreshable
{
    /// <param name="openMonth">月の棒を選んだときに呼ぶ（「週・月」の画面の，その月へ移る頼み．渡すのは，その月の 1 日）．</param>
    /// <param name="initial">作り直す前の状態．null なら，今年を見て，追いかける．追いかけていたなら，渡された年が古くても，今年．年が今年より先なら，今年．</param>
    public HighlightViewModel(
        IHighlightReportSource source, DisplayFormat format, Localizer text, TimeProvider time, TimeZoneInfo zone,
        Action<DateOnly> openMonth, HighlightViewState? initial = null);

    public int? Year { get; }                           // 見ている年．通算は null
    public bool IsFollowingThisYear { get; }
    public HighlightViewState State { get; }
    public bool IsAllTime { get; }
    public IReadOnlyList<int> Years { get; }            // 年の選択肢．新しい年が上
    public int? SelectedYear { get; set; }              // 年を選ぶ部品の選択．通算の間は null．null は受け付けない（無視する）
    public RelayCommand AllTimeCommand { get; }

    public string TotalText { get; }                    // 「812 時間 14 分」
    public string GamesPlayedText { get; }              // 「41」
    public string? NewGamesText { get; }                // 「うち新しいゲーム 12」．通算は null
    public string LaunchesText { get; }                 // 「1,204 回」
    public string StreakText { get; }                   // 「23 日」
    public string? StreakRangeText { get; }             // 「3/2〜3/24」．0 日なら null

    public string ChartTitle { get; }                   // 「月ごとの移り変わり」「年ごとの移り変わり」
    public string ChartCaption { get; }
    public IReadOnlyList<PeriodLegendItem> Legend { get; }
    public StackedBarChartModel? Chart { get; }         // 読めた集計を出している間だけ
    public HighlightStreakViewModel? Streak { get; }    // 最長連続が 0 日なら null

    public IReadOnlyList<HighlightGameRowViewModel> Games { get; }      // いま出している行（上位だけ，または全部）
    public string? MoreText { get; }                    // 「ほか 35 本を表示」「上位だけを表示」．行が 6 本以下なら null
    public RelayCommand ToggleMoreCommand { get; }
    public string? Message { get; }

    public Task SelectYearAsync(int year);
    public Task SelectAllTimeAsync();
    public Task RefreshAsync();
    public Task TickAsync();
    public Task ActivatedAsync();
}
```

**決まり（設計書 5.3，5.5，5.6）**

- **年の選択肢**: 今年から，「記録のいちばん古い年」まで，新しい年を上に並べる．記録のいちばん古い年は，最後に読めた集計の `FirstRecordedDay` の年（まだ読めていない，記録がない，その日が今日より先，のときは今年）．見ている年が，それより古ければ，見ている年まで並べる．中身が前と同じなら，一覧を入れ替えない（選ぶ部品の選択が，外れないように）．読めなかったときは，前の一覧のまま．
- **年を選ぶ**（`SelectYearAsync`，`SelectedYear` に入れる）: 今年より先は，今年にする．見ている年と同じなら，何もしない．今年なら追いかけ，過去の年なら追いかけない．「ほか N 本を表示」を閉じて，読む．`SelectedYear` に null が入ってきても，何もしない（通算へ移るのは，「通算」のボタンだけ）．
- **通算**（`SelectAllTimeAsync`）: すでに通算なら，何もしない．追いかけるのをやめ，「ほか N 本を表示」を閉じて，読む．通算の間，`SelectedYear` は null．
- **読み直し**（`TickAsync`．枠が 5 秒ごとに呼ぶ）: 今年が変わっていたら，年の選択肢を作り直す．今年を追いかけていて，見ている年が今年と違えば，新しい今年へ移って読む．そうでなければ，今年か通算を見ていて，前に読み始めてから 60 秒以上たっていれば（まだ一度も読んでいなければ，すぐ），読み直す．過去の年は，定期的には読まない．時間は，単調な時計（`TimeProvider.GetTimestamp`／`GetElapsedTime`）で数える（`PeriodViewModel` と同じ）．
- `ActivatedAsync` は，どの年を見ていても，読み直す．読み直しは `ReloadLoop`（キーは `int?`），読めなかったときは `LoadFailure`．
- **4 つの枠**: 合計は `DurationLong`．遊んだゲームは `Count(Games.Count)`．新しいゲームは `viewer.highlight.new_games` に `Count` を差す（`NewGames` が null なら，null）．起動は `viewer.day.launch_count` に `Count` を差す．最長連続は `viewer.period.day_count` に `Count` を差す（0 日は「0 日」）．その下の期間は `DateRangeShort(First, Last, withYear: 通算か)`（0 日なら null）．
- **図**（`HighlightChart.Build`）: 列は，棒ごと．名前は，年の集計が `MonthShort(First)`，通算が `Year(First.Year)`．棒の上の数字は，まだ来ていない棒は null，それ以外は `DurationShort(Total)`（0 でも「0:00」）．区分は，`Segments` の順のまま（色の番号は，そのゲームの `SeriesIndex`．「その他」は null）．ツールチップは `viewer.highlight.segment` に，棒の名前（年の集計は `Month(First)`，通算は `Year`），棒の合計（`h:mm`），区分の名前（「その他」は `viewer.period.other`），区分の時間（`h:mm`），区分の割合（`Percent`）を差す．棒の下の 2 行目は，`TopGameIndex` があれば，そのゲームの色の番号と名前．命令は，まだ来ていない棒は null，それ以外は `commandOf(First)`．目盛りは，いちばん高い棒の合計を `DurationAxis.For` に渡す（`PeriodChart.Build` と同じ．どの棒も 0 なら，目盛りの値は出さない）．
- **棒を選ぶ**: 年の集計では，`openMonth(その月の 1 日)`．通算では，`SelectYearAsync(その年)`．
- **最長連続の枠**: `LongestStreak` が null なら，null．題は `viewer.highlight.streak_title` に「N 日」を差す．期間は `DateRange(First, Last)`．本数は `viewer.highlight.streak_games` に `Count` を差す．
- **表**: 行は，集計の `Games` の順．時間は `DurationShort`，割合は `Percent`，起動は「N 回」，最長連続は「N 日」．札は `GameTag.Of`．「新しいゲーム」の札は `IsNew`．印は，`SeriesIndex` が null でないときだけ．閉じている間は，上から `HighlightTopGames` 本だけを出す．`MoreText` は，行がそれ以下なら null．閉じていれば `viewer.highlight.show_more`（N は，残りの本数），開いていれば `viewer.highlight.show_less`．`ToggleMoreCommand` で入れ替わる．読み直しでは，開け閉めを変えない．
- **知らせ**: 読めて，行がなく，起動も 0 なら，年の集計は `viewer.highlight.no_sessions`，通算は `viewer.highlight.no_sessions_all`．読めなかったときは `LoadFailure`．データベースがない，版が違う，開けない，のときは，数字を 0 の形にし，凡例・図・最長連続の枠・行を空にする（`PeriodViewModel.ShowNothing` と同じ）．
- 最初は，何も読まない（読むのは，枠が，この画面を選んだとき）．

- [ ] **Step 1: 失敗するテストを書く**（補助は `PeriodViewModelTests` と同じ形: 日本語，UTC，時計は `TestData.Now`（2026-12-22 23:00），読み元は `TestData.HighlightReportOf` を返す `FakeHighlightReportSource`，`openMonth` は，呼ばれた日を覚える一覧）．命令（`Command.Execute`）は，読み終わりを待たずに戻るので，そのあとの確かめは，このクラスに足す補助 `WaitUntil(Func<bool> condition)`（`Assert.True(SpinWait.SpinUntil(condition, WaitLimit))`．`WaitLimit` は 10 秒）で待つ

```csharp
    // 通算で年の棒を選ぶと，同じ画面のまま，その年になって，その年を読む
    [Fact]
    public async Task ChartColumn_OfAYearInAllTime_SwitchesToThatYear()
    {
        var x = Make(sessions: [Closed(1, 1, At("10:00:00").AddYears(-1), At("11:00:00").AddYears(-1)), Closed(2, 1, At("10:00:00"), At("11:00:00"))]);
        await x.ViewModel.SelectAllTimeAsync();

        Assert.Equal(["2025", "2026"], x.ViewModel.Chart!.Columns.Select(column => column.Label));
        x.ViewModel.Chart.Columns[0].Command!.Execute(null);
        await WaitUntil(() => x.ViewModel.Year == 2025 && x.Source.Calls.Count == 2);

        Assert.Equal((2025, false, false), (x.ViewModel.Year, x.ViewModel.IsAllTime, x.ViewModel.IsFollowingThisYear));
        Assert.Equal(2025, x.Source.Calls[^1].Year);
        Assert.Empty(x.Opened);                                          // 「週・月」の画面へは，移らない
    }
```

同じ形で，次も書く（`HighlightViewModelTests`）:

- 作るとき: `Constructor_Default_ShowsThisYearAndFollows`／`Constructor_PastYearState_KeepsIt`／`Constructor_FollowingStateWithAnOldYear_ShowsThisYear`／`Constructor_YearAfterThisYear_ShowsThisYear`／`Constructor_AllTimeState_KeepsAllTime`／`Constructor_ReadsNothing`
- 年の選択肢: `Years_BeforeLoading_IsThisYearOnly`／`Years_NoRecords_IsThisYearOnly`／`Years_FirstRecordIn2024_ListsDownTo2024`（[2026, 2025, 2024]．間の年に記録がなくても並ぶ）／`Years_FirstRecordAfterToday_IsThisYearOnly`／`Years_AfterAFailedLoad_KeepsTheList`／`Years_Unchanged_KeepsTheSameInstance`
- 年と通算: `SelectYearAsync_PastYear_LoadsItWithoutFollowing`／`SelectYearAsync_ThisYear_FollowsAgain`／`SelectYearAsync_SameYear_DoesNothing`／`SelectYearAsync_AfterThisYear_ShowsThisYear`／`SelectAllTimeAsync_LoadsWithNoYear`（読み元に null が渡る．`SelectedYear` は null）／`SelectYearAsync_FromAllTime_ReturnsToTheSameYearAsBefore`／`SelectedYear_Set_LoadsThatYear`／`SelectedYear_SetToNull_IsIgnored`／`AllTimeCommand_Executed_SwitchesToAllTime`
- 枠と数字: `Loaded_ShowsTheFourTiles`（起動が 1,204 回になる入力で，桁の区切り．新しいゲーム．「3/2〜3/24」）／`Loaded_AllTime_HidesNewGamesAndPutsTheYearInTheStreakRange`／`Loaded_NoStreak_HidesTheRangeAndTheStreakPanel`／`Loaded_Streak_ShowsThePanelWithItsGames`
- 図: `Chart_Year_HasTwelveColumnsWithMonthNames`／`Chart_FutureMonth_HasNoTopTextAndNoCommand`／`Chart_PastMonthWithoutRecords_ShowsZeroAndCanBeSelected`／`Chart_Column_ShowsTheTopGameUnderTheBar`／`ChartColumn_OfAMonth_AsksToOpenThatMonth`（`openMonth` に，その月の 1 日）／`ChartTitle_FollowsYearOrAllTime`
- 表: `Games_MoreThanSix_ShowsTheTopSixAndTheMoreText`（9 本 → 6 行，「ほか 3 本を表示」）／`ToggleMore_ShowsAllAndThenTheTopAgain`／`Refresh_KeepsTheTableExpanded`／`SelectYearAsync_CollapsesTheTable`／`Games_SixOrFewer_HasNoMoreText`／`Games_NewGame_HasTheNewTag`／`Games_AllTime_HasNoNewTag`／`Games_UncoloredGame_HasNoChip`
- 読み直し: `TickAsync_ThisYearAfterSixtySeconds_Reloads`／`TickAsync_ThisYearJustBeforeSixtySeconds_DoesNotReload`（59.999 秒）／`TickAsync_PastYear_DoesNotReload`／`TickAsync_AllTime_Reloads`／`TickAsync_WhenTheYearChanges_MovesToTheNewYear`（追いかけているとき．選択肢に 2027 が足される）／`TickAsync_WhenTheYearChanges_KeepsThePastYear`／`TickAsync_WhenTheYearChanges_KeepsAllTime`／`ActivatedAsync_PastYear_Reloads`
- 読めないとき: `Refresh_FailedAfterLoaded_KeepsTheContentAndTellsIt`／`Refresh_FailedForAnotherYear_ShowsNothing`／`Refresh_NoDatabase_ShowsNothing`／`Refresh_VersionMismatch_ShowsNothing`／`Refresh_LoadedAfterFailed_ClearsTheMessage`／`Refresh_YearWithoutRecords_TellsIt`／`Refresh_AllTimeWithoutRecords_TellsIt`
- 競合: `SelectYearAsync_WhileALoadIsRunning_EndsUpShowingTheNewYear`（読みを待たせている間に，年を替える → 出ている内容は，新しい年のもの）

`HighlightChartTests`:

- `Build_Segments_AreTopTwoAndOtherFromTheBottom`（色の番号，値（秒），ツールチップの文字: 「2026 年 3 月  合計 10:00」と「A  6:00（60%）」）
- `Build_UncoloredTopGame_IsOtherInTheBarButNamedUnderIt`（区分は「その他」だけ．棒の下は，そのゲームの名前と，「その他」の色）
- `Build_AllTime_LabelsTheColumnsWithYears`／`Build_NoTime_HasNoTickLabels`／`Build_Ticks_FitTheHighestBucket`
- `Legend_ListsTheColoredGamesBySeriesIndexThenOther`／`Legend_AllColored_HasNoOther`

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*HighlightViewModelTests"`．Expected: FAIL
- [ ] **Step 3: `HighlightViewState`，`HighlightRows`，`HighlightChart`，`HighlightViewModel`，`ViewerDefaults.HighlightTopGames` を実装する**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*HighlightViewModelTests"`，`"*HighlightChartTests"`，`"*ViewerDefaultsTests"` で PASS．読みを待たせるテスト（競合と，`TickAsync` の 60 秒）だけ，3 回続けて通す
- [ ] **Step 5: 壊して，落ちるのを見る（2 か所まで）** — 過去の年でも 60 秒ごとに読むようにする → `TickAsync_PastYear_DoesNotReload` が落ちる．読み直しで表を閉じるようにする → `Refresh_KeepsTheTableExpanded` が落ちる．戻す．
- [ ] **Step 6: コミット**（`feat(viewer): 「年間ハイライト」の画面の裏側を足す`）

---

### Task 9: 「年間ハイライト」の画面の見た目（Viewer）【軽】

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Highlights/HighlightView.xaml`，`HighlightView.xaml.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/HighlightViewTests.cs`（新規）

**Interfaces:**
- Consumes: `HighlightViewModel`（Task 8），`StackedBarChart`（`PlotHeight`，`MaxBarWidth`，`CaptionHeight`．Task 7），`SeriesChip`，`Themes/Controls.xaml`（`ChoiceBox`，`ChoiceBoxItem`，`ChoiceButton`，`BarButton`），`Themes/ReportStyles.xaml`（`CaptionText`，`HeaderText`，`TagText`，`GameNameText`，`MessageTextStyle`）．
- Produces: `HighlightView`（`UserControl`．`DataContext` は `HighlightViewModel`．手順は持たない）．名前を付ける部品: `YearBox`，`AllTimeButton`，`MessageText`，`ChartSection`，`LegendList`，`BarChart`，`StreakPanel`，`TableHeader`，`RowList`，`MoreButton`．

**並べ方（設計書 5.3，5.8．土台は `Periods/PeriodView.xaml`）**

全体は，縦にスクロールする（`PeriodView.xaml` と同じ `ScrollViewer` と余白）．上から:

1. 操作の行: 年を選ぶ部品（`ComboBox`．`ChoiceBox`．`ItemsSource` は `Years`，`SelectedItem` は `SelectedYear` と双方向．ツールチップは `viewer.highlight.year_tooltip`），「通算」（`RadioButton`．`ChoiceButton`．`IsChecked` は `IsAllTime` を片方向，命令は `AllTimeCommand`）．
2. 4 つの枠: 合計，遊んだゲーム，起動，最長連続．それぞれ，`GridBrush` の線（太さ 1），角丸 8，中の余白 12，幅の下限 150 の枠に，ラベル（`CaptionText`），数字（24，太字），その下の行（12．`MutedBrush`．null なら出さない）を入れる．横に並べ，入りきらなければ折り返す（`WrapPanel`）．
3. 知らせ（`MessageTextStyle`）．
4. 図の部分（`Chart` が null なら，まるごと出さない）: 題（`ChartTitle`．14，太め），説明（`ChartCaption`．`CaptionText`．折り返す），凡例（`PeriodView.xaml` と同じ並べ方），図（`PlotHeight="170"`，`MaxBarWidth="30"`，`CaptionHeight="18"`）．
5. 最長連続の枠（`Streak` が null なら出さない）: 2 と同じ線と角丸の枠に，題（14，太め），期間，本数（`CaptionText`），ゲームの並び（色の印と名前．凡例と同じ並べ方．折り返す）．
6. 表: 見出しの行（行がなければ出さない），行，「ほか N 本を表示」（`BarButton`．文字は `MoreText`．null なら出さない）．列は，名前（下限 190．`SharedSizeGroup`），時間 72，割合 56，起動 80，最長連続 72．数字は右寄せ．名前の左に，色の印（`HasChip` が偽なら，場所は取るが，見せない）．名前の右に，種別の札（`TagText`），「新しいゲーム」の札（`IsNew` が偽なら出さない．見た目は，種別の札と同じ）．見出しは `viewer.day.column.game`／`time`／`share`，`viewer.day.launches`，`viewer.highlight.longest_streak`．

- [ ] **Step 1: 実装する**
- [ ] **Step 2: テストを書く**（`PeriodViewTests` と同じ形: `Sta.Run`，色の一覧を入れた `ResourceDictionary`，`BindingErrorWatch`）

  - `Build_WithAReport_HasNoBindingErrors`（年と通算．4 つのテーマ × 日本語と英語）
  - `Build_WithoutAReport_HidesTheChartTheStreakAndTheTable`（データベースがないとき: 図の部分，最長連続の枠，表の見出し，「ほか N 本を表示」が出ない．知らせは出る）
  - `Tiles_ShowTheFourNumbers`／`Tiles_AllTime_HideTheNewGamesLine`
  - `YearBox_ListsTheYears`／`YearBox_InAllTime_HasNoSelection`／`AllTimeButton_InAllTime_IsChecked`
  - `Table_UncoloredRow_KeepsTheNameAligned`（色を持つ行と，持たない行で，名前の左の位置が同じ）
  - `Table_NewGame_ShowsTheNewTag`／`MoreButton_Clicked_ShowsAllRows`（`VisualTree.Click`）
  - `LongNames_AreTrimmedEverywhere`（60 文字の名前: 棒の下，最長連続の枠，表．幅 700 で，中身が，画面の幅を超えない）
  - `NarrowWindow_WrapsTheTiles`（幅 420 で，4 つの枠が折り返し，横にはみ出さない）

- [ ] **Step 3: 通ることを確かめる** — `--filter-class "*HighlightViewTests"`，`"*TextKeysTests"`，`"*ThemeColorNamesTests"` で PASS（画面とコードが引く文言と色の名前が，全部あることは，いまある 2 つのテストが見る）
- [ ] **Step 4: コミット**（`feat(viewer): 「年間ハイライト」の画面の見た目を足す`）

---

### Task 10: 画面から画面へ移る口と，枠の配線（Viewer）【重】

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/Periods/PeriodViewModel.cs`，`ViewerComposer.cs`，`MainWindow.xaml`，`App.xaml.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/PeriodViewModelTests.cs`，`ViewerComposerTests.cs`，`MainWindowTests.cs`（足す・直す）

**Interfaces:**
- Consumes: `HighlightViewModel`，`HighlightViewState`（Task 8），`HighlightView`（Task 9），`IHighlightReportSource`，`DatabaseHighlightReportSource`，`FakeHighlightReportSource`（Task 6）．
- Produces:

```csharp
// PeriodViewModel に足す
/// <summary>
/// ほかの画面から，月を指して開く入口．単位を月にして，その月を見せる．今月なら，今日を基準の日にして，追いかける．今月より先を指されたら，今月にする．
/// それ以外は，その月の 1 日を基準の日にして，追いかけない．ここでは読まない（枠が，この画面を選んだときの読み直しで読む）．
/// </summary>
public void ShowMonth(DateOnly dayInTheMonth);

// ViewerComposer: コンストラクターの periodSource の次に，引数を足す
public ViewerComposer(
    ResourceDictionary resources, Action<Localizer> setCurrentText, IDayReportSource daySource, IPeriodReportSource periodSource,
    IHighlightReportSource highlightSource, IDisplaySettingsStore store, /* 以下は，いまのまま */ …);
```

**決まり（設計書 5.1，5.4，5.7）**

- ナビの並びは，上から「日」，「週・月」，「年間ハイライト」（`viewer.nav.highlight`），「設定」．
- `ViewerComposer` は，年間ハイライトの裏側を作るとき，「月を開く」頼みの受け口（自分の private なメソッド）を渡す．受け口は，**いま並べている**週・月の画面の `ShowMonth(日)` を呼んでから，枠の選択を，週・月の画面の項目にする（順は，`OpenDay` と同じ．先に見せてから，選ぶ）．
- 作り直し（言語，テーマ）で，年間ハイライトの `State`（見ている年か通算，追いかけているか）を，新しい裏側へ渡す．
- `MainWindow.xaml` に，`HighlightViewModel` の `DataTemplate`（`x:Shared="False"`）を足す．
- `App.xaml.cs` は，`new DatabaseHighlightReportSource(databasePath, zone, TrackerOptions.Default.SleepGap, ViewerDefaults.SeriesCount, log.Write)` を渡す．

- [ ] **Step 1: 失敗するテストを書く**

`ViewerComposerTests` の補助（`Compose`，`Make`）に，年間ハイライトの読み元（`FakeHighlightReportSource`．既定は，何も決めていないもの）を渡せるようにする．

```csharp
    // 年間ハイライトで月の棒を選ぶと，週・月の画面が，月の単位でその月を見せ，ナビの選択も「週・月」に移る
    [Fact]
    public void HighlightColumn_OfAMonth_ShowsThatMonthOnThePeriodScreen() => Sta.Run(() =>
    {
        var source = new FakeHighlightReportSource
        {
            OnLoad = (year, nowUtc) => new HighlightLoadResult.Loaded(TestData.HighlightReportOf(year, nowUtc, ViewerDefaults.SeriesCount)),
        };
        var x = Make(clock: new FakeTimeProvider(TestData.Now), highlightSource: source);        // 2026-12-22
        var highlight = ScreenOf<HighlightViewModel>(x.Composer);
        x.Composer.Shell.Selected = x.Composer.Shell.Screens.Single(screen => ReferenceEquals(screen.ViewModel, highlight));
        Task.Run(highlight.RefreshAsync).GetAwaiter().GetResult();

        highlight.Chart!.Columns[2].Command!.Execute(null);                                       // 3 月

        var period = ScreenOf<PeriodViewModel>(x.Composer);
        Assert.Same(period, x.Composer.Shell.Selected.ViewModel);
        Assert.Equal(
            (PeriodUnit.Month, new DateOnly(2026, 3, 1), false),
            (period.Unit, period.Anchor, period.IsFollowingToday));
    });
```

同じ形で，次も書く:

- `PeriodViewModelTests`: `ShowMonth_PastMonth_ShowsItAsAMonthWithoutFollowing`／`ShowMonth_ThisMonth_FollowsToday`（基準の日は今日）／`ShowMonth_MonthAfterThisMonth_ShowsThisMonth`／`ShowMonth_FromTheWeekUnit_SwitchesToTheMonthUnit`（期間の名前，「◀」「▶」のツールチップ，「今月」が，月のものになる．「▶」が使えるかも，伝わる）／`ShowMonth_ReadsNothing`／`ShowMonth_WhileALoadIsRunning_EndsUpShowingThatMonth`
- `ViewerComposerTests`:
  - `Constructor_BuildsTheScreensInTheLanguageAndLoadsTheTheme`（直す）: 並びが `["Day", "Week / Month", "Highlights", "Settings"]`，型が `DayViewModel`，`PeriodViewModel`，`HighlightViewModel`，`SettingsViewModel`．ほかに，ナビの項目の数を確かめているテストも，4 つに合わせて直す．
  - `HighlightColumn_OfThisMonth_MakesThePeriodScreenFollowToday`
  - `HighlightColumn_SelectedAfterARebuild_UsesTheNewPeriodScreen`（言語を替えたあとの年間ハイライトで棒を選ぶ → 新しい週・月の画面が，その月を見せる．古い画面は，変わらない）
  - `ApplyLanguage_KeepsTheHighlightYear`（過去の年にして，言語を替える → 新しい裏側の `State` が同じ）／`ApplyTheme_KeepsAllTime`
  - `HighlightColumn_ClickedInTheWindow_SwitchesToThePeriodView`（ウィンドウで，3 月の列のボタンを `VisualTree.Click` → 中身が `PeriodView` に替わり，ナビの選択が「週・月」，期間の名前が「2026 年 3 月」）
  - `Navigation_BackToHighlights_KeepsTheYear`（過去の年にして，月の棒で週・月へ移り，ナビで年間ハイライトに戻る → 同じ年）
- `MainWindowTests`: `Layout_WithTheHighlightScreen_ShowsTheHighlightView`．足した `DataTemplate` に `x:Shared="False"` があることは，いまある `ScreenTemplates_AreAllNotShared` が見る．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ViewerComposerTests"`．Expected: FAIL
- [ ] **Step 3: `PeriodViewModel.ShowMonth`，`ViewerComposer`，`MainWindow.xaml`，`App.xaml.cs` を実装する**
- [ ] **Step 4: 通ることを確かめる** — `--filter-class "*ViewerComposerTests"`，`"*PeriodViewModelTests"`，`"*MainWindowTests"`，`"*ScreenTemplateSelectorTests"` で PASS
- [ ] **Step 5: コミット**（`feat(viewer): 「年間ハイライト」を枠に並べ，月の棒から「週・月」へ移れるようにする`）

---

### Task 11: 見本のデータベース，文書，全体の確認【軽】

**Files:**
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/SampleDatabase.cs`，`SampleDatabaseTests.cs`
- Modify: `README.md`，`docs/superpowers/plans/2026-12-22-playledger-roadmap.md`

**Interfaces:**
- Produces（テストのプロジェクトの中だけ．製品には入れない）:

```csharp
/// <summary>手で動かす確認と，重さを測るための，見本のデータベースを作る．中身は，毎回同じ（乱数の種を固定する）．</summary>
public static class SampleDatabase
{
    /// <summary>
    /// <paramref name="path"/> に，<paramref name="lastDay"/> までの <paramref name="years"/> 年ぶんの記録を作る（UTC の日付で）．
    /// ゲームは 12 本（名前は <c>Sample Game 01</c> から <c>Sample Game 12</c>．Steam と，エミュレータ（機種は <c>PS2</c>）を混ぜる）．
    /// 1 日に 0〜20 個のセッション．遊ばない日，20 日を超える連続，年をまたぐ連続，日をまたぐセッション，同時に動く 2 本を含む．
    /// 遊ぶゲームは，時期で入れ替わる（どの年も，月の上位 2 本に入るゲームが，8 本を超える）．
    /// </summary>
    public static void Create(string path, DateOnly lastDay, int years);
}
```

- [ ] **Step 1: `SampleDatabase` と，テストを書く**

  - `Create_TwoYears_CanBeReadAsYearsAndAllTime`（一時フォルダに 2 年ぶん．`DatabaseHighlightReportSource` で，年と通算が読める）
  - `Create_TwoYears_MonthsAddUpToTheYearAndYearsToAllTime`（月の棒を足すと年の合計．年の合計を足すと通算の合計．設計書のゴール 7）
  - `Create_TwoYears_HasMoreThanSevenCandidatesAndALongStreak`（色を持たないゲームが 1 本以上．最長連続が 20 日を超える）
  - `Create_Twice_MakesTheSameContent`（2 回作って，通算の合計と，起動の数が同じ）
  - `Export_WhenAPathIsGiven_WritesTenYearsAndTheTimings`: 環境変数 `PLAYLEDGER_SAMPLE_DB` に場所が入っているときだけ動く（`Assert.SkipUnless`．入っていなければ飛ばす）．その場所に，今日までの 10 年ぶんを作り，今年と通算を，3 回ずつ読んで，かかった時間（ミリ秒）と，セッションの数を，同じフォルダの `sample-timing.txt` に書く．時間で，合否は決めない．

- [ ] **Step 2: README を直す**
  - 「主な機能」の頭の「いま使えるのは，…」に，「年間ハイライト」の画面を足す．
  - 「週・月」の画面の行の次に，行を足す: 「「年間ハイライト」の画面: 年か通算を選んで，合計，遊んだゲームの数（うち新しいゲーム），起動の回数，最長連続，月ごとの積み上げ棒（その月の上位 2 本とその他）と，その月の 1 位，ゲームごとの時間・割合・起動・最長連続を見られます．月の棒を選ぶと，「週・月」の画面のその月に移ります．通算では，棒が年ごとになり，年の棒を選ぶと，その年に移ります．今年と通算を見ている間は，60 秒ごとに読み直します．」
  - 「残りの画面（…）は，まだありません．」から，「年間ハイライト」を外す．ほかに，画面の一覧を書いている所があれば，同じように直す．
- [ ] **Step 3: 順番表の，計画 2 の行に，計画 2e の状態を書く**（実装が済んだこと．dev に入れた PR の番号は，入れたあとに，依頼者が書く）
- [ ] **Step 4: 全体を通す** — Run: `dotnet build PlayLedger.slnx -c Release`（警告 0，エラー 0）→ `dotnet test --solution PlayLedger.slnx -c Release --no-build`（失敗 0．飛ばすテストが増えるのは，`Export_…` の 1 件だけ）．Core の行カバレッジが 80% 以上（CI と同じ指定で）．
- [ ] **Step 5: コミット**（テストと見本で 1 つ: `test(viewer): 見本のデータベースと，数字のつながりの確認を足す`．文書で 1 つ: `docs: README と順番表に，年間ハイライトを書く`）

---

## 手で動かす確認（ユーザーに断ってから，依頼者が行う．途中では止めず，最後にまとめて渡す）

実機に入れるときは，記録係，画面，止める役を，同じ版に入れ替える（README の手順．画面を閉じてもらい，記録係は，トレイの「記録を止めて終了」で，ユーザーに止めてもらう）．見本のデータベースは，`PLAYLEDGER_SAMPLE_DB` に場所を入れて `Export_…` のテストを動かして作り，画面を `--database` で，その場所に向けて開く（本物のデータベースには，触らない）．

1. 本物の記録で，年間ハイライトの今月の棒の上の数字が，「週・月」の画面の今月の合計と合う．
2. 月の棒を選ぶと，「週・月」の画面の，その月（単位は月）に移り，ナビの選択も「週・月」になる．今月の棒からは，今日を追いかける月になる．まだ来ていない月は，選べない．ナビで年間ハイライトに戻ると，前に見ていた年のまま．
3. 「通算」で，棒が年ごとになる．年の棒を選ぶと，その年になる．通算から，前に見ていた年と同じ年にも，戻れる．
4. 見本のデータベース（10 年ぶん）で，今年，過去の年，通算を見る．`sample-timing.txt` の時間が，1 秒を超えていないか（設計書 6.6）．開いたとき，年を替えたときに，画面が固まらないか．
5. 見本のデータベースで，8 本より多いゲームの色（色を持たないゲームが 1 位の月は，棒が「その他」の色で，下に名前が出る），最長連続の枠，年をまたぐ連続（年では切れ，通算ではつながる）．
6. 4 つのテーマで，棒の色の見分け，4 つの枠の線，「新しいゲーム」の札．言語とテーマを切り替えても，見ている年（か通算）が残る．英語で，月の名前と期間が，英語の形になる．
7. 「ほか N 本を表示」を開いたまま，60 秒の読み直しをまたぐ → 開いたまま．年を替えると，閉じる．
8. 長い名前のゲームがあるときの，棒の下の 1 位，最長連続の枠，表．ウィンドウを最小の幅まで縮めたときの，4 つの枠と，12 本の棒．
9. 記録中に，今月の棒が，1 分ごとに伸びる．
10. `--database` で，何もないフォルダを指して開く → 年間ハイライトに「まだ記録がありません．…」が出て，年の選択肢は今年だけで，落ちない．

## 設計書との対応

| 設計書 | Task |
|---|---|
| 5.1 ナビ（「年間ハイライト」） | 10 |
| 5.3 年と通算の操作 | 8，9 |
| 5.3 上の 4 つの枠 | 3，8，9 |
| 5.3 月ごとの移り変わり | 3，7，8，9 |
| 5.3 最長連続の枠 | 3，8，9 |
| 5.3 ゲームの表 | 3，8，9 |
| 5.3 通算，何もないとき | 3，4，8 |
| 5.4 年間ハイライト → 週・月，通算 → 年 | 8，10 |
| 5.5 年間ハイライトの色 | 3 |
| 5.6 読み直し（年間ハイライト） | 5，8 |
| 5.7 引き継ぐ状態（年間ハイライト） | 10 |
| 5.8 大きさ | 7，9 |
| 6.1（年，通算），6.3（連続日数，新しいゲーム），6.4，6.5 | 2，3，4 |
| 6.6 重さ | 2（回し方），11（見本で測る） |
| 7 章（残りの行） | 1 |
| 9 章 | 5，6，8 |
| 10 章 | 各 Task．実機は「手で動かす確認」 |
| 計画 2d からの持ち越し（順位の決まり，読み直しのループ） | 2，5 |

## 実装のときに変えたこと

計画の文面と，できあがったものが違う所．理由は，実装の途中の判定と，2 回のレビュー．

1. **凡例の「その他」**（Task 8）: 計画は「色を持たないゲームが 1 本でもあれば，最後に『その他』」と書いたが，「どこかの棒に『その他』の区分があれば」に直した．色を持つゲームも，上位 2 本に入らない月の棒では「その他」に入るので，全部のゲームが色を持つ年で，図にある色が凡例に出ないことがあった（最後のレビューの指摘）．
2. **英語の「最長連続」の題**（Task 1）: `Longest streak: {0}` ではなく `Longest streak (days): {0}`．英語の「N 日」は数字だけなので，単位が分からなくなるため．
3. **年の選択肢を入れ替えたあとの通知**（Task 8・9）: 選択肢（`Years`）を入れ替えたら，そのあとに `SelectedYear` の変更通知を出す．選ぶ部品は，選択肢が替わると選択を外して，null を書き戻すため．
4. **「いま出している内容」の持ち方**（Task 8）: 「まだ何も出していない」と「通算を出している」を，別の印で区別して持つ．年（null は通算）だけで持つと，最初の通算の読みが失敗したとき，「前に読めた内容を出しています」になるため（1 回目のレビューの勧め）．
5. **年の範囲**（Task 4）: 読む入口が受け付ける年は，1〜9998（9999 年は，12 月 31 日の次の日が作れない）．
6. **年を選ぶ部品の見た目**（Task 9）: 年を見ている間は，年を選ぶ部品も，選択中の見た目にする（設計書 5.3 の「選んでいるほうを，選択中の見た目」）．表の名前の欄には，幅の上限 380 を付けた（幅 700 で，数字の列がはみ出さないように）．
7. **棒の下の名前のツールチップ**（Task 7）: 命令のない列でも出るようにした．
8. **見本のデータベース**（Task 11）: 「years 年ぶん」は，暦の年で数える（最初の日は 1 月 1 日）．遊ぶ日のセッションは，1〜20 個．書き出す先にファイルがあれば，上書きせずに失敗する．

測ったこと（設計書 6.6）: 見本のデータベース（10 年ぶん．セッション 34,206 件）で，今年を読むのに 15〜55 ミリ秒，通算を読むのに 61〜72 ミリ秒（Debug ビルド．2026-12-29）．目安の 1 秒より，ずっと短い．
