# PlayLedger 計画 2c: 設定の画面の「記録するもの」「エミュレータ」「起動」の節 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 設定の画面から，監視フォルダ，除外フォルダ，除外する exe，エミュレータの登録，自動起動を変えられるようにする．変えた設定は，動いている記録係に，起動し直さずに数秒で効く．

**Architecture:** 変更の決まり（同じものは足さない，など）は，Core の，入力と結果だけの部品（`RecorderSettingsEditor`）に置く．保存は，1 回の書き込みの中で「いまの設定を読む → 変更を当てる → 保存して，版を進める」（`SettingsRepository.UpdateRecorderSettings`）．画面は，保存のたびにデータベースを開いて閉じる入口（`DatabaseRecorderSettingsStore`）から読み書きし，画面が持っている古い内容では上書きしない．節ごとに裏側（`RecordingSectionViewModel`，`EmulatorSectionViewModel`，`StartupSectionViewModel`）を作り，設定の画面の枠（`SettingsViewModel`）が，読み直しの知らせを，見ている節へ配る．自動起動と記録係の状態は，窓口（`IRecorderControl`）の後ろに置いて，テストでは代役に差し替える．

**Tech Stack:** C# / .NET 11（`net11.0`，`net11.0-windows`），WPF，Microsoft.Data.Sqlite（既存），xUnit v3，coverlet，Microsoft.Extensions.TimeProvider.Testing．

**Spec:** `docs/superpowers/specs/2026-12-24-playledger-viewer-settings-design.md`（以下「設計書」）．土台は `docs/superpowers/specs/2026-12-23-playledger-viewer-day-design.md`（以下「日の設計書」），その親は `docs/superpowers/specs/2026-12-22-playledger-design.md`．

この計画は，設計書を 2 本に分けた 2 本目．1 本目（計画 2b: `2026-12-24-playledger-plan2b-viewer-settings-display.md`）は，設定の画面の枠と「表示」の節を作って，dev に入っている（PR #14）．この計画が作るのは，設計書の 4.2，4.3，4.4，5.2（残り: 節 4 つ，2 列の並べ方），5.3，5.4，5.5，5.8，5.9（残りの部品），5.10（残り: 起動の節を出さない，引数が正しくないとき），8 章（変更の決まり，JSON の入口の位置づけ），9 章の残り，10 章，README の使い方．

**ユーザーが決めたこと（2026-12-24．設計書の 12 章の 22，23）**

- 起動引数が正しくないときは，そのことをメッセージで出して，画面を開かずに終わる（計画 2a の「ログに残して，引数なしとして続ける」を替える）．
- 保存できなかったときの知らせは，どの節でも，節の上（節の名前のすぐ下）に出す．「表示」の節の知らせも，そこへ移す．

**計画 2b から持ち越したこと（この計画で入れる）**

- キーボードで言語やテーマを選ぶと，画面の作り直しでフォーカスが外れる → 作り直したあと，操作した部品へフォーカスを戻す（Task 10）．
- ボタンのフォーカスの枠が，暗いテーマで見えにくい → 部品の見た目に，フォーカスの枠を足す（Task 5）．
- 節が 2 つ以上になったので，言語・テーマを替えたときの「見ている節の引き継ぎ」を，テストで確かめる（Task 10）．
- テストの土台の残り（同名の補助が 2 つある，古い説明）を片づける（Task 4）．

計画 2b で分かった，WPF とテストの決まり（計画 2b の文書の末尾「実装のときに変えたこと」）は，Global Constraints に入れてある．

実装のときに，この計画の手順から変えた所と，足した所がある．末尾の「実装のときに変えたこと」を見る．

## Global Constraints

- namespace は `YuukaDev.PlayLedger.*`．public リポジトリ，GPLv3．個人のパス，ユーザー名，実際のゲームのフォルダ名を，コード・テスト・文書に書かない（例に使う場所は，`D:\Games`，`E:\Emu\pcsx2-qt.exe` のような，作りものにする）．
- **NuGet の依存を `src` に足さない**（`Core` の `Microsoft.Data.Sqlite` だけのまま）．テストのプロジェクトは，既存のテストと同じパッケージと版を使う．
- `Core` は `net11.0`．WPF，Windows Forms，`Microsoft.Win32`，P/Invoke を参照しない．変更の決まり（Task 2）は，ファイルにもデータベースにも触らない（実際の場所は，呼ぶ側が渡す）．
- **スキーマは変えない**（`PlayLedgerDatabase.SchemaVersion` は 1 のまま）．記録の設定は，いまと同じ形で，いまと同じキー（`recorder`）に保存する．
- `Viewer` が参照するのは，`Core` と `Platform.Windows`（`Platform.Windows` への参照は，Task 9 で足す）．`Platform.Windows` は変えない（`AutostartRegistrar` を，そのまま使う）．
- **画面がデータベースに書く入口は 2 つだけ**: `DatabaseDisplaySettingsStore`（言語，テーマ）と，この計画で足す `DatabaseRecorderSettingsStore`（記録の設定）．どちらも，保存のたびに開いて閉じる（`PlayLedgerDatabase.Open`．なければ作る）．読むだけのときは `PlayLedgerDatabase.OpenReadOnly`（ファイルもフォルダも作らない）．
- **画面が持っている古い内容で，上書きしない．** 記録の設定の変更は，必ず `IRecorderSettingsStore.TryUpdate`（読む → 変える → 保存）を通す．画面に出していない設定（自作のエミュレータの種類）は，読んだままを書き戻す．
- **見ているだけでは，保存しない．** 画面を開いた，節を切り替えた，読み直した，だけでは，何も書かない．
- **遅い処理は，UI のスレッドの外で行う**（`Task.Run`）: データベースの読み書き，フォルダやファイルがあるかの確認，`schtasks` を起こす自動起動の登録・解除・確認，プロセスの起動．結び付けに効く値の書き換えと通知は，呼んだ側の文脈（製品では UI のスレッド）で行う（`ConfigureAwait(false)` を付けない）．処理中の印（`IsBusy` など）は，最初の `await` より前に立てる．見本は `DisplaySectionViewModel`．
- 読み直しは，書きかけの入力（除外する exe の入力欄，種類を選ぶ前のエミュレータの行）を消さない．前の番の読み直しが終わっていなければ，その番は飛ばす（設計書 5.8）．
- 保存できなかった・読めなかったときの知らせは，節の上の 1 か所（`SettingsView` の知らせの欄）に出す．節の裏側は，`ISectionMessage.Message` に文を入れるだけ．
- 文言はコードに直接書かず，`Core` の 5 つの言語ファイル（`ja`，`ja-kansai`，`en`，`ja-inmu`，`ja-menhera`）に同じキーで足す．フォントは Meiryo UI．
- 色の値を書いてよいのは，`Themes/{テーマ}.xaml` の中だけ（テストの期待値は別）．画面は `{DynamicResource 名前}` で引く．色を，値や，作ったときの写しで持つ部品を作らない（設計書 5.7）．色の名前は足さない（いまある 21 個で足りる）．
- 画面の部品の見た目は，`Themes/Controls.xaml` に置き，使う画面が，自分の `Resources` の `MergedDictionaries` に `Source` で取り込む（見本は `Settings/DisplaySectionView.xaml`）．Windows の既定の色（白い一覧，青い選択）が混ざらないようにする．
- 設計書の値: 設定の見出しの列の幅 150，枠を 2 列に並べる中身の幅 640 以上，節の名前の文字 16，説明の文字 12，読み直しの間隔 5 秒（`ViewerDefaults.RefreshInterval`），既定の除外する exe は 6 つ（`RecorderSettings.Default.ExcludedExePatterns`）．
- **テストから，本物に触らない．** この PC では，本物の記録係と，本物の自動起動のタスク（`PlayLedger Recorder`）が動いている．テストで，`schtasks` を起こさない，記録係の exe を起こさない，本物の多重起動の印（`RecorderInstance.MutexName`）を作らない・開かない，Windows のフォルダやファイルを選ぶ窓・確認の窓を出さない．どれも，窓口（`IRecorderControl`，`ISettingsDialogs`）の代役で確かめる．
- WPF のテストの決まり: WPF の部品を作るテストは `Sta.Run` の中で動かす．**`Sta.Run` の中から `Sta.Run` を呼ばない**（止まる）．`Texts.Current`（プロセス全体で 1 つ）は，読むのも書くのも `Sta.Run` の中．書き換えたら，`finally` で戻す．保存のあとの続きを待つテストは，共有の `PumpContext` を使う．
- 画面を足すとき（この計画では足さない．節を足すだけ）は，`MainWindow.xaml` の `DataTemplate` に `x:Shared="False"` を付ける．節の画面の `DataTemplate` は，`SettingsView.xaml` に 1 つずつ足す．
- `Directory.Build.props` が全プロジェクトに効く: `Nullable=enable`，`ImplicitUsings=enable`，`TreatWarningsAsErrors=true`．ビルドは警告 0 で通す．`UseWPF=true` のプロジェクト（`Viewer`，`Viewer.Tests`）では，`System.IO` が暗黙の using から外れるので，`File`，`Path` などを使うファイルには `using System.IO;` を書く．
- コメントと docstring は日本語．句読点は「，」「．」．public な型とメンバーには `<summary>` を書く．テストは `対象_条件_期待` の名前にし，上に意図を日本語で 1 行書く．検証は xUnit の `Assert`．コメントに，リポジトリに入っていない文書（作業用のメモなど）を指す言葉を書かない．
- コミットメッセージは日本語で `<型>(スコープ): タイトル`．本文の最後に `refs #12`．`Co-Authored-By` などの付記は入れない．PR と issue にも，生成ツールの付記を入れない．
- ブランチ: `feature/12-viewer-settings-sections`（`dev` から切る）．最初のコミットに，この計画と，設計書の直し（ユーザーが決めた 2 つ）と，順番表の直しを入れる．PR は `dev` 向けで，`refs #12`．
- 実装のエージェントは，exe を起動しない（画面も，記録係も）．手で動かす確認（Task 11）は，ユーザーに断ってから，依頼者が行う．
- テストの実行: `dotnet test --project <テストのプロジェクト> --filter-class "*<クラス名>"`．全体は `dotnet build PlayLedger.slnx -c Release` → `dotnet test --solution PlayLedger.slnx -c Release --no-build`．Core の行カバレッジは 80% 以上（CI が確かめる）．

## Review Focus

設計書が暗に求めているが，放っておくとどのテストも踏まない入力．各行のテストは，担当の Task に入れてある．

1. **画面を開いている間に，JSON の入口（`--apply-settings`）から設定が変わる**: 画面からの次の変更で，その変更を消さない．5 秒ごとの読み直しで，画面に出る．→ Task 3（読む → 変える → 保存が 1 回の書き込み），Task 4（入口が，保存の直前に読む），Task 7（読み直しで一覧が替わる）
2. **見つからない監視フォルダ**（外付けドライブをつないでいない）: 足せる（保存する）．その行の下に注意が出る．つないだあとの読み直しで，注意が消える．→ Task 7
3. **記録係が書いている最中に，設定を保存する**（データベースがロックされている）: 待っても書けなければ，一覧を変えずに，節の上に知らせる．待っている間，画面は止まらない．→ Task 4（ロック中は Failed），Task 7（保存は UI のスレッドの外．一覧は変えない）
4. **読み直しの最中に，入力欄に書きかけがある・種類を選ぶ前の行がある**: 読み直しのあとも残る．→ Task 7（入力欄），Task 8（種類を選ぶ前の行）
5. **自動起動の登録が失敗する・時間切れになる，記録係の exe が同じフォルダにない**: スイッチが元に戻って，理由が出る．exe がなくても，登録済みの自動起動は切れる．→ Task 9

## File Structure

```
docs/superpowers/
  specs/2026-12-24-playledger-viewer-settings-design.md   ユーザーが決めた 2 つを足す（最初のコミット）
  plans/2026-12-22-playledger-roadmap.md                  計画 2 の状態（最初のコミット，Task 11）
src/YuukaDev.PlayLedger.Core/
  Localization/Strings/*.json                  新しいキーを足す（5 言語）
  Settings/RecorderSettingsEditor.cs           新規．変更の決まり（EditRejection，EditResult）
  Settings/BroadFolders.cs                     新規．広すぎる場所の判定（BroadFolderRoots）
  Storage/SettingsRepository.cs                UpdateRecorderSettings（読む → 変える → 保存）．JSON の入口の説明
  Lifecycle/RecorderInstance.cs                新規．記録係の多重起動の印の名前
src/YuukaDev.PlayLedger.Recorder/
  Program.cs                                   多重起動の印の名前を Core から取る．使い方の文
src/YuukaDev.PlayLedger.Viewer/
  YuukaDev.PlayLedger.Viewer.csproj            Platform.Windows への参照
  App.xaml.cs                                  引数が正しくないときは開かずに終える．起動の配線
  ViewerComposer.cs                            節を 4 つ並べる（--database のときは 3 つ）．フォーカスを戻す合図
  ViewerDefaults.cs                            記録係の exe の名前，2 列に並べる幅
  Themes/Controls.xaml                         部品の見た目を足す（PrimaryButton，RowButton，InputBox，Switch，FocusVisual，TableHeaderText）
  Settings/SettingsViewModel.cs                節のキー．読み直しを，見ている節へ配る
  Settings/SettingsView.xaml(.cs)              節の上の知らせ．節の画面の DataTemplate を 3 つ足す
  Settings/ISectionMessage.cs                  新規．節の上に出す知らせ
  Settings/DisplaySectionViewModel.cs  DisplaySectionView.xaml(.cs)   知らせを節の上へ移す．フォーカスを戻す
  Settings/SettingsWriter.cs                   新規．開いて，書いて，閉じる（2 つの入口が使う）
  Settings/IRecorderSettingsStore.cs  DatabaseRecorderSettingsStore.cs   新規
  Settings/ISettingsDialogs.cs  WindowsSettingsDialogs.cs                新規
  Settings/RecordingSectionViewModel.cs  RecordingSectionView.xaml(.cs)  新規
  Settings/EmulatorSectionViewModel.cs  EmulatorSectionView.xaml(.cs)    新規
  Settings/IRecorderControl.cs  WindowsRecorderControl.cs                新規
  Settings/StartupSectionViewModel.cs  StartupSectionView.xaml(.cs)      新規
tests/YuukaDev.PlayLedger.Core.Tests/
  Settings/RecorderSettingsEditorTests.cs  Settings/BroadFoldersTests.cs  Lifecycle/RecorderInstanceTests.cs   新規
  （既存に足す: LocalizerTests，SettingsRepositoryTests）
tests/YuukaDev.PlayLedger.Viewer.Tests/
  FakeRecorderSettingsStore.cs  FakeSettingsDialogs.cs  FakeRecorderControl.cs   新規（代役）
  DatabaseRecorderSettingsStoreTests.cs  RecordingSectionViewModelTests.cs  RecordingSectionViewTests.cs
  EmulatorSectionViewModelTests.cs  EmulatorSectionViewTests.cs
  WindowsRecorderControlTests.cs  StartupSectionViewModelTests.cs  StartupSectionViewTests.cs   新規
  （既存に足す・直す: ControlsTests，SettingsViewModelTests，SettingsViewTests，DisplaySectionViewModelTests，ViewerComposerTests，MainWindowTests，DayViewModelTests，PumpContext，Sta）
README.md                                       設定の画面の使い方，JSON の入口の位置づけ，起動引数
```

---

### Task 1: 新しい文言（Core）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Localization/Strings/ja.json`，`ja-kansai.json`，`en.json`，`ja-inmu.json`，`ja-menhera.json`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Localization/LocalizerTests.cs`（足す）

**Interfaces:**
- Consumes: `Localizer.Load(string languageId)`，`Localizer` の添字（`text["キー"]`）．5 言語のキーがそろっていることと，差し込みの番号が合っていることは，いまあるテストが見ている．
- Produces: 下の表のキー（5 言語）．あとの Task は，この名前で引く．

日本語（`ja.json`）の値は，下の表のとおりにする（設計書が決めている文は，そのまま）．ほかの 4 言語は，意味を日本語と同じに保ち，その言語のファイルにいまある文言の書きぶりに合わせる．メンヘラ（`ja-menhera`）は，設計書 7 章の口調と見本に合わせる（自分を傷つけることや，死を思わせる言い回しは使わない）．差し込み（`{0}`）は，5 言語で同じ番号を使う．

| キー | 日本語の値 |
|---|---|
| `viewer.settings.section.recording` | 記録するもの |
| `viewer.settings.section.emulators` | エミュレータ |
| `viewer.settings.section.startup` | 起動 |
| `viewer.settings.read_failed` | 設定を読めませんでした．ログを確かめてください． |
| `viewer.settings.remove` | 削除 |
| `viewer.settings.recording.watch_folders` | 監視フォルダ |
| `viewer.settings.recording.excluded_folders` | 除外フォルダ |
| `viewer.settings.recording.excluded_exe` | 除外する exe |
| `viewer.settings.recording.add_folder` | フォルダを追加… |
| `viewer.settings.recording.no_watch_folders` | 監視フォルダがありません．フォルダに置いたゲームは記録されません（Steam のゲームは記録されます）． |
| `viewer.settings.recording.broad_folder_confirm` | {0} は，ゲームを置く場所としては広すぎます．監視フォルダにすると，その下のフォルダが 1 つずつ，ゲームとして扱われます．追加しますか？ |
| `viewer.settings.recording.pattern_hint` | * と ? が使えます．例: *Launcher*.exe |
| `viewer.settings.recording.add_pattern` | 追加 |
| `viewer.settings.recording.pattern_empty` | パターンを入力してください． |
| `viewer.settings.recording.pattern_exists` | 同じパターンが，もうあります． |
| `viewer.settings.recording.pattern_has_separator` | ファイル名のパターンを入力してください（フォルダの区切りと「:」は使えません）． |
| `viewer.settings.recording.reset_patterns` | 初期値に戻す |
| `viewer.settings.recording.reset_patterns_confirm` | 除外する exe を，初期値に戻します．自分で足した分は消えます．よろしいですか？ |
| `viewer.settings.emulators.column.exe` | exe |
| `viewer.settings.emulators.column.kind` | 種類 |
| `viewer.settings.emulators.column.platform` | 機種 |
| `viewer.settings.emulators.add_exe` | exe を追加… |
| `viewer.settings.emulators.exe_filter` | 実行ファイル |
| `viewer.settings.emulators.choose_kind` | 種類を選んでください |
| `viewer.settings.emulators.cancel` | やめる |
| `viewer.settings.emulators.none` | エミュレータの登録がありません．登録すると，エミュレータで動かしたゲームを，ゲームごとに記録します． |
| `viewer.settings.emulators.already_registered` | その exe は，もう登録されています． |
| `viewer.settings.startup.autostart` | 自動起動 |
| `viewer.settings.startup.autostart_note` | Windows にサインインしたときに，記録を始めます．落ちたときは，1 分以内に起動し直します． |
| `viewer.settings.startup.install_failed` | 自動起動を登録できませんでした．ログを確かめてください． |
| `viewer.settings.startup.uninstall_failed` | 自動起動を解除できませんでした．ログを確かめてください． |
| `viewer.settings.startup.recorder` | 記録係 |
| `viewer.settings.startup.recorder_running` | 動いています |
| `viewer.settings.startup.recorder_stopped` | 止まっています |
| `viewer.settings.startup.start_recorder` | 記録を始める |
| `viewer.settings.startup.start_failed` | 記録係を起動できませんでした．ログを確かめてください． |
| `viewer.settings.startup.recorder_missing` | 記録係が，画面と同じフォルダにありません． |
| `viewer.error.invalid_arguments` | 起動引数が正しくありません．画面を開かずに終了します．使い方: YuukaDev.PlayLedger.Viewer.exe [--database <ファイル>] |

注意の文（監視フォルダが見つからない，exe が見つからない，種類がない）と，ビルドの出力先の注意は，いまあるキー（`settings.warning.*`，`autostart.warning.build_output`）を，そのまま使う（足さない）．

- [ ] **Step 1: 失敗するテストを書く**（`LocalizerTests.cs` に足す）

```csharp
    // 設定の画面の節（記録するもの，エミュレータ，起動）の文言が，日本語に，設計書のとおりに入っている
    [Theory]
    [InlineData("viewer.settings.section.recording", "記録するもの")]
    [InlineData("viewer.settings.recording.no_watch_folders", "監視フォルダがありません．フォルダに置いたゲームは記録されません（Steam のゲームは記録されます）．")]
    [InlineData("viewer.settings.emulators.none", "エミュレータの登録がありません．登録すると，エミュレータで動かしたゲームを，ゲームごとに記録します．")]
    [InlineData("viewer.settings.startup.recorder_missing", "記録係が，画面と同じフォルダにありません．")]
    [InlineData("viewer.settings.startup.install_failed", "自動起動を登録できませんでした．ログを確かめてください．")]
    public void Load_Japanese_HasTheSettingsSectionTexts(string key, string expected) =>
        Assert.Equal(expected, Localizer.Load(Languages.Japanese)[key]);

    // 広すぎる場所の確認の文は，どの言語でも，場所を差し込める
    [Fact]
    public void Load_EveryLanguage_BroadFolderConfirmTakesThePlace() =>
        Assert.All(Languages.All, id => Assert.Contains("{0}", Localizer.Load(id)["viewer.settings.recording.broad_folder_confirm"]));
```

（`Languages.Japanese` の名前が違えば，いまある定数の名前に合わせる．）

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*LocalizerTests"`．Expected: 足したテストが FAIL（キーがない）．
- [ ] **Step 3: 5 つの言語ファイルに，表のキーを足す．** ファイルの文字コードと改行は，いまのまま（BOM なし）．
- [ ] **Step 4: 通ることを確かめる** — 同じコマンド．Expected: 全部 PASS（キーがそろっていること，差し込みの番号が合っていることを見る，いまあるテストも）．
- [ ] **Step 5: コミット** — `feat(core): 設定の画面の 3 つの節の文言を足す`

---

### Task 2: 設定の変更の決まり（Core．入力と結果だけ）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Core/Settings/RecorderSettingsEditor.cs`
- Create: `src/YuukaDev.PlayLedger.Core/Settings/BroadFolders.cs`
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Settings/RecorderSettingsEditorTests.cs`，`BroadFoldersTests.cs`（新規）

**Interfaces:**
- Consumes: `RecorderSettings`（`WatchFolders`，`ExcludedFolders`，`ExcludedExePatterns`，`Emulators`，`CustomEmulatorKinds`，`Default`，`FindKind`），`EmulatorRegistration(ExePath, KindId)`，`PathNormalizer.Normalize`（同じ場所かを比べるのに使う）．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>変更を当てなかった理由．</summary>
public enum EditRejection
{
    None,            // 当てた（設定が変わった）
    NoChange,        // 当てても変わらない（消すものがない，もう初期値，同じ種類）
    Empty,           // 空，または空白だけ
    NotAbsolutePath, // ドライブや共有から始まる絶対パスではない
    AlreadyExists,   // 同じものが，もうある
    HasSeparator,    // ファイル名のパターンに，フォルダの区切り（\ /）か : がある
    UnknownKind,     // 用意してある種類にも，自作の種類にもない
}

/// <param name="Settings">変更を当てたあとの設定．当てなかったときは，渡された設定そのもの．</param>
/// <param name="Rejection">当てなかった理由．当てたときは None．</param>
public sealed record EditResult(RecorderSettings Settings, EditRejection Rejection)
{
    public bool Applied => Rejection == EditRejection.None;
}

public static class RecorderSettingsEditor
{
    public static EditResult AddWatchFolder(RecorderSettings settings, string path);
    public static EditResult RemoveWatchFolder(RecorderSettings settings, string path);
    public static EditResult AddExcludedFolder(RecorderSettings settings, string path);
    public static EditResult RemoveExcludedFolder(RecorderSettings settings, string path);
    public static EditResult AddExcludedExePattern(RecorderSettings settings, string pattern);
    public static EditResult RemoveExcludedExePattern(RecorderSettings settings, string pattern);
    public static EditResult ResetExcludedExePatterns(RecorderSettings settings);
    public static EditResult AddEmulator(RecorderSettings settings, string exePath, string kindId);
    public static EditResult ChangeEmulatorKind(RecorderSettings settings, string exePath, string kindId);
    public static EditResult RemoveEmulator(RecorderSettings settings, string exePath);
}

/// <param name="Windows">Windows のフォルダ．分からなければ null．</param>
public sealed record BroadFolderRoots(string? Windows, string? ProgramFiles, string? ProgramFilesX86, string? UserProfile);

public static class BroadFolders
{
    /// <summary>監視フォルダにするには広すぎる場所か（足す前に，確認を挟む場所）．</summary>
    public static bool IsTooBroad(string folder, BroadFolderRoots roots);
}
```

**決まり（設計書 8 章）**

- どの関数も，渡された設定を書き換えない．当てたときは，新しい `RecorderSettings`（`with`）を返す．触らない項目（とくに `CustomEmulatorKinds`）は，渡されたままにする．
- 一覧の並びは，渡された順．足したものは，末尾に付く．
- **フォルダ**（監視，除外）: 前後の空白を取る．空なら `Empty`．`Path.IsPathFullyQualified` が偽なら `NotAbsolutePath`（いまの検査の部品 `RecorderSettingsValidator` と同じ見方．ネットワークの共有 `\\サーバー\共有\…` は通る）．末尾の区切りは，全部取って保存する（`D:\Games\` は `D:\Games`．ドライブの直下 `D:\` は，そのまま）．同じ一覧に，同じ場所（`PathNormalizer.Normalize` した結果が，大文字小文字を区別せずに同じ）がもうあれば `AlreadyExists`．消すときも，同じ見方で探し，なければ `NoChange`．
- **除外する exe のパターン**: 前後の空白を取る．空なら `Empty`．`\`，`/`，`:` のどれかを含めば `HasSeparator`．大文字小文字を区別せずに同じものがあれば `AlreadyExists`．消すときも，大文字小文字を区別せずに探し，なければ `NoChange`．`ResetExcludedExePatterns` は，一覧を `RecorderSettings.Default.ExcludedExePatterns` に置き換える．もう同じ並びなら `NoChange`．
- **エミュレータ**: `AddEmulator` は，exe の場所の前後の空白を取り，空なら `Empty`，絶対パスでなければ `NotAbsolutePath`，種類が空なら `Empty`，`settings.FindKind(kindId)` が null なら `UnknownKind`，同じ exe（大文字小文字を区別せずに同じ場所）がもうあれば `AlreadyExists`．通れば，末尾に足す．`ChangeEmulatorKind` は，同じ exe の行の種類だけを替える（位置は変えない）．行がない，または同じ種類なら `NoChange`．種類が空なら `Empty`，知らない種類なら `UnknownKind`．`RemoveEmulator` は，同じ exe の行を消す．なければ `NoChange`．
- **広すぎる場所**: ドライブの直下（`D:\`），ネットワークの共有の直下（`\\サーバー\共有`），`roots` の 4 つの場所そのもの（Windows のフォルダ，`Program Files`，`Program Files (x86)`，ユーザーのプロファイル）．大文字小文字と，末尾の区切りの違いは区別しない．その下のフォルダ（`C:\Program Files\Steam` など）は，広すぎる場所に数えない．`roots` の null の項目は，見ない．出発ロックの設計書（`docs/superpowers/specs/2026-12-24-playledger-departure-lock-design.md` の 8.3）の「根にできない場所」と，同じ見方にする（食い違いを見つけたら，実装せずに報告する）．

- [ ] **Step 1: 失敗するテストを書く**

`RecorderSettingsEditorTests.cs`（代表．同じ形で，下の一覧を全部書く）:

```csharp
public sealed class RecorderSettingsEditorTests
{
    private static RecorderSettings Watching(params string[] folders) => RecorderSettings.Default with { WatchFolders = folders };

    // 監視フォルダを足す: 末尾に付く．末尾の区切りは取って保存する（ドライブの直下は，そのまま）
    [Theory]
    [InlineData(@"D:\Games", @"D:\Games")]
    [InlineData(@"D:\Games\", @"D:\Games")]
    [InlineData(@"  D:\Games\\  ", @"D:\Games")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData(@"\\server\share\games\", @"\\server\share\games")]
    public void AddWatchFolder_AbsolutePath_AppendsItTrimmed(string input, string saved)
    {
        var before = Watching(@"C:\First");

        var result = RecorderSettingsEditor.AddWatchFolder(before, input);

        Assert.True(result.Applied);
        Assert.Equal([@"C:\First", saved], result.Settings.WatchFolders);
        Assert.Equal([@"C:\First"], before.WatchFolders);
    }

    // 同じ場所（大文字小文字，末尾の区切り，区切りの書き方の違いを除いて同じ）は，足さない
    [Theory]
    [InlineData(@"d:\games")]
    [InlineData(@"D:\Games\")]
    [InlineData("D:/Games")]
    public void AddWatchFolder_SamePlace_IsRejected(string input)
    {
        var before = Watching(@"D:\Games");

        var result = RecorderSettingsEditor.AddWatchFolder(before, input);

        Assert.Equal(EditRejection.AlreadyExists, result.Rejection);
        Assert.Same(before, result.Settings);
    }

    // 絶対パスでないもの，空は，足さない
    [Theory]
    [InlineData("Games", EditRejection.NotAbsolutePath)]
    [InlineData(@"\Games", EditRejection.NotAbsolutePath)]
    [InlineData("D:Games", EditRejection.NotAbsolutePath)]
    [InlineData("", EditRejection.Empty)]
    [InlineData("   ", EditRejection.Empty)]
    public void AddWatchFolder_NotAnAbsolutePath_IsRejected(string input, EditRejection expected) =>
        Assert.Equal(expected, RecorderSettingsEditor.AddWatchFolder(RecorderSettings.Default, input).Rejection);

    // 除外する exe のパターン: 前後の空白を取って，末尾に足す
    [Fact]
    public void AddExcludedExePattern_Pattern_AppendsItTrimmed()
    {
        var result = RecorderSettingsEditor.AddExcludedExePattern(RecorderSettings.Default, "  *Launcher*.exe ");

        Assert.True(result.Applied);
        Assert.Equal([.. RecorderSettings.Default.ExcludedExePatterns, "*Launcher*.exe"], result.Settings.ExcludedExePatterns);
    }

    // 足せないパターン: 空，もうある（大文字小文字を区別しない），フォルダの区切りや : を含む
    [Theory]
    [InlineData("", EditRejection.Empty)]
    [InlineData("   ", EditRejection.Empty)]
    [InlineData("UNINS*.EXE", EditRejection.AlreadyExists)]
    [InlineData(@"bin\game.exe", EditRejection.HasSeparator)]
    [InlineData("bin/game.exe", EditRejection.HasSeparator)]
    [InlineData("C:game.exe", EditRejection.HasSeparator)]
    public void AddExcludedExePattern_Unusable_IsRejected(string input, EditRejection expected) =>
        Assert.Equal(expected, RecorderSettingsEditor.AddExcludedExePattern(RecorderSettings.Default, input).Rejection);
}
```

同じファイルに，次も書く（名前と，確かめること）:

- `AddExcludedFolder_AbsolutePath_AppendsItTrimmed`／`AddExcludedFolder_SamePlace_IsRejected`: 監視フォルダと同じ決まりが，`ExcludedFolders` に効く．監視フォルダの一覧は変わらない．
- `RemoveWatchFolder_Existing_RemovesOnlyThatOne`（`d:\games\` で `D:\Games` が消える．ほかの行と並びは残る）／`RemoveWatchFolder_Missing_IsNoChange`（`Assert.Same`）．除外フォルダも同じ 2 つ．
- `RemoveExcludedExePattern_Existing_RemovesItIgnoringCase`／`RemoveExcludedExePattern_Missing_IsNoChange`．
- `ResetExcludedExePatterns_Customized_ReplacesWithTheSixDefaults`（足した分が消え，`RecorderSettings.Default.ExcludedExePatterns` と同じ並びになる．件数は 6）／`ResetExcludedExePatterns_AlreadyDefault_IsNoChange`．
- `AddEmulator_ExeAndKind_AppendsTheRegistration`（`E:\Emu\pcsx2-qt.exe` と `pcsx2-qt`）／`AddEmulator_SameExe_IsRejected`（`e:\emu\PCSX2-QT.EXE` は `AlreadyExists`）／`AddEmulator_Unusable_IsRejected`（Theory: 場所が空 → `Empty`，`pcsx2-qt.exe` → `NotAbsolutePath`，種類が空 → `Empty`，種類 `nope` → `UnknownKind`）／`AddEmulator_CustomKind_IsAccepted`（`CustomEmulatorKinds` にある種類の ID で足せる）．
- `ChangeEmulatorKind_Registered_ReplacesTheKindInPlace`（2 行あるうちの 1 行目の種類だけが替わり，位置は同じ）／`ChangeEmulatorKind_SameKindOrMissing_IsNoChange`／`ChangeEmulatorKind_UnknownKind_IsRejected`．
- `RemoveEmulator_Registered_RemovesIt`／`RemoveEmulator_Missing_IsNoChange`．
- `EveryEdit_KeepsTheCustomEmulatorKinds`: 自作の種類を 1 つ持つ設定に，上の 10 個の関数を 1 回ずつ当てて，どの結果でも `CustomEmulatorKinds` が，渡したものと同じ参照のまま（画面に出していない設定を消さない）．

`BroadFoldersTests.cs`:

```csharp
public sealed class BroadFoldersTests
{
    private static readonly BroadFolderRoots Roots = new(
        Windows: @"C:\Windows", ProgramFiles: @"C:\Program Files", ProgramFilesX86: @"C:\Program Files (x86)", UserProfile: @"C:\Users\someone");

    // 広すぎる場所: ドライブの直下，共有の直下，Windows，Program Files（2 つ），ユーザーのプロファイル
    [Theory]
    [InlineData(@"D:\")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\server\share\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"c:\windows\")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)\")]
    [InlineData(@"C:\Users\someone")]
    public void IsTooBroad_BroadPlace_IsTrue(string folder) => Assert.True(BroadFolders.IsTooBroad(folder, Roots));

    // その下のフォルダは，広すぎる場所に数えない
    [Theory]
    [InlineData(@"D:\Games")]
    [InlineData(@"\\server\share\games")]
    [InlineData(@"C:\Program Files\Steam")]
    [InlineData(@"C:\Users\someone\Games")]
    [InlineData(@"C:\Windows\System32")]
    public void IsTooBroad_FolderBelow_IsFalse(string folder) => Assert.False(BroadFolders.IsTooBroad(folder, Roots));

    // 分からない場所（null）は見ない．ドライブの直下は，それでも広すぎる
    [Fact]
    public void IsTooBroad_UnknownRoots_OnlyChecksTheDriveAndShareRoots()
    {
        var unknown = new BroadFolderRoots(null, null, null, null);

        Assert.False(BroadFolders.IsTooBroad(@"C:\Windows", unknown));
        Assert.True(BroadFolders.IsTooBroad(@"C:\", unknown));
    }
}
```

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*RecorderSettingsEditorTests"`（と `*BroadFoldersTests`）．Expected: コンパイルエラー（型がない）．
- [ ] **Step 3: `RecorderSettingsEditor.cs` と `BroadFolders.cs` を実装する．** 末尾の区切りを取るのは `Path.TrimEndingDirectorySeparator`（1 回に 1 つしか取らないので，変わらなくなるまで繰り返す．ドライブの直下は取らない）．
- [ ] **Step 4: 通ることを確かめる** — 同じコマンド．Expected: 全部 PASS．
- [ ] **Step 5: コミット** — `feat(core): 記録の設定の変更の決まりと，広すぎる場所の判定を足す`

---

### Task 3: 「読む → 変える → 保存」の入口と，多重起動の印の名前（Core，Recorder）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Core/Storage/SettingsRepository.cs`
- Create: `src/YuukaDev.PlayLedger.Core/Lifecycle/RecorderInstance.cs`
- Modify: `src/YuukaDev.PlayLedger.Recorder/Program.cs`（`MutexName` を Core から取る）
- Test: `tests/YuukaDev.PlayLedger.Core.Tests/Storage/SettingsRepositoryTests.cs`（足す），`tests/YuukaDev.PlayLedger.Core.Tests/Lifecycle/RecorderInstanceTests.cs`（新規）

**Interfaces:**
- Consumes: `SettingsRepository`（`LoadRecorderSettings`，`SaveRecorderSettings`，`GetRevision`，private の `Set`，`BumpRevision`），`PlayLedgerDatabase.BeginWrite()`（最初から書き込みロックを取る）．
- Produces:

```csharp
// SettingsRepository
/// <summary>
/// 記録の設定を，1 回の書き込みの中で，読んで，変えて，保存する（版の番号を 1 つ進める）．
/// 変える関数には，いま保存されている設定を渡す（ほかの接続が，直前に保存した変更も入っている）．
/// 関数が null を返したら，保存しない（版も進めない）．
/// </summary>
/// <returns>保存したら true．</returns>
public bool UpdateRecorderSettings(Func<RecorderSettings, RecorderSettings?> change, DateTimeOffset nowUtc);

// Core/Lifecycle/RecorderInstance.cs
namespace YuukaDev.PlayLedger.Core.Lifecycle;
/// <summary>記録係が，多重起動を防ぐために持つ印．画面は，この印があるかで，記録係が動いているかを見る．</summary>
public static class RecorderInstance
{
    /// <summary>印（名前つきの Mutex）の名前．同じログオンの中で 1 つ．</summary>
    public const string MutexName = @"Local\YuukaDev.PlayLedger.Recorder";
}
```

- `UpdateRecorderSettings` は，`BeginWrite` で書き込みのまとまりを始めてから，読む．関数が例外を投げたら，何も保存せずに，例外をそのまま外へ出す（まとまりは，確定せずに捨てる）．
- `ImportRecorderSettings` の説明の「設定の画面ができるまでの入れ方として使う」を，「画面にない設定（自作のエミュレータの種類）を入れる道」に直す（設計書 8 章．動きは変えない）．
- `Program.cs` は，自分の `MutexName` の定数を消して，`RecorderInstance.MutexName` を使う（値は同じ）．使い方の文（`Usage`）や説明に，`--apply-settings` を「設定の画面ができるまでの入れ方」と書いている所があれば，同じく直す．

- [ ] **Step 1: 失敗するテストを書く**（`SettingsRepositoryTests.cs` に足す．データベースの作り方は，同じファイルのいまあるテストに合わせる）

- `UpdateRecorderSettings_Change_SavesItAndBumpsTheRevisionOnce`: 監視フォルダを 1 つ足す関数を渡す → true．読み直すと入っている．版は，前より 1 だけ大きい．
- `UpdateRecorderSettings_ChangeReturnsNull_SavesNothing`: null を返す関数 → false．版が変わらない．`settings` の表の `recorder` の行の更新時刻が，前のまま（先に，別の時刻で 1 回保存しておく）．
- `UpdateRecorderSettings_AnotherConnectionSavedJustBefore_KeepsThatChange`（Review Focus 1）: 同じファイルを 2 つの接続で開く．1 つ目で，監視フォルダ `D:\Games` を保存する．そのあと，2 つ目で，除外フォルダ `D:\Games\_notGame` を足す関数を渡す．読み直すと，監視フォルダも，除外フォルダも入っている（2 つ目が，自分の古い内容で上書きしない）．
- `UpdateRecorderSettings_ChangeThrows_LeavesTheSettingsAndTheRevision`: `InvalidOperationException` を投げる関数 → 同じ例外が外へ出る．設定と版は，前のまま．そのあと，同じ接続で，ふつうの保存ができる（まとまりが残っていない）．
- `UpdateRecorderSettings_KeepsTheCustomEmulatorKinds`: 自作の種類を持つ設定を，JSON の入口（`ImportRecorderSettings`）で入れる．監視フォルダを足す関数を渡す．読み直すと，自作の種類が，前と同じ中身で残っている．

`RecorderInstanceTests.cs`:

```csharp
    // 印の名前は，記録係と画面が同じものを使う．値を変えると，前の版の記録係と，互いに見えなくなる
    [Fact]
    public void MutexName_IsTheSessionLocalName() =>
        Assert.Equal(@"Local\YuukaDev.PlayLedger.Recorder", RecorderInstance.MutexName);
```

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --filter-class "*SettingsRepositoryTests"`．Expected: コンパイルエラー（`UpdateRecorderSettings` がない）．
- [ ] **Step 3: 実装する**（`SettingsRepository.cs`，`RecorderInstance.cs`，`Program.cs`）．
- [ ] **Step 4: 通ることを確かめる** — `dotnet build PlayLedger.slnx -c Release`（警告 0）→ `Core.Tests` と `Recorder.Tests` を動かす．Expected: 全部 PASS．
- [ ] **Step 5: コミット** — `feat(core): 記録の設定を 1 回の書き込みで読んで変えて保存する入口と，記録係の印の名前を足す`

---

### Task 4: 画面の，記録の設定の読み書きの入口（Viewer）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/IRecorderSettingsStore.cs`，`DatabaseRecorderSettingsStore.cs`，`SettingsWriter.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Settings/DatabaseDisplaySettingsStore.cs`（開いて書いて閉じる所を，`SettingsWriter` に寄せる．動きは変えない）
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/FakeRecorderSettingsStore.cs`，`DatabaseRecorderSettingsStoreTests.cs`
- Modify: `tests/YuukaDev.PlayLedger.Viewer.Tests/PumpContext.cs`，`DayViewModelTests.cs`，`Sta.cs`（テストの土台の片づけ）

**Interfaces:**
- Consumes: Task 2 の `EditResult`／`EditRejection`，Task 3 の `SettingsRepository.UpdateRecorderSettings`，`PlayLedgerDatabase.Open`／`OpenReadOnly`，`RecorderSettingsValidator.Validate(RecorderSettings)`，`ReadFailure.Is`／`Describe`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>記録の設定を読んだ結果．</summary>
public abstract record RecorderSettingsRead
{
    /// <summary>読めた．データベースがまだないときは，既定の設定．</summary>
    public sealed record Loaded(RecorderSettings Settings, IReadOnlyList<SettingsWarning> Warnings) : RecorderSettingsRead;

    /// <summary>読めなかった（開けない，版が違う，途中で失敗した）．理由はログにある．</summary>
    public sealed record Failed : RecorderSettingsRead;
}

/// <summary>変更を保存しようとした結果．</summary>
public enum SaveOutcome
{
    Saved,    // 保存した
    NotSaved, // 変更を当てなかったので，保存していない（理由は Rejection）
    Failed,   // 開けない・書けないので，保存できなかった（理由はログ）
}

/// <param name="Rejection">当てなかった理由．保存したとき，保存できなかったときは None．</param>
public sealed record UpdateResult(SaveOutcome Outcome, EditRejection Rejection);

/// <summary>
/// 記録の設定を読み書きする入口．同期の処理で，ほかの接続が書き込み中だと，約 5 秒戻らないことがある．
/// フォルダやファイルがあるかも確かめるので，UI のスレッドから呼ばない．
/// </summary>
public interface IRecorderSettingsStore
{
    /// <summary>読む．読み取り専用で開く（ファイルもフォルダも作らない）．</summary>
    RecorderSettingsRead Read();

    /// <summary>開いて（なければ作る），1 回の書き込みで，いまの設定を読み，変更を当てて，保存する．</summary>
    UpdateResult TryUpdate(Func<RecorderSettings, EditResult> edit);
}

public sealed class DatabaseRecorderSettingsStore(
    string databasePath, TimeProvider time, Action<string> log,
    Func<RecorderSettings, IReadOnlyList<SettingsWarning>>? validate = null) : IRecorderSettingsStore;

/// <summary>画面からデータベースへ書く，ただ 1 つの道．開いて，書いて，閉じる．開けない・書けないときは，ログに残して false．</summary>
internal static class SettingsWriter
{
    public static bool TryWrite(string databasePath, Action<string> log, string logHead, Action<SettingsRepository> write);
}
```

- `Read`: `OpenReadOnly` が null（データベースがない）なら，`Loaded(RecorderSettings.Default, 注意)`．開けたら，設定を読んで閉じてから，注意を作る（`validate`．渡されなければ `RecorderSettingsValidator.Validate`）．読むときの例外（`ReadFailure.Is` が真のもの）は，ログに `error recorder settings: 型: 内容` を残して `Failed`．それ以外の例外は，外へ出す．
- `TryUpdate`: `SettingsWriter.TryWrite` の中で，`UpdateRecorderSettings(current => { 結果 = edit(current); return 結果.Applied ? 結果.Settings : null; }, time.GetUtcNow())` を呼ぶ．書けなければ `(Failed, None)`．当てなかったら `(NotSaved, 理由)`．保存したら `(Saved, None)`．
- `SettingsWriter.TryWrite` が受ける例外の型は，いまの `DatabaseDisplaySettingsStore` と同じ 4 つ（`SqliteException`，`IOException`，`UnauthorizedAccessException`，`InvalidOperationException`）．**型を広げない**（プログラムの誤りまで，保存できなかったことにして隠さない）．ログの頭は，表示の設定が `error display settings:`（いまのまま），記録の設定が `error recorder settings:`．`DatabaseDisplaySettingsStoreTests` は，手を入れずに通ること．
- `FakeRecorderSettingsStore`（テストの代役）: メモリの中に `RecorderSettings` を持つ．`Read` は `Loaded(いまの設定, Warnings)` を返す（`Warnings` と，「次の Read は Failed」「次の TryUpdate は Failed」は，テストから切り替えられる）．`TryUpdate` は，いまの設定に `edit` を当てて，本物と同じ決まりで結果を返す．呼ばれた回数（`Reads`，`Updates`）と，呼ばれたスレッドの ID を覚える．止めておける門（`ManualResetEventSlim`）を持ち，テストから，保存や読み込みを途中で待たせられる．

**テストの土台の片づけ**（計画 2b の持ち越し．動きは変えない）

- `DayViewModelTests.cs` の中に，共有の `PumpContext`（`PumpContext.cs`）と同じ名前の private な `PumpContext` がある．共有のほうに，足りない入口（`Task` が終わるまで動かす）を足して，private のほうを消す．
- `Sta.cs` の説明の「呼び出しは 60 回あまり」は古い．数を書かない言い方に直す．同じ説明に，「`Texts.Current` は，読むのも書くのも `Sta.Run` の中」の決まりを，1 行足す．

- [ ] **Step 1: 失敗するテストを書く**（`DatabaseRecorderSettingsStoreTests.cs`．一時フォルダと，設定の表を直接読む補助は，`DatabaseDisplaySettingsStoreTests.cs` と同じ形）

- `Read_NoDatabase_IsTheDefaultAndCreatesNothing`: まだないファイルを指して読む → `Loaded` で，設定は既定（除外する exe が 6 つ）．ファイルも，フォルダの中身も，できていない．
- `Read_SavedSettings_ReturnsThemWithWarnings`: 監視フォルダ `D:\Games` を保存しておく．`validate` に「監視フォルダが見つからない」を 1 つ返す関数を渡す → `Loaded` の設定に `D:\Games`，注意が 1 つ．
- `Read_NewerSchemaVersion_IsFailedAndLogs`: `PRAGMA user_version=99` にしたファイル → `Failed`．ログが 1 行で，`error recorder settings:` で始まる．
- `TryUpdate_NoDatabaseYet_CreatesItAndSaves`（`--database` で新しい場所を指したとき）: まだないファイルに，監視フォルダを足す → `(Saved, None)`．ファイルができて，読み直すと入っている．
- `TryUpdate_Applied_BumpsTheRevisionOnce`／`TryUpdate_Rejected_SavesNothing`（同じフォルダをもう一度足す → `(NotSaved, AlreadyExists)`．版と，`recorder` の行の更新時刻が，前のまま）．
- `TryUpdate_AnotherConnectionSavedJustBefore_KeepsThatChange`（Review Focus 1）: 入口を作ったあとで，別の接続（`SettingsRepository.ImportRecorderSettings`）が，自作の種類とエミュレータを入れる．そのあと，入口から監視フォルダを足す → 読み直すと，自作の種類，エミュレータ，監視フォルダが，全部ある．
- `TryUpdate_LockedByAnotherWriter_IsFailedAndLogs`（Review Focus 3）: 別の接続が `BEGIN IMMEDIATE` を握ったまま → `(Failed, None)`．ログが 1 行．約 5 秒かかる．
- `TryUpdate_NewerSchemaVersion_IsFailedAndLeavesTheSettings`: 設定の表の全部の行（キー，値，更新時刻）が，前と同じ．
- `TryUpdate_AfterReturning_DoesNotKeepTheFileOpen`: 保存のあと，`FileShare.None` で開ける．
- `TryUpdate_PathCannotBeAFile_IsFailed`（Theory: `a|b.db`，`bad|folder\playledger.db`）: 例外を外へ出さずに `Failed`．

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*DatabaseRecorderSettingsStoreTests"`．Expected: コンパイルエラー．
- [ ] **Step 3: 実装する**（`IRecorderSettingsStore.cs`，`DatabaseRecorderSettingsStore.cs`，`SettingsWriter.cs`，`DatabaseDisplaySettingsStore.cs` の寄せ替え，`FakeRecorderSettingsStore.cs`，テストの土台の片づけ）．
- [ ] **Step 4: 通ることを確かめる** — `dotnet build PlayLedger.slnx -c Release`（警告 0）→ `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: 全部 PASS（`DatabaseDisplaySettingsStoreTests`，`DayViewModelTests` を含む）．
- [ ] **Step 5: コミット** — `feat(viewer): 記録の設定の読み書きの入口を足す`

---

### Task 5: 部品の見た目を足す（Viewer）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/Themes/Controls.xaml`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/ControlsTests.cs`（足す）

**Interfaces:**
- Consumes: いまある見た目（`BarButton`，`ChoiceButton`，`ChoiceBox`，`Pane`，`NoteText`，`WarningText`），テーマの色の名前 21 個．
- Produces: `Controls.xaml` の，次の名前（`x:Key`）．あとの Task の画面は，`{StaticResource 名前}` で使う．

| 名前 | 当てる部品 | 見た目（設計書 5.9） |
|---|---|---|
| `PrimaryButton` | `Button` | いちばん押してほしいボタン（「追加」）．背景は `AccentBrush`，文字は `OnAccentBrush`，角丸 6 |
| `RowButton` | `Button` | 行の中の小さなボタン（「削除」「やめる」）．`BarButton` と同じ色づかいで，余白を小さく |
| `InputBox` | `TextBox` | 入力欄．背景は `InputBackgroundBrush`，線は `BarButton` の枠と同じ色，角丸 6．入力中（フォーカスがある間）は，線が `AccentBrush`．カーソルと選択の色も，テーマの色 |
| `Switch` | `ToggleButton` | スイッチ．入っているとき（`IsChecked`）は `AccentBrush`．つまみが右に寄る |
| `TableHeaderText` | `TextBlock` | 表の列の名前．文字 12，`MutedBrush` |
| `FocusVisual` | （`FocusVisualStyle` に入れる `Style`） | キーボードのフォーカスの枠．`AccentBrush` の線 2，角丸は部品に合わせる |

- `FocusVisual` を，いまある `BarButton`，`ChoiceButton` と，新しい `PrimaryButton`，`RowButton`，`Switch` の `FocusVisualStyle` に入れる（暗いテーマでも，フォーカスの枠が見える）．`InputBox` と `ChoiceBox` は，線の色で示すので，`FocusVisualStyle` は `{x:Null}` でよい．
- 押せないとき（`IsEnabled` が偽）は，いまある部品と同じく，薄くする（`Opacity` 0.4）．
- マウスを載せたとき，押したときの色は，`BarButton`／`ChoiceButton` に合わせる．Windows の既定の色（青い枠，白い背景）が出ないよう，`Template` を自分で書く．
- 色は，全部 `{DynamicResource 名前}`．色の値を書かない．

- [ ] **Step 1: 失敗するテストを書く**（`ControlsTests.cs` に足す．部品の作り方と，テーマの入れ方は，同じファイルのいまあるテストに合わせる）

- `NewStyles_ApplyUnderEveryTheme`（Theory: 4 つのテーマ × `PrimaryButton`，`RowButton`，`InputBox`，`Switch`）: テーマの色を入れて，部品に見た目を当て，並べて描く（`Measure`／`Arrange`）．例外が出ない．`Template` が，自分で書いたもの（null でない）．
- `PrimaryButton_UsesTheAccentColors`: 背景の筆が，テーマの `AccentBrush` の色，文字が `OnAccentBrush` の色（4 つのテーマで）．
- `InputBox_WhileFocused_HasTheAccentBorder`: フォーカスがないときの線の色と，あるとき（`IsKeyboardFocused` のトリガーが効いた状態）の線の色が違い，あるときが `AccentBrush` の色．フォーカスをテストで当てられないときは，`Style` のトリガーを読んで，`AccentBrush` を引いていることを確かめる．
- `Switch_Checked_UsesTheAccentColor`: `IsChecked` を真にすると，背景が `AccentBrush` の色になる．
- `Buttons_HaveAVisibleFocusVisual`（Theory: `BarButton`，`ChoiceButton`，`PrimaryButton`，`RowButton`，`Switch`）: `FocusVisualStyle` が null でなく，`FocusVisual` と同じもの．
- `NewStyles_Disabled_AreFaded`: `IsEnabled` を偽にすると，`Opacity` が 0.4．

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ControlsTests"`．Expected: 足したテストが FAIL（名前がない）．
- [ ] **Step 3: `Controls.xaml` に足す．**
- [ ] **Step 4: 通ることを確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: 全部 PASS（色の名前を見る `ThemeColorNamesTests` を含む）．
- [ ] **Step 5: コミット** — `feat(viewer): 入力欄，スイッチ，行のボタンの見た目と，フォーカスの枠を足す`

---

### Task 6: 設定の画面の枠（読み直しを節へ配る．知らせを節の上に出す）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/ISectionMessage.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Settings/SettingsViewModel.cs`，`SettingsView.xaml`，`SettingsView.xaml.cs`，`DisplaySectionViewModel.cs`，`DisplaySectionView.xaml`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/SettingsViewModelTests.cs`，`SettingsViewTests.cs`（足す・直す）

**Interfaces:**
- Consumes: `IRefreshable`（`RefreshAsync`，`TickAsync`，`ActivatedAsync`．ウィンドウが，選んでいる画面に対して呼ぶ），`SettingsSection(Key, Title, ViewModel)`，`DisplaySectionViewModel.Message`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>節の上に出す知らせを持つ，節の裏側．知らせが変わったら，通知する．</summary>
public interface ISectionMessage
{
    /// <summary>節の上に出す知らせ．なければ null．</summary>
    string? Message { get; }
}

public sealed class SettingsViewModel : ObservableObject, IRefreshable
{
    public const string RecordingKey = "recording";
    public const string EmulatorsKey = "emulators";
    public const string StartupKey = "startup";
    public const string DisplayKey = "display";   // いまあるもの

    /// <summary>見ている節が <see cref="IRefreshable"/> なら，その節を読み直す．違えば何もしない．</summary>
    public Task RefreshAsync();
    public Task TickAsync();
    public Task ActivatedAsync();
}
```

**決まり**

1. `SettingsViewModel` は，読み直しの知らせ（3 つ）を，**見ている節だけ**に配る．見ていない節は，読まない．
2. 見出しで節を替えたら，新しい節を 1 回読み直す（設計書 5.8 の「起動の節を選んだとき」）．受け口は `SettingsView.xaml.cs` の，見出しの選択が変わったときの処理（`async void`．結果を `await` して，例外を「予期しない例外」の受け口へ届ける．`MainWindow.xaml.cs` と同じ書き方）．**前の節から替わったときだけ**読み直す（画面を読み込んだときの，最初の選択では読み直さない．最初の読み直しは，ウィンドウが配る）．選択が外れて選び直す，いまある処理は，そのまま残す．
3. 知らせの欄を，`SettingsView.xaml` の，節の名前の下・節の中身の上に，1 つ置く（`x:Name="SectionMessage"`）．出すのは，見ている節の裏側の `Message`（`Selected.ViewModel.Message` に結び付ける）．見た目は `WarningText` で，頭に「⚠ 」を付ける．`Message` が null のときと，節の裏側が `Message` を持たないときは，欄ごと出さない（余白も残さない）．
4. `DisplaySectionViewModel` は `ISectionMessage` を実装する（`Message` は，いまあるもの）．`DisplaySectionView.xaml` の中の知らせ（`MessageText`）は，消す．
5. `DisplaySectionViewModel` の動き（保存できなければ，効かせずに戻して，`Message` に文を入れる）は，変えない．

- [ ] **Step 1: 失敗するテストを書く**

`SettingsViewModelTests.cs`:
- `RefreshAsync_SelectedSectionIsRefreshable_ForwardsOnlyToIt`: 読み直せる節を 2 つ並べ，2 つ目を選ぶ → `RefreshAsync`，`TickAsync`，`ActivatedAsync` を 1 回ずつ呼ぶと，2 つ目の節だけが，それぞれ 1 回ずつ受け取る．1 つ目は 0 回．
- `RefreshAsync_SelectedSectionIsNotRefreshable_DoesNothing`: 裏側が `object` の節でも，例外にならない．

`SettingsViewTests.cs`:
- `Headings_SwitchingTheSection_RefreshesTheNewSectionOnce`: 読み直せる節を 2 つ並べた設定の画面を組み立てる．組み立てただけでは，どの節も読み直されない．見出しで 2 つ目を選ぶ → 2 つ目が 1 回だけ読み直される．
- `SectionMessage_SectionHasAMessage_ShowsItBetweenTheTitleAndTheContent`: 節の裏側の `Message` に文を入れる → 知らせの欄が出て，文は「⚠ 」で始まる．欄の位置は，節の名前より下で，節の中身より上（並べたあとの縦の位置で比べる）．`Message` を null に戻すと，欄が出なくなる．
- `SectionMessage_SectionHasNoMessageProperty_IsCollapsed`: 裏側が `object` の節では，欄が出ない．
- `DisplaySection_SaveFails_TellsInTheFrame`: 本物の `DisplaySectionViewModel`（保存できない代役）を節にした設定の画面で，言語を選ぶ → 知らせの欄に，「⚠ 」と `viewer.settings.save_failed` の文が出る．`DisplaySectionView` の中には，知らせの部品がない．
- いまあるテストのうち，表示の節の画面の中の知らせ（`MessageText`）を見ているものは，裏側の `Message` を見る形か，設定の画面ごと組み立てて知らせの欄を見る形に直す（確かめる中身は，弱めない）．

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*SettingsViewModelTests"`（と `*SettingsViewTests`）．Expected: コンパイルエラーか，足したテストの FAIL．
- [ ] **Step 3: 実装する．**
- [ ] **Step 4: 通ることを確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: 全部 PASS．
- [ ] **Step 5: コミット** — `feat(viewer): 設定の画面が，読み直しを見ている節へ配り，知らせを節の上に出す`

---

### Task 7: 「記録するもの」の節（Viewer）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/ISettingsDialogs.cs`，`WindowsSettingsDialogs.cs`，`RecordingSectionViewModel.cs`，`RecordingSectionView.xaml`，`RecordingSectionView.xaml.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Settings/SettingsView.xaml`（`RecordingSectionViewModel` に `RecordingSectionView` を当てる `DataTemplate`），`src/YuukaDev.PlayLedger.Viewer/ViewerDefaults.cs`（`TwoColumnMinWidth`）
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/FakeSettingsDialogs.cs`，`RecordingSectionViewModelTests.cs`，`RecordingSectionViewTests.cs`

**Interfaces:**
- Consumes: Task 1 の文言，Task 2 の `RecorderSettingsEditor`／`BroadFolders`／`BroadFolderRoots`，Task 4 の `IRecorderSettingsStore`／`RecorderSettingsRead`／`UpdateResult`／`FakeRecorderSettingsStore`，Task 5 の見た目，Task 6 の `ISectionMessage`，`SettingsWarning.Describe(Localizer)`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>Windows の，選ぶ窓と確認の窓．UI のスレッドから呼ぶ．</summary>
public interface ISettingsDialogs
{
    /// <summary>フォルダを選ぶ窓を出す．取り消したら null．</summary>
    string? PickFolder();

    /// <summary>exe を選ぶ窓を出す．取り消したら null．</summary>
    /// <param name="filterLabel">ファイルの種類の欄に出す名前（「実行ファイル」）．</param>
    string? PickExe(string filterLabel);

    /// <summary>はい・いいえを聞く窓を出す．「はい」なら true．</summary>
    bool Confirm(string message);
}

/// <summary>本物の窓（Microsoft.Win32 の OpenFolderDialog，OpenFileDialog と，MessageBox）．</summary>
public sealed class WindowsSettingsDialogs : ISettingsDialogs;

/// <summary>フォルダの一覧の 1 行．</summary>
/// <param name="Warning">行の下に出す注意．なければ null．</param>
public sealed record FolderRow(string Path, string? Warning, RelayCommand RemoveCommand);

/// <summary>除外する exe の一覧の 1 行．</summary>
public sealed record PatternRow(string Pattern, RelayCommand RemoveCommand);

public sealed class RecordingSectionViewModel : ObservableObject, IRefreshable, ISectionMessage
{
    public RecordingSectionViewModel(IRecorderSettingsStore store, ISettingsDialogs dialogs, Localizer text, BroadFolderRoots roots);

    public IReadOnlyList<FolderRow> WatchFolders { get; }     // 以下，変わったら通知する
    public bool HasNoWatchFolders { get; }                    // 読めていて，監視フォルダが 1 つもない
    public IReadOnlyList<FolderRow> ExcludedFolders { get; }
    public IReadOnlyList<PatternRow> Patterns { get; }
    public string PatternInput { get; set; }                  // 入力欄
    public string? PatternError { get; }                      // 入力欄の下に出す，足せない理由
    public string? Message { get; }
    public bool IsBusy { get; }                               // 保存している間

    public RelayCommand AddWatchFolderCommand { get; }
    public RelayCommand AddExcludedFolderCommand { get; }
    public RelayCommand AddPatternCommand { get; }
    public RelayCommand ResetPatternsCommand { get; }

    public Task AddWatchFolderAsync();
    public Task RemoveWatchFolderAsync(string path);
    public Task AddExcludedFolderAsync();
    public Task RemoveExcludedFolderAsync(string path);
    public Task AddPatternAsync();
    public Task RemovePatternAsync(string pattern);
    public Task ResetPatternsAsync();
    public Task RefreshAsync();
    public Task TickAsync();
    public Task ActivatedAsync();
}

// ViewerDefaults
/// <summary>節の中身の幅が，これ以上なら，枠を 2 列に並べる（設計書 5.2）．</summary>
public const double TwoColumnMinWidth = 640;
```

**裏側の決まり**

1. **読む**（`RefreshAsync`，`TickAsync`，`ActivatedAsync` は，どれも同じ）: `store.Read()` を UI のスレッドの外で呼ぶ．前の番の読み込みか，保存が終わっていなければ，その番は飛ばす．`Loaded` なら，一覧を入れ替えて，読めなかったときの知らせを消す．**読んだ中身（設定と注意）が，いま出しているものと同じなら，一覧を入れ替えない**（行の実体を替えると，フォーカスやスクロールが乱れるため）．`Failed` なら，一覧は前のまま残して，`Message` に `viewer.settings.read_failed`．
2. 監視フォルダの行の注意は，その場所についての注意（`WatchFolderNotFound`，`PathNotAbsolute` で，`Value` が，その行の場所）を，`Describe(text)` した文．除外フォルダの行は，`PathNotAbsolute` だけ．
3. **変える**（足す，消す，戻す）は，どれも同じ流れ: 保存している間は，次の変更を受け付けない → `IsBusy` を真にする → `store.TryUpdate(...)` を UI のスレッドの外で呼ぶ → `IsBusy` を戻す → 結果で分ける．
   - `Saved`: `Message` を消して，読み直す（1 の読む．保存のあと）．
   - `NotSaved`: 一覧は変えない．パターンを足したときだけ，理由を `PatternError` に出す（`Empty` → `…pattern_empty`，`AlreadyExists` → `…pattern_exists`，`HasSeparator` → `…pattern_has_separator`）．ほかは，何も出さない．
   - `Failed`: 一覧は変えない．`Message` に `viewer.settings.save_failed`．
4. **監視フォルダを足す**: `dialogs.PickFolder()`．null なら何もしない．`BroadFolders.IsTooBroad` が真なら，`dialogs.Confirm(…broad_folder_confirm に場所を差し込んだ文)` を挟み，「いいえ」なら何もしない．そのあと，3 の流れで `RecorderSettingsEditor.AddWatchFolder`．除外フォルダを足すときは，広すぎる場所の確認を挟まない．
5. **パターンを足す**: `PatternInput` を，3 の流れで `AddExcludedExePattern` に渡す．保存できたら，`PatternInput` を空にして，`PatternError` を消す．足せなかったら，`PatternInput` は残す．`PatternInput` を書き換えたら，`PatternError` を消す．
6. **初期値に戻す**: `dialogs.Confirm(…reset_patterns_confirm)` を挟み，「はい」なら，3 の流れで `ResetExcludedExePatterns`．
7. **消す**（行の `RemoveCommand`）: 確認を挟まずに，3 の流れで消す．
8. 読み直しは，`PatternInput` と `PatternError` を変えない．
9. コマンドは，対応する `…Async` を呼ぶだけ（`async void` の受け口で `await` して，例外を「予期しない例外」の受け口へ届ける．見本は `DisplaySectionViewModel`）．

**画面の決まり（設計書 5.2，5.3，5.9）**

- 枠（`Pane`）を 2 つ．1 つ目に，監視フォルダ（一覧，「フォルダを追加…」，1 つもないときの文）と，除外フォルダ（一覧，「フォルダを追加…」）．2 つ目に，除外する exe（一覧，入力欄と「追加」，使える記号の説明，足せない理由，「初期値に戻す」）．
- 中身の幅が `ViewerDefaults.TwoColumnMinWidth` 以上なら，枠を横に 2 列，それより狭ければ，縦に 1 列（幅が変わったら，並べ直す）．
- 一覧の 1 行は，場所（または，パターン）と，右に「削除」（`RowButton`）．注意は，その行の下に，`WarningText` で，頭に「⚠ 」を付ける．長い場所は，途中を切らずに，折り返すか，行の中で省略して，ツールチップに全部を出す．
- 「追加」は `PrimaryButton`．入力欄（`InputBox`）で Enter を押しても，足せる．足せない理由は，入力欄の下に `WarningText` で出す．説明の文は `NoteText`．
- 保存している間（`IsBusy`）は，この節の部品を，押せなくする．
- 文言は `{l:Text キー}`，色は `{DynamicResource 名前}`．

- [ ] **Step 1: 失敗するテストを書く**

`FakeSettingsDialogs.cs`: 次に返す値を，テストから入れておける代役（`NextFolder`，`NextExe`，`ConfirmAnswer`）．聞かれた文（`Confirmations`）と，呼ばれた回数を覚える．

`RecordingSectionViewModelTests.cs`（WPF の部品は作らない．代役は `FakeRecorderSettingsStore` と `FakeSettingsDialogs`．文言は `Localizer.Load("ja")`）:

- `RefreshAsync_Loaded_ShowsTheFoldersAndPatterns`: 監視フォルダ 2 つ，除外フォルダ 1 つの設定 → 行が，保存されている順に並ぶ．パターンは 6 つ．
- `RefreshAsync_NoWatchFolders_SaysSo`／`RefreshAsync_WatchFolderNotFound_ShowsTheWarningOnThatRow`（Review Focus 2: 注意のある行だけに，「監視フォルダが見つかりません: D:\Games」．ほかの行は null）．
- `TickAsync_WarningGoesAway_ClearsItOnTheNextRead`（Review Focus 2: 代役の注意を空にして `TickAsync` → その行の注意が消える）．
- `TickAsync_SettingsChangedElsewhere_ShowsTheChange`（Review Focus 1: 代役の設定を，外から替えて `TickAsync` → 一覧に出る）．
- `TickAsync_NothingChanged_KeepsTheSameRows`: 2 回読んでも，`WatchFolders` が同じ実体（`Assert.Same`）．
- `TickAsync_WhileAReadIsRunning_SkipsThatTurn`: 代役の門で読み込みを止めている間に `TickAsync` → 代役の `Reads` が増えない．
- `RefreshAsync_ReadFails_KeepsTheRowsAndTells`: 1 回読めたあと，次の読み込みを `Failed` に → 行は前のまま．`Message` が `viewer.settings.read_failed` の文．そのあと読めたら，`Message` が消える．
- `AddWatchFolderAsync_PickedFolder_SavesAndShowsIt`／`AddWatchFolderAsync_Cancelled_DoesNothing`（代役の `Updates` が 0）．
- `AddWatchFolderAsync_BroadPlace_AsksFirst`: `D:\` を選ぶ → 確認の文に `D:\` が入っている．「いいえ」なら保存しない．「はい」なら保存する．`D:\Games` では，聞かれない．
- `AddExcludedFolderAsync_BroadPlace_DoesNotAsk`．
- `AddWatchFolderAsync_NotFoundFolder_IsSavedWithTheWarning`（Review Focus 2: 見つからない場所でも保存する．行に注意が出る）．
- `RemoveWatchFolderAsync_Row_RemovesItWithoutAsking`（確認の回数が 0）．行の `RemoveCommand` からも消せる．
- `AddPatternAsync_Saved_ClearsTheInput`／`AddPatternAsync_Rejected_KeepsTheInputAndTellsWhy`（Theory: 空 → `…pattern_empty`，`UNINS*.EXE` → `…pattern_exists`，`bin\game.exe` → `…pattern_has_separator`．どれも，`PatternInput` が残り，代役に保存されていない）．
- `PatternInput_Edited_ClearsTheError`．
- `TickAsync_WithTextInTheInput_KeepsIt`（Review Focus 4: 入力欄に書きかけがあり，足せない理由が出ている状態で，読み直す → どちらも残る）．
- `ResetPatternsAsync_Confirmed_RestoresTheSixDefaults`／`ResetPatternsAsync_Declined_DoesNothing`．
- `Change_SaveFails_KeepsTheRowsAndTells`（Review Focus 3: 代役の次の保存を `Failed` に → 行は前のまま．`Message` が `viewer.settings.save_failed` の文．`IsBusy` は偽に戻る）．
- `Change_WhileSaving_IsIgnored`: 門で保存を止めている間は `IsBusy` が真で，次の変更は，代役に届かない．
- `Change_RunsTheStoreOffTheCallingThread`: 代役が覚えた，保存と読み込みのスレッドが，専用のスレッドで動かしたテストの呼び出し元と違う（`PumpContext` を使う．見本は `SettingsViewTests` の，保存のスレッドを見るテスト）．
- `Constructor_DoesNotReadOrSave`: 作っただけでは，代役の `Reads` も `Updates` も 0（見ているだけで保存しない．読むのは，読み直しの知らせが来てから）．

`RecordingSectionViewTests.cs`（`Sta.Run` の中）:

- `Layout_WideContent_PutsThePanesSideBySide`（幅 640）／`Layout_NarrowContent_StacksThePanes`（幅 639．設計書の，最小のウィンドウでの幅 578 も）: 2 つの枠の位置で確かめる．
- `Rows_ShowThePathTheWarningAndARemoveButton`: 注意のある行の下に，「⚠ 」で始まる文．各行に「削除」．押すと，その行が消える（代役に保存される）．
- `PatternInput_Enter_AddsThePattern`: 入力欄に書いて Enter → 代役に保存され，入力欄が空になる．
- `PatternError_Shown_UnderTheInput`．
- `WhileSaving_TheControlsAreDisabled`．
- `SettingsView_WithTheRecordingSection_ShowsTheRecordingView`: 設定の画面に，この節を並べると，`RecordingSectionView` が出る（`DataTemplate` が効いている）．4 つのテーマのそれぞれで，組み立てと並べ直しに，例外が出ない．

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*RecordingSectionViewModelTests"`．Expected: コンパイルエラー．
- [ ] **Step 3: 裏側を実装する**（`ISettingsDialogs.cs`，`RecordingSectionViewModel.cs`，`FakeSettingsDialogs.cs`）．裏側のテストが通ることを確かめる．
- [ ] **Step 4: 画面を実装する**（`RecordingSectionView.xaml(.cs)`，`SettingsView.xaml` の `DataTemplate`，`ViewerDefaults.TwoColumnMinWidth`，`WindowsSettingsDialogs.cs`）．`WindowsSettingsDialogs` は，本物の窓を出すので，テストは書かない（中身は，窓を出して結果を返すだけにする）．
- [ ] **Step 5: 通ることを確かめる** — `dotnet build PlayLedger.slnx -c Release`（警告 0）→ `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: 全部 PASS．
- [ ] **Step 6: コミット** — `feat(viewer): 設定の画面に「記録するもの」の節を足す`

---

### Task 8: 「エミュレータ」の節（Viewer）

**Files:**
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/EmulatorSectionViewModel.cs`，`EmulatorSectionView.xaml`，`EmulatorSectionView.xaml.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Settings/SettingsView.xaml`（`DataTemplate`）
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/EmulatorSectionViewModelTests.cs`，`EmulatorSectionViewTests.cs`

**Interfaces:**
- Consumes: Task 7 と同じもの（`IRecorderSettingsStore`，`ISettingsDialogs`，代役）．`EmulatorPresets.All`（用意してある 6 種），`RecorderSettings.CustomEmulatorKinds`，`RecorderSettingsEditor.AddEmulator`／`ChangeEmulatorKind`／`RemoveEmulator`．
- Produces:

```csharp
namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>「種類」の選択肢 1 つ．</summary>
/// <param name="Platform">機種（PS2 など）．</param>
public sealed record KindChoice(string Id, string DisplayName, string Platform);

/// <summary>エミュレータの表の 1 行．</summary>
public sealed class EmulatorRow : ObservableObject
{
    public string ExePath { get; }
    public IReadOnlyList<KindChoice> Kinds { get; }      // 用意してある 6 種と，設定にある自作の種類
    public KindChoice? SelectedKind { get; set; }        // 選んだら保存する．種類を選ぶ前と，知らない種類のときは null
    public string Platform { get; }                      // 選んだ種類の機種．なければ空
    public IReadOnlyList<string> Warnings { get; }       // 行の下に出す注意
    public bool IsPending { get; }                       // 種類を選ぶ前（まだ保存していない行）
    public RelayCommand RemoveCommand { get; }           // 登録済みの行は消す．種類を選ぶ前の行は，やめる
}

public sealed class EmulatorSectionViewModel : ObservableObject, IRefreshable, ISectionMessage
{
    public EmulatorSectionViewModel(IRecorderSettingsStore store, ISettingsDialogs dialogs, Localizer text);

    public IReadOnlyList<EmulatorRow> Rows { get; }      // 登録済みの行（保存されている順）のあとに，種類を選ぶ前の行
    public bool HasNoRows { get; }                       // 読めていて，行が 1 つもない
    public string? Message { get; }
    public bool IsBusy { get; }
    public RelayCommand AddExeCommand { get; }

    public Task AddExeAsync();
    public Task SelectKindAsync(EmulatorRow row, string kindId);
    public Task RemoveAsync(EmulatorRow row);
    public Task RefreshAsync();
    public Task TickAsync();
    public Task ActivatedAsync();
}
```

**裏側の決まり**

1. 読む，変える，知らせの流れは，Task 7 の 1 と 3 と同じ（外のスレッドで読む・保存する，処理中は受け付けない，同じ中身なら行を入れ替えない，読めないときは前のまま残して知らせる，保存できないときは変えずに知らせる）．
2. 行の注意は，その行についての注意を `Describe(text)` した文: exe についてのもの（`EmulatorExeNotFound`，`PathNotAbsolute` で，`Value` が exe の場所）と，種類についてのもの（`UnknownEmulatorKind` で，`Value` が，その行の種類の ID）．
3. 登録済みの行の種類が，選択肢にない（知らない種類）ときは，`SelectedKind` は null，`Platform` は空．注意が出る．種類を選べば，その種類で保存される．
4. **exe を足す**: `dialogs.PickExe(text["viewer.settings.emulators.exe_filter"])`．null なら何もしない．その exe が，もう登録されている（大文字小文字を区別せずに同じ場所）なら，行を足さずに，`Message` に `viewer.settings.emulators.already_registered`．種類を選ぶ前の行に，同じ exe がもうあるときも，足さない．それ以外は，末尾に，種類を選ぶ前の行（`IsPending` が真）を足す．**この時点では，保存しない．**
5. **種類を選ぶ**（`SelectedKind` に入れる，または `SelectKindAsync`）: 種類を選ぶ前の行なら `AddEmulator`，登録済みの行なら `ChangeEmulatorKind` を，保存の流れに渡す．保存できたら，読み直す（種類を選ぶ前の行は，登録済みの行になる）．保存できなかったら，選択を，前の値（種類を選ぶ前の行は null）に戻す．`SelectedKind` の入れ方と戻し方は，`DisplaySectionViewModel.SelectedLanguage` と同じ形（null は無視する．同じ値なら何もしない．戻すのは，結び付けの受け口の外）．
6. **消す・やめる**（行の `RemoveCommand`）: 登録済みの行は，確認を挟まずに `RemoveEmulator` を保存する．種類を選ぶ前の行は，保存せずに，行を消すだけ．
7. **読み直しは，種類を選ぶ前の行を消さない**（設計書 5.8）．読み直したあとも，末尾に残す．ただし，その exe が，読んだ設定に登録されていたら（JSON の入口から入った），種類を選ぶ前の行のほうを消す．
8. 言語やテーマを替えて，画面を作り直したときは，種類を選ぶ前の行は引き継がない（設計書 5.7．この裏側は，何もしなくてよい）．

**画面の決まり（設計書 5.4，5.9）**

- 枠（`Pane`）を 1 つ．上に列の名前（`TableHeaderText`: exe，種類，機種）．その下に行．1 行は，exe の場所，種類を選ぶ部品（`ChoiceBox`．選択肢は `DisplayName`），機種（見るだけ），右にボタン（`RowButton`．登録済みは「削除」，種類を選ぶ前は「やめる」）．注意は，その行の下に `WarningText` で，頭に「⚠ 」．
- 種類を選ぶ前の行の，種類を選ぶ部品には，選ぶまで「種類を選んでください」と出す．
- 行の下に，「exe を追加…」（`BarButton`）．1 つもないときは，`viewer.settings.emulators.none` の文（`NoteText`）．
- 列の幅は，行をまたいでそろえる．長い場所は，Task 7 と同じ扱い．
- 保存している間（`IsBusy`）は，この節の部品を，押せなくする．

- [ ] **Step 1: 失敗するテストを書く**

`EmulatorSectionViewModelTests.cs`（WPF の部品は作らない）:

- `RefreshAsync_Loaded_ShowsTheRegistrationsWithKindAndPlatform`: `E:\Emu\pcsx2-qt.exe`／`pcsx2-qt` → 行の `SelectedKind` の名前が「PCSX2（Qt 版）」，`Platform` が「PS2」．
- `Rows_Kinds_AreThePresetsAndTheCustomKinds`: 自作の種類を 1 つ持つ設定 → 選択肢は 7 つ（用意してある 6 種のあとに，自作の種類）．
- `RefreshAsync_UnknownKind_HasNoSelectionAndWarns`／`RefreshAsync_ExeNotFound_WarnsOnThatRow`．
- `AddExeAsync_Picked_AddsAPendingRowWithoutSaving`（代役の `Updates` が 0．行は `IsPending`，`SelectedKind` が null）／`AddExeAsync_Cancelled_DoesNothing`．
- `AddExeAsync_AlreadyRegistered_TellsInsteadOfAdding`（`e:\emu\PCSX2-QT.EXE` を選ぶ → 行は増えず，`Message` が `…already_registered` の文）／`AddExeAsync_SamePendingExe_DoesNotAddTwice`．
- `SelectKindAsync_PendingRow_SavesTheRegistration`: 種類を選ぶ → 代役に `EmulatorRegistration` が 1 つ入り，読み直したあとの行は `IsPending` が偽．
- `SelectedKind_Set_SavesLikeSelectKindAsync`（結び付けから入る道）．
- `SelectKindAsync_RegisteredRow_ChangesTheKind`（位置は変わらない）／`SelectKindAsync_SameKind_DoesNotSave`．
- `SelectKindAsync_SaveFails_RevertsTheSelectionAndTells`（登録済みの行は，前の種類に戻る．種類を選ぶ前の行は，null に戻って，行は残る．`Message` が `viewer.settings.save_failed` の文）．
- `RemoveCommand_RegisteredRow_RemovesItWithoutAsking`／`RemoveCommand_PendingRow_DropsItWithoutSaving`．
- `TickAsync_WithAPendingRow_KeepsIt`（Review Focus 4）／`TickAsync_PendingExeGotRegisteredElsewhere_DropsThePendingRow`．
- `TickAsync_NothingChanged_KeepsTheSameRows`（`Assert.Same`）．
- `Change_KeepsTheCustomKinds`: 自作の種類を持つ設定で，足す・種類を替える・消す，をしても，代役の設定の `CustomEmulatorKinds` が，前と同じ中身．
- `Constructor_DoesNotReadOrSave`．

`EmulatorSectionViewTests.cs`（`Sta.Run` の中）:

- `Rows_ShowExeKindPlatformAndTheButton`: 登録済みの行のボタンは「削除」，種類を選ぶ前の行は「やめる」．
- `KindBox_Choosing_SavesTheKind`: 種類を選ぶ部品（`ComboBox`）の `SelectedItem` に選択肢を入れる → 代役に保存される（保存と続きは `PumpContext` で待つ）．
- `NoRows_ShowsTheNote`．
- `SettingsView_WithTheEmulatorSection_ShowsTheEmulatorView`: 4 つのテーマのそれぞれで，組み立てと並べ直しに，例外が出ない．

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*EmulatorSectionViewModelTests"`．Expected: コンパイルエラー．
- [ ] **Step 3: 裏側を実装する．** 裏側のテストが通ることを確かめる．
- [ ] **Step 4: 画面を実装する**（`EmulatorSectionView.xaml(.cs)`，`SettingsView.xaml` の `DataTemplate`）．
- [ ] **Step 5: 通ることを確かめる** — `dotnet build PlayLedger.slnx -c Release`（警告 0）→ `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: 全部 PASS．
- [ ] **Step 6: コミット** — `feat(viewer): 設定の画面に「エミュレータ」の節を足す`

---

### Task 9: 「起動」の節（Viewer）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/YuukaDev.PlayLedger.Viewer.csproj`（`Platform.Windows` への `ProjectReference`），`src/YuukaDev.PlayLedger.Viewer/ViewerDefaults.cs`（`RecorderExeName`）
- Create: `src/YuukaDev.PlayLedger.Viewer/Settings/IRecorderControl.cs`，`WindowsRecorderControl.cs`，`StartupSectionViewModel.cs`，`StartupSectionView.xaml`，`StartupSectionView.xaml.cs`
- Modify: `src/YuukaDev.PlayLedger.Viewer/Settings/SettingsView.xaml`（`DataTemplate`）
- Create: `tests/YuukaDev.PlayLedger.Viewer.Tests/FakeRecorderControl.cs`，`WindowsRecorderControlTests.cs`，`StartupSectionViewModelTests.cs`，`StartupSectionViewTests.cs`

**Interfaces:**
- Consumes: Task 3 の `RecorderInstance.MutexName`，`Platform.Windows` の `AutostartRegistrar`（`Install(string recorderExePath)`＝exe がない・記録係の exe でないときは `ArgumentException`，登録できなければ `InvalidOperationException`／`Uninstall()`＝消せなければ `InvalidOperationException`／`IsInstalled()`／static の `IsBuildOutputPath(string exePath)`），Task 1 の文言と，いまある `autostart.warning.build_output`．
- Produces:

```csharp
// ViewerDefaults
/// <summary>記録係の exe の名前．画面と同じフォルダにある．</summary>
public const string RecorderExeName = "YuukaDev.PlayLedger.Recorder.exe";

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 記録係と，自動起動への窓口．どの呼び出しも，Windows のプログラムを起こしたり，ファイルを見たりするので，UI のスレッドから呼ばない．
/// </summary>
public interface IRecorderControl
{
    bool RecorderExeExists();        // 記録係の exe が，画面と同じフォルダにある
    bool IsBuildOutput();            // その exe が，ビルドの出力先にある
    bool IsAutostartInstalled();     // 自動起動が登録されている
    bool TryInstallAutostart();      // 登録する．できなければ false（理由はログ）
    bool TryUninstallAutostart();    // 解除する．できなければ false（理由はログ）
    bool IsRecorderRunning();        // 記録係が動いている（多重起動の印がある）
    bool TryStartRecorder();         // 記録係を，引数なしで起こす．できなければ false（理由はログ）
}

public sealed class WindowsRecorderControl(
    string recorderExePath, AutostartRegistrar registrar, Action<string> log,
    string mutexName = RecorderInstance.MutexName) : IRecorderControl;

public sealed class StartupSectionViewModel : ObservableObject, IRefreshable, ISectionMessage
{
    public StartupSectionViewModel(IRecorderControl control, Localizer text);

    public bool IsAutostartOn { get; }             // 以下，変わったら通知する
    public bool CanToggleAutostart { get; }        // スイッチを押せる
    public string? AutostartWarning { get; }       // 入っていて，exe がビルドの出力先にあるときの注意
    public string? RecorderMissingNote { get; }    // exe がないときの文
    public bool IsRecorderRunning { get; }
    public string RecorderStateText { get; }       // 「動いています」「止まっています」
    public bool CanStartRecorder { get; }          // 「記録を始める」を出して，押せる
    public string? Message { get; }
    public RelayCommand ToggleAutostartCommand { get; }
    public RelayCommand StartRecorderCommand { get; }

    public Task ToggleAutostartAsync();
    public Task StartRecorderAsync();
    public Task RefreshAsync();
    public Task TickAsync();
    public Task ActivatedAsync();
}
```

**`WindowsRecorderControl` の決まり**

- `TryInstallAutostart`: `registrar.Install(recorderExePath)`．`ArgumentException` と `InvalidOperationException` は，ログに `error autostart: 型: 内容` を残して false．`TryUninstallAutostart` も同じ（`InvalidOperationException`）．それ以外の例外は，外へ出す．
- `IsRecorderRunning`: `Mutex.TryOpenExisting(mutexName, out var mutex)`．開けたら，すぐ離して true．印はあるが，開く権限がない（`UnauthorizedAccessException`）ときも，動いているものとして true．
- `TryStartRecorder`: exe がなければ，起こさずに，ログに残して false．あれば，`Process.Start`（引数なし．作業フォルダは exe のフォルダ．`UseShellExecute` は偽）．起こせなかった（`Win32Exception`，`InvalidOperationException`，`IOException`）ら，ログに `error start recorder: 型: 内容` を残して false．起こしたプロセスの終了は，待たない．

**裏側の決まり（設計書 5.5，5.8，10 章）**

1. 作っただけでは，何も調べない（最初は，スイッチは切れていて，押せない．記録係は「止まっています」．「記録を始める」は出さない）．
2. `RefreshAsync`（節を選んだとき）と `ActivatedAsync`（ウィンドウが前に出たとき）: UI のスレッドの外で，exe があるか，ビルドの出力先か，自動起動が登録されているか，記録係が動いているか，を調べて，全部を入れ替える．
3. `TickAsync`（5 秒ごと）: **記録係が動いているかだけ**を調べる（自動起動は，Windows のプログラムを起こして調べるので，5 秒ごとには見ない）．
4. 前の番の調べが終わっていなければ，その番は飛ばす．
5. `CanToggleAutostart`: 処理中でなく，1 回は調べ終えていて，（exe がある，または，いま入っている）．exe がなくても，入っているものを切ることはできる．
6. **スイッチ**（`ToggleAutostartAsync`）: 押せないときは何もしない．処理中にして，スイッチを，押したあとの向きで出す → UI のスレッドの外で，入れるなら `TryInstallAutostart`，切るなら `TryUninstallAutostart` → 終わったら，`IsAutostartInstalled` を調べ直して，その結果でスイッチを出す → できなかったときは，`Message` に `…install_failed`（切るときは `…uninstall_failed`）．できたときは，`Message` を消す．
7. `AutostartWarning`: 入っていて，exe がビルドの出力先にあるとき，`autostart.warning.build_output` の文．
8. `RecorderMissingNote`: exe がないとき，`viewer.settings.startup.recorder_missing` の文．
9. `CanStartRecorder`: 記録係が止まっていて，exe があって，処理中でないとき．
10. **記録を始める**（`StartRecorderAsync`）: UI のスレッドの外で `TryStartRecorder`．できなかったら，`Message` に `…start_failed`．できたら，`Message` を消す（動いているかは，次の 5 秒ごとの調べで替わる）．

**画面の決まり（設計書 5.5，5.9）**

- 枠（`Pane`）を 1 つ．1 行目: 「自動起動」，スイッチ（`Switch`．向きは `IsAutostartOn` に片方向で結び付け，押したら `ToggleAutostartCommand`．押せるかは `CanToggleAutostart`），説明（`…autostart_note`．`NoteText`）．その下に，注意（`AutostartWarning`．「⚠ 」付き）と，exe がないときの文（`RecorderMissingNote`）．
- 2 行目: 「記録係」，状態（`RecorderStateText`），止まっているときだけ「記録を始める」（`BarButton`）．
- スイッチの向きを，結び付けの書き戻しで変えない（押した結果は，裏側が決める）．

- [ ] **Step 1: 失敗するテストを書く**

`FakeRecorderControl.cs`: 状態（exe があるか，ビルドの出力先か，登録されているか，動いているか）と，次の操作の成否を，テストから入れておける代役．呼ばれた操作の名前と，スレッドの ID を覚える．門で，操作を途中で待たせられる．`TryInstallAutostart` が成功したら，登録されている状態にする（切るときも同じ）．

`StartupSectionViewModelTests.cs`（WPF の部品は作らない）:

- `Constructor_ChecksNothing`: 代役は 1 回も呼ばれていない．`CanToggleAutostart` が偽．
- `RefreshAsync_ReadsEverything`（登録済み・動いている → スイッチが入っていて，「動いています」．`CanStartRecorder` が偽）／`ActivatedAsync_ReadsEverything`．
- `TickAsync_ChecksOnlyWhetherTheRecorderIsRunning`: 代役の `IsAutostartInstalled` は呼ばれない．動いているかは替わる．
- `ToggleAutostartAsync_Off_InstallsAndTurnsOn`／`ToggleAutostartAsync_On_UninstallsAndTurnsOff`．
- `ToggleAutostartAsync_InstallFails_TurnsBackOffAndTells`（Review Focus 5: `Message` が `…install_failed` の文）／`ToggleAutostartAsync_UninstallFails_StaysOnAndTells`（`…uninstall_failed`）．
- `ToggleAutostartAsync_WhileWorking_ShowsTheNewPositionAndIsDisabled`: 門で止めている間，スイッチは押したあとの向きで，`CanToggleAutostart` が偽．次の押しは，代役に届かない．
- `RecorderExeMissing_CannotTurnOnButCanTurnOff`（Review Focus 5: exe がなく，切れているとき → 押せない．`RecorderMissingNote` が出る．exe がなく，入っているとき → 押せて，切れる）．
- `AutostartOnFromTheBuildOutput_Warns`: 入っていて，ビルドの出力先 → `AutostartWarning` が `autostart.warning.build_output` の文．切れているときは null．
- `RecorderStopped_CanStartIt`／`StartRecorderAsync_Fails_Tells`（`…start_failed`）／`StartRecorderAsync_Started_ShowsRunningOnTheNextTick`．
- `Operations_RunOffTheCallingThread`（`PumpContext`）．

`WindowsRecorderControlTests.cs`（**本物の自動起動のタスクと，本物の記録係には触らない．`schtasks` も，プロセスも起こさない道だけを確かめる**）:

- `RecorderExeExists_FileInTheFolder_IsTrue`／`RecorderExeExists_NoFile_IsFalse`（一時フォルダ）．
- `IsRecorderRunning_MutexHeld_IsTrue`／`IsRecorderRunning_NoMutex_IsFalse`: テストごとに作った，ほかと重ならない名前（`Local\PlayLedgerTests.` に GUID を付ける）を `mutexName` に渡す．テストが，その名前の `Mutex` を持っている間は true，離したら false．
- `TryStartRecorder_NoExe_IsFalseAndLogs`: ない場所を渡す → false．ログが 1 行で，`error start recorder:` で始まる．
- `TryInstallAutostart_NoExe_IsFalseAndLogs`: ない場所を渡す → false．ログが `error autostart:` で始まる（`AutostartRegistrar.Install` は，exe がないと，Windows のプログラムを起こす前に `ArgumentException` を投げる）．`registrar` には，テスト用の名前（`PlayLedger Recorder Tests` に GUID を付ける）のものを渡す．

`StartupSectionViewTests.cs`（`Sta.Run` の中）:

- `Switch_Clicked_TogglesTheAutostart`（スイッチを押す → 代役に登録の操作が届き，終わるとスイッチが入っている）．
- `RecorderStopped_ShowsTheStartButton`／`RecorderRunning_HidesTheStartButton`．
- `SettingsView_WithTheStartupSection_ShowsTheStartupView`: 4 つのテーマのそれぞれで，例外が出ない．

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*StartupSectionViewModelTests"`．Expected: コンパイルエラー．
- [ ] **Step 3: 裏側と窓口を実装する**（csproj の参照，`ViewerDefaults.RecorderExeName`，`IRecorderControl.cs`，`WindowsRecorderControl.cs`，`StartupSectionViewModel.cs`，`FakeRecorderControl.cs`）．
- [ ] **Step 4: 画面を実装する**（`StartupSectionView.xaml(.cs)`，`SettingsView.xaml` の `DataTemplate`）．
- [ ] **Step 5: 通ることを確かめる** — `dotnet build PlayLedger.slnx -c Release`（警告 0）→ `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests`．Expected: 全部 PASS．
- [ ] **Step 6: コミット** — `feat(viewer): 設定の画面に「起動」の節を足す`

---

### Task 10: 組み立てと，起動の配線（Viewer）

**Files:**
- Modify: `src/YuukaDev.PlayLedger.Viewer/ViewerComposer.cs`，`App.xaml.cs`，`Settings/DisplaySectionViewModel.cs`，`Settings/DisplaySectionView.xaml.cs`
- Test: `tests/YuukaDev.PlayLedger.Viewer.Tests/ViewerComposerTests.cs`，`MainWindowTests.cs`，`DisplaySectionViewModelTests.cs`，`SettingsViewTests.cs`（足す・直す）

**Interfaces:**
- Consumes: Task 4 の `IRecorderSettingsStore`／`DatabaseRecorderSettingsStore`，Task 6 の節のキー，Task 7〜9 の節の裏側と窓口，`ViewerStartup.LoadText`，`ViewerArguments.Parse`（変えない）．
- Produces:

```csharp
// ViewerComposer の作り方（足す引数は，store のあと）
public ViewerComposer(
    ResourceDictionary resources, Action<Localizer> setCurrentText, IDayReportSource daySource, IDisplaySettingsStore store,
    IRecorderSettingsStore recorderStore, ISettingsDialogs dialogs, IRecorderControl? recorderControl, BroadFolderRoots roots,
    TimeProvider time, TimeZoneInfo zone, Localizer text, ThemeInfo theme);

// 作り直したあとに，フォーカスを戻す先
public enum DisplayFocus { None, Language, Theme }

// DisplaySectionViewModel
public DisplaySectionViewModel(IDisplaySettingsStore store, IAppearanceSwitcher switcher, Localizer text, DisplayFocus focus = DisplayFocus.None);
/// <summary>画面を読み込んだときに，フォーカスを入れる先．言語かテーマを替えて作り直した直後だけ，None 以外．</summary>
public DisplayFocus Focus { get; }
```

**組み立ての決まり**

1. 設定の画面の節は，上から，記録するもの（`RecordingKey`），エミュレータ（`EmulatorsKey`），起動（`StartupKey`），表示（`DisplayKey`）．名前は，Task 1 の `viewer.settings.section.*` と，いまある `viewer.settings.section.display`．最初に出す節は，記録するもの（設計書 5.2）．
2. `recorderControl` が null のとき（`--database` を付けた起動）は，起動の節を並べない（設計書 5.10）．
3. 言語やテーマを替えて作り直すときは，いまと同じく，選んでいる画面の位置，設定で見ている節（キー），日の画面の状態を引き継ぐ．節の裏側は，全部，新しく作る（書きかけの入力，種類を選ぶ前の行は，引き継がない）．
4. **フォーカスを戻す**: `ApplyLanguage` で作り直した表示の節には `DisplayFocus.Language` を，`ApplyTheme` では `DisplayFocus.Theme` を渡す．最初の組み立てでは `None`．`DisplaySectionView` は，読み込まれたとき（`Loaded`）に，`Focus` が `Language` なら言語を選ぶ部品へ，`Theme` なら，選ばれているテーマのボタンへ，フォーカスを入れる．`None` なら，何もしない．

**起動の配線（`App.xaml.cs`）**

5. **引数が正しくないとき**（ユーザーの決め）: 手順 3 で，`arguments.IsValid` が偽なら，ログに残し（いまのまま），いつものデータベースから文言を読み（`ViewerStartup.LoadText(AppPaths.DatabasePath, log.Write)`），`viewer.error.invalid_arguments` の文を，メッセージの窓で出して，`Shutdown(2)` で終わる．二重起動の確認も，ウィンドウも，作らない．終了コード 2 は，記録係の「引数が正しくない」と同じ値．
6. 手順 7 で，`ViewerComposer` に渡すものを足す:
   - `new DatabaseRecorderSettingsStore(databasePath, TimeProvider.System, log.Write)`（日の画面の読み元，表示の設定の保存先と，同じ `databasePath`）．
   - `new WindowsSettingsDialogs()`．
   - `--database` を付けていない起動だけ，`new WindowsRecorderControl(Path.Combine(AppContext.BaseDirectory, ViewerDefaults.RecorderExeName), new AutostartRegistrar(), log.Write)`．付けた起動では null．
   - `new BroadFolderRoots(...)`: `Environment.GetFolderPath` の `Windows`，`ProgramFiles`，`ProgramFilesX86`，`UserProfile`（空の文字が返ったら null）．
7. `App.xaml.cs` の手順は，テストでは通らない（`Application` は，1 つのプロセスに 1 つしか作れない）．書いたあと，読み直して，上のとおりになっていることを確かめる．

- [ ] **Step 1: 失敗するテストを書く**

`ViewerComposerTests.cs`（`Sta.Run` の中．代役は `FakeRecorderSettingsStore`，`FakeSettingsDialogs`，`FakeRecorderControl`．いまあるテストは，足した引数を渡す形に直す）:

- `Settings_HasTheFourSectionsInOrder`: 節のキーが `recording`，`emulators`，`startup`，`display` の順．名前が，日本語の「記録するもの」「エミュレータ」「起動」「表示」．最初に見せる節は `recording`．
- `Settings_WithoutTheRecorderControl_HasNoStartupSection`: `recorderControl` に null → 節は 3 つ（`startup` がない）．
- `ApplyLanguage_KeepsTheSectionBeingViewed`（Theory: `emulators`，`startup`，`display`）: その節を選んでから言語を替える → 作り直したあとも，同じキーの節を見ている．節の名前は，新しい言語．`ApplyTheme` でも同じ．
- `ApplyLanguage_RebuildsEverySectionViewModel`: 作り直したあとの 4 つの節の裏側が，どれも，前と別の実体．
- `ApplyLanguage_RebuiltDisplaySection_AsksForTheLanguageFocus`／`ApplyTheme_RebuiltDisplaySection_AsksForTheThemeFocus`／`Constructor_DisplaySection_AsksForNoFocus`．

`MainWindowTests.cs` か `ViewerComposerTests.cs`:

- `SettingsScreen_EverySection_BuildsUnderEveryTheme`（Theory: 4 つのテーマ）: 本物の `ViewerComposer` と `MainWindow` で，設定の画面を選び，4 つの節を順に選ぶ → どの節でも，その節の画面（`RecordingSectionView`，`EmulatorSectionView`，`StartupSectionView`，`DisplaySectionView`）が出て，並べ直しに例外が出ない．節を選ぶたびに，その節の裏側が 1 回読み直される（代役の回数で確かめる）．
- `SettingsScreen_Tick_ReachesOnlyTheSectionBeingViewed`: 記録するものの節を見ている間に，一定の間隔の知らせを起こす → 記録の設定は読み直されるが，起動の節の代役（`FakeRecorderControl`）は呼ばれない．
- `SettingsScreen_ComingBackFromTheDayScreen_ShowsTheSectionSeenBefore`: エミュレータの節を選んでから，ナビで「日」へ移り，「設定」へ戻る → エミュレータの節を見ている（設計書 5.2．画面を開いている間だけ覚える）．
- `DisplaySection_AfterChoosingALanguage_FocusesTheLanguageBox`: 設定の画面の表示の節で，言語を選ぶ（`ViewerComposerTests` の，設定の画面から言語を選ぶテストと同じ入れ方）→ 作り直したあとの画面で，言語を選ぶ部品が，ウィンドウのフォーカスの相手になっている（`FocusManager.GetFocusedElement(window)`）．テーマも同じ（選ばれているテーマのボタン）．**ウィンドウを表示しないテストでは，フォーカスが入らないことがある．確かめられなかったら，無理に通る形にせず，`Focus` の値を見るテストまでにして，報告に書く．**

- [ ] **Step 2: 失敗を確かめる** — `dotnet test --project tests/YuukaDev.PlayLedger.Viewer.Tests --filter-class "*ViewerComposerTests"`．Expected: コンパイルエラー．
- [ ] **Step 3: 実装する**（`ViewerComposer.cs`，`DisplaySectionViewModel.cs`，`DisplaySectionView.xaml.cs`，`App.xaml.cs`）．
- [ ] **Step 4: 通ることを確かめる** — `dotnet build PlayLedger.slnx -c Release`（警告 0）→ `dotnet test --solution PlayLedger.slnx -c Release --no-build`．Expected: 全部 PASS．そのあと，`Viewer.Tests` を続けて 10 回動かして，10 回とも通ることを確かめる（結果を報告に書く）．
- [ ] **Step 5: コミット** — `feat(viewer): 設定の画面に 4 つの節を並べ，引数が正しくないときは開かずに終える`

---

### Task 11: 文書と，全体の確認

**Files:**
- Modify: `README.md`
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

- 「主な機能」: 設定の画面で変えられるもの（監視フォルダ，除外フォルダ，除外する exe，エミュレータの登録，自動起動，言語，テーマ）を書く．「残りの節は，まだありません」を外す（残っているのは，ほかの 5 画面）．
- 設定の画面の使い方の節を足す（設計書 14 章）: 4 つの節でできること．変えた設定は，保存のボタンなしで，その場で保存され，動いている記録係に，数秒で効くこと．見つからないフォルダや exe には，その行に注意が出ること．広すぎる場所を監視フォルダにするときは，確認が出ること．
- `--apply-settings` の位置づけを直す（設計書 8 章）: 「設定の画面ができるまでの入れ方」ではなく，「画面にない設定（自作のエミュレータの種類）を入れる道」．画面から変えても，JSON で入れた自作の種類は消えないこと．
- 自動起動: 画面の「起動」の節からも，登録・解除できること（コマンドも残っている）．「記録を止めて終了」のあと，「記録を始める」で始められること．
- `--database` の節: 引数の書き方が正しくないときは，メッセージを出して，画面を開かずに終わること（「引数なしの起動と同じになります」を直す）．この引数を付けた起動では，「起動」の節が出ないこと．
- 個人のパスを書かない．例の場所は，作りもの（`D:\Games` など）にする．

- [ ] **Step 3: 順番表を直す**

計画 2 の「状態」: 区切り 2 の 2 本目（計画 2c．このファイルの名前）を実装したこと．issue #12．手で動かす確認が残っているなら，そう書く．

- [ ] **Step 4: コミット** — `docs: README と順番表を，設定の画面の 4 つの節がそろったあとの状態にする`

- [ ] **Step 5: 手で動かして確かめる**（依頼者が，ユーザーに断ってから行う．実装のエージェントは行わない．1 つずつ断る）

まず，確認用のファイルを指して起動する（本物の設定に触れない）: `YuukaDev.PlayLedger.Viewer.exe --database <一時フォルダの新しいファイル>`

- 設定の見出しが，記録するもの，エミュレータ，表示の 3 つ（起動は出ない）．開いたときは，記録するもの．
- 監視フォルダ，除外フォルダを足す・消す．見つからない場所を足すと，その行に注意が出る．ドライブの直下を選ぶと，確認が出る．
- 除外する exe を足す（Enter でも）・消す．空，同じもの，区切りを含むものは，理由が出て，入力が残る．「初期値に戻す」は，確認のあと，6 つに戻る．
- エミュレータの exe を足すと，種類を選ぶ前の行が出る．種類を選ぶと保存される．「やめる」「削除」．
- 入力欄に書きかけがある状態で，5 秒以上待っても，消えない．
- 4 つのテーマで，入力欄，スイッチ，選ぶ部品の一覧に，白い背景や青い選択が出ない．キーボードの Tab で，フォーカスの枠が見える．
- 表示の節で，キーボードで言語を替えても，フォーカスが言語の部品に残る．
- 閉じて，確認用のファイルに，設定が入っている（`sqlite3 -readonly`）．
- つづりを間違えた引数（`--databse x`）で起動すると，メッセージが出て，画面が開かない．

そのあと，本物で（記録係を，この計画の版に入れ替えてから．入れ替えは，ユーザーに断ってから．ゲームが動いていないときに）:

- 監視フォルダを画面から足して，その下の exe を起こすと，記録される．除外に足すと，記録されなくなる．どちらも，記録係を起動し直さずに効く．
- 自動起動を切る・入れると，タスクスケジューラのタスクが消える・出る（`schtasks /Query /TN "PlayLedger Recorder"`）．最後は，入れた状態に戻す．
- トレイの「記録を止めて終了」のあと，起動の節が「止まっています」になり，「記録を始める」で始まる．
- 画面を開いたまま，`--apply-settings` で設定を入れると，5 秒ほどで画面に出る．そのあと画面から足しても，JSON で入れた自作の種類が残っている．

---

## 実装のときに変えたこと

計画の手順のうち，実装のときに変えた所と，足した所．計画の本文は，書いたときのまま残してある．実際の形は，コードと，ここを正とする．

### 計画の手順を変えた所

1. **Task 7（変えるときの順番と，知らせ）**: 計画の決まり 3 は，「`IsBusy` を戻す → 結果で分ける（保存できたら，読み直す）」としていた．実装は，保存のあとの読み直しが終わるまで，`IsBusy` を立てたままにする（読み直しの間に，次の変更を受け付けない）．保存のあとの読み直しは，別の読み込みが動いていても飛ばさず，古い読み込みの結果は出さない．知らせは，種類を分けて持つ: 保存できなかった知らせは，5 秒ごとの読み直しでは消えない（次の変更を始めたときに消える）．読めなかった知らせは，次に読めたときに消える．理由: 計画のままだと，保存できなかった知らせが，最長 5 秒で消えて，読む間がない．
2. **Task 7（入力欄の Enter）**: 入力欄の Enter は，`KeyBinding` ではなく，入力欄のキーの受け口（`KeyDown`）で受け，日本語入力が処理していない，素の Enter（修飾キーなし）のときだけ足す．理由: `KeyBinding` は，日本語入力で変換を確定する Enter にも照合されて，変換を確定しただけで「追加」が走る（実際に動かして確かめた）．
3. **Task 7〜9（保存している間，部品を押せなくする）**: 決まりは残したまま，フォーカスを戻す仕組み（`Settings/FocusRestorer.cs`．新しいファイル）を足した．押せなくなるときに，入れ物の中でフォーカスを持っていた部品を覚え，押せるように戻ったら，その部品へ戻す．戻すのは，そのときのフォーカスの持ち主が，なし・入れ物の中・入れ物の祖先，のときだけ（保存の間に，利用者が別の所へ移っていたら，引き戻さない）．理由: フォーカスのある部品が押せなくなると，キーボードのフォーカスが外れて，入力欄に打って Enter，を続けて行えなかった．4 つの節の画面すべてに付けてある．
4. **Task 8（読み直しと，行）**: 計画は，「読んだ中身が，いま出しているものと同じなら，一覧を入れ替えない」としていた．エミュレータの節は，さらに，中身が替わったときも，行の実体を使い回す（読んだ登録と，いまの行を，exe の場所で対応づけて，中身だけを通知つきで替える．一覧を出し直すのは，行の増減・並べ替えのときだけ）．理由: 種類を選んで保存できたあと，行の部品が作り直されて，フォーカスが戻らなかった．
5. **Task 8（共通の土台）**: 記録の設定を読む・保存する・知らせる流れを，2 つの節（記録するもの，エミュレータ）が使う土台（`Settings/RecorderSettingsSectionViewModel.cs`．新しいファイル）へ切り出した．継承にした理由と，代わりの案は，そのクラスの説明にある．起動の節は，記録の設定の入口を使わないので，この土台を使わない．
6. **Task 9（自動起動の調べ）**: 窓口の `IsAutostartInstalled()` の戻り値を，`bool` から `bool?` に変えた．調べられなかった（`schtasks` を起こせない，時間切れ）ときは null で，裏側は，スイッチを前の向きのままにして，節の上に「設定を読めませんでした」と出す．登録・解除も，`schtasks` を起こせない場合（`Win32Exception`）を，失敗として受ける．理由: 計画の窓口の決まりに，調べの失敗が抜けていて，起動の節を開いただけで，画面が「予期しない例外」で終わる道があった．
7. **Task 10（作り直したあとのフォーカス）**: `DisplaySectionViewModel.Focus` は，画面が 1 回受け取ると `None` に戻る．理由: 戻さないと，別の節から「表示」へ戻るたびに，言語を選ぶ部品がフォーカスを取り，次の ↓ キーで言語が替わる．

### 計画に足した所

- **Task 3**: 「書き込みロックを取ってから読む」順番を固定するテスト（別の接続がロックを持っている間に呼ぶ）．
- **Task 4**: 変更（`edit`）の中で起きた例外は，「保存できなかった」にせず，そのまま外へ出す（`DatabaseRecorderSettingsStore.TryUpdate`）．テストの代役（`FakeRecorderSettingsStore`）は，本物と同じく，読むたびに新しい一覧を返す．代役そのもののテスト（`FakeRecorderSettingsStoreTests`）．
- **Task 7**: 入口が例外を投げる道のテスト．テストの補助の共有（`BindingErrorWatch.cs`，`SettingsTestData.cs`）．
- **Task 10**: 言語やテーマを替えたあと，見ている節の読み直しが，ちょうど 1 回であることを数えるテスト．
- **文書**: `docs/examples/recorder-settings.example.json` の冒頭の説明も，設定ファイルの位置づけに合わせて直した．

### ブランチ全体の確認のあとに直した所

ブランチ全体の確認（土台と画面の 2 つに分けて行った）のあと，まとめて直した．

1. **ドライブの直下の監視フォルダ**（`Core/Detection/PathNormalizer.cs`．この計画より前からあったコード）: そろえた形の `X:` を，もう一度絶対パスに直すと，そのドライブの作業フォルダになり，監視の範囲が，記録係の作業フォルダの下だけになっていた．`X:` は，ドライブの直下として解く．理由: この計画で，画面から，ドライブの直下を監視フォルダに足せるようになった．記録係の作業フォルダは，自動起動では `C:\Windows\System32`，画面の「記録を始める」では exe のフォルダなので，`C:\` を監視フォルダにすると，記録されなかった．
2. **同じ場所かの比べ**: `PathNormalizer.IsSamePlace` の 1 か所にまとめた（`RecorderSettingsEditor` と `BroadFolders` にあった，同じ式を消した）．動きは同じ．
3. **データベースがないときの保存**（`DatabaseRecorderSettingsStore.TryUpdate`）: ファイルがないときだけ，開く前に，既定の設定へ変更を当ててみて，当たらなければ，開かずに「保存しなかった」を返す．理由: 空の入力のまま「追加」を押すだけで，フォルダとファイルができていた（設計書 4.3，5.10 の「保存のときに作る」と違う）．変更を当てる関数は，このとき 2 回呼ばれる．
4. **自動起動の登録の失敗**（`WindowsRecorderControl.TryInstallAutostart`）: `schtasks` に渡す一時ファイルを書けないとき（`IOException`，`UnauthorizedAccessException`）も，失敗として受ける．理由: 受けていなかったので，画面が「予期しない例外」で終わる道があった．この道を通すテストは，ない（一時フォルダの差し替えも，本物の `schtasks` も，テストから使わないため）．
5. **エミュレータの種類の欄**（`Settings/ClosedChoiceGuard.cs`．新しいファイル）: 一覧を閉じているときは，選びを替えない．矢印キー，Home，End，PageUp，PageDown は，一覧を開くだけ．文字キーと，マウスのホイールでは，替わらない（ホイールは，画面のスクロールへ渡す）．決まるのは，開いた一覧で，Enter かクリックで選んだとき．理由: WPF の選ぶ部品は，閉じたままでも，矢印キー・文字キー・ホイールで選びが替わり，そのたびに保存されていた（種類を選ぶ前の行は，↓ 1 回で，先頭の種類として登録された）．表示の節の言語の欄には，付けていない（いままでどおり，閉じたまま ↓ で替わる）．
6. **表示の節の知らせ**（`DisplaySectionViewModel`）: 「保存できませんでした」は，次の操作を始めたときに消す（ほかの節と同じ決まり）．処理中の印は，通知先が例外を投げても戻る．
7. **作り直したあとのフォーカス**（`ViewerComposer`）: 言語やテーマを替えて画面を作り直すとき，表示の節を見ていたときだけ，フォーカスの頼みを渡す．理由: 保存している間に，別の節や画面へ移ると，あとで表示の節を開いたとき，言語を選ぶ部品が，フォーカスを取っていた．
8. **「記録を始める」**（`StartupSectionViewModel.ShowsStartRecorder`）: 処理中も，出したままにする（押せなくするだけ）．理由: スイッチを押して，自動起動の登録・解除が終わるまでの間，ボタンが消えて，行の高さが変わっていた．
9. **Tab の止まり所**: 4 つの節の画面と，設定の枠の，部品を入れるだけの入れ物（`ItemsControl`，`ContentControl`）が，Tab で止まらないようにした．
10. **そのほか**: パターンを足せなかった理由を，パターンの行を消す・初期値に戻す操作を始めたときに消す．同じ注意を，1 つの行に 2 回出さない．`PrimaryButton` の，押している間の文字色を守るテスト．古い動きを説明したままのコメントとテスト名．

### 確認で挙がって，直していない所

- 行を消したあと，キーボードのフォーカスの行き先がない（押した「削除」のボタンが消えるため．次の操作は，Tab でやり直しになる）．
- 設定の見出しに，キーボードのフォーカスの枠が出ない（選ばれた見出しの色で，場所は分かる）．
- 入力欄の右クリックのメニュー（切り取り・コピー・貼り付け）が，Windows の既定の色のまま．
- 「処理中は押せなくして，フォーカスを戻す」定義が，4 つの節の画面に，同じ形で並ぶ．同じ場所かを比べる関数も，エミュレータの節の裏側（`EmulatorSectionViewModel`）に，別に 1 つある．
- 種類を選ぶ前の行の exe が，ほかの入口（設定ファイルの取り込み）で先に登録されていたとき，その行の種類を選ぶと，知らせは出ずに，選びが空へ戻る（次の読み直しで，登録済みの行に替わる）．
- 枠の右の中身の入れ物（`MainWindow.xaml`）と，日の画面の一覧の入れ物が，Tab の止まり所の形のまま（実際に止まるかは，確かめていない）．
- 保存している間に，その前に始めた読み込みの結果が届くと，登録済みのエミュレータの種類が，一瞬，前の種類に戻って見える（表示だけ．保存される値は正しい）．
- 手で書いた設定の `X:`（区切りなし）は，ドライブの直下として効くが，検査は「絶対パスではない」の注意を出す．
- エミュレータの種類の欄は，開いた一覧でも，文字キーで，その文字の種類へ飛べない（文字キーで選びが替わらないようにしたため）．

