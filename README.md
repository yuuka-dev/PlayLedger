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

開発中です．現在は記録の土台（データの保存，ゲームの判定，記録係）を作っています．進み具合は [実装の順番](docs/superpowers/plans/2026-12-22-playledger-roadmap.md) を見てください．

## 技術スタック

| カテゴリ | 技術 |
|---|---|
| 言語・実行環境 | C# / .NET 11 |
| 画面 | WPF（予定） |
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

### 記録係を動かす（画面ができるまでの手順）

記録係は，ビルドの出力先（`bin`）からではなく，決まった場所へ置いてから動かします．ビルドの出力先の exe を自動起動に登録すると，`dotnet clean` などで exe が消えたときに，記録が黙って止まります．

コマンドプロンプト（cmd）での書き方です．

```
dotnet publish src/YuukaDev.PlayLedger.Recorder -c Release -r win-x64 --self-contained false -o "%LOCALAPPDATA%\Programs\PlayLedger"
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

1. トレイのメニューの「記録を止めて終了」で止めます（動いている間は，exe を上書きできません）．
2. 上の `dotnet publish` をもう一度実行します．
3. `YuukaDev.PlayLedger.Recorder.exe` を引数なしで起動します（手で起動すると，止めた状態が解けます）．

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
