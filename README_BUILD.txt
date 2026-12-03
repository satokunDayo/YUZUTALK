YUZU-TALK — ユズ先輩のありがたい推薦

大学の機械学習授業のFinal Projectとして制作した、教育・学習目的の非商用作品です。

起動：
YUZUTALK.exeを実行してください。初回はローカルLLMの読み込みに時間がかかります。
exeだけを取り出さず、_Dataフォルダ、UnityPlayer.dll、LocalAIなどを同じ構成で残してください。

LLMを省いたZIPの場合：
Qwen3-4B-Instruct-2507のQ4_K_M GGUFを別途取得し、次の名前で配置します。
LocalAI/llm/models/Qwen_Qwen3-4B-Instruct-2507-Q4_K_M.gguf
取得したファイル名が違う場合は、上記の名前へ揃えてください。
配布元：https://huggingface.co/bartowski/Qwen3-4B-Instruct-2507-GGUF

推薦モデル：
MusicBrainz由来の750組から学習した32次元AutoEncoderを使用しています。
好きなアーティストを入力し、「好き」「好みじゃない」「知らない」「追加する」で操作します。
アーティスト情報を実行中にMusicBrainzから収集する構成ではありません。

ライセンス：
LICENSE：自作ソースコードのMITライセンス。
DATA_LICENSE.md：音楽データ・学習モデル・評価図のCC BY-NC-SA 3.0と出典。
THIRD_PARTY_NOTICES.md・licenses/：Qwen、llama.cppなどの表記。
データ・モデルを含むアプリ全体を、MITによって商用利用可能にしたものではありません。

公開ソースと実行版ZIPは別の配布物です。起動確認はWindows上で行ってください。
