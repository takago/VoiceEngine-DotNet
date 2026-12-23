# VoiceEngine-DotNet

> v0.2.3 開発版：Unityマイク収録とPCMフレームキューの既存APIを公開する．MotionAI v0.9.14は独立UPMを参照する．従来の同梱型MotionAI UPM（v0.9.13以前）とは併用しない．DSP・既定値は変更しない．

[English](README.md)

クライアント側で音響エコー除去を行う，UI非依存のPure C#リアルタイム音声対話エンジン．MotionAI-DotNet v0.9.12から分離した．CoreはMotionAI・VRM・Unity・StereoKitに依存しない．

- 24kHz PCM，リサンプリング，AEC，遅延追跡，VAD，DTD，入力ゲイン，先読み，送信保護．
- OpenAI互換Realtime API（OpenAI-Compat-Gatewayを主な統合対象とする）．
- 利用者のTTS APIを使う明示的な音声自動調整，プロファイル管理，明示的に有効化する60秒音声診断，回帰テスト．
- Unity・StereoKitの音声入出力アダプター，Avalonia Tester，Android版Chat・Basic Chat．会話用音声素材は同梱しない．一般的な環境雑音除去は未実装．

## ビルド・利用方法

Microsoft公式のユーザローカルSDK `~/.dotnet/dotnet` を使用する（未導入なら `make setup`）．

```sh
make audit build test stereokit
make pack           # ローカルNuGet
make unity-pack     # 独立Unity UPMとtgz
make verify-dist    # 配布物の監査とNuGet利用側の実行テスト
```

[API利用例](docs/QUICKSTART.ja.md)，[AEC](docs/AEC.ja.md)，[Realtime API](docs/UCHAT.md)を参照．`settings.example.json` は単体用UChatSettingsの例，`audio-setup-tts.example.json` は自動調整用TTS設定の例である．APIキーや録音データはGitに登録しない．

Unityでは `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.2.3` または生成した `dist/Unity/package.json` またはtgzをPackage Managerからインストールする．**VoiceEngine同梱版のMotionAI UPMと単体UPMを同時に入れないこと．** MotionAI v0.9.14以降では独立UPMを使う．StereoKitではNuGetまたはProjectReferenceを使う．初回分離ではC#名前空間を変更せず，アセンブリ・パッケージ名のみVoiceEngineとする．

## v0.2.2 プレリリース

Android版VoiceEngine Chatを改良した．ストリーミングMarkdown，外部画像・音声リンク，4種類のテーマ，IME対応，手動操作優先のスクロール，履歴クリア，通知音，カラー絵文字に対応する．Basic Chatとの共通処理でテキストの二重表示を修正した．[Chatの詳細](docs/CHAT-MARKDOWN-DEV.ja.md)と[技術ノート](TECHNICAL_NOTES.md)を参照．

Android版は `make apk` / `make basic-apk` でビルドし，`make install-apk` / `make install-basic-apk` で端末へ導入する．Avalonia Testerは `make run` で起動できる．Coreの演算式と既定値は変更していない．全二重・ダブルトークは試験的であり，独立UPMのUnity Editor，Quest/IL2CPP，Windows，OpenAI直接接続は別途検証が必要．SVGとアプリ内音楽再生は未対応．画像取得時の証明書例外はオリジン単位の明示許可であり，正しい証明書の利用を推奨する．

v0.2.2ではChatのUI責務分離，履歴・設定の共通化，外部メディア処理の独立，画像・絵文字のライフサイクル管理，不要な再描画の抑制を行った．CoreのDSP・既定値・アプリID・通信仕様は維持する．

開発時のChat内部構成とメディア設定については[Chatの詳細](docs/CHAT-MARKDOWN-DEV.ja.md)を参照．Android workloadなしで `make test-chat-media` による回帰検査が可能．

ライセンス：MIT（[LICENSE](LICENSE)）．
