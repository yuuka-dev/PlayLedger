# PlayLedger 計画 2b: 設定の画面の枠と「表示」の節（言語とテーマの切り替え） Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 画面から，表示言語（5 つ）とテーマ（4 つ）を選べるようにし，選んだその場で画面に効かせる．言語は，記録係のトレイにも数秒で効かせる．

**Architecture:** 保存は Core の `SettingsRepository` に置く（言語は設定の版を進める．テーマは新しいキー `ui.theme`）．画面は，保存のたびにデータベースを開いて閉じる入口（`DatabaseDisplaySettingsStore`）から書く．言語かテーマが替わったら，`ViewerComposer` が，文言と色の一覧を入れ替え，枠の中の画面（`ScreenEntry` の並び）を作り直して，`ShellViewModel.Replace` で入れ替える（ウィンドウは作り直さない）．記録係は，見張りが設定の版の変化で読んだ言語（`RecordingService.LanguageId`）を見て，トレイの文言を入れ替える．

**Tech Stack:** C# / .NET 11（`net11.0`，`net11.0-windows`），WPF，Windows Forms（記録係），Microsoft.Data.Sqlite（既存），xUnit v3，coverlet，Microsoft.Extensions.TimeProvider.Testing．

**Spec:** `docs/superpowers/specs/2026-12-24-playledger-viewer-settings-design.md`（以下「設計書」）．土台は `docs/superpowers/specs/2026-12-23-playledger-viewer-day-design.md`（以下「日の設計書」），その親は `docs/superpowers/specs/2026-12-22-playledger-design.md`．

この計画は，設計書を 2 本に分けた 1 本目．作るのは，設計書の S3，S4，S5，4.1，4.5，5.1，5.2（枠），5.6，5.7，5.9（使う部品だけ），5.10（表示の分），6 章，7 章，8 章の「言語とテーマ」．残り（「記録するもの」「エミュレータ」「起動」の節，8 章の変更の決まり，4.4，README の使い方）は，計画 2c で作る．この計画が終わった時点では，設定の見出しは「表示」1 つだけになる．

実装のときに，計画の手順から変えた所がある（Task 4，5，8，10）．末尾の「実装のときに変えたこと」を見る．

## Global Constraints

- namespace は `YuukaDev.PlayLedger.*`．public リポジトリ，GPLv3．個人のパス，ユーザー名，実際のゲームのフォルダ名を，コード・テスト・文書に書かない．
- **NuGet の依存を `src` に足さない**（`Core` の `Microsoft.Data.Sqlite` だけのまま）．テストのプロジェクトは，既存のテストと同じパッケージと版を使う．
- `Core` は `net11.0`．WPF，Windows Forms，`Microsoft.Win32`，P/Invoke を参照しない．
- **スキーマは変えない**（`PlayLedgerDatabase.SchemaVersion` は 1 のまま）．足す設定は，`settings` 表のキー `ui.theme` だけ．
- 画面がデータベースを読むだけのときは，これまでどおり `PlayLedgerDatabase.OpenReadOnly`．書くのは，この計画で足す `DatabaseDisplaySettingsStore` だけ（`PlayLedgerDatabase.Open`．保存のたびに開いて閉じる）．
- `Viewer` が参照するのは `Core` だけ（`Platform.Windows` への参照は，計画 2c で足す）．
- 文言はコードに直接書かず，`Core` の 5 つの言語ファイル（`ja`，`ja-kansai`，`en`，`ja-inmu`，`ja-menhera`）に同じキーで足す．フォントは Meiryo UI．
- 色の値を書いてよいのは，`Themes/{テーマ}.xaml` の中だけ（テストの期待値は別）．画面は `{DynamicResource 名前}` で引く．色を，値や，作ったときの写しで持つ部品を作らない（設計書 5.7）．
- 設計書の値: 既定の言語 `ja`，既定のテーマ `dark`，設定の見出しの列の幅 150，ナビの幅 132，節の名前の文字 16，説明の文字 12．
- `Directory.Build.props` が全プロジェクトに効く: `Nullable=enable`，`ImplicitUsings=enable`，`TreatWarningsAsErrors=true`．ビルドは警告 0 で通す．`UseWPF=true` のプロジェクト（`Viewer`，`Viewer.Tests`）では，`System.IO` が暗黙の using から外れるので，`File`，`Path` などを使うファイルには `using System.IO;` を書く．
- コメントと docstring は日本語．句読点は「，」「．」．public な型とメンバーには `<summary>` を書く．テストは `対象_条件_期待` の名前にし，上に意図を日本語で 1 行書く．検証は xUnit の `Assert`．
- コミットメッセージは日本語で `<型>(スコープ): タイトル`．`Co-Authored-By` などの付記は入れない．PR と issue にも，生成ツールの付記を入れない．
- ブランチ: PR #13（設計書）が `dev` に入ってから，`feature/12-viewer-settings-display` を `dev` から切る．最初のコミットに，この計画を入れる．PR は `dev` 向けで，`refs #12`．
- 実装のエージェントは，exe を起動しない（この PC では，本物の記録係が動いている）．手で動かす確認（Task 11）は，ユーザーに断ってから，依頼者が行う．
- テストの実行: `dotnet test --project <テストのプロジェクト> --filter-class "*<クラス名>"`．全体は `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build`．Core の行カバレッジは 80% 以上（CI が確かめる）．

## Review Focus

設計書が暗に求めているが，放っておくとどのテストも踏まない入力．各行のテストは，担当の Task に入れてある．

1. **記録係が書いている最中に，表示の設定を保存する**（データベースがロックされている）: 待っても書けなければ，効かせずに知らせる．待っている間，画面は止まらない．→ Task 7（ロック中は false），Task 9（保存は UI のスレッドの外）
2. **データベースに，知らない言語・テーマの値が入っている**（古い版，手で書いた値）: 既定で出す．選び直すまで，値は書き換えない．→ Task 3（`LanguageSwitch`），Task 5（`ThemeLoader.Find`），Task 7（`LoadTheme`）
3. **保存が終わる前に，次の言語やテーマを選ぶ**: 保存している間は，次を受け付けない．保存された値と，効いている値が食い違わない．→ Task 9
4. **`--database` で，まだないファイルを指して，表示を変える**: そのファイルが作られて，保存される．いつものデータベースには触れない．→ Task 7
5. **起動のときに設定を読めなかった記録係**（日本語で始まっている）: 読めるようになった周期で，設定の言語に替わる．→ Task 3，Task 4

## File Structure

```
src/YuukaDev.PlayLedger.Core/
  Localization/Languages.cs                    メンヘラを足す
  Localization/LanguageSwitch.cs               新規．設定の言語と，いまの文言を比べる
  Localization/Strings/ja-menhera.json         新規．全部のキー
  Localization/Strings/*.json                  新しいキーを 10 個足す（5 言語）
  Storage/SettingsRepository.cs                SetLanguage で版を進める．GetTheme，SetTheme
  Recording/RecordingService.cs                LanguageId（設定の言語を，見張りが読む）
src/YuukaDev.PlayLedger.Recorder/
  RecorderApplicationContext.cs                ApplyLanguage（トレイの文言の入れ替え）
src/YuukaDev.PlayLedger.Viewer/
  App.xaml.cs                                  起動の配線を ViewerComposer に寄せる
  ViewerStartup.cs                             LoadTheme を足す
  ViewerComposer.cs                            新規．枠の中の画面の組み立てと，組み立て直し
  ShellViewModel.cs                            Replace，SelectedIndex
  MainWindow.xaml  MainWindow.xaml.cs          設定の画面の DataTemplate．ナビの見た目を共通へ移す
  Themes/Dark.xaml                             色の名前を 4 つ足す
  Themes/White.xaml  MenheraPink.xaml  Jirai.xaml   新規
  Themes/Controls.xaml                         新規．画面をまたいで使う部品の見た目
  Themes/ThemeLoader.cs                        ThemeInfo，All，Find
  Day/DayViewState.cs                          新規．組み立て直しで引き継ぐ値
  Day/DayViewModel.cs                          最初の状態を受け取る．State
  Day/DayView.xaml                             共通へ移した見た目の定義を外す
  Settings/IAppearanceSwitcher.cs              新規
  Settings/IDisplaySettingsStore.cs  DatabaseDisplaySettingsStore.cs   新規
  Settings/SettingsViewModel.cs  SettingsView.xaml(.cs)                  新規
  Settings/DisplaySectionViewModel.cs  DisplaySectionView.xaml(.cs)      新規
tests/YuukaDev.PlayLedger.Core.Tests/
  Localization/LanguageSwitchTests.cs          新規
  （既存に足す: LocalizerTests，DisplayFormatTests，SettingsRepositoryTests，RecordingServiceTests）
tests/YuukaDev.PlayLedger.Recorder.Tests/
  （既存に足す: RecorderApplicationContextTests）
tests/YuukaDev.PlayLedger.Viewer.Tests/
  ThemeContrastTests.cs  ControlsTests.cs  DatabaseDisplaySettingsStoreTests.cs
  SettingsViewModelTests.cs  DisplaySectionViewModelTests.cs  SettingsViewTests.cs  ViewerComposerTests.cs   新規
  （既存に足す・直す: ThemeLoaderTests，ThemeColorNamesTests，ViewerStartupTests，ShellViewModelTests，DayViewModelTests，MainWindowTests）
```

---

### Task 1: 言語「メンヘラ」と，新しい文言（Core）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/Languages.cs`
- Create: `src/YuukaDev.PlayLedger.Core/Localization/Strings/ja-menhera.json`
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/Strings/ja.json`，`ja-kansai.json`，`en.json`，`ja-inmu.json`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Localization/LocalizerTests.cs`，`DisplayFormatTests.cs`

**Interfaces:**
- Consumes: 既存の `Languages`，`Localizer`（言語ファイルは，`Localization\Strings\*.json` が自動で埋め込まれる）．
- Produces: `Languages.Menhera = "ja-menhera"`．`Languages.All` は `[Japanese, Kansai, English, Inmu, Menhera]`．新しいキー 10 個（下の表）が，5 言語にある．

- [ ] **Step 1: 失敗するテストを書く**

`LocalizerTests` の `Languages_All_HasTheFourLanguages` を，次に置き換える．あわせて 2 つ足す．

```csharp
[Fact]
public void Languages_All_HasTheFiveLanguages()
{
    Assert.Equal(new[] { "ja", "ja-kansai", "en", "ja-inmu", "ja-menhera" }, Languages.All);
}

[Fact]
public void Load_Menhera_ReturnsText() =>
    Assert.Equal("PlayLedger（ずっと記録してるよ…♡）", Localizer.Load("ja-menhera")["tray.tooltip"]);

// 設定の画面の言語の選択肢は，その言語自身の書き方で出す（どの言語で表示していても同じ）
[Theory]
[InlineData("ja", "日本語（標準語）")]
[InlineData("ja-kansai", "関西弁")]
[InlineData("en", "English")]
[InlineData("ja-inmu", "淫夢語録")]
[InlineData("ja-menhera", "メンヘラ")]
public void LanguageName_IsWrittenInThatLanguage(string id, string name) =>
    Assert.Equal(name, Localizer.Load(id)["language.name"]);
```

`DisplayFormatTests` の，言語ごとの期待を並べた `[InlineData("ja-inmu", …)]` の 2 か所（時間の書き方，日付の書き方）の下に，`ja-menhera` の行を足す．期待は，同じ所の `ja` の行と同じ値．

- [ ] **Step 2: 失敗を確かめる**

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*LocalizerTests"`
Expected: FAIL（`Languages.All` が 4 つ．`language.name` がキーのまま返る）

- [ ] **Step 3: `Languages` にメンヘラを足す**

`public const string Menhera = "ja-menhera";`（`<summary>メンヘラ．</summary>`）を足し，`All` の末尾に入れる．

- [ ] **Step 4: `ja-menhera.json` を作る**

口調は，設計書 7 章（寂しがりで，重くて，甘える．語尾に「…」「♡」．意味は日本語と同じに保つ．自分を傷つけることや，死を思わせる言い回しは使わない）．いまあるキーの中身は，次のとおりにする（差し込みの番号 `{0}` などは，日本語と同じ）．

```json
{
  "tray.tooltip": "PlayLedger（ずっと記録してるよ…♡）",
  "tray.tooltip_failing": "PlayLedger（記録できてないの…）",
  "tray.failing_notice": "記録できてないの…．トレイのメニューの「ログのフォルダを開いてほしいな」から，原因を確かめてほしいな…．",
  "tray.open_viewer": "画面を開いてほしいな♡",
  "tray.open_logs": "ログのフォルダを開いてほしいな",
  "tray.stop_and_exit": "記録を止めて終わっちゃうの…",
  "tray.stop_confirm": "次にログオンするまで，記録を止めちゃうの…？ ほんとにいいの…？",
  "tray.stop_failed": "記録を止められなかったの…（止めたことを保存できなかったの）．記録は続けるね…♡",
  "cli.failed": "失敗しちゃった…ごめんね…．",
  "cli.invalid_arguments": "引数の書き方が違うみたい…．",
  "cli.settings_applied": "設定，入れておいたよ…♡",
  "cli.autostart_installed": "自動起動，登録しておいたよ…♡ これでずっと一緒だね…",
  "cli.autostart_uninstalled": "自動起動，解除しちゃった…．",
  "cli.warnings": "ねぇ，気をつけてほしいの…:",
  "settings.warning.unknown_emulator_kind": "エミュレータの種類「{0}」がないの…（KindId の打ち間違いか，CustomEmulatorKinds に足してないみたい）．このエミュレータは記録できないの…．",
  "settings.warning.unusable_title_pattern": "タイトルのパターンが使えないの…（正規表現の誤りか，title グループがないみたい）．この種類のゲームは記録できないの…: {0}",
  "settings.warning.path_not_absolute": "ドライブから始まる絶対パスで書いてほしいな…: {0}",
  "settings.warning.watch_folder_not_found": "監視フォルダが見つからないの…: {0}",
  "settings.warning.emulator_exe_not_found": "エミュレータの exe が見つからないの…: {0}",
  "settings.warning.incomplete_emulator": "エミュレータの登録「{0}」は読み飛ばしちゃった…（ExePath と KindId の両方が要るの）．このエミュレータは記録できないの…．",
  "settings.warning.incomplete_emulator_kind": "エミュレータの種類「{0}」は読み飛ばしちゃった…（Id と TitlePattern の両方が要るの）．",
  "autostart.warning.build_output": "登録した exe は，ビルドの出力先にあるの…．clean やビルドのやり直しで消えちゃうと，記録が止まっちゃう…．決まった場所へ publish した exe から，登録し直してほしいな…．",
  "viewer.day.running": "起動中…♡",
  "viewer.day.segment_running": "{0} {1}〜（起動中…♡）",
  "viewer.day.no_database": "まだ記録がないの…．記録係を動かしてくれたら，ここに出すね…♡",
  "viewer.day.no_sessions": "この日の記録はないの…．",
  "viewer.day.cannot_open": "データベースを開けないの…．ログを確かめてほしいな…．",
  "viewer.day.version_mismatch": "記録係と画面の版が合ってないの…．両方を同じ版に入れ替えてほしいな…．",
  "viewer.day.read_failed": "読めなかったの…．前に読めた内容を出してるね…．",
  "viewer.error.fatal": "予期しないエラーで終わっちゃう…．ログを確かめてほしいな…．"
}
```

上に出ていない，いまあるキー（`format.*` の 11 個，`viewer.nav.day`，`viewer.tag.steam`，`viewer.day.` の `previous`・`next`・`today`・`games_played`・`launches`・`launch_count`・`column.*` の 6 個・`sessions`・`until_now`・`last_seen`・`segment`）は，`ja.json` と同じ値を入れる（見出しや書き方は，日本語と同じにする）．キーの並びは `ja.json` に合わせる．

- [ ] **Step 5: 新しいキーを，5 つの言語ファイルに足す**

| キー | ja | ja-kansai | en | ja-inmu | ja-menhera |
|---|---|---|---|---|---|
| `language.name` | 日本語（標準語） | 関西弁 | English | 淫夢語録 | メンヘラ |
| `viewer.nav.settings` | 設定 | 設定 | Settings | 設定 | 設定 |
| `viewer.settings.section.display` | 表示 | 表示 | Display | 表示 | 表示 |
| `viewer.settings.display.language` | 言語 | 言語 | Language | 言語 | 言語 |
| `viewer.settings.display.theme` | テーマ | テーマ | Theme | テーマ | テーマ |
| `viewer.theme.dark` | ダーク | ダーク | Dark | ダーク | ダーク |
| `viewer.theme.white` | 白 | 白 | White | 白 | 白 |
| `viewer.theme.menhera_pink` | メンヘラピンク | メンヘラピンク | Menhera Pink | メンヘラピンク | メンヘラピンク |
| `viewer.theme.jirai` | 地雷系 | 地雷系 | Jirai | 地雷系 | 地雷系 |
| `viewer.settings.save_failed` | 保存できませんでした．ログを確かめてください． | 保存でけへんかったわ．ログ確かめてや． | Could not save. Check the log. | 保存できなかったゾ…．ログを確かめて，どうぞ． | 保存できなかったの…．ログを確かめてほしいな…． |

- [ ] **Step 6: 通るのを確かめる**

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests`
Expected: PASS（全部．`LocalizerTests` の「キーがそろっている」「差し込みの番号が同じ」「ツールチップが 127 文字以内」「知らせがメニューの項目名を含む」は，`Languages.All` を回るので，メンヘラも確かめる）

- [ ] **Step 7: コミット** — `git commit -m "feat(core): 表示言語にメンヘラを足し，設定の画面の文言を足す"`

---

### Task 2: 言語の保存で版を進める．テーマの読み書き（Core）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Storage/SettingsRepository.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Storage/SettingsRepositoryTests.cs`

**Interfaces:**
- Consumes: 既存の `SettingsRepository`（`Get`，`Set`，`GetRevision`，`db.BeginWrite()`）．
- Produces:

```csharp
/// <summary>表示言語の ID を保存し，設定の版の番号を 1 つ進める（記録係が，言語を読み直す合図になる）．</summary>
public void SetLanguage(string languageId, DateTimeOffset nowUtc)

/// <summary>テーマの ID．設定していなければ null．</summary>
public string? GetTheme()

/// <summary>テーマの ID を保存する．設定の版の番号は進めない（テーマは，記録係に関わらない）．</summary>
public void SetTheme(string themeId, DateTimeOffset nowUtc)
```

- [ ] **Step 1: 失敗するテストを書く**

```csharp
// 言語を替えたことを，記録係が，設定の版の番号で知る
[Fact]
public void SetLanguage_BumpsRevision()
{
    using var t = TestDb.Create();
    var r = new SettingsRepository(t.Db);
    var before = r.GetRevision();
    r.SetLanguage("en", T("10:00:00"));
    Assert.Equal(before + 1, r.GetRevision());
    Assert.Equal("en", r.GetLanguage());
}

[Fact]
public void Theme_DefaultsToNull_AndRoundTrips()
{
    using var t = TestDb.Create();
    var r = new SettingsRepository(t.Db);
    Assert.Null(r.GetTheme());
    r.SetTheme("white", T("10:00:00"));
    Assert.Equal("white", r.GetTheme());
}

// テーマは記録係に関わらないので，記録係に設定を読み直させない
[Fact]
public void SetTheme_DoesNotBumpRevision()
{
    using var t = TestDb.Create();
    var r = new SettingsRepository(t.Db);
    var before = r.GetRevision();
    r.SetTheme("jirai", T("10:00:00"));
    Assert.Equal(before, r.GetRevision());
}

// テーマを足しても，記録の設定には触れない
[Fact]
public void SetLanguageAndTheme_LeaveTheRecorderSettingsAlone()
{
    using var t = TestDb.Create();
    var r = new SettingsRepository(t.Db);
    r.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [@"D:\Games"] }, T("10:00:00"));
    r.SetLanguage("ja-menhera", T("10:00:01"));
    r.SetTheme("menhera-pink", T("10:00:02"));
    Assert.Equal([@"D:\Games"], r.LoadRecorderSettings().WatchFolders);
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*SettingsRepositoryTests"`．Expected: コンパイルエラー（`GetTheme` がない）

- [ ] **Step 3: 実装する**

キーは `ui.theme`（`private const string ThemeKey`）．`SetLanguage` は，`SaveRecorderSettings` と同じく，1 回の書き込み（`db.BeginWrite()`）の中で，言語の保存と，版の番号の +1 を行う．

- [ ] **Step 4: 通るのを確かめる** — 同じコマンド．Expected: PASS

- [ ] **Step 5: コミット** — `git commit -m "feat(core): 言語の保存で設定の版を進め，テーマの読み書きを足す"`

---

### Task 3: 見張りが，設定の言語を読む（Core）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Recording/RecordingService.cs`
- Create: `src/YuukaDev.PlayLedger.Core/Localization/LanguageSwitch.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Recording/RecordingServiceTests.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Localization/LanguageSwitchTests.cs`

**Interfaces:**
- Consumes: Task 2 の `SetLanguage`（版が進む）．`RecordingService.Refresh`（周期ごとに `GetRevision()` を見ている）．
- Produces:

```csharp
// RecordingService
/// <summary>
/// 設定にある表示言語の ID（設定に入っている値のまま）．まだ一度も設定を読めていなければ null．
/// 最初に設定を読めた周期と，設定の版が変わった周期に，読み直す．
/// </summary>
public string? LanguageId { get; private set; }

// Core/Localization/LanguageSwitch.cs
/// <summary>設定の言語と，いま使っている文言を比べる．</summary>
public static class LanguageSwitch
{
    /// <summary>
    /// 設定の言語が，いま使っている文言の言語と違えば，その言語の文言を返す．
    /// 同じとき（知らない値で，結局いまと同じ言語になるときを含む）と，まだ読めていないとき（null）は，null を返す．
    /// </summary>
    public static Localizer? Next(Localizer current, string? settingLanguageId)
}
```

- [ ] **Step 1: 失敗するテストを書く**

`RecordingServiceTests` に足す．

```csharp
// 起動して最初に設定を読めた所で，言語も読む
[Fact]
public void LanguageId_IsReadOnStart()
{
    using var t = TestDb.Create();
    new SettingsRepository(t.Db).SetLanguage("en", T("09:00:00"));
    var x = Make(t, watch: null);
    Assert.Null(x.Service.LanguageId);
    x.Service.Start();
    Assert.Equal("en", x.Service.LanguageId);
}

// 画面で言語を替えたら（版が進んだら），次の周期で読み直す
[Fact]
public void LanguageId_ChangedWhileRunning_IsPickedUpOnNextTick()
{
    using var t = TestDb.Create();
    var x = Make(t, watch: null);
    x.Service.Start();
    Assert.Equal("ja", x.Service.LanguageId);
    new SettingsRepository(t.Db).SetLanguage("ja-menhera", x.Time.GetUtcNow());
    x.Time.Advance(TimeSpan.FromSeconds(5));
    x.Service.TickOnce();
    Assert.Equal("ja-menhera", x.Service.LanguageId);
}

// 起動のときにデータベースを開けなくても，開けるようになった周期で，言語を読む
[Fact]
public void LanguageId_DatabaseUnavailableAtStart_IsReadWhenItOpens()
{
    using var t = TestDb.Create();
    new SettingsRepository(t.Db).SetLanguage("ja-kansai", T("09:00:00"));
    var unavailable = true;
    var service = new RecordingService(
        new FakeProcesses(), new FakeTitles(),
        () => unavailable ? throw new InvalidOperationException("開けない") : t.Db,
        () => SteamLibraryIndex.Empty, new FakeTimeProvider(T("10:00:00")), _ => { });
    service.Start();
    Assert.Null(service.LanguageId);
    unavailable = false;
    Assert.True(service.TickOnce());
    Assert.Equal("ja-kansai", service.LanguageId);
}
```

`LanguageSwitchTests`（新規）．

```csharp
namespace YuukaDev.PlayLedger.Core.Tests;

public class LanguageSwitchTests
{
    // 設定の言語が，いまの文言と違えば，その言語の文言を返す．知らない値は日本語として扱う
    [Theory]
    [InlineData("ja", "en", "en")]
    [InlineData("en", "ja", "ja")]
    [InlineData("ja", "JA-KANSAI", "ja-kansai")]
    [InlineData("en", "xx", "ja")]
    public void Next_DifferentLanguage_ReturnsThatLanguage(string current, string setting, string expected) =>
        Assert.Equal(expected, LanguageSwitch.Next(Localizer.Load(current), setting)?.LanguageId);

    // 同じ言語，知らない値で結局同じ言語，まだ読めていない，のときは，入れ替えない
    [Theory]
    [InlineData("ja", "ja")]
    [InlineData("en", "EN")]
    [InlineData("ja", "xx")]
    [InlineData("ja", null)]
    [InlineData("en", null)]
    public void Next_SameUnknownOrUnread_ReturnsNull(string current, string? setting) =>
        Assert.Null(LanguageSwitch.Next(Localizer.Load(current), setting));
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*RecordingServiceTests"`．Expected: コンパイルエラー（`LanguageId` がない）

- [ ] **Step 3: 実装する**

`RecordingService.Refresh` の中で，`LanguageId is null || revision != _settingsRevision` のとき（`_settingsRevision` を書き換える前）に，`LanguageId = settings.GetLanguage()` とする．読むのは，設定を読み直すのと同じ所（同じ接続を，別のスレッドから同時に使わない．設計書 4.5）．`LanguageSwitch.Next` は，`Localizer.Load(settingLanguageId)` の `LanguageId` を，`current.LanguageId` と比べるだけにする．

- [ ] **Step 4: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests`．Expected: PASS

- [ ] **Step 5: コミット** — `git commit -m "feat(core): 見張りが設定の言語を読み，文言の入れ替えを判断できるようにする"`

---

### Task 4: 記録係が，トレイの文言を入れ替える（Recorder）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Recorder/RecorderApplicationContext.cs`
- Test: `tests/YuukaDev.PlayLedger.Recorder.Tests/RecorderApplicationContextTests.cs`

**Interfaces:**
- Consumes: Task 3 の `RecordingService.LanguageId`，`LanguageSwitch.Next(Localizer, string?)`．
- Produces（`RecorderApplicationContext`．どれも `internal`）:

```csharp
/// <summary>トレイの文言（メニュー，ツールチップ，以後の通知）を，渡した文言に入れ替える．UI のスレッドで呼ぶ．</summary>
internal void ApplyLanguage(Localizer text)

/// <summary>いまのメニューの項目の文言（上から．区切り線は除く）．テストが確かめるために見せる．</summary>
internal IReadOnlyList<string> MenuTexts { get; }

/// <summary>いまのツールチップの文言．テストが確かめるために見せる．</summary>
internal string TooltipText { get; }
```

- [ ] **Step 1: 失敗するテストを書く**

```csharp
// 言語を替えると，メニューとツールチップが，その言語になる
[Fact]
public void ApplyLanguage_ReplacesTheMenuAndTheTooltip()
{
    IReadOnlyList<string> before = [], after = [];
    var tooltip = string.Empty;
    var error = OnUiThread(directory =>
    {
        using var database = new LazyDatabase(Path.Combine(directory, "playledger.db"));
        using var context = new RecorderApplicationContext(
            database.Get, Localizer.Load(Languages.Japanese), new FileLog(Path.Combine(directory, "logs"), TimeProvider.System), Stop(directory));
        before = context.MenuTexts;
        context.ApplyLanguage(Localizer.Load(Languages.English));
        after = context.MenuTexts;
        tooltip = context.TooltipText;
    });

    Assert.Null(error);
    var ja = Localizer.Load(Languages.Japanese);
    var en = Localizer.Load(Languages.English);
    Assert.Equal([ja["tray.open_viewer"], ja["tray.open_logs"], ja["tray.stop_and_exit"]], before);
    Assert.Equal([en["tray.open_viewer"], en["tray.open_logs"], en["tray.stop_and_exit"]], after);
    Assert.Equal(en["tray.tooltip"], tooltip);
}

// 起動のとき，設定の言語が，渡された文言と違えば（起動時に読めなかった場合など），設定の言語に入れ替わる
[Fact]
public void Constructor_SettingHasAnotherLanguage_UsesThatLanguage()
{
    var tooltip = string.Empty;
    var error = OnUiThread(directory =>
    {
        var path = Path.Combine(directory, "playledger.db");
        using (var db = PlayLedgerDatabase.Open(path))
        {
            new SettingsRepository(db).SetLanguage(Languages.Menhera, DateTimeOffset.UnixEpoch);
        }

        using var database = new LazyDatabase(path);
        using var context = new RecorderApplicationContext(
            database.Get, Localizer.Load(Languages.Japanese), new FileLog(Path.Combine(directory, "logs"), TimeProvider.System), Stop(directory));
        tooltip = context.TooltipText;
    });

    Assert.Null(error);
    Assert.Equal(Localizer.Load(Languages.Menhera)["tray.tooltip"], tooltip);
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Recorder.Tests --filter-class "*RecorderApplicationContextTests"`．Expected: コンパイルエラー

- [ ] **Step 3: 実装する**

- `_text` と `_menu` を，入れ替えられるようにする．`ApplyLanguage` は，文言を覚え，メニューを作り直して付け替え（古いメニューは破棄），ツールチップを，いまの状態（記録できているか）に合うキーで入れ直す．（**メニューを作り直す所は，実装では変えた．** 末尾の「実装のときに変えたこと」の 1）
- 言語を見る所は 2 つ．(1) コンストラクタで `_service.Start()` を呼んだ直後（UI のスレッド）．(2) 見張りの周期（`WatchAsync`）で `TickOnce()` を呼んだあと．(2) は見張りのスレッドなので，`_service.LanguageId` が，前に見た値と違うときだけ，UI のスレッドへ渡す（`_ui.Post`）．渡した先で，`LanguageSwitch.Next(いまの文言, 設定の言語)` が null でなければ，`ApplyLanguage` を呼ぶ．`_text` に触るのは，UI のスレッドだけにする．
- 破棄のあとに届いた分は，何もしない（`ShowHealth` と同じ見方）．

- [ ] **Step 4: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Recorder.Tests`．Expected: PASS

- [ ] **Step 5: コミット** — `git commit -m "feat(recorder): 設定の言語が替わったら，トレイの文言を入れ替える"`

---

### Task 5: テーマ 3 つと，色の名前 4 つ（Viewer）

> 実装のときに，テストの土台に足したものがある．末尾の「実装のときに変えたこと」の 2．

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/Themes/Dark.xaml`，`Themes/ThemeLoader.cs`
- Create: `src/YuukaDev.PlayLedger.Viewer/Themes/White.xaml`，`MenheraPink.xaml`，`Jirai.xaml`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/ThemeLoaderTests.cs`，`ThemeColorNamesTests.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/ThemeContrastTests.cs`

**Interfaces:**
- Consumes: 既存の `ThemeLoader.Load(string name)`（`Themes/{name}.xaml` を読む），`ThemeLoader.Dark`．
- Produces:

```csharp
/// <summary>選べるテーマ 1 つ．</summary>
/// <param name="Id">設定に保存する名前．</param>
/// <param name="ResourceName">色の一覧のファイルの名前（<c>Themes/{ResourceName}.xaml</c>）．</param>
/// <param name="NameKey">画面に出す名前の，文言のキー．</param>
public sealed record ThemeInfo(string Id, string ResourceName, string NameKey);

// ThemeLoader に足す
/// <summary>既定のテーマの ID．</summary>
public const string DefaultId = "dark";

/// <summary>選べるテーマ．設定の画面に出す順．</summary>
public static IReadOnlyList<ThemeInfo> All { get; }

/// <summary>ID からテーマを探す．知らない ID と null は，既定（ダーク）．大文字小文字は区別しない．</summary>
public static ThemeInfo Find(string? id)
```

`All` の中身（この順）:

| Id | ResourceName | NameKey |
|---|---|---|
| `dark` | `Dark` | `viewer.theme.dark` |
| `white` | `White` | `viewer.theme.white` |
| `menhera-pink` | `MenheraPink` | `viewer.theme.menhera_pink` |
| `jirai` | `Jirai` | `viewer.theme.jirai` |

色の値（設計書 6.1．この表が，テーマのファイルと，テストの期待の元）:

| 名前 | Dark | White | MenheraPink | Jirai |
|---|---|---|---|---|
| PlaneBrush | 0d0d0d | f9f9f7 | fbdce9 | 0b080a |
| SurfaceBrush | 1a1a19 | fcfcfb | fff3f8 | 1b1318 |
| NavBackgroundBrush | 141413 | f1f0eb | fad1e2 | 120c10 |
| NavSelectedBrush | 2a2a28 | e1e0d9 | f5a9c8 | 4d1f36 |
| InkBrush | f0efec | 0b0b0b | 3a1528 | ffeaf3 |
| Ink2Brush | c3c2b7 | 52514e | 6b4157 | e3b5ca |
| MutedBrush | 898781 | 71706a | 8f5f76 | a8869a |
| GridBrush | 2c2c2a | e1e0d9 | f7d9e6 | 2e2028 |
| AxisBrush | 383835 | c3c2b7 | e9aecb | 4b3140 |
| Series1Brush | 3987e5 | 2a78d6 | 2a78d6 | 3987e5 |
| Series2Brush | d95926 | eb6834 | d95926 | d95926 |
| Series3Brush | 199e70 | 1baf7a | 199e70 | 199e70 |
| Series4Brush | c98500 | eda100 | c98500 | c98500 |
| Series5Brush | d55181 | e87ba4 | d55181 | d55181 |
| Series6Brush | 008300 | 008300 | 008300 | 008300 |
| Series7Brush | 9085e9 | 6250d6 | 6250d6 | 9085e9 |
| OtherBrush | 5a5955 | b9b8b0 | cdb4c0 | 62525b |
| AccentBrush（新） | 256abf | 256abf | d6336c | ff5fa2 |
| OnAccentBrush（新） | ffffff | ffffff | ffffff | 1b1318 |
| DangerBrush（新） | e66767 | c7322f | b3261e | ff7a7a |
| InputBackgroundBrush（新） | 121211 | ffffff | ffffff | 120c10 |

- [ ] **Step 1: 失敗するテストを書く**

`ThemeLoaderTests` の，ダークだけの `[Theory]` を，上の表の全部（4 テーマ × 21 個）を確かめるものに置き換える．表は，テストの中に，上と同じ並びの文字列で 1 つ持つ．

```csharp
/// <summary>設計書 6.1 の色の表．1 行に，名前，Dark，White，MenheraPink，Jirai の順．</summary>
private const string DesignColors = """
    PlaneBrush           0d0d0d f9f9f7 fbdce9 0b080a
    SurfaceBrush         1a1a19 fcfcfb fff3f8 1b1318
    NavBackgroundBrush   141413 f1f0eb fad1e2 120c10
    NavSelectedBrush     2a2a28 e1e0d9 f5a9c8 4d1f36
    InkBrush             f0efec 0b0b0b 3a1528 ffeaf3
    Ink2Brush            c3c2b7 52514e 6b4157 e3b5ca
    MutedBrush           898781 71706a 8f5f76 a8869a
    GridBrush            2c2c2a e1e0d9 f7d9e6 2e2028
    AxisBrush            383835 c3c2b7 e9aecb 4b3140
    Series1Brush         3987e5 2a78d6 2a78d6 3987e5
    Series2Brush         d95926 eb6834 d95926 d95926
    Series3Brush         199e70 1baf7a 199e70 199e70
    Series4Brush         c98500 eda100 c98500 c98500
    Series5Brush         d55181 e87ba4 d55181 d55181
    Series6Brush         008300 008300 008300 008300
    Series7Brush         9085e9 6250d6 6250d6 9085e9
    OtherBrush           5a5955 b9b8b0 cdb4c0 62525b
    AccentBrush          256abf 256abf d6336c ff5fa2
    OnAccentBrush        ffffff ffffff ffffff 1b1318
    DangerBrush          e66767 c7322f b3261e ff7a7a
    InputBackgroundBrush 121211 ffffff ffffff 120c10
    """;

private static readonly string[] ResourceNames = ["Dark", "White", "MenheraPink", "Jirai"];

/// <summary>表を，（テーマのファイルの名前，色の名前，#AARRGGBB）の並びにする．</summary>
public static TheoryData<string, string, string> DesignColorCases()
{
    var cases = new TheoryData<string, string, string>();
    foreach (var line in DesignColors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var cells = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < ResourceNames.Length; i++)
        {
            cases.Add(ResourceNames[i], cells[0], "#FF" + cells[i + 1].ToUpperInvariant());
        }
    }

    return cases;
}

// どのテーマにも，画面が引く名前がすべてあり，値が設計書のとおり
[Theory]
[MemberData(nameof(DesignColorCases))]
public void Load_EachTheme_HasTheBrushWithTheDesignColor(string resourceName, string key, string color) =>
    Sta.Run(() => Assert.Equal(color, ((SolidColorBrush)ThemeLoader.Load(resourceName)[key]).Color.ToString()));

// 選べるテーマは 4 つ．設定に保存する名前と，ファイルの名前と，画面に出す名前のキー
[Fact]
public void All_HasTheFourThemesInOrder() =>
    Assert.Equal(
        [
            new ThemeInfo("dark", "Dark", "viewer.theme.dark"),
            new ThemeInfo("white", "White", "viewer.theme.white"),
            new ThemeInfo("menhera-pink", "MenheraPink", "viewer.theme.menhera_pink"),
            new ThemeInfo("jirai", "Jirai", "viewer.theme.jirai"),
        ],
        ThemeLoader.All);

// 知らない値と，まだ設定していないときは，ダーク
[Theory]
[InlineData("white", "white")]
[InlineData("MENHERA-PINK", "menhera-pink")]
[InlineData("no-such-theme", "dark")]
[InlineData("", "dark")]
[InlineData(null, "dark")]
public void Find_ReturnsTheThemeOrTheDefault(string? id, string expected) => Assert.Equal(expected, ThemeLoader.Find(id).Id);
```

`ThemeColorNamesTests` の 3 つのテスト（`Xaml_EveryDynamicResourceName_ExistsInTheDarkTheme`，`TimelineTrack_EveryThemeName_IsABrushInTheDarkTheme`，`Theme_SeriesBrushCount_MatchesViewerDefaults`）は，ダークだけでなく `ThemeLoader.All` の全部について確かめる形に直す（名前も `…InEveryTheme` に直す．足りないものの知らせには，テーマの名前を付ける）．もう 1 つ足す．

```csharp
// どのテーマも，同じ名前を全部持つ（あるテーマにだけ名前がない，を防ぐ）
[Fact]
public void EveryTheme_HasTheSameNames() => Sta.Run(() =>
{
    var dark = ThemeLoader.Load(ThemeLoader.Dark).Keys.OfType<string>().Order(StringComparer.Ordinal).ToArray();
    foreach (var theme in ThemeLoader.All)
    {
        Assert.Equal(dark, ThemeLoader.Load(theme.ResourceName).Keys.OfType<string>().Order(StringComparer.Ordinal).ToArray());
    }
});
```

`ThemeContrastTests`（新規）．設計書 6.2 の目安を，テストにする．

```csharp
using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>テーマの，文字と背景のコントラスト（WCAG の比）の目安．テーマを足す・値を変えるたびに確かめる（設計書 6.2，6.3）．</summary>
public sealed class ThemeContrastTests
{
    private static double Channel(byte value)
    {
        var c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(Color color) =>
        (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));

    /// <summary>WCAG のコントラストの比（1〜21）．</summary>
    private static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    // 計算のしかたの確かめ: 黒と白は 21，同じ色は 1
    [Fact]
    public void Contrast_BlackOnWhiteIs21_AndSameColorIs1()
    {
        Assert.Equal(21.0, Contrast(Colors.Black, Colors.White), precision: 6);
        Assert.Equal(1.0, Contrast(Colors.Gray, Colors.Gray), precision: 6);
    }

    // どのテーマも，設計書 6.2 の目安を満たす
    [Theory]
    [InlineData("InkBrush", "SurfaceBrush", 7.0)]
    [InlineData("InkBrush", "NavBackgroundBrush", 7.0)]
    [InlineData("InkBrush", "InputBackgroundBrush", 7.0)]
    [InlineData("InkBrush", "NavSelectedBrush", 4.5)]
    [InlineData("Ink2Brush", "SurfaceBrush", 4.5)]
    [InlineData("Ink2Brush", "NavBackgroundBrush", 4.5)]
    [InlineData("Ink2Brush", "NavSelectedBrush", 4.5)]
    [InlineData("MutedBrush", "SurfaceBrush", 4.5)]
    [InlineData("MutedBrush", "NavBackgroundBrush", 3.0)]
    [InlineData("AccentBrush", "SurfaceBrush", 3.0)]
    [InlineData("OnAccentBrush", "AccentBrush", 4.5)]
    [InlineData("DangerBrush", "SurfaceBrush", 4.5)]
    public void EveryTheme_MeetsTheContrastGuide(string foreground, string background, double atLeast) => Sta.Run(() =>
    {
        foreach (var theme in ThemeLoader.All)
        {
            var colors = ThemeLoader.Load(theme.ResourceName);
            var ratio = Contrast(((SolidColorBrush)colors[foreground]).Color, ((SolidColorBrush)colors[background]).Color);
            Assert.True(ratio >= atLeast, $"{theme.Id}: {foreground} と {background} の比が {ratio:0.000}（目安 {atLeast}）");
        }
    });
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ThemeLoaderTests"`．Expected: コンパイルエラー（`ThemeInfo` がない）

- [ ] **Step 3: 実装する**

- `Dark.xaml` に，新しい 4 つ（`AccentBrush`，`OnAccentBrush`，`DangerBrush`，`InputBackgroundBrush`）を足す．
- `White.xaml`，`MenheraPink.xaml`，`Jirai.xaml` を，`Dark.xaml` と同じ形（同じ名前，`po:Freeze="True"`，頭のコメント）で作る．値は，上の表．
- `ThemeLoader` に，`ThemeInfo`，`DefaultId`，`All`，`Find` を足す．

- [ ] **Step 4: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: PASS（コントラストの余裕がいちばん小さいのは，メンヘラピンクの `Ink2Brush` と `NavSelectedBrush` で 4.52．目安は 4.5）

- [ ] **Step 5: コミット** — `git commit -m "feat(viewer): テーマを 4 つにし，部品のための色の名前を足す"`

---

### Task 6: 画面をまたいで使う部品の見た目（Viewer）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Themes/Controls.xaml`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Day/DayView.xaml`，`MainWindow.xaml`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/ControlsTests.cs`

**Interfaces:**
- Consumes: Task 5 の色の名前．`ThemeLoader.Load("Controls")`（`Themes/Controls.xaml` を読める）．
- Produces: `Themes/Controls.xaml` に，次の名前の見た目（`x:Key`）．使う画面は，自分の `Resources` に，このファイルを取り込んで（`MergedDictionaries`），`{StaticResource 名前}` で引く．

| 名前 | 対象 | 中身 |
|---|---|---|
| `BarButton` | `Button` | いま `DayView.xaml` にあるものを，そのまま移す |
| `ScrollBarThumbStyle`，`ScrollBarPageButtonStyle`，スクロールバーそのものの見た目 | — | いま `DayView.xaml` にあるものを，そのまま移す |
| `NavItemStyle` | `ListBoxItem` | いま `MainWindow.xaml` にあるものを，そのまま移す（設定の見出しの列でも使う） |
| `ChoiceButton` | `RadioButton` | 見た目は `BarButton` と同じ（丸は出さない）．選ばれているとき（`IsChecked`）は，背景 `NavSelectedBrush`，線 `AccentBrush`，文字 `InkBrush` |
| `ChoiceBox` | `ComboBox` | 背景 `InputBackgroundBrush`，線 `AxisBrush`（キーボードのフォーカスがあるとき，開いているときは `AccentBrush`），文字 `InkBrush`，角丸 6．選択肢の一覧は，背景 `SurfaceBrush`，線 `AxisBrush`．選択肢は，文字 `Ink2Brush`，マウスを載せたとき・選ばれているときは，背景 `NavSelectedBrush`，文字 `InkBrush` |
| `Pane` | `Border` | 線 `GridBrush` 1，角丸 8，内側の余白 14,12 |
| `SectionTitleText` | `TextBlock` | 16，太め（SemiBold），`InkBrush` |
| `FieldLabelText` | `TextBlock` | 12，`MutedBrush`，幅 72 |
| `NoteText` | `TextBlock` | 12，`MutedBrush`，折り返す |
| `WarningText` | `TextBlock` | 12，`DangerBrush`，折り返す |

- [ ] **Step 1: 失敗するテストを書く**（`ControlsTests`．新規）

```csharp
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ControlsTests
{
    // 画面をまたいで使う見た目が，名前と対象のとおりにある
    [Theory]
    [InlineData("BarButton", typeof(Button))]
    [InlineData("NavItemStyle", typeof(ListBoxItem))]
    [InlineData("ChoiceButton", typeof(RadioButton))]
    [InlineData("ChoiceBox", typeof(ComboBox))]
    [InlineData("Pane", typeof(Border))]
    [InlineData("SectionTitleText", typeof(TextBlock))]
    [InlineData("FieldLabelText", typeof(TextBlock))]
    [InlineData("NoteText", typeof(TextBlock))]
    [InlineData("WarningText", typeof(TextBlock))]
    public void Load_HasTheStyleForTheTarget(string key, Type target) => Sta.Run(() =>
        Assert.Equal(target, Assert.IsType<Style>(ThemeLoader.Load("Controls")[key]).TargetType));

    // どのテーマでも，部品に見た目を当てて組み立てられる（色の名前の打ち間違い，型の合わない値は，ここで例外になる）
    [Fact]
    public void Styles_ApplyInEveryTheme() => Sta.Run(() =>
    {
        foreach (var theme in ThemeLoader.All)
        {
            var host = new StackPanel();
            host.Resources.MergedDictionaries.Add(ThemeLoader.Load(theme.ResourceName));
            host.Resources.MergedDictionaries.Add(ThemeLoader.Load("Controls"));
            var box = new ComboBox { Style = (Style)host.FindResource("ChoiceBox"), ItemsSource = new[] { "a", "b" }, SelectedIndex = 0 };
            var choice = new RadioButton { Style = (Style)host.FindResource("ChoiceButton"), Content = "x", IsChecked = true };
            var button = new Button { Style = (Style)host.FindResource("BarButton"), Content = "y" };
            host.Children.Add(box);
            host.Children.Add(choice);
            host.Children.Add(button);

            host.Measure(new Size(400, 300));
            host.Arrange(new Rect(0, 0, 400, 300));
            host.UpdateLayout();

            Assert.True(box.ActualHeight > 0 && choice.ActualHeight > 0 && button.ActualHeight > 0, theme.Id);
        }
    });

    // 選ばれているボタンは，背景が「ナビの選択中」，線が「アクセント」になる
    [Fact]
    public void ChoiceButton_Checked_UsesTheSelectedColors() => Sta.Run(() =>
    {
        var host = new StackPanel();
        var theme = ThemeLoader.Load("MenheraPink");
        host.Resources.MergedDictionaries.Add(theme);
        host.Resources.MergedDictionaries.Add(ThemeLoader.Load("Controls"));
        var choice = new RadioButton { Style = (Style)host.FindResource("ChoiceButton"), Content = "x", IsChecked = true };
        host.Children.Add(choice);
        host.Measure(new Size(200, 100));
        host.Arrange(new Rect(0, 0, 200, 100));
        host.UpdateLayout();

        // 見た目の木の，いちばん外の枠（Border）．たどり方は，このプロジェクトの VisualTree の補助に合わせる．
        var frame = VisualTree.Descendants<Border>(choice).First();
        Assert.Equal(((SolidColorBrush)theme["NavSelectedBrush"]).Color, ((SolidColorBrush)frame.Background).Color);
        Assert.Equal(((SolidColorBrush)theme["AccentBrush"]).Color, ((SolidColorBrush)frame.BorderBrush).Color);
    });
}
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ControlsTests"`．Expected: FAIL（`Themes/Controls.xaml` がない）

- [ ] **Step 3: 実装する**

- `Controls.xaml` を作る．色は，全部 `{DynamicResource 名前}` で引く．Windows の既定の色（白い選択肢の一覧，青い選択）が残らないように，`ChoiceBox` は，部品の形（押す所，選択肢の一覧，選択肢 1 つ）を，自前で定義する．
- `DayView.xaml` と `MainWindow.xaml` は，自分の `Resources` に `Controls.xaml` を取り込み，移した定義（`BarButton`，スクロールバー，`NavItemStyle`）を消す．見た目と動きは変えない．

- [ ] **Step 4: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: PASS（`DayViewTests` と `MainWindowTests` が，そのまま通る＝移しても見た目が壊れていない．`ThemeColorNamesTests` が，`Controls.xaml` の色の名前も，4 つのテーマで確かめる）

- [ ] **Step 5: コミット** — `git commit -m "feat(viewer): 画面をまたいで使う部品の見た目を 1 か所にまとめる"`

---

### Task 7: 表示の設定の保存と，起動のときのテーマの読み込み（Viewer）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/IDisplaySettingsStore.cs`，`Settings/DatabaseDisplaySettingsStore.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/ViewerStartup.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/DatabaseDisplaySettingsStoreTests.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/ViewerStartupTests.cs`

**Interfaces:**
- Consumes: Task 2 の `SetLanguage`，`GetTheme`，`SetTheme`．Task 5 の `ThemeLoader.Find`，`ThemeInfo`．既存の `PlayLedgerDatabase.Open`（なければ作る），`OpenReadOnly`，`ReadFailure`．
- Produces:

```csharp
/// <summary>表示の設定（言語，テーマ）を保存する入口．</summary>
public interface IDisplaySettingsStore
{
    /// <summary>表示言語を保存する．保存できたら true．できなければ false（理由はログに残す）．</summary>
    bool TrySaveLanguage(string languageId);

    /// <summary>テーマを保存する．保存できたら true．できなければ false（理由はログに残す）．</summary>
    bool TrySaveTheme(string themeId);
}

/// <summary>データベースに保存する．保存のたびに開いて，閉じる（接続を持ち続けない）．データベースがなければ，作る．</summary>
public sealed class DatabaseDisplaySettingsStore(string databasePath, TimeProvider time, Action<string> log) : IDisplaySettingsStore

// ViewerStartup に足す
/// <summary>データベースの設定からテーマを読む．データベースがない・読めない・知らない値のときはダーク（読めなかったときはログに残す）．ファイルは作らない．</summary>
public static ThemeInfo LoadTheme(string databasePath, Action<string> log)
```

- [ ] **Step 1: 失敗するテストを書く**

`DatabaseDisplaySettingsStoreTests`（新規）．一時フォルダとデータベースの作り方は，`ViewerStartupTests` と同じ（`TempFolder`，`PlayLedgerDatabase.Open`）．

```csharp
// 言語を保存すると，データベースに入り，設定の版が進む（記録係が読み直す）
[Fact]
public void TrySaveLanguage_SavesAndBumpsTheRevision()
{
    using var folder = new TempFolder();
    var path = folder.File("playledger.db");
    long before;
    using (var db = PlayLedgerDatabase.Open(path))
    {
        before = new SettingsRepository(db).GetRevision();
    }

    Assert.True(new DatabaseDisplaySettingsStore(path, TimeProvider.System, _ => { }).TrySaveLanguage(Languages.Menhera));

    using var check = PlayLedgerDatabase.Open(path);
    Assert.Equal(Languages.Menhera, new SettingsRepository(check).GetLanguage());
    Assert.Equal(before + 1, new SettingsRepository(check).GetRevision());
}

// まだないデータベース（--database で新しい場所を指したとき，記録係を動かす前）でも，保存できる．そこに作る
[Fact]
public void TrySaveTheme_NoDatabaseYet_CreatesItAndSaves()
{
    using var folder = new TempFolder();
    var path = folder.File("new.db");

    Assert.True(new DatabaseDisplaySettingsStore(path, TimeProvider.System, _ => { }).TrySaveTheme("white"));

    using var check = PlayLedgerDatabase.Open(path);
    Assert.Equal("white", new SettingsRepository(check).GetTheme());
}

// 保存のあと，ファイルを握り続けない（握っていると，記録係の入れ替えや，ファイルの差し替えができない）
[Fact]
public void TrySave_AfterReturning_DoesNotKeepTheFileOpen()
{
    using var folder = new TempFolder();
    var path = folder.File("playledger.db");
    Assert.True(new DatabaseDisplaySettingsStore(path, TimeProvider.System, _ => { }).TrySaveTheme("jirai"));

    using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    Assert.True(exclusive.CanWrite);
}

// 開けない場所（ファイルのはずの所がフォルダ）: 落ちずに false を返し，理由をログに残す
[Fact]
public void TrySave_CannotOpen_ReturnsFalseAndLogs()
{
    using var folder = new TempFolder();
    var path = folder.File("is-a-folder");
    Directory.CreateDirectory(path);
    var logs = new List<string>();
    var store = new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add);

    Assert.False(store.TrySaveLanguage(Languages.English));
    Assert.False(store.TrySaveTheme("white"));
    Assert.Equal(2, logs.Count);
    Assert.All(logs, line => Assert.StartsWith("error ", line));
}

// 新しい版のプログラムが作ったデータベース: 書かずに false を返す
[Fact]
public void TrySave_NewerSchemaVersion_ReturnsFalseAndLeavesTheSettings()
{
    using var folder = new TempFolder();
    var path = folder.File("playledger.db");
    using (var db = PlayLedgerDatabase.Open(path))
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "PRAGMA user_version=99";
        command.ExecuteNonQuery();
    }

    var logs = new List<string>();
    Assert.False(new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add).TrySaveTheme("white"));
    Assert.Single(logs);
}

// ほかの接続が書き込みを握ったままのとき（記録係が書いている最中）: 待っても書けなければ false．約 5 秒かかる（待ちの上限）
[Fact]
public void TrySave_LockedByAnotherWriter_ReturnsFalseAndLogs()
{
    using var folder = new TempFolder();
    var path = folder.File("playledger.db");
    PlayLedgerDatabase.Open(path).Dispose();
    using var other = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
    other.Open();
    using (var begin = other.CreateCommand())
    {
        begin.CommandText = "BEGIN IMMEDIATE";
        begin.ExecuteNonQuery();
    }

    var logs = new List<string>();
    Assert.False(new DatabaseDisplaySettingsStore(path, TimeProvider.System, logs.Add).TrySaveTheme("white"));
    Assert.Single(logs);
}
```

`ViewerStartupTests` に足す．

```csharp
// データベースがまだないときはダーク．テーマを読むためだけに，ファイルを作らない
[Fact]
public void LoadTheme_NoDatabase_IsDarkAndCreatesNothing()
{
    using var folder = new TempFolder();
    var logs = new List<string>();
    Assert.Equal("dark", ViewerStartup.LoadTheme(folder.File("playledger.db"), logs.Add).Id);
    Assert.False(File.Exists(folder.File("playledger.db")));
    Assert.Empty(logs);
}

// データベースに設定してあるテーマを使う
[Fact]
public void LoadTheme_ThemeSetInTheDatabase_IsThatTheme()
{
    using var folder = new TempFolder();
    using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
    {
        new SettingsRepository(db).SetTheme("menhera-pink", DateTimeOffset.UnixEpoch);
    }

    Assert.Equal("menhera-pink", ViewerStartup.LoadTheme(folder.File("playledger.db"), _ => { }).Id);
}

// 知らない値はダークで出す．データベースの値は書き換えない
[Fact]
public void LoadTheme_UnknownValue_IsDarkAndLeavesTheValue()
{
    using var folder = new TempFolder();
    using (var db = PlayLedgerDatabase.Open(folder.File("playledger.db")))
    {
        new SettingsRepository(db).SetTheme("no-such-theme", DateTimeOffset.UnixEpoch);
    }

    Assert.Equal("dark", ViewerStartup.LoadTheme(folder.File("playledger.db"), _ => { }).Id);

    using var check = PlayLedgerDatabase.Open(folder.File("playledger.db"));
    Assert.Equal("no-such-theme", new SettingsRepository(check).GetTheme());
}
```

読めないデータベースのとき（`LoadText_UnreadableDatabase_IsJapaneseAndLogsIt` と同じ作り方）に，ダークになってログに 1 行残ることも，同じ形で 1 つ足す（`LoadTheme_UnreadableDatabase_IsDarkAndLogsIt`）．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DatabaseDisplaySettingsStoreTests"`．Expected: コンパイルエラー

- [ ] **Step 3: 実装する**

- `DatabaseDisplaySettingsStore`: `PlayLedgerDatabase.Open(databasePath)` で開き，`SettingsRepository` の `SetLanguage`／`SetTheme` を呼び，閉じる．時刻は `time.GetUtcNow()`．開けない・書けない（`SqliteException`，`IOException`，`UnauthorizedAccessException`，`InvalidOperationException`）は，握って，`log($"error display settings: {型の名前}: {メッセージ}")` を書き，false を返す．
- `ViewerStartup.LoadTheme`: `LoadText` と同じ流儀（`OpenReadOnly`．なければ既定．読めなければ既定にしてログ）．返すのは `ThemeLoader.Find(設定の値)`．

- [ ] **Step 4: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: PASS

- [ ] **Step 5: コミット** — `git commit -m "feat(viewer): 表示の設定の保存と，起動のときのテーマの読み込みを足す"`

---

### Task 8: 画面の並びの入れ替えと，日の画面の引き継ぎ（Viewer）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/ShellViewModel.cs`，`MainWindow.xaml.cs`，`Day/DayViewModel.cs`
- Create: `src/YuukaDev.PlayLedger.Viewer/Day/DayViewState.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/ShellViewModelTests.cs`，`DayViewModelTests.cs`，`MainWindowTests.cs`

**Interfaces:**
- Consumes: 既存の `ShellViewModel`，`ScreenEntry`，`MainWindow`（選んでいる画面が `IRefreshable` なら，読み直しを知らせる），`DayViewModel`．
- Produces:

```csharp
// ShellViewModel
/// <summary>ナビに並べる画面．<see cref="Replace"/> で入れ替わる．</summary>
public IReadOnlyList<ScreenEntry> Screens { get; private set; }

/// <summary>いま選んでいる画面の，並びの中の位置（0 から）．</summary>
public int SelectedIndex { get; }

/// <summary>
/// 並べる画面を入れ替える．選ぶのは，新しい並びの <paramref name="selectedIndex"/> 番目（範囲の外なら 0 番目）．
/// <see cref="Screens"/>，<see cref="Selected"/> の順に，変わったことを知らせる．
/// </summary>
/// <exception cref="ArgumentException"><paramref name="screens"/> が空．</exception>
public void Replace(IReadOnlyList<ScreenEntry> screens, int selectedIndex)

// Day/DayViewState.cs
/// <summary>日の画面を作り直すときに，引き継ぐ値．</summary>
/// <param name="Date">見ている日．</param>
/// <param name="IsFollowingToday">今日を追いかけているか．</param>
public sealed record DayViewState(DateOnly Date, bool IsFollowingToday);

// DayViewModel
public DayViewModel(IDayReportSource source, DisplayFormat format, Localizer text, TimeProvider time, TimeZoneInfo zone, DayViewState? initial = null)

/// <summary>見ている日と，今日を追いかけているか．作り直すときに，次の画面へ渡す．</summary>
public DayViewState State { get; }
```

最初の状態の決まり: `initial` が null，または `IsFollowingToday` が真 → 今日を見て，追いかける（いまと同じ）．偽 → `initial.Date` を見て，追いかけない（その日が今日より先なら，今日を見て，追いかける）．

- [ ] **Step 1: 失敗するテストを書く**

`ShellViewModelTests` に足す．

```csharp
// 並びを入れ替えると，新しい画面が並び，指定した位置の画面が選ばれる
[Fact]
public void Replace_SwapsTheScreensAndSelectsTheGivenPosition()
{
    var shell = new ShellViewModel([new ScreenEntry("日", new object()), new ScreenEntry("設定", new object())]);
    var day = new ScreenEntry("Day", new object());
    var settings = new ScreenEntry("Settings", new object());

    shell.Replace([day, settings], selectedIndex: 1);

    Assert.Equal([day, settings], shell.Screens);
    Assert.Same(settings, shell.Selected);
    Assert.Equal(1, shell.SelectedIndex);
}

// 知らせる順番は，並び → 選んでいる画面（ナビが，新しい並びの中から，選んでいる画面を探せるように）
[Fact]
public void Replace_RaisesScreensThenSelected()
{
    var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
    var raised = new List<string?>();
    shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

    shell.Replace([new ScreenEntry("Day", new object())], selectedIndex: 0);

    Assert.Equal([nameof(ShellViewModel.Screens), nameof(ShellViewModel.Selected)], raised);
}

// 位置が範囲の外なら，最初の画面を選ぶ
[Theory]
[InlineData(-1)]
[InlineData(5)]
public void Replace_IndexOutOfRange_SelectsTheFirst(int index)
{
    var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
    var first = new ScreenEntry("Day", new object());

    shell.Replace([first, new ScreenEntry("Settings", new object())], index);

    Assert.Same(first, shell.Selected);
}

[Fact]
public void Replace_NoScreens_Throws()
{
    var shell = new ShellViewModel([new ScreenEntry("日", new object())]);
    Assert.Throws<ArgumentException>(() => shell.Replace([], 0));
}
```

`DayViewModelTests` に足す（作り方は，このファイルの `MakeWithClock` と同じ．「いま」は 12-22）．

```csharp
// 作り直すとき: 前の日を見ていたなら，その日を見たまま，今日は追いかけない
[Fact]
public void Constructor_InitialStateOnAPastDay_ShowsThatDayWithoutFollowing()
{
    var text = Localizer.Load(Languages.Japanese);
    var vm = new DayViewModel(
        new FakeDayReportSource(), new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc,
        new DayViewState(Dec21, IsFollowingToday: false));

    Assert.Equal(Dec21, vm.Date);
    Assert.False(vm.IsFollowingToday);
    Assert.Equal(new DayViewState(Dec21, false), vm.State);
}

// 作り直すとき: 今日を追いかけていたなら，今日を見て，追いかける（渡された日付が古くても）
[Fact]
public void Constructor_InitialStateFollowingToday_ShowsToday()
{
    var text = Localizer.Load(Languages.Japanese);
    var vm = new DayViewModel(
        new FakeDayReportSource(), new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc,
        new DayViewState(Dec21, IsFollowingToday: true));

    Assert.Equal(Dec22, vm.Date);
    Assert.True(vm.IsFollowingToday);
}

// 作り直すとき: 渡された日が今日より先なら（時計が戻った），今日を見る
[Fact]
public void Constructor_InitialStateInTheFuture_ShowsToday()
{
    var text = Localizer.Load(Languages.Japanese);
    var vm = new DayViewModel(
        new FakeDayReportSource(), new DisplayFormat(text), text, new FakeTimeProvider(Now), TimeZoneInfo.Utc,
        new DayViewState(Dec23, IsFollowingToday: false));

    Assert.Equal(Dec22, vm.Date);
    Assert.True(vm.IsFollowingToday);
}
```

`MainWindowTests` に足す（補助は，このファイルの `CountingScreen`，`RaiseLoaded`，`Layout`，`LogicalDescendants` を使う）．

```csharp
// 画面の並びを入れ替えると，ナビと中身が新しい画面になり，新しい画面が 1 回読み直される．古い画面には，もう知らせが届かない
[Fact]
public void Replace_AfterLoaded_ShowsAndFollowsOnlyTheNewScreens() => Sta.Run(() =>
{
    var oldScreen = new CountingScreen();
    var newScreen = new CountingScreen();
    var shell = new ShellViewModel([new ScreenEntry("日", new object()), new ScreenEntry("設定", oldScreen)]);
    shell.Selected = shell.Screens[1];
    var window = new MainWindow(shell);
    RaiseLoaded(window);
    Layout(window);
    var replaced = new ScreenEntry("Settings", newScreen);

    shell.Replace([new ScreenEntry("Day", new object()), replaced], selectedIndex: 1);
    Layout(window);
    RaiseActivated(window);

    var navigation = Assert.Single(LogicalDescendants<ListBox>(window));
    Assert.Equal(["Day", "Settings"], navigation.Items.Cast<ScreenEntry>().Select(screen => screen.Title));
    Assert.Same(replaced, navigation.SelectedItem);
    Assert.Same(replaced, shell.Selected);
    Assert.Equal((1, 0, 1), newScreen.Counts);   // 入れ替えの読み直し 1 回と，前に出たときの 1 回
    Assert.Equal((1, 0, 0), oldScreen.Counts);   // 最初の読み直しだけ．入れ替えのあとは届かない
});
```

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ShellViewModelTests"`．Expected: コンパイルエラー（`Replace` がない）

- [ ] **Step 3: 実装する**

- `ShellViewModel.Replace`: 渡された一覧の写しを持つ（コンストラクタと同じ）．`Screens` と，選んでいる画面を入れ替えてから，`Screens`，`Selected` の順に知らせる．
- `MainWindow.OnNavigationSelectionChanged`: 外れた項目が，いまの並びにないとき（並びを入れ替えた直後）は，選び直さない（位置が −1 になる）．選んでいる画面は，`Selected` の知らせで決まる．（**実装では変えた．** 末尾の「実装のときに変えたこと」の 3）
- `DayViewModel`: 上の「最初の状態の決まり」のとおりに，最初の日と，追いかけるかを決める．`State` は，いまの `Date` と `IsFollowingToday`．

- [ ] **Step 4: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: PASS

- [ ] **Step 5: コミット** — `git commit -m "feat(viewer): 枠の中の画面を入れ替えられるようにし，日の画面の状態を引き継げるようにする"`

---

### Task 9: 設定の画面と，「表示」の節（Viewer）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/IAppearanceSwitcher.cs`，`SettingsViewModel.cs`，`SettingsView.xaml`，`SettingsView.xaml.cs`，`DisplaySectionViewModel.cs`，`DisplaySectionView.xaml`，`DisplaySectionView.xaml.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/MainWindow.xaml`（`SettingsViewModel` に `SettingsView` を当てる `DataTemplate`）
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/SettingsViewModelTests.cs`，`DisplaySectionViewModelTests.cs`，`SettingsViewTests.cs`

**Interfaces:**
- Consumes: Task 1 のキー（`language.name`，`viewer.settings.*`，`viewer.theme.*`）．Task 5 の `ThemeLoader.All`，`ThemeInfo`．Task 6 の見た目（`NavItemStyle`，`ChoiceButton`，`ChoiceBox`，`Pane`，`SectionTitleText`，`FieldLabelText`，`WarningText`）．Task 7 の `IDisplaySettingsStore`．
- Produces:

```csharp
// Settings/IAppearanceSwitcher.cs
/// <summary>言語とテーマを，その場で効かせる役（設計書 5.7）．効かせると，枠の中の画面は作り直される．</summary>
public interface IAppearanceSwitcher
{
    /// <summary>いま効いている言語の ID．</summary>
    string LanguageId { get; }

    /// <summary>いま効いているテーマの ID．</summary>
    string ThemeId { get; }

    /// <summary>言語を替えて，枠の中の画面を作り直す．UI のスレッドで呼ぶ．</summary>
    void ApplyLanguage(string languageId);

    /// <summary>テーマを替えて，枠の中の画面を作り直す．UI のスレッドで呼ぶ．</summary>
    void ApplyTheme(string themeId);
}

// Settings/SettingsViewModel.cs
/// <summary>設定の画面の節 1 つ．</summary>
public sealed record SettingsSection(string Key, string Title, object ViewModel);

/// <summary>設定の画面の裏側．節の並びと，いま見ている節を持つ．</summary>
public sealed class SettingsViewModel : ObservableObject
{
    /// <summary>「表示」の節のキー．</summary>
    public const string DisplayKey = "display";

    /// <param name="sections">節．1 つ以上．並べる順．</param>
    /// <param name="selectedKey">最初に見せる節のキー．null か，知らないキーなら，最初の節．</param>
    public SettingsViewModel(IReadOnlyList<SettingsSection> sections, string? selectedKey = null)
    public IReadOnlyList<SettingsSection> Sections { get; }
    /// <summary>いま見ている節．null は受け付けない（無視する）．</summary>
    public SettingsSection Selected { get; set; }
}

// Settings/DisplaySectionViewModel.cs
/// <summary>言語の選択肢．名前は，その言語自身の書き方．</summary>
public sealed record LanguageChoice(string Id, string Name);

/// <summary>テーマの選択肢．</summary>
public sealed class ThemeChoice : ObservableObject
{
    public string Id { get; }
    public string Name { get; }
    public bool IsSelected { get; }          // 変わったら知らせる
    public RelayCommand SelectCommand { get; }
}

/// <summary>「表示」の節の裏側．選んだら，保存してから，効かせる（設計書 5.6）．</summary>
public sealed class DisplaySectionViewModel : ObservableObject
{
    public DisplaySectionViewModel(IDisplaySettingsStore store, IAppearanceSwitcher switcher, Localizer text)
    public IReadOnlyList<LanguageChoice> Languages { get; }
    /// <summary>選んでいる言語．入れると，<see cref="SelectLanguageAsync"/> が走る．</summary>
    public LanguageChoice SelectedLanguage { get; set; }
    public IReadOnlyList<ThemeChoice> Themes { get; }
    /// <summary>保存している間は真．その間，選ぶ部品は押せない．</summary>
    public bool IsBusy { get; }
    /// <summary>保存できなかったときの知らせ．なければ null．</summary>
    public string? Message { get; }
    public Task SelectLanguageAsync(string languageId);
    public Task SelectThemeAsync(string themeId);
}
```

`Select…Async` の決まり（言語もテーマも同じ）:

1. いま効いているものと同じなら，何もしない．
2. 保存している最中（`IsBusy`）なら，何もしない（受け付けない）．
3. `IsBusy` を真にして，保存を，UI のスレッドの外で行う（`store.TrySave…`）．終わったら `IsBusy` を偽に戻す．
4. 保存できたら，`Message` を消して，`switcher.Apply…` を呼ぶ（このあと，この裏側は捨てられる）．
5. 保存できなければ，効かせない．選択を，効いているものへ戻し，`Message` に `viewer.settings.save_failed` を入れる．

画面の形（設計書 5.2，5.6）:

- `SettingsView`: 左に見出しの列（幅 150．`ListBox`．項目は `NavItemStyle`．背景は `SurfaceBrush`，右に `GridBrush` の線 1 本），右に，選んだ節の名前（`SectionTitleText`）と，その中身．中身が縦に収まらないときは，右側だけが縦にスクロールする．
- `DisplaySectionView`: `Pane` の中に 2 行．1 行目は「言語」（`FieldLabelText`）と，選ぶ部品（`ChoiceBox`．`Languages` を並べ，名前を出す）．2 行目は「テーマ」と，`Themes` を横に並べたボタン（`ChoiceButton`）．その下に，`Message` があるときだけ，「⚠ 」を頭に付けて出す（`WarningText`）．`IsBusy` の間は，選ぶ部品とボタンを押せなくする．

- [ ] **Step 1: 失敗するテストを書く**

`DisplaySectionViewModelTests`（新規）．

```csharp
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DisplaySectionViewModelTests
{
    /// <summary>保存の代役．呼ばれた順を覚える．結果と，途中で止めるための門を，差し替えられる．</summary>
    private sealed class FakeStore : IDisplaySettingsStore
    {
        public List<string> Saved { get; } = [];
        public bool Result { get; set; } = true;
        public ManualResetEventSlim? Gate { get; set; }

        public bool TrySaveLanguage(string languageId) => Save($"language:{languageId}");

        public bool TrySaveTheme(string themeId) => Save($"theme:{themeId}");

        private bool Save(string what)
        {
            Gate?.Wait(TimeSpan.FromSeconds(10));
            lock (Saved)
            {
                Saved.Add(what);
            }

            return Result;
        }
    }

    /// <summary>効かせる役の代役．</summary>
    private sealed class FakeSwitcher : IAppearanceSwitcher
    {
        public string LanguageId { get; set; } = "ja";
        public string ThemeId { get; set; } = "dark";
        public List<string> Applied { get; } = [];

        public void ApplyLanguage(string languageId)
        {
            LanguageId = languageId;
            Applied.Add($"language:{languageId}");
        }

        public void ApplyTheme(string themeId)
        {
            ThemeId = themeId;
            Applied.Add($"theme:{themeId}");
        }
    }

    private static (DisplaySectionViewModel Vm, FakeStore Store, FakeSwitcher Switcher) Make(string shownLanguage = "ja")
    {
        var store = new FakeStore();
        var switcher = new FakeSwitcher();
        return (new DisplaySectionViewModel(store, switcher, Localizer.Load(shownLanguage)), store, switcher);
    }

    // 言語の選択肢は 5 つ．どの言語で表示していても，その言語自身の書き方で出す
    [Theory]
    [InlineData("ja")]
    [InlineData("en")]
    public void Languages_AreTheFiveInOrderWithTheirOwnNames(string shownLanguage)
    {
        var (vm, _, _) = Make(shownLanguage);
        Assert.Equal(
            [
                new LanguageChoice("ja", "日本語（標準語）"), new LanguageChoice("ja-kansai", "関西弁"), new LanguageChoice("en", "English"),
                new LanguageChoice("ja-inmu", "淫夢語録"), new LanguageChoice("ja-menhera", "メンヘラ"),
            ],
            vm.Languages);
    }

    // テーマの選択肢は 4 つ．名前は，表示している言語で出す．効いているテーマが選ばれている
    [Fact]
    public void Themes_AreTheFourInOrderNamedInTheShownLanguage()
    {
        var (vm, _, _) = Make("en");
        Assert.Equal(["dark", "white", "menhera-pink", "jirai"], vm.Themes.Select(theme => theme.Id));
        Assert.Equal(["Dark", "White", "Menhera Pink", "Jirai"], vm.Themes.Select(theme => theme.Name));
        Assert.Equal([true, false, false, false], vm.Themes.Select(theme => theme.IsSelected));
    }

    [Fact]
    public void SelectedLanguage_IsTheLanguageInEffect() => Assert.Equal("ja", Make().Vm.SelectedLanguage.Id);

    // 選ぶと，保存してから，効かせる
    [Fact]
    public async Task SelectLanguageAsync_Saved_AppliesIt()
    {
        var (vm, store, switcher) = Make();
        await vm.SelectLanguageAsync("ja-menhera");
        Assert.Equal(["language:ja-menhera"], store.Saved);
        Assert.Equal(["language:ja-menhera"], switcher.Applied);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
    }

    // 保存できなければ，効かせない．選択を元へ戻して，知らせる（次に開いたときに元へ戻る状態を，作らない）
    [Fact]
    public async Task SelectLanguageAsync_NotSaved_DoesNotApplyAndRevertsAndTells()
    {
        var (vm, store, switcher) = Make();
        store.Result = false;
        await vm.SelectLanguageAsync("en");
        Assert.Empty(switcher.Applied);
        Assert.Equal("ja", vm.SelectedLanguage.Id);
        Assert.Equal(Localizer.Load("ja")["viewer.settings.save_failed"], vm.Message);
        Assert.False(vm.IsBusy);
    }

    // いま効いているものを選び直しても，何もしない（見ているだけで，設定を書き換えない）
    [Fact]
    public async Task SelectAsync_SameAsInEffect_DoesNothing()
    {
        var (vm, store, switcher) = Make();
        await vm.SelectLanguageAsync("ja");
        await vm.SelectThemeAsync("dark");
        Assert.Empty(store.Saved);
        Assert.Empty(switcher.Applied);
    }

    // 保存が終わる前に次を選んでも，受け付けない（保存された値と，効いている値を，食い違わせない）
    [Fact]
    public async Task SelectAsync_WhileSaving_IsIgnored()
    {
        var (vm, store, switcher) = Make();
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var first = vm.SelectLanguageAsync("en");
        Assert.True(vm.IsBusy);
        await vm.SelectLanguageAsync("ja-kansai");
        await vm.SelectThemeAsync("white");
        gate.Set();
        await first;

        Assert.Equal(["language:en"], store.Saved);
        Assert.Equal(["language:en"], switcher.Applied);
    }

    [Fact]
    public async Task SelectThemeAsync_Saved_AppliesIt()
    {
        var (vm, store, switcher) = Make();
        await vm.SelectThemeAsync("jirai");
        Assert.Equal(["theme:jirai"], store.Saved);
        Assert.Equal(["theme:jirai"], switcher.Applied);
    }

    [Fact]
    public async Task SelectThemeAsync_NotSaved_KeepsTheThemeInEffectSelectedAndTells()
    {
        var (vm, store, switcher) = Make();
        store.Result = false;
        await vm.SelectThemeAsync("white");
        Assert.Empty(switcher.Applied);
        Assert.Equal([true, false, false, false], vm.Themes.Select(theme => theme.IsSelected));
        Assert.NotNull(vm.Message);
    }
}
```

`SettingsViewModelTests`（新規）．

```csharp
// 最初の節を見せる．キーを渡されたら，その節．知らないキーなら，最初の節
[Theory]
[InlineData(null, "a")]
[InlineData("b", "b")]
[InlineData("no-such-section", "a")]
public void Constructor_SelectsTheSectionForTheKey(string? selectedKey, string expected)
{
    var vm = new SettingsViewModel([new SettingsSection("a", "A", new object()), new SettingsSection("b", "B", new object())], selectedKey);
    Assert.Equal(expected, vm.Selected.Key);
}

[Fact]
public void Constructor_NoSections_Throws() => Assert.Throws<ArgumentException>(() => new SettingsViewModel([]));

// 見出しの選択が外れても（Ctrl を押しながらクリック），見ている節は変えない
[Fact]
public void Selected_SetToNull_KeepsTheCurrentSection()
{
    var vm = new SettingsViewModel([new SettingsSection("a", "A", new object())]);
    vm.Selected = null!;
    Assert.Equal("a", vm.Selected.Key);
}
```

`SettingsViewTests`（新規）．画面を実際に組み立てる（作り方は，`MainWindowTests` の `Layout` と同じ考え方．出さずに並べる）．

```csharp
// 設定の画面を，4 つのテーマと，日本語・英語で組み立てて，読み込みで例外が出ない．見出しは「表示」1 つ，言語の選択肢は 5 つ，テーマのボタンは 4 つ
[Theory]
[InlineData("Dark", "ja")]
[InlineData("White", "en")]
[InlineData("MenheraPink", "ja-menhera")]
[InlineData("Jirai", "ja")]
public void Layout_ShowsTheDisplaySection(string themeResource, string language) => Sta.Run(() =>
{
    var text = Localizer.Load(language);
    var display = new DisplaySectionViewModel(new NoStore(), new NoSwitcher(), text);
    var view = new SettingsView
    {
        DataContext = new SettingsViewModel([new SettingsSection(SettingsViewModel.DisplayKey, text["viewer.settings.section.display"], display)]),
    };
    view.Resources.MergedDictionaries.Add(ThemeLoader.Load(themeResource));

    view.Measure(new Size(968, 720));
    view.Arrange(new Rect(0, 0, 968, 720));
    view.UpdateLayout();

    var headings = Assert.Single(VisualTree.Descendants<ListBox>(view));
    // 見出しの列は幅 150（右の線 1 本ぶんは，列の内か外か，作り方で変わるので，幅を持たせて確かめる）
    Assert.InRange(headings.ActualWidth, 148, 150);
    Assert.Equal([text["viewer.settings.section.display"]], headings.Items.Cast<SettingsSection>().Select(section => section.Title));
    Assert.Equal(5, Assert.Single(VisualTree.Descendants<ComboBox>(view)).Items.Count);
    Assert.Equal(4, VisualTree.Descendants<RadioButton>(view).Count());
});
```

`NoStore`（どちらも true を返す）と `NoSwitcher`（`LanguageId` は `"ja"`，`ThemeId` は `"dark"`．`Apply…` は何もしない）は，このテストのファイルの中に，小さな代役として置く．`MainWindowTests` に，`SettingsViewModel` を選んだとき，中身に `SettingsView` が出ることを，`Layout_WithTheDayScreen_ShowsTheNavigationAndTheDayView` と同じ形で 1 つ足す．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DisplaySectionViewModelTests"`．Expected: コンパイルエラー

- [ ] **Step 3: 裏側を実装する**（`IAppearanceSwitcher`，`SettingsViewModel`，`DisplaySectionViewModel`）

言語の名前は，`Languages.All` を回って，`Localizer.Load(id)["language.name"]` で引く．テーマの名前は，`ThemeLoader.All` を回って，`text[theme.NameKey]` で引く．`SelectedLanguage` を入れる入口と，`ThemeChoice.SelectCommand` は，`Select…Async` を呼ぶ（例外は握りつぶさずに UI の文脈へ流す．`DayViewModel` のコマンドと同じ書き方）．

- [ ] **Step 4: 画面を実装する**（`SettingsView`，`DisplaySectionView`，`MainWindow.xaml` の `DataTemplate`）

上の「画面の形」のとおり．文言は `{l:Text キー}` で引く．色は `{DynamicResource 名前}` で引く．

- [ ] **Step 5: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: PASS（`TextKeysTests` が，新しい画面のキーも確かめる）

- [ ] **Step 6: コミット** — `git commit -m "feat(viewer): 設定の画面の枠と，表示の節を足す"`

---

### Task 10: その場で効かせる仕組みと，起動の配線（Viewer）

> 実装のときに，計画の前提が違うと分かり，足したものがある．末尾の「実装のときに変えたこと」の 4．

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/ViewerComposer.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/App.xaml.cs`
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/ViewerComposerTests.cs`

**Interfaces:**
- Consumes: Task 5（`ThemeLoader`，`ThemeInfo`），Task 7（`IDisplaySettingsStore`，`ViewerStartup.LoadTheme`），Task 8（`ShellViewModel.Replace`，`SelectedIndex`，`DayViewState`，`DayViewModel.State`），Task 9（`IAppearanceSwitcher`，`SettingsViewModel`，`DisplaySectionViewModel`）．
- Produces:

```csharp
/// <summary>
/// 枠の中の画面を組み立てる．言語かテーマが替わるたびに，文言と色の一覧を入れ替えて，画面を作り直す（設計書 5.7）．
/// ウィンドウは作り直さない．
/// </summary>
public sealed class ViewerComposer : IAppearanceSwitcher
{
    /// <param name="resources">色の一覧を入れる先（製品では，アプリ全体の <c>Application.Resources</c>）．</param>
    /// <param name="setCurrentText">XAML が引く文言（<c>Texts.Current</c>）を入れ替える関数．</param>
    /// <param name="daySource">日の画面の読み元．作り直しても，同じものを使う．</param>
    /// <param name="store">表示の設定の保存先．</param>
    /// <param name="time">いまの時刻の元．</param>
    /// <param name="zone">日の区切りと，時刻の表示に使うタイムゾーン．</param>
    /// <param name="text">最初の文言．</param>
    /// <param name="theme">最初のテーマ．</param>
    public ViewerComposer(
        ResourceDictionary resources, Action<Localizer> setCurrentText, IDayReportSource daySource, IDisplaySettingsStore store,
        TimeProvider time, TimeZoneInfo zone, Localizer text, ThemeInfo theme)

    /// <summary>枠の裏側．ウィンドウに渡す．作り直しても，同じもの（中の並びだけが入れ替わる）．</summary>
    public ShellViewModel Shell { get; }

    public string LanguageId { get; }
    public string ThemeId { get; }
    public void ApplyLanguage(string languageId);
    public void ApplyTheme(string themeId);
}
```

決まり:

- 並べる画面は，「日」（`viewer.nav.day`．`DayViewModel`），「設定」（`viewer.nav.settings`．`SettingsViewModel`．節は「表示」1 つ）の順．
- コンストラクタは，色の一覧を `resources` に足し，`setCurrentText(text)` を呼んでから，画面を作る．
- `ApplyLanguage`: 文言を読み（知らない ID は日本語），`setCurrentText` を呼んでから，作り直す．`ApplyTheme`: `ThemeLoader.Find`（知らない ID はダーク）の色の一覧を足してから，前の一覧を外し（色のない瞬間を作らない），作り直す．
- 作り直しで引き継ぐもの: 選んでいる画面の位置（`Shell.SelectedIndex`），設定で見ている節のキー，日の画面の `State`．引き継がないもの: それ以外（書きかけの入力，スクロールの位置）．
- 作り直しは，新しい画面を作って，`Shell.Replace(新しい並び, 前の位置)` を呼ぶ．

- [ ] **Step 1: 失敗するテストを書く**（`ViewerComposerTests`．新規）

```csharp
using System.Windows;
using System.Windows.Media;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Day;
using YuukaDev.PlayLedger.Viewer.Settings;
using YuukaDev.PlayLedger.Viewer.Themes;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class ViewerComposerTests
{
    /// <summary>保存の代役．いつも保存できたことにする．</summary>
    private sealed class OkStore : IDisplaySettingsStore
    {
        public bool TrySaveLanguage(string languageId) => true;

        public bool TrySaveTheme(string themeId) => true;
    }

    private sealed record Harness(ViewerComposer Composer, ResourceDictionary Resources, List<Localizer> CurrentTexts);

    private static Harness Make(string language = "ja", string theme = "dark")
    {
        var resources = new ResourceDictionary();
        var texts = new List<Localizer>();
        var composer = new ViewerComposer(
            resources, texts.Add, new FakeDayReportSource(), new OkStore(), TimeProvider.System, TimeZoneInfo.Utc,
            Localizer.Load(language), ThemeLoader.Find(theme));
        return new Harness(composer, resources, texts);
    }

    private static Color ColorOf(ResourceDictionary resources, string key) => ((SolidColorBrush)resources[key]).Color;

    private static Color DesignColor(string themeResource, string key) => ((SolidColorBrush)ThemeLoader.Load(themeResource)[key]).Color;

    // 最初に，「日」と「設定」を，渡された言語で並べ，渡されたテーマの色を入れ，XAML が引く文言を入れる
    [Fact]
    public void Constructor_BuildsTheScreensInTheLanguageAndLoadsTheTheme() => Sta.Run(() =>
    {
        var x = Make("en", "white");

        Assert.Equal(["Day", "Settings"], x.Composer.Shell.Screens.Select(screen => screen.Title));
        Assert.IsType<DayViewModel>(x.Composer.Shell.Screens[0].ViewModel);
        var settings = Assert.IsType<SettingsViewModel>(x.Composer.Shell.Screens[1].ViewModel);
        Assert.Equal([SettingsViewModel.DisplayKey], settings.Sections.Select(section => section.Key));
        Assert.IsType<DisplaySectionViewModel>(settings.Sections[0].ViewModel);
        Assert.Equal(("en", "white"), (x.Composer.LanguageId, x.Composer.ThemeId));
        Assert.Equal(DesignColor("White", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));
        Assert.Equal("en", Assert.Single(x.CurrentTexts).LanguageId);
    });

    // 言語を替えると，XAML が引く文言を入れ替えてから，画面を，新しい言語で作り直す
    [Fact]
    public void ApplyLanguage_RebuildsTheScreensInTheNewLanguage() => Sta.Run(() =>
    {
        var x = Make();
        var before = x.Composer.Shell.Screens.Select(screen => screen.ViewModel).ToArray();

        x.Composer.ApplyLanguage("ja-kansai");

        var kansai = Localizer.Load("ja-kansai");
        Assert.Equal([kansai["viewer.nav.day"], kansai["viewer.nav.settings"]], x.Composer.Shell.Screens.Select(screen => screen.Title));
        Assert.Equal("ja-kansai", x.Composer.LanguageId);
        Assert.Equal(["ja", "ja-kansai"], x.CurrentTexts.Select(text => text.LanguageId));
        Assert.All(x.Composer.Shell.Screens, screen => Assert.DoesNotContain(screen.ViewModel, before));
    });

    // 作り直しても，選んでいる画面，設定で見ている節，日の画面で見ている日は，そのまま
    [Fact]
    public void ApplyLanguage_KeepsTheSelectedScreenTheSectionAndTheDay() => Sta.Run(() =>
    {
        var x = Make();
        var shell = x.Composer.Shell;
        var day = Assert.IsType<DayViewModel>(shell.Screens[0].ViewModel);
        // 前の日へ移る．待つのは，このスレッドの外で行う（このスレッドで続きを待つと，止まることがあるため）．
        Task.Run(day.GoPreviousAsync).GetAwaiter().GetResult();
        var state = day.State;
        Assert.False(state.IsFollowingToday);
        shell.Selected = shell.Screens[1];

        x.Composer.ApplyLanguage("en");

        Assert.Equal(1, shell.SelectedIndex);
        Assert.Equal(state, Assert.IsType<DayViewModel>(shell.Screens[0].ViewModel).State);
        Assert.Equal(SettingsViewModel.DisplayKey, Assert.IsType<SettingsViewModel>(shell.Screens[1].ViewModel).Selected.Key);
    });

    // テーマを替えると，色の一覧を差し替えて（前の一覧は残さない），画面を作り直す
    [Fact]
    public void ApplyTheme_SwapsTheColorsAndRebuildsTheScreens() => Sta.Run(() =>
    {
        var x = Make();
        var before = x.Composer.Shell.Screens.Select(screen => screen.ViewModel).ToArray();
        Assert.Equal(DesignColor("Dark", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));

        x.Composer.ApplyTheme("menhera-pink");

        Assert.Equal("menhera-pink", x.Composer.ThemeId);
        Assert.Equal(DesignColor("MenheraPink", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));
        Assert.Equal(DesignColor("MenheraPink", "Series2Brush"), ColorOf(x.Resources, "Series2Brush"));
        Assert.Single(x.Resources.MergedDictionaries);
        Assert.All(x.Composer.Shell.Screens, screen => Assert.DoesNotContain(screen.ViewModel, before));
    });

    // 知らない ID は，既定（日本語，ダーク）として効かせる
    [Fact]
    public void Apply_UnknownId_FallsBackToTheDefault() => Sta.Run(() =>
    {
        var x = Make("en", "white");

        x.Composer.ApplyLanguage("no-such-language");
        x.Composer.ApplyTheme("no-such-theme");

        Assert.Equal(("ja", "dark"), (x.Composer.LanguageId, x.Composer.ThemeId));
        Assert.Equal(DesignColor("Dark", "SurfaceBrush"), ColorOf(x.Resources, "SurfaceBrush"));
    });

    // 作り直した表示の節は，いま効いている言語とテーマを，選んだ状態で出す（節が，この役の状態を見ている）
    [Fact]
    public void DisplaySection_AfterApplying_ShowsWhatIsInEffect() => Sta.Run(() =>
    {
        var x = Make();

        x.Composer.ApplyLanguage("en");
        x.Composer.ApplyTheme("jirai");

        var settings = Assert.IsType<SettingsViewModel>(x.Composer.Shell.Screens[1].ViewModel);
        var display = Assert.IsType<DisplaySectionViewModel>(settings.Sections[0].ViewModel);
        Assert.Equal("en", display.SelectedLanguage.Id);
        Assert.Equal("jirai", Assert.Single(display.Themes, theme => theme.IsSelected).Id);
    });

    // ウィンドウに出している日の画面も，テーマを替えると，新しい部品に作り直される（帯が，新しい色で描き直される）
    [Fact]
    public void ApplyTheme_WithTheWindow_RecreatesTheDayViewUnderTheNewColors() => Sta.Run(() =>
    {
        // 色の一覧の入れ先を，ウィンドウの Resources に取り込んでおく（製品では Application.Resources．テストでは Application を作れない）．
        var resources = new ResourceDictionary();
        var composer = new ViewerComposer(
            resources, _ => { }, new FakeDayReportSource(), new OkStore(), TimeProvider.System, TimeZoneInfo.Utc,
            Localizer.Load("ja"), ThemeLoader.Find("dark"));
        var main = new MainWindow(composer.Shell);
        main.Resources.MergedDictionaries.Add(resources);
        var before = Assert.Single(VisualTree.Descendants<DayView>(LayoutOf(main)));

        composer.ApplyTheme("white");

        var after = Assert.Single(VisualTree.Descendants<DayView>(LayoutOf(main)));
        Assert.NotSame(before, after);
        Assert.Equal(DesignColor("White", "Series2Brush"), ((SolidColorBrush)after.FindResource("Series2Brush")).Color);
    });
}
```

`LayoutOf(main)` は，`MainWindowTests.Layout` と同じこと（結び付けを働かせて，中身を 1100×720 で並べ，いちばん外の部品を返す）をする補助．`MainWindowTests` の補助を，2 つのテストのファイルから使える所（`VisualTree` と同じ並びの補助のクラス）へ移して使う．

- [ ] **Step 2: 失敗を確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ViewerComposerTests"`．Expected: コンパイルエラー

- [ ] **Step 3: `ViewerComposer` を実装する**（上の「決まり」のとおり）

- [ ] **Step 4: `App.xaml.cs` の起動の手順を，`ViewerComposer` に寄せる**

手順の 6〜10（文言，テーマ，日の画面の裏側，枠の裏側，ウィンドウ）を，次に置き換える．1〜5 は変えない．

```csharp
// 6. 文言とテーマ．データベースの設定から読む（読めなければ，日本語とダーク）．
var text = ViewerStartup.LoadText(databasePath, log.Write);
var theme = ViewerStartup.LoadTheme(databasePath, log.Write);

// 7. 枠の中の画面．言語かテーマが替わるたびに，ここが作り直す．色の一覧と，XAML が引く文言も，ここが入れる．
//    日の区切りと時刻の表示のタイムゾーンは，読む側と出す側で同じ値を使う（1 回だけ取る）．
var zone = TimeZoneInfo.Local;
var composer = new ViewerComposer(
    Resources,
    current => Texts.Current = current,
    new DatabaseDayReportSource(databasePath, zone, TrackerOptions.Default.SleepGap, log.Write),
    new DatabaseDisplaySettingsStore(databasePath, TimeProvider.System, log.Write),
    TimeProvider.System,
    zone,
    text,
    theme);

// 8. ウィンドウ．閉じたあとに合図が届いても何もしないよう，閉じたら覚えているウィンドウを手放す．
var window = new MainWindow(composer.Shell);
```

`--database` を付けた起動では，`databasePath` が，指したファイルになる．表示の設定は，そのファイルに読み書きされる（設計書 5.10）．

- [ ] **Step 5: 通るのを確かめる** — Run: `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: PASS

- [ ] **Step 6: コミット** — `git commit -m "feat(viewer): 言語とテーマを，選んだその場で効かせる"`

---

### Task 11: 文書と，全体の確認

**Files:**
- Modify: `README.md`（「残りの画面…と，テーマや言語の切り替えは，これから作ります」の行）
- Modify: `docs/superpowers/plans/2026-12-22-playledger-roadmap.md`（計画 2 の状態）

**Interfaces:**
- Consumes: Task 1〜10 の全部．
- Produces: なし（文書と，確認の記録）．

- [ ] **Step 1: 全体のビルドとテスト**

Run: `dotnet build PlayLedger.slnx -c Release`
Expected: 警告 0，エラー 0

Run: `dotnet test --solution PlayLedger.slnx -c Release --no-build`
Expected: 全部 PASS

Run: `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests -c Release --no-build --coverlet --coverlet-include "[YuukaDev.PlayLedger.Core]*" --coverlet-threshold 80 --coverlet-threshold-type line`
Expected: PASS（行カバレッジ 80% 以上）

- [ ] **Step 2: README を直す**

「残りの画面」の行を，いまの状態に合わせる: 設定の画面に「表示」の節があり，言語（5 つ）とテーマ（4 つ）を切り替えられること．残りの画面（週・月，カレンダー，年間ハイライト，ゲームの詳細，ゲーム）と，設定の残りの節（記録するもの，エミュレータ，起動）は，これから作ること．設定の画面の使い方の節は，計画 2c で，節がそろってから書く．

- [ ] **Step 3: 順番表を直す**

計画 2 の「状態」に，区切り 2 を 2 本に分けたことと，1 本目（この計画．ファイル名）を書く．2 本目（計画 2c）は「未計画」と書く．

- [ ] **Step 4: コミット** — `git commit -m "docs: README と順番表を，表示の節を足したあとの状態にする"`

- [ ] **Step 5: 手で動かして確かめる**（依頼者が，ユーザーに断ってから行う．実装のエージェントは行わない）

確認用のファイルを指して起動する（本物の設定に触れない）: `YuukaDev.PlayLedger.Viewer.exe --database <一時フォルダの新しいファイル>`

- ナビに「設定」があり，見出しは「表示」1 つ．
- 言語を 5 つとも選ぶ．選んだ瞬間に，ナビ，見出し，日の画面の文言が替わる．選んでいる画面（設定）と節（表示）は，そのまま．
- テーマを 4 つとも選ぶ．選んだ瞬間に，全部の色が替わる．前のテーマの色が残る所がない（選ぶ部品の選択肢の一覧，スクロールバー，ツールチップ，日の画面の帯も見る）．
- 「日」で前の日へ移ってから，「設定」でテーマを替えて，「日」に戻る．前の日を見たまま．
- 閉じて，同じ引数で開き直す．選んだ言語とテーマで開く．指したファイルが，できている．
- いつものデータベースの画面（引数なし）と，記録係のトレイは，変わっていない．

そのあと，引数なしの画面で言語を替えて，記録係のトレイのメニューが，5 秒ほどで替わるのを見る（記録係を，この計画の版に入れ替えたあと．入れ替えは，ユーザーに断ってから．ゲームが動いていないときに）．

---

## 実装のときに変えたこと

計画の手順のうち，実装のときに変えた所と，足した所．計画の本文は，書いたときのまま残してある．実際の形は，コードと，ここを正とする．

### 計画の手順を取り下げた所

1. **Task 4 の Step 3（記録係のメニュー）**: 計画は「メニューを作り直して付け替え，古いメニューは破棄する」としていた．実装は，いまあるメニューの項目の文言を，その場で書き換える（`RecorderApplicationContext.ApplyLanguage`．メニューは作り直さない）．理由: メニューを開いている途中や，確認のダイアログを出している間にも，画面から言語を替えられる．計画の書き方だと，そのとき，使っている途中のメニューを破棄しうる．
2. **Task 5（テストの土台）**: 計画にない鍵を，テストの土台 `Sta.Run` に足した（プロセス全体で 1 つ．STA のテストの中身を，1 つずつ動かす）．理由: 並んで動くテストが，同じテーマのファイルを同時に読むと，WPF の読み込みが，ときどき失敗した．製品のコード（`ThemeLoader.Load`）には，鍵を入れていない（製品は，UI のスレッドでしか読まない）．`Sta.Run` の中から `Sta.Run` を呼ぶと，止まる．
3. **Task 8 の Step 3（ナビの選び直し）**: 計画は「外れた項目が，いまの並びにないときは，選び直さない」としていた．実装は，そのとき，`ShellViewModel.SelectedIndex` の位置を選ぶ（`MainWindow.OnNavigationSelectionChanged`）．理由: 計画の書き方だと，並びを入れ替えたあと，ナビの `SelectedItem` は新しい項目になるが，`SelectedIndex` が −1 のままで，どの項目も選ばれて見えない．
4. **Task 10（画面の部品の作り直し）**: 計画は，「裏側（`ViewModel`）が新しいものに替われば，WPF が `DataTemplate` から画面の部品を作り直す」と考えていた．実際は，同じ型の裏側に替わっただけでは，部品を使い回して `DataContext` だけを替える．そのままだと，言語を替えても，XAML に直接書いた文言（`{l:Text}`）が，前の言語のまま残る．実装は，`ScreenTemplateSelector`（新しいファイル）を右の `ContentControl` に付け，`MainWindow.xaml` の画面の `DataTemplate` を `x:Shared="False"` にした．両方が要る．画面を足すときは，`DataTemplate` に `x:Shared="False"` を付ける（付け忘れは，テスト `ScreenTemplates_AreAllNotShared` が拾う）．

### 計画に足した所

- **Task 9**: 言語を選ぶ部品に `MinWidth="180"` を付けた（`ChoiceBox` の幅は，選んでいる項目の幅になるため）．`IDisplaySettingsStore` の説明に，「時間がかかることがあるので，UI のスレッドから呼ばない」を足した．選んだ言語・テーマは，保存している間も選ばれた状態で出し，保存できなければ，効いているものへ戻す．設定の見出しの選択が外れたときは，選び直す（枠のナビと同じ）．
- **Task 10**: 起動引数 `--database` の値が，空か空白だけのときは，引数が正しくないものとして扱う（`ViewerArguments.Parse`）．空の値のまま進むと，設定を保存するときに，例外が外へ出るため．
