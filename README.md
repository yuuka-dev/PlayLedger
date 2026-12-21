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
