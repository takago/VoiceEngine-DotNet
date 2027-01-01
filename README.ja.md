# VoiceEngine-DotNet

[English](README.md) · [v0.4.1 ダウンロード](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.4.1) · [MIT License](LICENSE)

**リアルタイムAI音声対話をC#アプリケーションに組み込むための音声ライブラリと，それを利用した実用アプリ群（VE Apps）です．** 音声入出力，エコー除去，発話検出，Realtime APIとの通信を共通化し，.NET，Unity，StereoKit，Android，デスクトップで利用できます．

## 特徴

- **リアルタイム音声対話**：音声・テキストの入出力，ストリーミング，応答への割り込み，関数呼び出しに対応します．
- **Pure C#の音声処理**：AEC（音響エコー除去），近端VAD（利用者の発話検出），同時発話検出，音声自動調整，プロファイル保存を備えています．全二重・同時発話は試験的です．
- **計測・診断**：Testerで波形や音声処理状態を確認し，マイク・スピーカーに合わせた調整と録音による診断ができます．
- **独立した音声合成**：TTS APIから取得したMP3/WAVの再生，音量補正，試験的なストリーミングを利用できます．
- **用途別アプリ**：AI音声対話，日英双方向通訳，外国語会話練習を用意しています．

VoiceEngineはクライアント側の音声処理・通信を担当します．音声認識・LLM・音声合成は接続先サーバーが担当し，主な接続対象は [OpenAI-Compat-Gateway](https://github.com/takago/OpenAI-Compat-Gateway) です．サーバー・AIモデル・APIキーは付属しません．AECなどの低レベル音声処理はネットワークなしで利用できます．VRMアバターとの会話・モーション制御には [MotionAI-DotNet](https://github.com/takago/MotionAI-DotNet) を利用できます．

## Realtime API設定と旧設定の移行

標準GA WebSocketセッション形式を使用します．`transcriptionModel` には利用するSTTの公開モデルIDを指定し，空欄ではモデル指定を省略します（Gatewayではプロファイル既定STTを使用）．`transcriptionLanguage` は `ja`，`en` などを指定し，対応サーバでは空欄で自動認識となります．OpenAIなどの接続先では対応する文字起こしモデルの明示指定が必要な場合があります．旧 `gatewayExtensions` と `speechStartMs` は旧設定の読み込み時のみ受理し，送信・保存しません．旧Gatewayモードで使われなかったSTTモデル値は移行時に破棄します．Gatewayの発話開始時間はサーバ側プロファイルで設定してください．AEC・近端VADは引き続きクライアント内部で動作します．[設定例](settings.example.json)を参照してください．

## すぐに試す：VE Apps

| アプリ | 用途 | 入手・利用 |
| --- | --- | --- |
| VE App. Tester | PCでの音声対話・音声処理実験・調整 | `make run`（下記） |
| VE App. Chat | Android音声対話・Markdown表示 | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-Chat-v0.4.1.apk) |
| VE App. BasicChat | Androidの最小構成の音声対話サンプル | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-BasicChat-v0.4.1.apk) |
| VE App. KonnyakuTalk | スマートフォン1台での日英双方向通訳 | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-KonnyakuTalk-v0.4.1.apk) · [ガイド](docs/KONNYAKUTALK.ja.md) |
| VE App. LanguageTrainer | AIによる会話練習・ヒント・評価・リスニング | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-LanguageTrainer-v0.4.1.apk) · [ガイド](docs/LANGUAGE_TRAINER.ja.md) |

### Android：ビルドせずにアプリを使う

上の表からAPKをダウンロードしてインストールします．開発用署名のAPKです．端末のインストール許可に従い，マイク権限を許可してください．PCからUSBデバッグでインストールする場合は，ADBを用意して次のように実行できます．

```bash
adb devices
adb install -r VoiceEngine-Chat-v0.4.1.apk
```

アプリの接続設定にRealtimeのWSS URL，モデル，APIキーを入力します．KonnyakuTalkとLanguageTrainerでは別途TTS接続設定も必要です．設定画面と各ガイドを参照してください．接続先はAndroid端末自身から到達できる必要があります．初回は半二重で動作確認することを推奨します．署名が異なる既存APKからの更新ではインストールが失敗する場合があります．設定を保全してから対応してください．

### Linux：Testerで音声対話とAECを試す

Debian/Ubuntu系のLinuxでは，次のコマンドでTesterを起動できます．

```bash
sudo apt install git make python3 curl libportaudio2
git clone --branch v0.4.1 https://github.com/takago/VoiceEngine-DotNet.git
cd VoiceEngine-DotNet
make setup
make run
```

`make setup` はMicrosoft公式.NET 10 SDKを既定で `~/.dotnet` に導入します．Testerの接続設定でURL・モデル・APIキーを入力し，マイクとスピーカーを選択してください．まず半二重（`halfDuplex`）で会話を試し，次に音声自動調整・AECを試すと問題の切り分けが容易になります．既存の非公開設定は `make prepare` で取り込めます（既存ファイルは上書きしません）．[AECの設計・調整](docs/AEC.ja.md)．

## 自分のアプリに組み込む

| ライブラリ／アダプター | 役割 | 配布 |
| --- | --- | --- |
| `VoiceEngine.Core` | 音声DSP・AEC・VAD・Realtime通信（.NET Standard 2.1 / .NET 10） | NuGet / Unity同梱 / ソース |
| `VoiceEngine.StereoKit` | StereoKit音声入出力との統合 | NuGet / ソース |
| Unityアダプター（`VoiceEngine.Unity`） | Unityのマイク・AudioSourceとの統合（`VoiceEngine.Runtime` アセンブリ） | UPM |
| `VoiceEngine.Desktop` | PortAudioによるPC音声入出力 | ソース |
| `VoiceEngine.Android` | Android音声入出力・端末標準AEC | ソース |
| `VoiceEngine.Speech` | TTS HTTP・MP3/WAVデコード・音量補正 | ソース |

### .NET：NuGetを導入する

NuGetはGitHub Releasesで配布しています（NuGet.orgではありません）．.NET 10 SDKとGitHub CLI (`gh`) を用意し，新しいコンソールアプリを作成します．

```bash
mkdir VoiceDemo && cd VoiceDemo
dotnet new console -f net10.0
mkdir packages
gh release download v0.4.1 -R takago/VoiceEngine-DotNet --pattern '*.nupkg' --dir packages
dotnet add package VoiceEngine.Core --version 0.4.1 --no-restore
dotnet restore --source "$PWD/packages" --source https://api.nuget.org/v3/index.json
```

`Program.cs` に以下を記述すると，音声デバイス・APIキーなしでAECの基本処理を試せます．

```csharp
using VoiceEngine.Core.Audio;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var mic = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[mic.Length];
aec.Process(reference, mic, output);
Console.WriteLine(aec.Diagnostics.Frames);
```

`dotnet run --no-restore` で実行します．実際のAECでは24 kHzモノラルの10 msごとに時刻のそろった再生参照履歴を渡します．この例はDSPのみであり，会話アプリには音声デバイスとRealtime通信も必要です．[API利用例](docs/QUICKSTART.ja.md)．

### Realtime API：対話セッションを作る

[settings.example.json](settings.example.json) を非公開の `settings.json` にコピーし，`OpenAI_RealtimeAPI_Param` のURL・モデル・APIキーを設定します．次はホストアプリからの基本的な呼び出し順序です．

```csharp
using System.Text.Json;
using VoiceEngine.Core.Realtime;

var cfg = JsonSerializer.Deserialize<RealtimeSettings>(
    File.ReadAllText("settings.json"))
    ?? throw new InvalidOperationException("Missing settings");
using var chat = new RealtimeEngine(cfg);
// ここで音声デバイスのアダプターを開始
await chat.ConnectAsync();
// ホストのループで音声入出力を継続
// chat.SendText("こんにちは");
// chat.Interrupt();
// chat.UserText / chat.AssistantText をUIに反映
// セッション終了時は音声アダプターを先にDispose
```

これはライフサイクルの抜粋で，単独では音声対話アプリになりません．ホストが音声デバイス・UI・セッションの存続を管理します．完全なUnityのMonoBehaviour例とStereoKitの組み込み方は [API利用例](docs/QUICKSTART.ja.md) を参照してください．

### Unity：UPMから導入する

Unity 6のPackage Managerで **Add package from git URL** を選び，次のURLを指定します．

```text
https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.4.1
```

`VoiceEngine.Unity.UnityRealtimeAudio` と `VoiceEngine.Core.Realtime.RealtimeEngine` を利用します．専用のAudioSourceを用意し，メインスレッドでアダプターを開始してUpdateから `Tick()` を呼びます．[最小MonoBehaviourと設定手順](docs/QUICKSTART.ja.md#unity)．

### StereoKit

上記のNuGet導入手順で `VoiceEngine.StereoKit` も追加します．初期化済みのStereoKitで `StereoKitRealtimeAudio.Start("default")` を呼び，フレームループで `Tick(Input.Head.position)` を呼びます．接続の非同期処理をフレームスレッドで待ち続けないようにします．[StereoKitの利用例](docs/QUICKSTART.ja.md#stereokit)．

## 設定と音声処理

- `OpenAI_RealtimeAPI_Param`：RealtimeのWSS URL・モデル・APIキー・音声・サーバーVADなど．
- `Client_Internal_Param`：音声モード・AEC・クライアント動作など．`halfDuplex` は再生中のマイク送信を抑制し，`aecFullDuplex` はAECによる同時発話を試すモードです．
- [audio-setup-tts.example.json](audio-setup-tts.example.json)：音声調整用のTTS設定例（PCM16 WAV対応エンドポイント）．通訳・会話練習用のTTS設定は別です．

設定・録音・音声プロファイルは非公開で管理してください．端末間でAECプロファイルをそのまま流用しないでください．[Realtime仕様](docs/UCHAT.md) ／ [AEC](docs/AEC.ja.md)．

## 開発・ソースビルド

```text
src/VoiceEngine.Core/       共通音声処理・Realtime API
src/VoiceEngine.Speech/     音声合成・再生用共通処理
adapters/                   Unity・StereoKit・Android・Desktop
apps/VEApp.*                実行可能なVE Apps
shared/                     アプリ間で共有するソース
tests/  tools/  docs/        テスト・ビルドツール・資料
```

```bash
make audit && make build && make test && make stereokit
make pack && make unity-pack && make verify-dist
```

AndroidのソースビルドにはAndroid SDK・JDK・.NET Android workloadが必要です．`make android-prepare` の後，対象アプリをビルド・インストールできます．既定のSDK/JDKは `~/Android/Sdk` と `~/Android/jdk` です．

| Androidアプリ | ビルド | インストール |
| --- | --- | --- |
| Chat | `make apk` | `make install-apk` |
| BasicChat | `make basic-apk` | `make install-basic-apk` |
| KonnyakuTalk | `make konnyaku-apk` | `make install-konnyaku-apk` |
| LanguageTrainer | `make trainer-apk` | `make install-trainer-apk` |

[リポジトリ構成](docs/REPOSITORY_LAYOUT.ja.md) ／ [技術ノート](TECHNICAL_NOTES.md)．

## 制限事項・移行

- 全二重AEC，同時発話，TTSストリーミングは試験的です．音響環境・デバイス・接続先によって性能が異なります．AndroidのVE Appsは端末標準AECを使います（Pure C# AECによる調整とは異なります）．
- Unity Editorの全構成，Quest/IL2CPP，Windows，OpenAIへの直接接続の互換性は個別検証が必要です．旧MotionAIのVoiceEngine同梱UPMと重複して導入しないでください．
- v0.4.0では旧 `MotionAI.DotNet` / `MotionAI.DotNet.UChat` 名前空間と `UChatEngine` などの型名を変更しました．NuGet・UPM ID，設定JSONの形式，Android IDは維持しています．[API移行ガイド](docs/API-MIGRATION-v040.md)．

## 資料・ライセンス

[API利用例](docs/QUICKSTART.ja.md) · [Realtime](docs/UCHAT.md) · [AEC](docs/AEC.ja.md) · [Android Chat](docs/CHAT-MARKDOWN-DEV.ja.md) · [KonnyakuTalk](docs/KONNYAKUTALK.ja.md) · [LanguageTrainer](docs/LANGUAGE_TRAINER.ja.md) · [変更履歴](CHANGELOG.md)

コードはMITライセンスです．配布物の第三者ライセンスも確認してください．
