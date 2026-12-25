# VoiceEngine API利用例（v0.4.0）

[English](QUICKSTART.md) · [トップへ](../README.ja.md)

<a id="net-nuget"></a>

## .NET / NuGet

GitHub CLI `gh` とMicrosoft .NET 10 SDK（`~/.dotnet`）を用意します．NuGetはGitHub Releaseの配布物を使います．以下は新しいコンソールプロジェクトへの導入例です（SDKが別の場所なら `dotnet` のパスを読み替えてください）．

```bash
mkdir VoiceEngineDemo
cd VoiceEngineDemo
~/.dotnet/dotnet new console --framework net10.0
mkdir -p packages
gh release download v0.4.0 --repo takago/VoiceEngine-DotNet \
  --pattern 'VoiceEngine.Core.0.4.0.nupkg' \
  --pattern 'VoiceEngine.StereoKit.0.4.0.nupkg' \
  --dir packages
~/.dotnet/dotnet add package VoiceEngine.Core --version 0.4.0 --no-restore
~/.dotnet/dotnet restore --source "$PWD/packages" \
  --source https://api.nuget.org/v3/index.json
```

下記のDSP単体例を `Program.cs` に貼り付けて `~/.dotnet/dotnet run --no-restore` で実行します．追加の復元時も同じソースを指定するか，プロジェクトのNuGet.Configに両ソースを登録してください．既存プロジェクトには同様のPackageReferenceを追加できます．ソースから作る場合は `make pack` で `dist/nuget` を生成するか，CoreのcsprojへのProjectReferenceを使います．

## Unity

1. Unity 6000以降で Package Manager → Add package from git URL を選び，`https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.4.0` を入力します．
2. シーンに空のGameObjectを作り，AudioSourceと以下の `VoiceChat.cs` を追加します．このAudioSourceはVoiceEngine専用にします．
3. [settings.example.json](../settings.example.json) を `Application.persistentDataPath` の `voiceengine-settings.json` として保存し，URL・モデル・キー・必要な音声名を編集します．ファイルがなければPlay時にConsoleに保存先が出ます．最初は `Client_Internal_Param.audioMode` を `halfDuplex` にします．
4. Playして話しかけます．停止すると音声デバイスと接続が破棄されます．UIが必要なら `SendText` / `Interrupt` をボタン等から呼び出せます．

```csharp
using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using VoiceEngine.Unity;
using VoiceEngine.Core.Realtime;
using UnityEngine;

[RequireComponent(typeof(AudioSource))]
public sealed class VoiceChat : MonoBehaviour
{
    private RealtimeEngine chat;
    private UnityRealtimeAudio audio;
    private CancellationTokenSource lifetime;

    async void Start()
    {
        lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        try
        {
            var path = Path.Combine(Application.persistentDataPath,
                                    "voiceengine-settings.json");
            if (!File.Exists(path))
            {
                Debug.LogError("Create private settings at: " + path);
                return;
            }
            var cfg = JsonSerializer.Deserialize<RealtimeSettings>(
                File.ReadAllText(path)) ?? throw new InvalidOperationException();
            chat = new RealtimeEngine(cfg);
            audio = new UnityRealtimeAudio(chat, GetComponent<AudioSource>());
            await audio.StartAsync(token);
            token.ThrowIfCancellationRequested();
            await chat.ConnectAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Debug.LogError("VoiceEngine: " + ex.GetType().Name);
            StopSession();
        }
    }

    void Update() => audio?.Tick();

    public void SendText(string text) => chat?.SendText(text);
    public void Interrupt() => chat?.Interrupt();

    void StopSession()
    {
        audio?.Dispose();
        audio = null;
        chat?.Dispose();
        chat = null;
    }

    void OnDestroy()
    {
        lifetime?.Cancel();
        StopSession();
        lifetime?.Dispose();
    }
}
```

この例はUnity Editorでのローカル開発向けです．ソースやAssetsにAPIキーを置かないでください．端末への配布では安全な認証方式とマイク・ネットワーク権限，接続失敗時の表示・再接続処理を追加してください．AECを使う場合は後述のデバイス別音声調整が必要です．Unity Editor/IL2CPP実機でのこの例の動作は未検証です．VoiceEngine同梱版MotionAI UPMとの併用は不可です．

## StereoKit

上のNuGet取得手順に加えて，既存のStereoKitプロジェクトへアダプターを追加します．

```bash
~/.dotnet/dotnet add package VoiceEngine.StereoKit --version 0.4.0 --no-restore
~/.dotnet/dotnet restore --source "$PWD/packages" \
  --source https://api.nuget.org/v3/index.json
```

StereoKitの初期化後に `RealtimeEngine` を生成し，`StereoKitRealtimeAudio.Start("default")` を呼び出します．`ConnectAsync()` のTaskをフレームループで監視し，毎フレーム `audio.Tick(Input.Head.position)` を実行します．下記のRealtime音声対話節にライフサイクルの具体例があります．最初は `halfDuplex` を選択してください．

## DSP単体（APIキー・ネット接続・マイク不要）

```csharp
using VoiceEngine.Core.Audio;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var microphone = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[microphone.Length];
aec.Process(reference, microphone, output);
Console.WriteLine(aec.Diagnostics.Frames);
```

24kHz mono，10msごとのfloat PCMを単一のキャプチャスレッドで処理する．再生参照は古いサンプルから順に配置し，最後はマイク入力の最終サンプル時刻に対応させる（音響遅延の事前補償は不要）．これは低レベルAECの例で，送信保護を含む通常処理とは異なる．独自デバイスは `RealtimeAudioProcessor.BeginCapture`，`WriteRender`，`ProcessCapture` を利用する．Realtime通信を含む場合は `RealtimeEngine.SendCapturedPcm` を利用する．[AECの詳細](AEC.ja.md)．

## Realtime音声対話

`settings.example.json` を非公開の `settings.json` にコピーし，Realtime URL・モデル・APIキーを設定する．

```csharp
using System.Text.Json;
using VoiceEngine.Core.Realtime;

var cfg = JsonSerializer.Deserialize<RealtimeSettings>(File.ReadAllText("settings.json"))
          ?? throw new InvalidOperationException("Missing settings");
using var chat = new RealtimeEngine(cfg);
// デバイスアダプターを先に開始する（下記）．
await chat.ConnectAsync();
// フレームループでアダプターをTickする．
// chat.UserText, chat.AssistantText, chat.Status, chat.PlaybackActiveを参照する．
// chat.SendText("こんにちは"); chat.Interrupt(); chat.MicMuted = true;
```

これはライフサイクルを示す断片で，単体アプリケーションではない．接続ごとに新しいインスタンスを作り，停止時はアダプター，エンジンの順にDisposeする．Unityはメインスレッドで開始し，専用AudioSourceを用意してUpdateでTickする．StereoKitはフレームスレッドで開始・Tick・停止し，接続Taskをフレームループで監視する（同期的に待たない）．

```csharp
// Unity
var audio = new VoiceEngine.Unity.UnityRealtimeAudio(chat, audioSource);
await audio.StartAsync(cancellationToken, null);
// chat.ConnectAsync()で接続し，Updateでaudio.Tick()，停止時にaudio.Dispose()．
```

```csharp
// StereoKit
var audio = new VoiceEngine.StereoKit.StereoKitRealtimeAudio(chat);
audio.Start("default");
// chat.ConnectAsync()を開始しTaskを監視，audio.Tick(Input.Head.position)を毎フレーム呼ぶ．
// 停止時はaudio.Dispose()．
```

## キャリブレーション・診断

通常会話を切断する．`audio-setup-tts.example.json` を非公開の `audio-setup-tts.json` にコピーし，利用者のOpenAI互換TTSを設定する．`new RealtimeEngine(cfg.WithAudioMode(RealtimeAudioMode.AecFullDuplex))` で診断用の別セッションを用意し，デバイス開始前に `chat.AudioProcessing.Diagnostic = new AudioDiagnostic()` とする．デバイス準備後，`chat.AudioProcessing.Diagnostic.BeginSetup(ttsConfigPath, cfg)` を明示的に実行する．このセッションでRealtime接続は行わない．Tickを継続し，`Setup.Heading`，`Instruction`，`ReadingText`，`Timer`，`Progress`，`Report`，`Succeeded` をアプリ側で表示する．成功時のみプロファイルが保存される．終了後に診断デバイスとエンジンを破棄し，新規会話セッションを作成する．

Unityは `Application.persistentDataPath/aec`，StereoKitは指定パス（既定 `LocalApplicationData/MotionAI/aec`）にデバイス固有のプロファイルを保存する．`HasSetupFile`，`DescribeSetup` で確認できる．異なるデバイスやバックエンドで係数を無条件に共有しない．未調整時は半二重保護となり，接続だけで測定が始まることはない．診断録音は同意を得て明示的に `aecRecordWav` を有効化し，`chat.AudioProcessing.SaveConversationTrace()` で保存する．生成音声や録音素材は原則公開しない．

Android・Questではホストアプリがマイク・ネットワーク権限，スリープ復帰，保存先を管理する．リンク設定は同梱するがIL2CPP/AOTと実機動作は要検証．Coreとアダプターは組み込み先のUIを提供しない（別途TesterとAndroidアプリを用意）．Androidアプリは標準AECを利用し，Pure C# AECの音声調整には未対応．
