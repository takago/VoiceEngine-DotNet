# VoiceEngine-DotNet

[日本語](README.ja.md) · [Download v0.4.1](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.4.1) · [MIT License](LICENSE)

**A C# library for integrating realtime AI voice conversations, with standalone applications built on it (VE Apps).** Share audio processing, echo cancellation, speech detection and Realtime API transport across .NET, Unity, StereoKit, Android and desktop applications.

## Features

- **Realtime voice conversations:** streaming audio and text input/output, response interruption and function calling.
- **Managed audio processing:** Pure C# acoustic echo cancellation (AEC), near-end voice activity detection (VAD), double-talk detection, automatic calibration and persistent profiles. Full duplex and double talk are experimental.
- **Audio diagnostics:** inspect waveforms and processing state in Tester, calibrate microphone/speaker combinations and record diagnostic data.
- **Separate speech synthesis:** MP3/WAV playback from TTS APIs, level normalization and experimental streaming.
- **Ready-to-use apps:** voice chat, bidirectional Japanese/English interpretation and AI language practice.

VoiceEngine handles client-side audio and transport. Speech recognition, language-model inference and speech synthesis run on configured servers, primarily [OpenAI-Compat-Gateway](https://github.com/takago/OpenAI-Compat-Gateway). Servers, AI models and credentials are not included. Low-level DSP such as AEC works offline. For conversational VRM avatars and motion control, see [MotionAI-DotNet](https://github.com/takago/MotionAI-DotNet).

## Realtime API settings and migration

Use the standard GA WebSocket session format. Set `transcriptionModel` to the published STT ID when selecting a model explicitly; an empty value omits the model field (Gateway uses the profile default). Set `transcriptionLanguage` to `ja`, `en`, etc., or leave it empty for automatic detection on compatible servers. OpenAI and other servers may require an explicit supported transcription model. The former `gatewayExtensions` and `speechStartMs` settings are accepted only during legacy configuration migration and are not sent or saved. A legacy Gateway-mode configuration discards the old, previously unused STT model value. Configure Gateway speech onset in the server profile instead. AEC and near-end VAD remain client-side. See [example settings](settings.example.json).

## Try it now: VE Apps

| Application | Purpose | Download / run |
| --- | --- | --- |
| VE App. Tester | Desktop voice conversation, audio experiments and calibration | `make run` (below) |
| VE App. Chat | Android voice conversation with Markdown | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-Chat-v0.4.1.apk) |
| VE App. BasicChat | Minimal Android voice chat example | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-BasicChat-v0.4.1.apk) |
| VE App. KonnyakuTalk | Bidirectional Japanese/English interpretation on one phone | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-KonnyakuTalk-v0.4.1.apk) · [Guide (Japanese)](docs/KONNYAKUTALK.ja.md) |
| VE App. LanguageTrainer | AI conversation practice, hints, assessment and listening | [APK](https://github.com/takago/VoiceEngine-DotNet/releases/download/v0.4.1/VoiceEngine-LanguageTrainer-v0.4.1.apk) · [Guide (Japanese)](docs/LANGUAGE_TRAINER.ja.md) |

### Android: install without building

Download the desired development-signed APK above. Follow the device's installation prompts and grant microphone permission. Alternatively, install from a PC using ADB with USB debugging enabled:

```bash
adb devices
adb install -r VoiceEngine-Chat-v0.4.1.apk
```

Open the app's settings and enter your Realtime WSS URL, model and API key. KonnyakuTalk and LanguageTrainer also need separate TTS settings; see the settings UI and app-specific guides. Services must be reachable from the Android device itself. Start with half duplex. Updates may fail if an installed APK uses a different signing key; preserve private settings before resolving a signature mismatch.

### Linux: try voice conversation and AEC in Tester

On Debian/Ubuntu-based Linux:

```bash
sudo apt install git make python3 curl libportaudio2
git clone --branch v0.4.1 https://github.com/takago/VoiceEngine-DotNet.git
cd VoiceEngine-DotNet
make setup
make run
```

`make setup` installs the official .NET 10 SDK under `~/.dotnet` by default. Enter your URL, model and API key in Tester's connection settings, and select the microphone and speakers. First test conversation with `halfDuplex`; then try audio calibration and AEC to isolate problems. `make prepare` can import existing private settings without overwriting local files. See [AEC design and calibration](docs/AEC.md).

## Integrate into your own application

| Library / adapter | Purpose | Distribution |
| --- | --- | --- |
| `VoiceEngine.Core` | Audio DSP, AEC, VAD and Realtime transport (.NET Standard 2.1 / .NET 10) | NuGet / bundled in Unity / source |
| `VoiceEngine.StereoKit` | StereoKit audio integration | NuGet / source |
| Unity adapter (`VoiceEngine.Unity`) | Unity microphone and AudioSource integration (`VoiceEngine.Runtime` assembly) | UPM |
| `VoiceEngine.Desktop` | Desktop audio via PortAudio | Source |
| `VoiceEngine.Android` | Android audio and native AEC | Source |
| `VoiceEngine.Speech` | TTS HTTP, MP3/WAV decoding and level normalization | Source |

### .NET: install NuGet packages

Packages are distributed through GitHub Releases, not NuGet.org. With the .NET 10 SDK and GitHub CLI (`gh`), create a console application:

```bash
mkdir VoiceDemo && cd VoiceDemo
dotnet new console -f net10.0
mkdir packages
gh release download v0.4.1 -R takago/VoiceEngine-DotNet --pattern '*.nupkg' --dir packages
dotnet add package VoiceEngine.Core --version 0.4.1 --no-restore
dotnet restore --source "$PWD/packages" --source https://api.nuget.org/v3/index.json
```

Minimal `Program.cs` to exercise AEC without audio hardware or API keys:

```csharp
using VoiceEngine.Core.Audio;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var mic = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[mic.Length];
aec.Process(reference, mic, output);
Console.WriteLine(aec.Diagnostics.Frames);
```

Run `dotnet run --no-restore`. Real AEC requires time-aligned playback reference history for each 10 ms frame of 24 kHz mono audio. This example exercises DSP only; conversation requires audio devices and Realtime transport. See the [API quick start](docs/QUICKSTART.md).

### Realtime API: create a conversation session

Copy [settings.example.json](settings.example.json) to a private `settings.json`, and configure the URL, model and API key in `OpenAI_RealtimeAPI_Param`. The basic lifecycle in a host application is:

```csharp
using System.Text.Json;
using VoiceEngine.Core.Realtime;

var cfg = JsonSerializer.Deserialize<RealtimeSettings>(
    File.ReadAllText("settings.json"))
    ?? throw new InvalidOperationException("Missing settings");
using var chat = new RealtimeEngine(cfg);
// Start the audio device adapter here.
await chat.ConnectAsync();
// Continue audio input/output in the host loop.
// chat.SendText("Hello");
// chat.Interrupt();
// Display chat.UserText / chat.AssistantText in your UI.
// Dispose the audio adapter before disposing the session.
```

This is a lifecycle excerpt, not a standalone voice chat application. The host manages devices, UI and session lifetime. See the [API quick start](docs/QUICKSTART.md) for a complete Unity MonoBehaviour and StereoKit integration instructions.

### Unity: install via UPM

In Unity 6 Package Manager, choose **Add package from git URL**:

```text
https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.4.1
```

Use `VoiceEngine.Unity.UnityRealtimeAudio` with `VoiceEngine.Core.Realtime.RealtimeEngine`. Reserve an AudioSource for the adapter, start it on the main thread and call `Tick()` from Update. See the [minimal MonoBehaviour and settings](docs/QUICKSTART.md#unity).

### StereoKit

Add `VoiceEngine.StereoKit` using the NuGet instructions above. After initializing StereoKit, call `StereoKitRealtimeAudio.Start("default")` and call `Tick(Input.Head.position)` in the frame loop. Do not block the frame thread waiting for asynchronous connection. See the [StereoKit integration example](docs/QUICKSTART.md#stereokit).

## Configuration and audio processing

- `OpenAI_RealtimeAPI_Param`: WSS URL, model, API key, voice and server VAD options.
- `Client_Internal_Param`: audio mode, AEC and client behavior. `halfDuplex` suppresses microphone transmission during playback; `aecFullDuplex` enables experimental AEC-based simultaneous speech.
- [audio-setup-tts.example.json](audio-setup-tts.example.json): TTS settings for calibration (PCM16 WAV-capable endpoint). Interpretation and language practice use separate TTS settings.

Keep settings, recordings and audio profiles private. Do not reuse calibration profiles across different devices without verification. See [Realtime](docs/UCHAT.md) and [AEC](docs/AEC.md).

## Development and source builds

```text
src/VoiceEngine.Core/       Shared audio processing and Realtime API
src/VoiceEngine.Speech/     Speech synthesis and playback helpers
adapters/                   Unity, StereoKit, Android, Desktop
apps/VEApp.*                Executable VE Apps
shared/                     App-only shared source
tests/  tools/  docs/       Tests, build tools and documentation
```

```bash
make audit && make build && make test && make stereokit
make pack && make unity-pack && make verify-dist
```

Android source builds require the Android SDK, JDK and .NET Android workload. Run `make android-prepare` and build/install the desired app. SDK/JDK defaults are `~/Android/Sdk` and `~/Android/jdk`.

| Android app | Build | Install |
| --- | --- | --- |
| Chat | `make apk` | `make install-apk` |
| BasicChat | `make basic-apk` | `make install-basic-apk` |
| KonnyakuTalk | `make konnyaku-apk` | `make install-konnyaku-apk` |
| LanguageTrainer | `make trainer-apk` | `make install-trainer-apk` |

See [repository layout](docs/REPOSITORY_LAYOUT.md) and [technical notes](TECHNICAL_NOTES.md).

## Limitations and migration

- Full-duplex AEC, double talk and TTS streaming are experimental. Performance depends on device acoustics and backend behavior. Android VE Apps use native Android AEC rather than the managed AEC calibration.
- Unity Editor configurations, Quest/IL2CPP, Windows and direct OpenAI interoperability require separate validation. Do not install alongside older MotionAI UPM packages that embed VoiceEngine.
- v0.4.0 changes the former `MotionAI.DotNet` / `MotionAI.DotNet.UChat` namespaces and types such as `UChatEngine`. NuGet and UPM IDs, JSON settings and Android app IDs remain unchanged. See the [API migration guide](docs/API-MIGRATION-v040.md).

## Documentation and license

[API quick start](docs/QUICKSTART.md) · [Realtime](docs/UCHAT.md) · [AEC](docs/AEC.md) · [Android Chat (Japanese)](docs/CHAT-MARKDOWN-DEV.ja.md) · [KonnyakuTalk (Japanese)](docs/KONNYAKUTALK.ja.md) · [LanguageTrainer (Japanese)](docs/LANGUAGE_TRAINER.ja.md) · [Changelog](CHANGELOG.md)

Code is MIT licensed. Review third-party notices in distributions as well.
