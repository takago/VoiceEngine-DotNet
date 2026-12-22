# API quick start

[日本語](QUICKSTART.ja.md)

## Install

Build with `make pack` and add the absolute `dist/nuget` path as a local NuGet source alongside the ordinary feed. Use `VoiceEngine.Core` 0.1.0 for DSP/Realtime, `VoiceEngine.StereoKit` 0.1.0 for the optional StereoKit adapter. A ProjectReference works as well. For Unity 6000 or newer, run `make unity-pack` and use Package Manager's Add package from disk (`dist/Unity/package.json`) or Add package from tarball. The generated package is `jp.takago.voiceengine`. The source template under `adapters/Unity` does not contain built DLLs. Do not install alongside MotionAI's embedded package; use a separate Unity project for standalone validation.

## Offline DSP (no keys, network or audio device)

```csharp
using MotionAI.DotNet;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var microphone = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[microphone.Length];
aec.Process(reference, microphone, output);
Console.WriteLine(aec.Diagnostics.Frames);
```

Process one 10 ms mono float frame at 24 kHz on a single capture thread. Supply chronological render history ending at the last capture sample, without precompensating acoustic delay. This is the low-level AEC, not the full send policy. For a custom device use `UChatAudioProcessor.BeginCapture`, `WriteRender` and `ProcessCapture` (or `UChatEngine.SendCapturedPcm` for transport). See [AEC](AEC.md).

## Realtime session

Deserialize `UChatSettings` from the standalone `settings.example.json` copied to a local private `settings.json` (fill in URL, model and key). Do not log keys. Use one `UChatEngine` per connection. The host owns the device and its lifecycle.

```csharp
using System.Text.Json;
using MotionAI.DotNet.UChat;

var cfg = JsonSerializer.Deserialize<UChatSettings>(File.ReadAllText("settings.json"))
          ?? throw new InvalidOperationException("Missing settings");
using var chat = new UChatEngine(cfg);
// Start the device adapter before connecting (see below).
await chat.ConnectAsync();
// Host frame loop continues to tick the device.
// Poll chat.UserText, chat.AssistantText, chat.Status, chat.PlaybackActive.
// chat.SendText("Hello"); chat.Interrupt(); chat.MicMuted = true;
```

These snippets show lifecycle calls, not a complete standalone application. Keep the session alive until the user disconnects. Dispose the device first, then the engine; create fresh instances for reconnect. In Unity, await `StartAsync` on the main thread, and call `Tick` in Update. Supply a dedicated AudioSource; use a cancellation token and dispose on scene teardown. In StereoKit, call `Start`, `Tick` and `Dispose` only on the StereoKit frame thread. Poll the asynchronous connection task from the frame loop rather than blocking it.

```csharp
// Unity: MotionAI.UnityUChatAudio is in VoiceEngine.Runtime
var audio = new MotionAI.UnityUChatAudio(chat, audioSource);
await audio.StartAsync(cancellationToken, null);
// await chat.ConnectAsync(); audio.Tick() each Update; audio.Dispose() on stop.
```

```csharp
// StereoKit: MotionAI.StereoKit.StereoKitUChatAudio
var audio = new MotionAI.StereoKit.StereoKitUChatAudio(chat);
audio.Start("default");
// Begin chat.ConnectAsync(); poll its Task while continuing the SK frame loop.
// audio.Tick(Input.Head.position) each frame; audio.Dispose() on stop.
```

## Explicit calibration (offline with respect to Realtime)

Stop the normal chat session. Copy `audio-setup-tts.example.json` to `audio-setup-tts.json` locally; enter the user's own OpenAI-compatible speech endpoint, model, voice and key. Create a separate `UChatEngine(cfg.WithAudioMode(UChatAudioMode.AecFullDuplex))`, set `chat.AudioProcessing.Diagnostic = new AudioDiagnostic()` before starting the adapter, then call `chat.AudioProcessing.Diagnostic.BeginSetup(ttsConfigPath, cfg)` once the device is ready. Do **not** call `ConnectAsync` for this offline session. Continue device ticks. Present `Setup.Heading`, `Instruction`, `ReadingText`, `Timer`, `Progress`, `Report` and `Succeeded` to the host user. The device adapter sets the profile path; a successful measurement saves it. Dispose the diagnostic device and engine before starting a new conversation. The host must obtain consent before recording, and should not log or redistribute synthesized or recorded voice by default.

Unity uses `Application.persistentDataPath/aec`; StereoKit uses a configurable directory (default `LocalApplicationData/MotionAI/aec`). Both derive device-specific profile keys. Do not copy coefficients between different devices/backends blindly. `HasSetupFile` and `DescribeSetup` expose saved results. A missing/invalid profile activates half-duplex protection, not automatic calibration. To save rolling diagnostic data, opt in with `aecRecordWav` in the session settings and call `chat.AudioProcessing.SaveConversationTrace()`.

Android/Quest hosts must request microphone permission, set Internet permission, handle suspend/resume and use a writable private profile directory. The package includes linker preservation metadata, but IL2CPP/AOT and hardware behavior still require testing. No device UI is supplied by VoiceEngine.
