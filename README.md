# YUZU-TALK — ユズ先輩のありがたい推薦

好きなアーティストを入力すると、ロック好きの先輩「佐伯ユズ」が次に聴くべきアーティストを紹介するUnity製の音楽推薦プロトタイプです。
 AutoEncoderを用いてアーティスト情報の特徴量を学習し、類似アーティスト検索を実現しました。さらに、ローカル環境で動作するLLMを組み合わせることで、推薦結果をキャラクターとの会話形式で提示します。

## ロック好きの先輩「佐伯ユズ」

音楽の話になると止まらないロック好きの先輩です。

ユーザーの好みから勝手な人物像を組み立てては揶揄い、妙な例え話を始めます。おすすめの紹介中にも脱線しがちですが、紹介する音楽への愛情だけは本物です。

少し面倒くさくて、少し失礼で、かなり偏っています。それでも思わず話を聞いてしまうような、音楽好きの先輩を目指して設計しました。


![YUZU-TALKの推薦画面](docs/images/screenshot.png)

## 目的

ロック好きの先輩「佐伯ユズ」との掛け合いを楽しみながら、自分の好みに合う未知のアーティストと出会える体験を目指して制作しました。

大学のFinal Projectで学習・評価したAutoEncoderを推薦に利用し、ローカルLLMによるキャラクター表現と組み合わせています。**Final Projectでは Deep Learning 手法のみ使用可能という条件のもとで推薦モデルを設計・評価しており、その経験を本作に応用しています。** 推薦・記憶・進行をC#で管理し、LLMが台詞を生成する構成を通して、ゲーム内でキャラクターAIを扱うための設計を検証しています。

**今後は、本作で得た知見をUnity製のロシア語学習アプリや、ローカルLLMを用いたゲームの開発へつなげる計画です。**

## デモ動画

https://youtu.be/5DDgjnfnb3A

実際の推薦フローやユズとの会話の様子はこちらから確認できます。

##  **大学の機械学習授業の最終課題（Final Project）として制作した、教育・学習目的の非商用作品です。**
MusicBrainz由来の750組でAutoEncoderを新規学習・評価し、EncoderをONNX形式でUnityへ組み込んでいます。
Windows実行版ZIPのダウンロードリンクは、アップロード後に追加します。

## ダウンロード・実行方法（Windows版）

配布するWindows実行版ZIPには、アプリ本体、学習済みAutoEncoder・音楽カタログ、llama.cpp Vulkan版ランタイムを同梱します。**Qwenのモデルファイル（GGUF）は含めていないため、別途ダウンロードが必要です。**

### 動作環境

- Windows 64bit
- Vulkan対応GPUを使用する構成です。
- Unity EditorやPythonのインストールは不要です。

### 起動手順

1.  GitHub Releases から Windows 実行版 ZIP をダウンロードし、フォルダ全体を解凍します。 
※ GitHub の「Code → Download ZIP」で取得できるものは実装閲覧用のソースコードです。
2. [Qwenモデルの配布ページ](https://huggingface.co/bartowski/Qwen_Qwen3-4B-Instruct-2507-GGUF/tree/main)で、**`Qwen_Qwen3-4B-Instruct-2507-Q4_K_M.gguf`（Q4_K_M、約2.5GB）**をダウンロードします。
3.  取得したファイルを、解凍先の `LocalAI/llm/models/` に配置します。`models` フォルダがなければ作成してください。


```text
YUZUTALK/
├─ YUZUTALK.exe
├─ YUZUTALK_Data/
├─ UnityPlayer.dll
└─ LocalAI/
   ├─ llm/
   │  ├─ models/
   │  │  └─ Qwen_Qwen3-4B-Instruct-2507-Q4_K_M.gguf  ← ここへ配置
   │  └─ runtime-vulkan/  ← ZIPに同梱
   └─ persona/           ← ZIPに同梱
```

4. `YUZUTALK.exe` を起動し、モデルの読み込みと準備が完了するまで待ちます。llama.cppサーバーはアプリが自動起動します。

ZIP内のほかのファイルやDLLも、そのまま残してください。初回起動・返答の速度は動作環境によって変わります。

## 処理の流れ

```text
自分で選定した約300組＋追加のアーティスト候補
  → MusicBrainzのアーティスト情報・ジャンル投票を取得
  → 本人照合とMBIDによる重複除去
  → ジャンル投票の正規化・訓練データからの語彙作成
  → AutoEncoderの学習
  → 32次元のアーティスト埋め込み
  → Unity内でのコサイン類似度による候補検索
  → 好み一覧・推薦候補・persona・返答ルールをLLMへ渡す
  → ユズの台詞と選択肢を表示
```

アーティスト情報を使う外部APIへのアクセスは、データセット作成時に行います。
アプリの実行時は、同梱したカタログとEncoderを使ってUnity内で候補を選び、同じPC内のllama.cppへ台詞生成を依頼します。
LLMに推薦順位や好みの記録を直接決めさせる構成にはしていません。

## データセットとモデル

自分で選定した303組を出発点に、AIで挙げた候補などを追加し、表記重複を除いた414候補を用意しました。
MusicBrainz APIへのアクセスは毎秒1リクエスト以下とし、実装では通常2秒間隔で照合・取得を繰り返します。
途中結果を保存して再開できるようにし、同名候補は国・活動内容を確認してMBIDを確定します。

- MBIDで重複を除き、正のジャンル投票がないものや、本人を特定できない候補は学習データへ混ぜません。
- 確認できたジャンルと地域を手掛かりにMusicBrainzから候補を広げ、重複しない750組を確保しました。未確認の名前で件数を埋めていません。
- スラブ圏のロックを多めに選ぶ方針です。国・地域情報や明示的な地域ジャンルを選定の目安とし、民族の判定はしません。
- 正のジャンル投票数を各アーティストの最大値で正規化します。欠損値をLLMの推測で補いません。
- 構造は`V → 512 → 256 → 32 → 256 → 512 → V`。`V`は訓練部分で確定する語彙数です。
- 損失関数は`BCEWithLogitsLoss`。訓練・検証・テストを分離し、検証指標で重みを選んでからテストを評価します。
- EncoderをONNXへ書き出し、カタログと組み合わせてUnityから利用します。

採用モデルは32次元・学習率0.0006です。750組を訓練525・検証112・テスト113に分割し、訓練部分から208タグの語彙を作成しました。

| 評価対象                     | Precision@5 | Recall@5 |   F1@5 |
| ---------------------------- | ----------: | -------: | -----: |
| 検証：AutoEncoder            |      0.4946 |   0.7276 | 0.5180 |
| テスト：頻出タグベースライン |      0.2212 |   0.3820 | 0.2466 |
| テスト：AutoEncoder          |      0.4867 |   0.7566 | 0.5244 |

比較実験の64次元・学習率0.001は検証F1@5が0.5118でした。この一回の比較では32次元版を採用しました。
学習率と次元数を同時に変えているため、それぞれの効果を分離した比較ではありません。
詳細は[採用モデルのレポート](docs/model-evaluation/report.md)を参照してください。

![テストのタグ復元指標](docs/model-evaluation/comparison.png)
![学習曲線](docs/model-evaluation/loss.png)
![タグ復元の具体例](docs/model-evaluation/examples.png)
評価するのは観測ジャンルの復元性能であり、推薦への満足度やLLMの会話品質とは区別します。

### 評価レポート

- [採用モデルの学習レポート](docs/model-evaluation/report.md)
- [AutoEncoderとPCAの比較レポート](docs/model-evaluation/YUZUTALK_AE_vs_CPA_Report.pdf)

## アプリの実装

- 入力したアーティスト名と別名をカタログへ照合する。
- 好きな直近最大10組とのコサイン類似度を等しい重みで平均し、候補を選ぶ。
- 上位候補の範囲で、ユズの地域・ジャンルの好みを提示順に反映する。
- 「好き」「好みじゃない」「知らない」「追加する」で操作する。
- 好み・推薦履歴と、直近の会話をローカルに記録する。
- 3種類の表情とGB風の4色UIでキャラクターを表現する。

選択肢はユーザーの意思と対象アーティストを明確に記録するために採用しました。
短期会話の保持は直近25往復です。現在のLLM入力はpersona・返答ルール・好み一覧・候補で、保存した会話全文を常に読み戻す仕組みではありません。
台詞には口調の揺れ、繰り返し、入力の取り違えが残るため、キャラクター表現は調整中です。

## 主なコード

```text
Assets/CharacterChat/Runtime/  推薦・照合・記憶・LLM接続・表示のC#
Assets/CharacterChat/UI/    UXML・USS
LocalAI/persona/           人格と返答ルール
Training/train.py          学習ループ
Training/model.py          AutoEncoderとタグベクトル処理
Training/training_support.py  分割・評価・保存
```

[ArtistRecommender.cs](Assets/CharacterChat/Runtime/ArtistRecommender.cs)がモデル推論と候補選定、
[ChatConnection.cs](Assets/CharacterChat/Runtime/ChatConnection.cs)が各処理の接続、
[RecommendationFlow.cs](Assets/CharacterChat/Runtime/RecommendationFlow.cs)がLLMへ渡すメッセージを扱います。

このリポジトリは実装閲覧用です。主要コードの抜粋を掲載し、Unityプロジェクト一式を再現する構成にはしていません。
実行用ZIPと、GitHubが自動生成するソースZIPは別の配布物です。
Unityプロジェクト直下をGitのルートにしていますが、公開対象はコード・UI定義・現在のプロンプト・学習コードの抜粋・評価資料に限定しています。
モデル・カタログ・画像素材・シーン・Unity設定・LLMランタイム・記憶ファイルは公開ソースに含めません。
`Training/`の3ファイルは実装閲覧用の抜粋で、学習用データ・設定・描画補助・依存環境一式は同梱していません。
実行版の案内は[README_BUILD.txt](README_BUILD.txt)を参照してください。

## 使用技術

Unity 6 / C# / UI Toolkit / PyTorch / ONNX / Unity Inference Engine / Qwen3-4B-Instruct-2507 Q4_K_M / llama.cpp Vulkan版。
Qwenは事前学習済みモデルを使用しており、Qwen自体の再学習は行っていません。

## 制作と生成AIの利用

企画・キャラクター設定・操作仕様の設計を行い、ChatGPT/Codexをペアプログラマーとして活用しながら実装・デバッグ・レビューを進めました。
キャラクターデザインは自作のキャラクター設定をもとに検討し、Days AIをラフ作成や方向性の整理に活用しました。その後、自身でドット絵を制作しています。

また、制作効率化のために独自の画像変換ツールを開発し、作成した画像をGame Boy風の4色パレットへ自動変換する処理を実装しました。

## 出典と利用条件

音楽データの取得先は[MusicBrainz](https://musicbrainz.org/)です。
アーティスト名・MBIDなどの基本情報と、ジャンルの関連付け・投票数ではライセンスが異なります。
ジャンル対応と投票数は[CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/)の条件で扱い、出典、取得日、正規化などの変更を記録します。
公開する派生データ・埋め込み・学習済みモデル・評価図にも同ライセンスを適用する方針です。
[MusicBrainzのデータ区分](https://musicbrainz.org/doc/MusicBrainz_Database)を参照してください。

このデータ用ライセンスを、独立したアプリコードや画像・Qwen・Unityパッケージへ一括適用するものではありません。
自作C#・PythonコードとUXML・USSには[MITライセンス](LICENSE)を適用します。
対象は`Assets/CharacterChat/Runtime/*.cs`、`Assets/CharacterChat/UI/`のUXML・USS、`Training/*.py`です。
音楽データ・カタログ・学習モデル・評価図はMITの対象に含めず、[DATA_LICENSE.md](DATA_LICENSE.md)のCC BY-NC-SA 3.0で提供します。
ペルソナ・キャラクター画像なども、このソースコード向けMIT許諾の対象外です。
第三者製品の表記は[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)を参照してください。
[Qwen](https://huggingface.co/Qwen/Qwen3-4B-Instruct-2507)、[量子化版](https://huggingface.co/bartowski/Qwen_Qwen3-4B-Instruct-2507-GGUF)、
[llama.cpp](https://github.com/ggml-org/llama.cpp)などは、それぞれの利用条件に従います。

## ライセンスについて

### 本プロジェクトの学習データには、MusicBrainz のメタデータを利用しています。
### 本作品は非商用の学生ポートフォリオとして制作しており、機械学習モデルでの利用についてライセンス管理者へ直接問い合わせを行い、非商用利用の範囲で問題ない旨の回答を得ています。
### また、Creative Commons による AI 学習データ利用ガイドラインを参考にし、本プロジェクトの学習済みモデルおよび生成結果についても NonCommercial-ShareAlike の考え方に従って取り扱っています。

## License Note

### The training data is based on MusicBrainz metadata.
### For this non-commercial student portfolio project, license compatibility was confirmed through direct inquiry to the license administrators. The project follows Creative Commons guidance regarding AI training and treats the model and outputs under NonCommercial-ShareAlike terms.



## プロジェクト名について

本プロジェクト名「YUZU-TALK」は、案内役キャラクター「佐伯ユズ」と、
『プリンセスコネクト！』のコンテンツ「CNCT@LK」から着想を得て命名しました。

本プロジェクトは個人学習目的で制作したオリジナル作品であり、
特定の作品・サービス・ファンプロジェクトとの関係はありません。
