# VoiceEngine-DotNet

[English](README.md) · [リリース](https://github.com/takago/VoiceEngine-DotNet/releases) · [MIT License](LICENSE)

**AIとのリアルタイム音声対話をC#アプリケーションに組み込むためのライブラリと，それを活用したアプリ群（VE Apps）です．**

- Realtime APIによる音声・テキスト対話，割り込み，関数呼び出し．
- Pure C#のAEC（音響エコー除去），近端VAD，同時発話検出，音声調整・波形監視．
- .NET，Unity，StereoKit，Android，デスクトップでの利用．
- 独立した音声合成APIによるMP3/WAV再生，音声通訳，外国語会話練習．

音声認識・LLM・音声合成は接続先サーバが担当します．主な接続対象は [OpenAI-Compat-Gateway](https://github.com/takago/OpenAI-Compat-Gateway) です．サーバ，モデル，APIキーは含みません．

## VE Apps

VEはVoiceEngineの略です．アプリは独立して利用できます．

| アプリ | 用途 | ビルド・利用 |
|---|---|---|
| VE App. Tester | PCでの対話・音声処理の実験 | `make run` |
| VE App. Chat | Androidでの音声対話・Markdown表示 | `make apk` |
| VE App. BasicChat | Androidでの最小構成サンプル | `make basic-apk` |
| VE App. KonnyakuTalk | Androidでの日英双方向通訳 | [導入・設定](docs/KONNYAKUTALK.ja.md) |
| VE App. LanguageTrainer | AndroidでのAI外国語会話練習（任意の個別評価・終了時の総合評価・文字なしリスニング） | [導入・設定](docs/LANGUAGE_TRAINER.ja.md) |

LanguageTrainerではAIが質問を始め，回答に困ったときはヒントや新しい話題を提供します．言語レベル，回答待ち時間，Reasoning effortを設定できます．

## リポジトリ構成

- `apps/VEApp.*` — 実行可能なアプリ．フォルダ名とプロジェクト名を統一．
- `shared/VoiceEngine.Conversation*` — アプリ間の共通ソース（コンパイル時にリンクし，独立パッケージにはしない）．
- `src/`・`adapters/` — 再利用可能なライブラリとプラットフォームアダプター．
- `tests/`・`tools/`・`mk/`・`docs/` — 試験，ビルドツール，資料．

アセンブリ名，Android ID，設定ファイル，makeターゲットは維持します．v0.4.0ではC#名前空間とUChat型名を変更しました．[API移行手順](docs/API-MIGRATION-v040.md)を参照してください．詳細は [構成と移行](docs/REPOSITORY_LAYOUT.ja.md) を参照してください．

## すぐに試す

Linux（Debian/Ubuntu系）でTesterを起動：

```bash
sudo apt install git make python3 curl libportaudio2
git clone --branch v0.4.0 https://github.com/takago/VoiceEngine-DotNet.git
cd VoiceEngine-DotNet
make setup
make run
```

`make setup` はMicrosoft公式SDKを `~/.dotnet` に導入します．Testerの接続設定でRealtime URL，モデル，APIキーを指定し，最初は `halfDuplex` で会話を確認してください．既存の `~/Downloads/MotionAI-settings.json` 等は `make prepare` で取り込めます（既存ローカル設定を上書きしません）．AEC調整は [AECの設計](docs/AEC.ja.md) と [API利用例](docs/QUICKSTART.ja.md) を参照してください．

Androidは.NET Android workloadと既存の `~/Android/Sdk`・`~/Android/jdk` が必要です．USBデバッグとマイク権限を許可してください．APKはローカルでビルドします．

```bash
make android-prepare
make trainer-apk
make install-trainer-apk
```

ほかのアプリは表のビルドターゲットと対応する `install-...` を利用します．Chatは `make install-apk`，BasicChatは `make install-basic-apk` です．既存の `practice-*` ターゲットも利用できます．詳しくは各アプリのガイドを参照してください．

## VoiceEngine Libraries

| ライブラリ／アダプター | 役割 | 配布 |
|---|---|---|
| `VoiceEngine.Core` | Realtime通信，音声処理，AEC・VAD | NuGet / Unity同梱 / ソース |
| `VoiceEngine.Speech` | TTS HTTP，MP3/WAVデコード，音量補正 | ソース |
| `VoiceEngine.Desktop` | PortAudioによるPC音声入出力 | ソース |
| `VoiceEngine.Android` | Android音声入出力・標準AEC | ソース |
| `VoiceEngine.StereoKit` | StereoKit統合 | NuGet / ソース |
| Unityアダプター | Unity統合（`VoiceEngine.Runtime`） | UPM |

NuGetはGitHub Release配布で，NuGet.orgには公開していません．Speechは独立したNuGet/UPMを配布していません．

### .NETへの組み込み

[API利用例](docs/QUICKSTART.ja.md#net-nuget) にパッケージ取得・参照コマンドがあります．AECだけならネットワークや音声デバイスなしで使用できます．

```csharp
using VoiceEngine.Core.Audio;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var mic = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[mic.Length];
aec.Process(reference, mic, output);
```

実際には10 msごとに時刻の揃った再生参照履歴を渡します．音声対話の組み込みは `RealtimeEngine` と各アダプターを利用してください．

### Unityへの組み込み

Package Manager → Add package from git URL：

```text
https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.4.0
```

[最小MonoBehaviour・設定例](docs/QUICKSTART.ja.md#unity) · [StereoKit](docs/QUICKSTART.ja.md#stereokit)．VoiceEngineを同梱した旧MotionAI UPMと同時に導入しないでください．

## 詳細資料・開発

[API利用例](docs/QUICKSTART.ja.md) · [Realtime](docs/UCHAT.md) · [AEC](docs/AEC.ja.md) · [Android Chat](docs/CHAT-MARKDOWN-DEV.ja.md) · [技術ノート](TECHNICAL_NOTES.md) · [変更履歴](CHANGELOG.md)

```bash
make audit build test stereokit
make pack unity-pack verify-dist
```

全二重・ダブルトーク，TTSストリーミングは試験的です．Androidでは端末標準AECを使用し，Pure C# AECは組み込んでいません．LanguageTrainerの通常応答・読み上げは半二重です．実機・音響環境・接続先によって動作が異なります．Unity Editor，Quest/IL2CPP，Windows，OpenAI直接接続の検証は別途必要です．APIキー・録音・端末設定は公開しないでください．
