# PlayLedger

[![CI](https://github.com/yuuka-dev/PlayLedger/actions/workflows/ci.yml/badge.svg)](https://github.com/yuuka-dev/PlayLedger/actions/workflows/ci.yml)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)
[![.NET](https://img.shields.io/badge/.NET-11-512BD4.svg)](https://dotnet.microsoft.com/)

> **一言で説明**: Windows で遊んだゲームの時間を自動で記録し，1 日・週・月・年の単位で見返すためのアプリです．

スクリーンショットは画面ができてから追加します．

## 概要

Steam のゲーム，指定したフォルダに置いたゲーム，エミュレータで動かしたゲームを，常駐する記録係が自動で記録します．記録はこの PC の中（SQLite）だけに保存します．

### なぜ作ったのか

- Steam の外で遊んだゲーム（フォルダに置いただけのゲーム，エミュレータ）も同じ場所で見返したい．
- エミュレータは「エミュレータを何時間使ったか」ではなく「どのゲームを何時間遊んだか」で残したい．
- 年の途中でも，その年にどの時期に何を遊んでいたかを見たい．

## 主な機能

開発中です．いま使えるのは，記録係と，「日」の画面，「設定」の画面の一部（表示）です．進み具合は [実装の順番](docs/superpowers/plans/2026-12-22-playledger-roadmap.md) を見てください．

- 記録係: 常駐して，ゲームを遊んだ時間を自動で記録します．Steam のゲームは，設定なしで記録されます．フォルダに置いたゲームと，エミュレータで動かしたゲームは，設定を入れると記録されます．
- 「日」の画面: 選んだ日の合計，ゲームごとの時間と割合，0〜24 時の帯（遊んだ時間帯），セッション（1 回の起動）ごとの開始・終了の時刻を見られます．「◀」「▶」「今日」で日を移ります．今日を見ている間は，5 秒ごとに読み直します．
- 「設定」の画面: いまあるのは「表示」の節だけです．表示言語（5 つ）とテーマ（ダーク，白，メンヘラピンク，地雷系）を選べます．選んだその場で，画面の文言と色が替わります．言語は，動いている記録係のトレイにも，次の周期（5 秒以内）で伝わります．

残りの画面（週・月，カレンダー，年間ハイライト，ゲームの詳細，ゲーム）と，設定の残りの節（記録するもの，エミュレータ，起動）は，まだありません．

## 技術スタック

| カテゴリ | 技術 |
|---|---|
| 言語・実行環境 | C# / .NET 11 |
| 画面 | WPF |
| 常駐 | Windows Forms（トレイアイコンのみ），タスクスケジューラ |
| 保存 | SQLite（Microsoft.Data.Sqlite） |
| テスト | xUnit v3，coverlet |

## アーキテクチャ

3 つの部品（共通ライブラリ・記録係・画面）に分かれます．記録係と画面は SQLite のファイルだけを介してつながります．

詳細は [設計書](docs/superpowers/specs/2026-12-22-playledger-design.md) を参照してください．

## はじめ方

### 前提条件

- Windows 11
- .NET SDK 11.0 以降
- Visual Studio で開く場合は，MSBuild 18.11 以降を含む版（2026 年 12 月時点では Visual Studio 2026 Insiders）．それより古い版で開くと `MSB4236: 指定された SDK 'Microsoft.NET.Sdk' は見つかりませんでした` と出ます．

### セットアップ

```
git clone https://github.com/yuuka-dev/PlayLedger.git
cd PlayLedger
dotnet build PlayLedger.slnx -c Release
```

### 記録係を動かす

記録係は，ビルドの出力先（`bin`）からではなく，決まった場所へ置いてから動かします．ビルドの出力先の exe を自動起動に登録すると，`dotnet clean` などで exe が消えたときに，記録が黙って止まります．

画面も，記録係と同じ置き場所へ出します．画面と記録係は，同じフォルダに置き，同じ版にそろえてください（共通ライブラリの DLL を共有するためです）．

コマンドプロンプト（cmd）での書き方です．1 行目が記録係，2 行目が画面です．

```
dotnet publish src/YuukaDev.PlayLedger.Recorder -c Release -r win-x64 --self-contained false -o "%LOCALAPPDATA%\Programs\PlayLedger"
dotnet publish src/YuukaDev.PlayLedger.Viewer -c Release -r win-x64 --self-contained false -o "%LOCALAPPDATA%\Programs\PlayLedger"
```

置き場所（`-o` のあと）の書き方は，使うシェルで変わります．ほかのフォルダでも構いません．

| シェル | 置き場所の書き方 |
|---|---|
| コマンドプロンプト | `"%LOCALAPPDATA%\Programs\PlayLedger"` |
| PowerShell | `"$env:LOCALAPPDATA\Programs\PlayLedger"` |
| Git Bash | `"$LOCALAPPDATA/Programs/PlayLedger"` |

コマンドプロンプト以外で `%LOCALAPPDATA%` と書くと，その名前のフォルダがいまの場所（リポジトリの中）に作られます．

置いた先の `YuukaDev.PlayLedger.Recorder.exe` を使います．ウィンドウはなく，トレイにアイコンが出ます．

| やりたいこと | コマンド |
|---|---|
| 記録を始める | `YuukaDev.PlayLedger.Recorder.exe` |
| Windows の起動時に自動で始め，落ちても 1 分以内に戻す | `YuukaDev.PlayLedger.Recorder.exe --install-autostart` |
| 自動起動をやめる | `YuukaDev.PlayLedger.Recorder.exe --uninstall-autostart` |
| 監視フォルダやエミュレータを設定する | `YuukaDev.PlayLedger.Recorder.exe --apply-settings <設定ファイル>` |

- Steam のゲームは，設定なしで記録されます．
- 記録は `%LOCALAPPDATA%\PlayLedger\playledger.db`，ログは `%LOCALAPPDATA%\PlayLedger\logs` にあります．
- 自動起動は管理者権限なしで登録できます．登録の確認は `schtasks /Query /TN "PlayLedger Recorder"` です．
- トレイのメニューの「記録を止めて終了」を選ぶと，次にログオンするまで記録を止めます．
- 記録できない状態が約 1 分続くと，トレイのアイコンが警告に変わり，通知が出ます．トレイのメニューの「ログのフォルダを開く」から原因を確かめてください．直れば，自動で記録に戻ります．

#### 設定ファイル

- 書き方は [設定の例](docs/examples/recorder-settings.example.json) を見てください．例をリポジトリの外（たとえば `%LOCALAPPDATA%\PlayLedger\recorder-settings.json`）へコピーしてから書き換えます．自分のフォルダの場所が入るので，リポジトリの中には置きません．
- 動いている記録係は，次の周期（5 秒以内）で新しい設定を読みます．
- 設定を入れたときに「注意」が出たら，その項目は書いたとおりには記録されません（エミュレータの種類の打ち間違い，`ExePath` と `KindId` の片方しか書いていない項目，見つからないフォルダや exe など）．
- 項目名（`WatchFolders` など）を打ち間違えたときと，同じ項目名を 2 回書いたときは，設定を入れずに止まります．いまの設定は変わりません．
- 監視フォルダのすぐ下のフォルダ 1 つが，1 本のゲームになります．シリーズをまとめたフォルダ（中に，ゲームごとのフォルダが並んでいる）は，そのフォルダも監視フォルダに足してください．足さないと，中のゲームがすべて 1 本にまとまります．記録が溜まったあとで分けることはできないので，記録を始める前に確かめてください．

#### 記録係を入れ替える（新しい版にする）

1. 画面を開いていれば，先に閉じます．そのあと，トレイのメニューの「記録を止めて終了」で記録係を止めます（動いている間は，exe と DLL を上書きできません）．ゲームが動いていないときに行うのが確実です（動いているときに入れ替えても記録は壊れませんが，記録係が止まっている間は，遊びを見ていません）．
2. 上の `dotnet publish` を，記録係と画面の両方について，もう一度実行します（2 つを同じ版にそろえるため）．
3. `YuukaDev.PlayLedger.Recorder.exe` を引数なしで起動します（手で起動すると，止めた状態が解けます）．

### 画面を開く

記録係のトレイのメニューの「画面を開く」を選びます．記録係は，自分と同じフォルダにある `YuukaDev.PlayLedger.Viewer.exe` を起動します．

- 2 回選んでも，画面は 1 つです（2 つ目は，開いている画面を前に出して終わります）．
- 画面は，記録（ゲームとセッション）を変えません．設定の画面で選んだ表示言語とテーマだけを，データベースの設定に保存します（データベースがなければ，保存のときに作ります）．
- 開いたままのセッション（終了がまだ記録されていないもの）のうち，「最後に確認した時刻」が 90 秒以内のものは，記録中として，帯をいままで伸ばし，終了の欄に「→ いま」と出します．
- 「最後に確認した時刻」が 90 秒より古いもの（記録係が止まっているか，確認が途切れている状態）は，その時刻で止めて，「→ 最後に確認 12:34:56」のように出します．
- 画面のログは，記録係のログと同じフォルダ（`%LOCALAPPDATA%\PlayLedger\logs`）に，`viewer-yyyyMMdd.log` の名前で書きます．

確認用に，いつものデータベースの代わりに，指したファイルを読ませることもできます．

| やりたいこと | コマンド |
|---|---|
| 確認用のデータベースを読む | `YuukaDev.PlayLedger.Viewer.exe --database <ファイル>` |

本物の記録に触れずに，確認用のデータを画面で見るためのものです．この引数を付けた起動は，いつもの画面と並べて開けます．

- この引数を付けた起動で，設定の画面から言語やテーマを選ぶと，指したファイルの設定が変わります（ファイルがなければ，作られます）．いつものデータベースと，動いている記録係には届きません．
- 引数の書き方が正しくないとき（値がない，値が空，名前のつづり違い）は，ログに残して，引数なしの起動と同じになります（いつものデータベースを開きます）．

### テスト/カバレッジ

```
dotnet test --solution PlayLedger.slnx -c Release
```

共通ライブラリ（Core）は行カバレッジ 80% 以上を保ちます．

```
dotnet test --project tests/YuukaDev.PlayLedger.Core.Tests --coverlet --coverlet-include "[YuukaDev.PlayLedger.Core]*" --coverlet-threshold 80 --coverlet-threshold-type line
```

## デモ

画面ができてから追加します．

## ライセンス

[GPL-3.0](LICENSE)
