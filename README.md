# VoiceEngine-DotNet

[日本語](README.ja.md) | [Release v0.3.1](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.3.1) | [MIT License](LICENSE)

**A C# library for adding realtime AI voice conversation to applications.**

Stream microphone input and AI speech over a Realtime API. Managed acoustic echo cancellation (AEC) supports speaker-based conversation and user interruptions. The core is independent of UI, avatars, VRM, Unity and StereoKit.

## Features

- Voice and text conversation, response cancellation and function calling.
- 24 kHz mono audio processing, managed AEC, near-end VAD, double-talk detection (DTD), onset recovery and send protection.
- Device-specific audio calibration and profiles, four-waveform monitoring, diagnostic recording and replay.
- Unity and StereoKit adapters, a desktop Tester, two Android chat applications, KonnyakuTalk (bidirectional voice interpreter), and LanguagePractice (language conversation practice).

VoiceEngine handles client-side audio and transport. Speech recognition and model inference run on the configured servers. The interpreter and language practice samples use separate configurable speech synthesis endpoints; no server or models are included. OpenAI-Compat-Gateway is the primary integration target.

## Get started

| Goal | Component | Start here |
|---|---|---|
| Try voice chat on a PC | Avalonia Tester | [Linux quick start](#desktop) |
| Integrate with Unity | Unity UPM | [Install and integrate](#unity) |
| Integrate with StereoKit | VoiceEngine.StereoKit | [API example](docs/QUICKSTART.md#stereokit) |
| Integrate with .NET | VoiceEngine.Core | [NuGet and API](#dotnet) |
| Chat on Android | Chat / Basic Chat | [Android build](#android) |
| Interpret Japanese and English | KonnyakuTalk | [Setup and diagnostics](docs/KONNYAKUTALK.ja.md) |
| Practice speaking a foreign language | LanguagePractice | [Setup guide (Japanese)](docs/LANGUAGE_PRACTICE.ja.md) |

<a id="desktop"></a>

### 1. Try it on Linux

Requires the .NET 10 SDK, Git, make, Python 3 and PortAudio. On Debian/Ubuntu-based Linux:

```bash
sudo apt install git make python3 curl libportaudio2
git clone --branch v0.3.1 https://github.com/takago/VoiceEngine-DotNet.git
cd VoiceEngine-DotNet
make setup
make run
```

`make setup` installs the Microsoft SDK under `~/.dotnet`. In the Tester, open the connection/parameters tab (接続・パラメータ), enter your Realtime URL, model, API key and voice if required, choose input/output devices, and click Connect (会話に接続). Select `halfDuplex` for an initial conversation without AEC calibration.

Alternatively, copy [settings.example.json](settings.example.json) to `settings.json` and edit it. If you have existing `~/Downloads/MotionAI-settings.json` and `audio-setup-tts.json`, run `make prepare` before launching to import them without overwriting local files.

For speaker-based interruption, select `aecFullDuplex`, copy [audio-setup-tts.example.json](audio-setup-tts.example.json) to `audio-setup-tts.json` and configure your TTS endpoint. Disconnect, open the audio setup tab (音声調整), run calibration (音声自動調整), follow the instructions, review and accept the result, end setup if necessary, and reconnect. An uncalibrated device uses half-duplex protection.

<a id="unity"></a>

### 2. Integrate with Unity

In Unity 6000 or newer, open Package Manager → **Add package from git URL**:

```text
https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.3.1
```

Alternatively, use **Add package from tarball** with `jp.takago.voiceengine-0.3.1.tgz` from the [release](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.3.1).

Create a dedicated `AudioSource`, a `UChatEngine` and its Unity audio adapter:

```csharp
using MotionAI.DotNet.UChat;
using MotionAI;

// cfg: UChatSettings; audioSource: dedicated AudioSource
var chat = new UChatEngine(cfg);
var audio = new UnityUChatAudio(chat, audioSource);
await audio.StartAsync(cancellationToken);
await chat.ConnectAsync();
// Call audio.Tick() in Update(); on teardown: audio.Dispose(); chat.Dispose();
```

See the [minimal MonoBehaviour and configuration steps](docs/QUICKSTART.md#unity). Do not install alongside MotionAI packages that embed VoiceEngine, such as MotionAI v0.9.13 and earlier.

<a id="dotnet"></a>

### 3. Integrate with .NET

Download `VoiceEngine.Core.0.3.1.nupkg` from [Release v0.3.1](https://github.com/takago/VoiceEngine-DotNet/releases/tag/v0.3.1). StereoKit also uses `VoiceEngine.StereoKit.0.3.1.nupkg`. These packages are not published on NuGet.org. Follow the [download and reference commands](docs/QUICKSTART.md#net-nuget).

Minimal offline AEC example (no microphone, keys or network):

```csharp
using MotionAI.DotNet;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var mic = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[mic.Length];
aec.Process(reference, mic, output);
```

In a real application, supply one 10 ms microphone frame and timestamp-aligned render history at a time. Use `UChatEngine` for Realtime communication and a device adapter or `UChatAudioProcessor` for audio I/O integration. See the [API guide](docs/QUICKSTART.md) for connection, playback, teardown and calibration.

<a id="android"></a>

### 4. Use on Android

Chat supports Markdown; Basic Chat is a minimal alternative. Set up the .NET Android workload and Android SDK/JDK, then run from the source root:

```bash
make setup
make android-prepare
make apk
make install-apk
```

For Basic Chat, use `make basic-apk` and `make install-basic-apk`. The default SDK/JDK paths are `~/Android/Sdk` and `~/Android/jdk`; override `ANDROID_SDK` / `JAVA_SDK` as required. Authorize USB debugging, install the app, configure the Realtime endpoint and grant microphone permission. APKs are not attached to the release. [Android details (Japanese)](docs/CHAT-MARKDOWN-DEV.ja.md).

### 5. KonnyakuTalk (Android, experimental)

Face-to-face Japanese/English interpretation on one phone. Uses Realtime audio input / text output and configurable Japanese and English speech synthesis endpoints (MP3 by default). Native Android AEC is used where available.

```bash
make android-prepare
make konnyaku-apk
make install-konnyaku-apk
make konnyaku-settings
# Edit ~/Downloads/interpreter-tts.json first (see guide).
make konnyaku-tts-settings
```

See the [setup guide](docs/KONNYAKUTALK.ja.md). TTS streaming and capture during playback are experimental and disabled by default.

### 6. LanguagePractice (Android, experimental)

```bash
make practice-apk
make install-practice-apk
make practice-settings
make practice-tts-settings
```

Install separately from KonnyakuTalk. Configure the dialogue LLM, target language, level and scenario in the app. See the [setup guide (Japanese)](docs/LANGUAGE_PRACTICE.ja.md).


## Architecture and platform support

```mermaid
flowchart LR
  M[Microphone] --> A[AEC / VAD / send protection]
  A --> R[Realtime client]
  R <--> S[Realtime server]
  R --> P[Audio playback]
  P -. Render reference .-> A
```

| Environment | Audio device API | Echo cancellation |
|---|---|---|
| Core | Host-provided | Managed C# AEC (netstandard2.1 / net10.0) |
| Avalonia Tester | PortAudio | Managed C# AEC |
| Unity / StereoKit | Engine audio APIs | Managed C# AEC |
| Android Chat / Basic Chat / KonnyakuTalk / LanguagePractice | Android AudioRecord / AudioTrack | Native Android AEC where available; half duplex or raw full duplex also supported |

v0.3.1 is a development prerelease. Full duplex and double talk are experimental; performance depends on devices and acoustic conditions. The Android apps do not use the managed AEC. Standalone Unity Editor, Quest/IL2CPP, Windows and direct OpenAI interoperability require further verification. General environmental noise suppression is not implemented.

## Developer resources

[API quick start](docs/QUICKSTART.md) · [AEC design](docs/AEC.md) · [Realtime API](docs/UCHAT.md) · [Technical notes](TECHNICAL_NOTES.md) · [Changelog](CHANGELOG.md) · [v0.2.4 development notes (Japanese)](docs/DEV5.ja.md)

```bash
make audit build test stereokit
make pack unity-pack verify-dist
```

Keep API keys, device profiles and diagnostic recordings private. Licensed under MIT.
