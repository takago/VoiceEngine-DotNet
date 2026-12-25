# VoiceEngine API quick start (v0.4.0)

[日本語](QUICKSTART.ja.md) · [Home](../README.md)

<a id="net-nuget"></a>

## .NET / NuGet

Install GitHub CLI (`gh`) and the Microsoft .NET 10 SDK (`~/.dotnet`). Packages are distributed on GitHub Releases, not NuGet.org. For a new console project:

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

Paste the offline DSP example below into `Program.cs` and run `~/.dotnet/dotnet run --no-restore`. For future restores, specify the same sources or add them to the project's NuGet.Config. Adapt the dotnet executable path if your SDK lives elsewhere. Existing projects can add the same PackageReference. To build from source, run `make pack` for `dist/nuget`, or use a ProjectReference to Core.

## Unity

1. In Unity 6000 or newer, open Package Manager → Add package from git URL and enter `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.4.0`.
2. Create an empty GameObject with an AudioSource and the following `VoiceChat.cs`. Reserve the AudioSource for VoiceEngine.
3. Copy [settings.example.json](../settings.example.json) to `voiceengine-settings.json` under `Application.persistentDataPath`, then edit the URL, model, API key and voice if required. If missing, the Console prints the path when you press Play. Set `Client_Internal_Param.audioMode` to `halfDuplex` for the first test.
4. Press Play and speak. Stopping Play disposes the audio device and session. Bind `SendText` / `Interrupt` to your own UI if desired.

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

This example is for local Unity Editor development. Do not put API keys in source code or Assets. For distributed applications, add appropriate authentication, microphone/network permissions, error UI and reconnect handling. For AEC, use the device-specific calibration described below. This sample has not been verified in Unity Editor or IL2CPP device runtime. Do not combine with a MotionAI UPM that embeds VoiceEngine.

## StereoKit

After downloading the packages above, add the adapter to an existing StereoKit project:

```bash
~/.dotnet/dotnet add package VoiceEngine.StereoKit --version 0.4.0 --no-restore
~/.dotnet/dotnet restore --source "$PWD/packages" \
  --source https://api.nuget.org/v3/index.json
```

After initializing StereoKit, create `RealtimeEngine` and call `StereoKitRealtimeAudio.Start("default")`. Monitor the `ConnectAsync()` task from the frame loop and call `audio.Tick(Input.Head.position)` every frame. The realtime session section below shows the lifecycle calls. Start with `halfDuplex`.

## Offline DSP (no keys, network or audio device)

```csharp
using VoiceEngine.Core.Audio;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var microphone = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[microphone.Length];
aec.Process(reference, microphone, output);
Console.WriteLine(aec.Diagnostics.Frames);
```

Process one 10 ms mono float frame at 24 kHz on a single capture thread. Supply chronological render history ending at the last capture sample, without precompensating acoustic delay. This is the low-level AEC, not the full send policy. For a custom device use `RealtimeAudioProcessor.BeginCapture`, `WriteRender` and `ProcessCapture` (or `RealtimeEngine.SendCapturedPcm` for transport). See [AEC](AEC.md).

## Realtime session

Deserialize `RealtimeSettings` from the standalone `settings.example.json` copied to a local private `settings.json` (fill in URL, model and key). Do not log keys. Use one `RealtimeEngine` per connection. The host owns the device and its lifecycle.

```csharp
using System.Text.Json;
using VoiceEngine.Core.Realtime;

var cfg = JsonSerializer.Deserialize<RealtimeSettings>(File.ReadAllText("settings.json"))
          ?? throw new InvalidOperationException("Missing settings");
using var chat = new RealtimeEngine(cfg);
// Start the device adapter before connecting (see below).
await chat.ConnectAsync();
// Host frame loop continues to tick the device.
// Poll chat.UserText, chat.AssistantText, chat.Status, chat.PlaybackActive.
// chat.SendText("Hello"); chat.Interrupt(); chat.MicMuted = true;
```

These snippets show lifecycle calls, not a complete standalone application. Keep the session alive until the user disconnects. Dispose the device first, then the engine; create fresh instances for reconnect. In Unity, await `StartAsync` on the main thread, and call `Tick` in Update. Supply a dedicated AudioSource; use a cancellation token and dispose on scene teardown. In StereoKit, call `Start`, `Tick` and `Dispose` only on the StereoKit frame thread. Poll the asynchronous connection task from the frame loop rather than blocking it.

```csharp
// Unity: VoiceEngine.Unity.UnityRealtimeAudio is in VoiceEngine.Runtime
var audio = new VoiceEngine.Unity.UnityRealtimeAudio(chat, audioSource);
await audio.StartAsync(cancellationToken, null);
// await chat.ConnectAsync(); audio.Tick() each Update; audio.Dispose() on stop.
```

```csharp
// StereoKit: VoiceEngine.StereoKit.StereoKitRealtimeAudio
var audio = new VoiceEngine.StereoKit.StereoKitRealtimeAudio(chat);
audio.Start("default");
// Begin chat.ConnectAsync(); poll its Task while continuing the SK frame loop.
// audio.Tick(Input.Head.position) each frame; audio.Dispose() on stop.
```

## Explicit calibration (offline with respect to Realtime)

Stop the normal chat session. Copy `audio-setup-tts.example.json` to `audio-setup-tts.json` locally; enter the user's own OpenAI-compatible speech endpoint, model, voice and key. Create a separate `RealtimeEngine(cfg.WithAudioMode(RealtimeAudioMode.AecFullDuplex))`, set `chat.AudioProcessing.Diagnostic = new AudioDiagnostic()` before starting the adapter, then call `chat.AudioProcessing.Diagnostic.BeginSetup(ttsConfigPath, cfg)` once the device is ready. Do **not** call `ConnectAsync` for this offline session. Continue device ticks. Present `Setup.Heading`, `Instruction`, `ReadingText`, `Timer`, `Progress`, `Report` and `Succeeded` to the host user. The device adapter sets the profile path; a successful measurement saves it. Dispose the diagnostic device and engine before starting a new conversation. The host must obtain consent before recording, and should not log or redistribute synthesized or recorded voice by default.

Unity uses `Application.persistentDataPath/aec`; StereoKit uses a configurable directory (default `LocalApplicationData/MotionAI/aec`). Both derive device-specific profile keys. Do not copy coefficients between different devices/backends blindly. `HasSetupFile` and `DescribeSetup` expose saved results. A missing/invalid profile activates half-duplex protection, not automatic calibration. To save rolling diagnostic data, opt in with `aecRecordWav` in the session settings and call `chat.AudioProcessing.SaveConversationTrace()`.

Android/Quest hosts must request microphone permission, set Internet permission, handle suspend/resume and use a writable private profile directory. The package includes linker preservation metadata, but IL2CPP/AOT and hardware behavior still require testing. Core and adapters do not supply a host UI; the separate Tester and Android apps do. The Android apps use native Android AEC, not the managed AEC calibration.
