# VE App. LanguageTrainer 0.2.0（Android）

AIの質問に答えながら外国語の会話を練習する独立アプリです．旧LanguagePracticeの上位版で，Android IDと既存設定を維持しています．対面通訳には [VE App. KonnyakuTalk](KONNYAKUTALK.ja.md) を利用してください．

## 1．導入

```bash
make android-prepare
make trainer-test
make trainer-apk
make install-trainer-apk
```

初回の接続先設定を取り込む場合だけ，次を実行します．既存設定を引き続き使う場合は不要です．

```bash
make trainer-settings
make trainer-tts-settings
```

それぞれ `~/Downloads/MotionAI-settings.json` と `~/Downloads/interpreter-tts.json` を転送します．既存の `practice-*` ターゲットも引き続き利用できます．

## 2．設定

| 設定 | 内容 |
|---|---|
| 練習する言語 | 英語・日本語 |
| 言語レベル | 初級・標準・上級（手動） |
| 会話場面・相手の役割 | 日常会話，旅行，研究発表など |
| 表現の改善案 | 任意の添削表示（読み上げない） |
| AIから会話を開始 | 既定ON，無効化可能 |
| 無言時にAIから話しかける | 既定ON，無効化可能 |
| 回答待ち時間 | 5〜60秒，既定15秒 |
| Reasoning effort | auto（省略），none，low，medium，high |

会話用LLMはHTTPSの `/v1/chat/completions` までのURL，モデル名，APIキーを設定します．Realtime接続先からURLとキーをコピーできますが，モデル名は別途入力します．Reasoning effortは会話用LLMの設定です．Gateway Realtime側の推論強度は管理画面のプロファイルで設定します．非対応のLLMではautoを使用してください．

Realtime接続・翻訳試験，AI対話試験，日英TTS試聴を行い，設定を保存します．音声合成の既定はMP3で，既存の明示的なWAV・ストリーミング指定も維持します．

## 3．会話練習

開始するとAIが最初の質問を生成します．ユーザが先に話せばそちらを優先します．回答後はAIが練習レベルに応じた短い質問を続けます．無言が続くとヒント・質問の言い換え，簡単な回答例，新しい話題の順に最大3回まで支援します．実際の回答を受けると回数はリセットされます．

会話支援の生成中はマイクを受け付け，ユーザの発話を検出すれば自動質問を破棄します．通常応答の生成・音声合成・読み上げ中は従来どおり半二重です．マイク停止・処理中・設定画面では無言タイマーを進めません．

カードの翻訳・再生・削除と左右／マージ／個別表示を利用できます．履歴は言語ごとにメモリ内で管理し，直近16発話を会話用LLMへ送ります．AIの返答だけを読み上げます．

## 4．制限と互換性

- Android ID `jp.takago.voiceengine.languagepractice`，設定ファイル `practice-options.json`，内部プロジェクト名を維持します．同じ署名鍵なら既存APKを更新できます．
- 自動発話はサーバVADと端末のPCM活動を保守的に検査します．騒音や小さな声，通信遅延によっては支援を見送る場合や競合する場合があります．実機で確認してください．
- マイク停止は送信・保留を止めますが，端末内の音声取得自体は継続します．自動生成のキャンセルはバックエンドでの計算停止を保証しません．
- APIキーはアプリ非公開領域に保存しますが暗号化保管ではありません．TLS検証無効化は信頼できる開発環境に限ります．会話は設定先サーバへ送信されます．

[共通処理の構成](CONVERSATION_SHARED.ja.md) · [技術ノート](../TECHNICAL_NOTES.md)
