# LanguagePractice 0.1.0（Android・開発プレリリース）

VoiceEngine-DotNetを利用する独立した外国語会話練習サンプルです．KonnyakuTalkとは別のアプリとしてインストールでき，対面通訳はKonnyakuTalkで行います．

## ビルド・設定

```bash
make android-prepare
make practice-test
make practice-apk
make install-practice-apk
make practice-settings
make practice-tts-settings
```

`practice-settings` は `~/Downloads/MotionAI-settings.json`，`practice-tts-settings` は `~/Downloads/interpreter-tts.json` を新しいアプリの非公開領域に転送します．TTS設定の書式は [KonnyakuTalk](KONNYAKUTALK.ja.md) と同じです．日英の音声形式・転送方式は個別指定でき，既定は通常・MP3です．既存アプリの非公開設定・APIキーは自動コピーしません．上の転送コマンドは新しいアプリだけを停止・更新します．端末のUSBデバッグとdebug APKが必要です．設定画面から手動設定することもできます．

設定の「会話練習」で練習言語（日本語・英語），レベル（初級・標準・上級），会話場面と相手の役割，任意の改善案を指定します．会話用LLMのHTTPS URL（`/v1/chat/completions` まで），公開モデル名，APIキーを設定します．「リアルタイム通信の接続先を使用」はURLとキーをコピーしますが，モデル名は別途入力してください．AI対話試験，Realtime接続・翻訳試験，日英TTS試聴を行い，設定を保存します．会話画面に戻って開始し，話しかけてください．

## 動作

- Realtimeの接続先で音声を認識し，原文と翻訳を取得します．独立した音声認識APIの設定は不要です．会話用LLMへ原文と直近16発話を送り，練習言語での返答，翻訳，任意の改善案をJSONで受け取ります．AIの返答だけを読み上げます．
- 全画面の会話履歴に自分とAIを表示します．カードの翻訳・再生・削除，左右／マージ／個別の表示切替を利用できます．日本語・英語の履歴はメモリ内で分離し，各最大24発話です．
- AI応答待ち・読み上げ中の音声入力は破棄する半二重方式です．読み上げ終了後に話してください．マイク停止操作は通信送信・保留を停止しますが，端末内の音声取得自体は継続します．
- 会話用LLM，Realtime，TTSはそれぞれ対応するAPI・モデルが必要です．会話内容は設定先に送られます．TLS検証無効化は信頼できる開発環境に限ります．APIキーはアプリ非公開領域に保存されますが暗号化保管ではありません．

Android ID: `jp.takago.voiceengine.languagepractice`．KonnyakuTalkのID・設定は変更しません．共通の履歴・入力保留処理は `apps/VoiceEngine.ConversationShared`，音声デコード・音量補正は `src/VoiceEngine.Speech` にあります．アプリ固有UIと会話LLM処理は独立しています．自動試験AI，読み上げ速度調整，AIからの会話開始は未実装です．Android実機での動作確認が必要です．

開発者向け：[共通処理の構成と回帰試験](CONVERSATION_SHARED.ja.md)．
