# VoiceEngine-DotNet

[English](README.md)

クライアント側で音響エコー除去を行う，UI非依存のPure C#リアルタイム音声対話エンジン．MotionAI-DotNet v0.9.12から分離した．CoreはMotionAI・VRM・Unity・StereoKitに依存しない．

- 24kHz PCM，リサンプリング，AEC，遅延追跡，VAD，DTD，入力ゲイン，先読み，送信保護．
- OpenAI互換Realtime API（OpenAI-Compat-Gatewayを主な統合対象とする）．
- 利用者のTTS APIを使う明示的な音声自動調整，プロファイル管理，明示的に有効化する60秒音声診断，回帰テスト．
- Unity・StereoKitの音声入出力アダプター．専用UIや音声素材の同梱なし．一般的な環境雑音除去は未実装．

## ビルド・利用方法

Microsoft公式のユーザローカルSDK `~/.dotnet/dotnet` を使用する（未導入なら `make setup`）．

```sh
make audit build test stereokit
make pack           # ローカルNuGet
make unity-pack     # 独立Unity UPMとtgz
make verify-dist    # 配布物の監査とNuGet利用側の実行テスト
```

[API利用例](docs/QUICKSTART.ja.md)，[AEC](docs/AEC.ja.md)，[Realtime API](docs/UCHAT.md)を参照．`settings.example.json` は単体用UChatSettingsの例，`audio-setup-tts.example.json` は自動調整用TTS設定の例である．APIキーや録音データはGitに登録しない．

Unityでは `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.2.0` または生成した `dist/Unity/package.json` またはtgzをPackage Managerからインストールする．**VoiceEngine同梱版のMotionAI UPMと単体UPMを同時に入れないこと．** MotionAIでは従来の同梱版を使う．StereoKitではNuGetまたはProjectReferenceを使う．初回分離ではC#名前空間を変更せず，アセンブリ・パッケージ名のみVoiceEngineとする．

## 開発状況

v0.1.0プレリリース．Phase 2の回帰・配布検証とMotionAIのLinux上のUnity・StereoKit実機動作を確認済み．独立UPMのUnityコンパイル，IL2CPP・Quest，他OS，OpenAI直接接続は別途検証する．全二重・ダブルトークは試験的である．演算式と既定値は変更しない．Avalonia Tester，自動試験，自動最適化，自律学習は今後の開発対象とする．

ライセンス：MIT（[LICENSE](LICENSE)）．

## v0.2.0 プレリリース

[Tester・Android Chatの導入と検証](docs/TESTER-DEV2.ja.md)を参照してください．Basic Chatは動作確認済みdev1の構成を引き継ぎます．新しいChatのUIとdev2のビルドは要検証です．[技術ノート](TECHNICAL_NOTES.md)も参照してください．
