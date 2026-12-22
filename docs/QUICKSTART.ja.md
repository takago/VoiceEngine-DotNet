# VoiceEngine API利用例

[English](QUICKSTART.md)

## 導入

`make pack` で生成した `dist/nuget` を通常のNuGetソースに追加し，`VoiceEngine.Core` 0.1.0を参照する．StereoKitでは `VoiceEngine.StereoKit` 0.1.0も利用できる．ProjectReferenceでもよい．Unity 6000以降は `make unity-pack` で生成した `dist/Unity/package.json` またはtgzをPackage Managerから追加する．パッケージIDは `jp.takago.voiceengine`．生成前の `adapters/Unity` はDLLを持たない．**VoiceEngine同梱版のMotionAI UPMと単体UPMは同時にインストールしない．** 単体検証には別のUnityプロジェクトを使用する．

## DSP単体（APIキー・ネット接続・マイク不要）

```csharp
using MotionAI.DotNet;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var microphone = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[microphone.Length];
aec.Process(reference, microphone, output);
Console.WriteLine(aec.Diagnostics.Frames);
```

24kHz mono，10msごとのfloat PCMを単一のキャプチャスレッドで処理する．再生参照は古いサンプルから順に配置し，最後はマイク入力の最終サンプル時刻に対応させる（音響遅延の事前補償は不要）．これは低レベルAECの例で，送信保護を含む通常処理とは異なる．独自デバイスは `UChatAudioProcessor.BeginCapture`，`WriteRender`，`ProcessCapture` を利用する．Realtime通信を含む場合は `UChatEngine.SendCapturedPcm` を利用する．[AECの詳細](AEC.ja.md)．

## Realtime音声対話

`settings.example.json` を非公開の `settings.json` にコピーし，Realtime URL・モデル・APIキーを設定する．

```csharp
using System.Text.Json;
using MotionAI.DotNet.UChat;

var cfg = JsonSerializer.Deserialize<UChatSettings>(File.ReadAllText("settings.json"))
          ?? throw new InvalidOperationException("Missing settings");
using var chat = new UChatEngine(cfg);
// デバイスアダプターを先に開始する（下記）．
await chat.ConnectAsync();
// フレームループでアダプターをTickする．
// chat.UserText, chat.AssistantText, chat.Status, chat.PlaybackActiveを参照する．
// chat.SendText("こんにちは"); chat.Interrupt(); chat.MicMuted = true;
```

これはライフサイクルを示す断片で，単体アプリケーションではない．接続ごとに新しいインスタンスを作り，停止時はアダプター，エンジンの順にDisposeする．Unityはメインスレッドで開始し，専用AudioSourceを用意してUpdateでTickする．StereoKitはフレームスレッドで開始・Tick・停止し，接続Taskをフレームループで監視する（同期的に待たない）．

```csharp
// Unity
var audio = new MotionAI.UnityUChatAudio(chat, audioSource);
await audio.StartAsync(cancellationToken, null);
// chat.ConnectAsync()で接続し，Updateでaudio.Tick()，停止時にaudio.Dispose()．
```

```csharp
// StereoKit
var audio = new MotionAI.StereoKit.StereoKitUChatAudio(chat);
audio.Start("default");
// chat.ConnectAsync()を開始しTaskを監視，audio.Tick(Input.Head.position)を毎フレーム呼ぶ．
// 停止時はaudio.Dispose()．
```

## キャリブレーション・診断

通常会話を切断する．`audio-setup-tts.example.json` を非公開の `audio-setup-tts.json` にコピーし，利用者のOpenAI互換TTSを設定する．`new UChatEngine(cfg.WithAudioMode(UChatAudioMode.AecFullDuplex))` で診断用の別セッションを用意し，デバイス開始前に `chat.AudioProcessing.Diagnostic = new AudioDiagnostic()` とする．デバイス準備後，`chat.AudioProcessing.Diagnostic.BeginSetup(ttsConfigPath, cfg)` を明示的に実行する．このセッションでRealtime接続は行わない．Tickを継続し，`Setup.Heading`，`Instruction`，`ReadingText`，`Timer`，`Progress`，`Report`，`Succeeded` をアプリ側で表示する．成功時のみプロファイルが保存される．終了後に診断デバイスとエンジンを破棄し，新規会話セッションを作成する．

Unityは `Application.persistentDataPath/aec`，StereoKitは指定パス（既定 `LocalApplicationData/MotionAI/aec`）にデバイス固有のプロファイルを保存する．`HasSetupFile`，`DescribeSetup` で確認できる．異なるデバイスやバックエンドで係数を無条件に共有しない．未調整時は半二重保護となり，接続だけで測定が始まることはない．診断録音は同意を得て明示的に `aecRecordWav` を有効化し，`chat.AudioProcessing.SaveConversationTrace()` で保存する．生成音声や録音素材は原則公開しない．

Android・Questではホストアプリがマイク・ネットワーク権限，スリープ復帰，保存先を管理する．リンク設定は同梱するがIL2CPP/AOTと実機動作は要検証．VoiceEngineは専用UIを提供しない．
