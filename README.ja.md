# VoiceEngine-DotNet

[English](README.md) | [Release v0.3.1](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.3.1) | [MIT License](LICENSE)

**C#アプリケーションにAIとのリアルタイム音声対話を組み込むためのライブラリです．**

マイク入力とAIの応答音声をRealtime APIで双方向にストリーミングします．Pure C#の音響エコー除去（AEC）により，スピーカーを使った会話や，AIの発話中の割り込みを支援します．キャラクター，VRM，UIには依存しません．

## 何ができるか

- 音声・テキストによるAIとの対話，応答の中断，関数呼び出し．
- 24kHzモノラル音声処理，AEC，近端VAD，同時発話検出（DTD），冒頭復元，送信保護．
- デバイス別の音声自動調整・プロファイル管理，4波形の監視，診断録音・再現試験．
- Unity・StereoKitへの組み込み，デスクトップでの動作確認，Android用チャットアプリ，日英双方向通訳アプリKonnyakuTalk，外国語会話練習サンプルLanguagePractice．

VoiceEngineはクライアント側の音声処理と通信を担当します．音声認識・LLMは接続先サーバが担当します．通訳・会話練習では独立した音声合成APIも使用します．OpenAI-Compat-Gatewayが主な接続対象です．サーバやモデルは同梱しません．

## すぐに使う

| やりたいこと | 利用するもの | 導入方法 |
|---|---|---|
| PCで音声対話を試す | Avalonia Tester | [下記の起動手順](#desktop) |
| Unityアプリに組み込む | Unity UPM | [UPMの導入と最小コード](#unity) |
| StereoKitアプリに組み込む | VoiceEngine.StereoKit | [API利用例](docs/QUICKSTART.ja.md#stereokit) |
| .NETアプリに組み込む | VoiceEngine.Core | [NuGetとAPI利用例](#dotnet) |
| Androidで会話する | Chat / Basic Chat | [Androidの起動手順](#android) |
| 日英の対面通訳 | KonnyakuTalk | [導入・診断手順](docs/KONNYAKUTALK.ja.md) |
| 外国語の会話練習 | LanguagePractice | [導入・設定](docs/LANGUAGE_PRACTICE.ja.md) |

<a id="desktop"></a>

### 1. PCで試す（Linux）

.NET 10 SDK，Git，make，Python 3，PortAudioを使用します．Debian/Ubuntu系Linuxでは次のように起動できます．

```bash
sudo apt install git make python3 curl libportaudio2
git clone --branch v0.3.1 https://github.com/takago/VoiceEngine-DotNet.git
cd VoiceEngine-DotNet
make setup
make run
```

`make setup` はMicrosoft公式SDKを `~/.dotnet` に導入します．Testerの「接続・パラメータ」にRealtime URL，モデル，APIキー，必要なら音声名を入力し，入力・出力デバイスを選んで「会話に接続」を押します．初回は音声モードを `halfDuplex` にすると，AEC未調整でも会話を試せます．

設定をファイルで与える場合は [settings.example.json](settings.example.json) を `settings.json` にコピーして編集します．既存の `~/Downloads/MotionAI-settings.json` と `audio-setup-tts.json` を使う場合は，起動前に `make prepare` を実行できます（既存ファイルは上書きしません）．

スピーカーでの割り込みを試す場合は `aecFullDuplex` を選び，[audio-setup-tts.example.json](audio-setup-tts.example.json) を `audio-setup-tts.json` にコピーしてTTS接続先を設定します．会話を切断した状態で「音声調整」→「音声自動調整」を行い，画面の指示に従います．測定結果を確認して採用し，必要なら音声調整を終了して再接続してください．未調整時は半二重保護が働きます．

<a id="unity"></a>

### 2. Unityに組み込む

Unity 6000以降の Package Manager → **Add package from git URL** に以下を入力します．

```text
https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.3.1
```

[Release](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.3.1) の `jp.takago.voiceengine-0.3.1.tgz` を **Add package from tarball** で追加することもできます．

専用の `AudioSource` を用意し，`UChatEngine` と `UnityUChatAudio` を生成します．

```csharp
using MotionAI.DotNet.UChat;
using MotionAI;

// cfg: UChatSettings，audioSource: 専用AudioSource
var chat = new UChatEngine(cfg);
var audio = new UnityUChatAudio(chat, audioSource);
await audio.StartAsync(cancellationToken);
await chat.ConnectAsync();
// Update() で audio.Tick()，終了時に audio.Dispose(); chat.Dispose();
```

[そのまま配置できる最小MonoBehaviourと設定手順](docs/QUICKSTART.ja.md#unity)を参照してください．MotionAI v0.9.13以前などVoiceEngine同梱版のUPMとは同時に導入しないでください．

<a id="dotnet"></a>

### 3. .NETに組み込む

[Release v0.3.1](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.3.1) の `VoiceEngine.Core.0.3.1.nupkg` を利用します．StereoKitでは `VoiceEngine.StereoKit.0.3.1.nupkg` も使用します．NuGet.orgへの公開は行っていません．[取得・参照のコマンド](docs/QUICKSTART.ja.md#net-nuget)を参照してください．

AECだけを利用する場合（マイク・ネット接続不要の最小動作例）：

```csharp
using MotionAI.DotNet;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var mic = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[mic.Length];
aec.Process(reference, mic, output);
```

実際には10msごとにマイク入力と時刻の揃った再生参照履歴を渡します．Realtime通信には `UChatEngine`，デバイスとの接続には各アダプターまたは `UChatAudioProcessor` を利用します．[API利用例](docs/QUICKSTART.ja.md)に接続・再生・終了・音声調整の方法があります．

<a id="android"></a>

### 4. Androidで使う

Markdown対応のChatと，最小構成のBasic Chatを用意しています．.NET Android workload，Android SDK/JDKを準備し，ソースのルートで実行します．

```bash
make setup
make android-prepare
make apk
make install-apk
```

Basic Chatは `make basic-apk` と `make install-basic-apk` を使用します．既定のSDK/JDKは `~/Android/Sdk` と `~/Android/jdk` です．必要なら `ANDROID_SDK` / `JAVA_SDK` を指定してください．USBデバッグを許可した端末に導入し，アプリの設定画面でRealtime接続先を設定してマイク権限を許可します．APKはReleaseに添付していません．[Androidの詳細](docs/CHAT-MARKDOWN-DEV.ja.md)．

### 5. KonnyakuTalk（Android・試験版）

スマートフォン1台による日英双方向通訳．Realtime APIの音声入力・テキスト出力と，日英それぞれに設定可能な音声合成APIを利用します（既定はMP3）．

```bash
make android-prepare
make konnyaku-apk
make install-konnyaku-apk
make konnyaku-settings
# ~/Downloads/interpreter-tts.json を設定してから実行
make konnyaku-tts-settings
```

詳しくは[KonnyakuTalkの導入・診断](docs/KONNYAKUTALK.ja.md)を参照してください．TTSストリーミングと再生中の音声入力保留は試験的で，既定ではOFFです．

### 6. LanguagePractice（Android・会話練習サンプル）

```bash
make practice-apk
make install-practice-apk
make practice-settings
make practice-tts-settings
```

KonnyakuTalkとは別にインストールできます．会話用LLM・練習言語・レベル・役割をアプリの設定で指定してください．[導入・設定](docs/LANGUAGE_PRACTICE.ja.md)


## 音声処理の構成と対応状況

```mermaid
flowchart LR
  M[マイク] --> A[AEC・VAD・送信保護]
  A --> R[Realtimeクライアント]
  R <--> S[Realtimeサーバ]
  R --> P[音声再生]
  P -. 再生参照 .-> A
```

| 実行環境 | 音声デバイス | エコー除去 |
|---|---|---|
| Core | ホストが供給 | Pure C# AEC（netstandard2.1 / net10.0） |
| Avalonia Tester | PortAudio | Pure C# AEC |
| Unity / StereoKit | 各エンジンの音声API | Pure C# AEC |
| Android Chat / Basic Chat / KonnyakuTalk / LanguagePractice | Android AudioRecord / AudioTrack | Android標準AEC（利用可能な端末），または半二重・生の全二重 |

v0.3.1は開発プレリリースです．全二重・ダブルトークは試験的で，実機や音響環境によって性能が異なります．AndroidにはPure C# AECを組み込んでいません．Unity Editor単体，Quest/IL2CPP，Windows，OpenAI直接接続の動作検証は未完了です．汎用の環境雑音除去も未実装です．

## 開発者向け資料

[API利用例](docs/QUICKSTART.ja.md) · [AECの設計](docs/AEC.ja.md) · [Realtime API](docs/UCHAT.md) · [技術ノート](TECHNICAL_NOTES.md) · [変更履歴](CHANGELOG.md) · [v0.2.4開発ノート](docs/DEV5.ja.md)

```bash
make audit build test stereokit
make pack unity-pack verify-dist
```

APIキー，端末別プロファイル，診断録音は公開しないでください．ライセンスはMITです．
