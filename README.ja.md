# VoiceEngine-DotNet

[English](README.md)

MotionAI-DotNet v0.9.12から分離したPure C#の音声処理・Realtime APIライブラリ．v0.1.0のローカル開発候補であり，分離後の実行検証は必要．

- PCM変換，リサンプリング，AEC，遅延追跡，VAD，DTD，ゲイン，先読み，送信制御．
- 現行の音声自動調整，プロファイル管理，明示的に有効化する60秒音声診断．TTSは利用者のOpenAI互換APIを使用するため，音声素材は同梱しない．
- CoreはVRM・MotionAI・Unity・StereoKitに依存しない．StereoKitは別プロジェクト．Unityは初回分離では音声入出力のソースをMotionAIのUPM生成時に組み込む．
- 初回分離では従来のC#名前空間（`MotionAI.DotNet` / `MotionAI.DotNet.UChat`）を残し，数値処理やAPI名の変更を同時に行わない．旧互換処理を復活させるものではない．

## ビルドと回帰テスト

Microsoft公式のユーザローカルSDK（`~/.dotnet/dotnet`）を利用する．未導入なら `make setup`．

```sh
make audit
make build
make test
make stereokit
```

`make test` はモーション・VRM・マイク・TTS・Gatewayを必要としない．`make pack` はローカルNuGet生成のみ．[AECの設定](docs/AEC.ja.md)と[Realtime API](docs/UCHAT.md)を参照．`settings.example.json` はUChatSettings単体の例であり，MotionAIの外側の設定構造は含まない．自動調整を行う場合は `audio-setup-tts.example.json` を `audio-setup-tts.json` として利用者の設定を記入する．APIキーや録音データはGitへ登録しない．

## 今後の開発

独立したUnity UPM・音声対話サンプル，LLM/TTSによる試験データ生成，仮想音響環境CLI，Avalonia Tester，自律学習は次段階で開発する．ダブルトーク・全二重は試験的機能である．Quest・IL2CPP・直接OpenAI接続は別途検証が必要．今回は演算式・閾値・自動調整方式を変更しない．

ライセンス：MIT（[LICENSE](LICENSE)）．
