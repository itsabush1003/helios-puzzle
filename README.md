# Puzzle of Helios

[![CI](https://github.com/itsabush1003/helios-puzzle/actions/workflows/ci.yml/badge.svg)](https://github.com/itsabush1003/helios-puzzle/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)
[![C#](https://img.shields.io/badge/C%23-239120?style=flat&logo=cs&logoColor=white)](https://dotnet.microsoft.com/ja-jp/languages/csharp)
[![Unity](https://img.shields.io/badge/Unity-FFFFFF?style=flat&logo=unity&logoColor=black)](https://unity.com)

> ギリシャ神話と現実の物理現象をベースにした太陽モチーフのシンプルな一人用パズルゲーム

![デモのスクリーンショットやGIF](docs/images/demo.gif)

## 概要

太陽活動の一環である黒点の変動をコントロールし、そこで生まれる爆発的なエネルギーを使って迫りくる敵を撃墜するゲーム

### なぜ作ったのか（モチベーション）

- 近年のパズルゲーム（特に３マッチ系）は基本ルールが同一でガワだけ変えたものが多い印象
- 新しいシステムと、マッチ系パズルである理由を突き詰めた作品を作りたかった
- Unityの習熟度の向上と表明の為

## 主な機能

- **画面をスワイプで状況を把握**: 画面上の何もないところをスワイプで周囲を見渡すことができ、画面上の太陽をスワイプすることでブロックの配置を確認することができる
- **ブロックを長押し->スワイプで操作**: 操作したいブロックが決まったら、そのブロックと同じ行又は列にあるブロックを長押し、すると白くハイライトされるので、上下又は左右どちらかにスワイプすることでブロックを移動させられる
- **ブロックを揃えて敵を攻撃**: 黒い黒点ブロックが４つ以上繋がったら、エネルギーが濃縮され、ブロックの揃った位置からレーザとなって外宇宙に放出されるので、これを敵に当てると倒すことができる

## 技術スタック

| カテゴリ | 技術 |
|:--|:--|
| フロントエンド | Unity 6.3 |
| CI/CD | GitHub Actions |
| テスト | Unity Test Framework |

## アーキテクチャ

```
[プレイヤー] -> [Controller]
               /         \
            [Model] <-> [View]
```

## はじめ方

### 前提条件

- Unity >= 6000.3.0
- Fast Mobile Sun == 1.0
  - 要事前ダウンロード（[リンク](https://assetstore.unity.com/packages/vfx/fast-mobile-sun-176779#description)） 

### セットアップ

```bash
# リポジトリをクローン
git clone https://github.com/itsabush1003/helios-puzzle.git
cd helios-puzzle

# Assetの準備をしてTitleSceneを開く
unity -projectPath HeliosHarmaElaseos -executeMethod SetupAutomation.Run
```

プレイボタンでゲームを始めることができる

### テストの実行

```bash
# 単体テスト
unity -runTests -projectPath HeliosHarmaElaseos -batchmode -testPlatform EditMode

# 画面テスト
unity -runTests -projectPath HeliosHarmaElaseos -batchmode -testPlatform PlayMode
```

## デモ

**ライブデモ**: 準備中

| 機能 | スクリーンショット |
|:--|:--|
| タイトル画面 | ![title](docs/images/title.png) |
| 操作画面 | ![start](docs/images/start.png) |
| ブロックを選択 | ![select](docs/images/select.png) |
| レーザを発射 | ![laser](docs/images/laser.png) |

## ライセンス

このプロジェクトは [MIT License](LICENSE) の下で公開されています。

## 謝辞

本プロジェクトでは下記のアセットを活用させていただいております。

- [Fast Mobile Sun](https://assetstore.unity.com/packages/vfx/fast-mobile-sun-176779#description)

この場を借りて御礼申し上げます。