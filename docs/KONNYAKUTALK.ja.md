# KonnyakuTalk 0.1.0（開発プレリリース）

スマートフォン1台を向かい合う二人の間に置いて使う日英双方向音声通訳アプリ．VoiceEngine-DotNetの独立Androidアプリで，ChatとBasic Chatは置き換えません．

## 導入

```bash
make setup
make prepare
make android-prepare
make konnyaku-test
make konnyaku-apk
make install-konnyaku-apk
make konnyaku-settings
cp -n interpreter-tts.example.json ~/Downloads/interpreter-tts.json
chmod 600 ~/Downloads/interpreter-tts.json
# URL，model，voice，apiKey を実環境に合わせて編集
make konnyaku-tts-settings
```

既存の `~/Downloads/MotionAI-settings.json` を使います．`audio-setup-tts.json` はTester向けであり，通訳用のTTS設定は別の `interpreter-tts.json` です．設定を転送するとアプリが停止します．再起動してください．既存previewからの更新時にはApplicationIdを維持するので，同じ署名でインストールすれば設定が残ります．再転送は設定を置き換えたい場合だけ実行します．`interpreter-*` の旧makeターゲットも利用できます．

## 使い方

下部の設定アイコンで接続を確認し，診断アイコンで日本語・英語TTS，STT，Realtimeを個別に試してください．開始ボタンで通訳を開始します．最新カードは明るく表示し，本文タップで原文と訳文を切り替えます．再生・コピー操作も利用できます．各言語の音量はパネル上で0〜200%調整します．音声区切りの既定は800ms，しきい値0.45です．変更は次回接続時に反映されます．

## サーバと音声

Realtimeの音声入力・テキスト出力とSTT自動言語判定が必要です．Gatewayの公開モデルおよびAPIキーに権限を設定し，通訳用プロファイルではサーバ側ツールを無効にすることを推奨します．TTSはHTTPSの `/v1/audio/speech` を使用します．Irodori（ja）とKokoro（en）のmodel/voiceは公開名に合わせます．通常はMP3要求，MP3とPCM16 WAVに対応します．ストリーミングはIrodori SSEまたはKokoro 24kHzモノラルPCM16 WAVのみで，対応しない場合はOFFにしてください．

Android標準AECが利用できる端末を推奨します．再生中の発話保留は既定OFFで，ONは試験的です．保留は最大20秒であり，無音を含む入力が破棄される場合があります．保留・破棄時間は診断画面で確認できます．VADによる保留区間の選別や完全な同時通訳は未実装です．

証明書検証は通常ONとし，無効化は信頼できる開発環境のみに限定してください．APIキーは端末の非公開領域に保存されますが暗号化保管ではありません．

## 依存関係

- VoiceEngine.Core / VoiceEngine.Android（MIT）
- Avalonia / Avalonia.Android / Avalonia.Themes.Fluent 11.3.20（MIT）
- NLayer 3.1.1（MIT，MP3デコード）
- Noto Sans CJK JP Regular/Bold（SIL OFL 1.1）．ビルド時に公式 notofonts/noto-cjk の main/Sans からライセンスとともに取得します．取得ファイルはGit管理外です．フォントの固定リビジョン化は今後の課題です．

Coreへの新しい外部依存はありません．Androidアプリの間接依存ライセンスは配布APKを公開する前に別途確認してください．本リリースはAPKを添付しません．
