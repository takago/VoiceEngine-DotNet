# VoiceEngine-DotNet

[日本語](README.ja.md) · [Releases](https://github.com/takago/VoiceEngine-DotNet/releases) · [MIT License](LICENSE)

**C# libraries for realtime AI voice conversation, plus applications built on them (VE Apps).**

- Realtime API voice/text conversation, interruptions and function calling.
- Managed acoustic echo cancellation (AEC), near-end VAD, double-talk detection, calibration and waveform monitoring.
- .NET, Unity, StereoKit, desktop and Android integration.
- Separate speech synthesis with MP3/WAV playback, voice interpretation and language training.

VoiceEngine handles client audio and transport. Speech recognition, inference and synthesis run on configured servers. [OpenAI-Compat-Gateway](https://github.com/takago/OpenAI-Compat-Gateway) is the primary integration target. No server, models or credentials are included.

## VE Apps

VE stands for VoiceEngine. Each application can be used independently.

| Application | Purpose | Build / setup |
|---|---|---|
| VE App. Tester | Desktop conversation and audio experiments | `make run` |
| VE App. Chat | Android voice chat with Markdown | `make apk` |
| VE App. BasicChat | Minimal Android voice chat sample | `make basic-apk` |
| VE App. KonnyakuTalk | Android Japanese/English interpreter | [Setup (Japanese)](docs/KONNYAKUTALK.ja.md) |
| VE App. LanguageTrainer | Android AI language training with on-demand feedback, end-of-session review and listening-only mode | [Setup (Japanese)](docs/LANGUAGE_TRAINER.ja.md) |

LanguageTrainer initiates conversation with questions and offers hints or new topics during silence. Language level, idle delay and reasoning effort are configurable.

## Repository layout

- `apps/VEApp.*` — executable apps; folder and project names match.
- `shared/VoiceEngine.Conversation*` — app-only shared source, linked at compile time (not separate packages).
- `src/` and `adapters/` — reusable libraries and platform adapters.
- `tests/`, `tools/`, `mk/`, `docs/` — tests, build tooling and documentation.

Assembly names, Android application IDs, settings files and make targets are retained. v0.4.0 changes the public C# namespaces and UChat type names; see [API migration](docs/API-MIGRATION-v040.md). See [repository layout and migration](docs/REPOSITORY_LAYOUT.md).

## Quick start

Launch Tester on Debian/Ubuntu-based Linux:

```bash
sudo apt install git make python3 curl libportaudio2
git clone --branch v0.4.0 https://github.com/takago/VoiceEngine-DotNet.git
cd VoiceEngine-DotNet
make setup
make run
```

`make setup` installs the official Microsoft SDK under `~/.dotnet`. Enter the Realtime URL, model and API key in Tester's connection settings. Start with `halfDuplex`. Run `make prepare` to import existing private settings from `~/Downloads` without overwriting local files. See [AEC](docs/AEC.md) and [API examples](docs/QUICKSTART.md) for calibration.

Android requires the .NET Android workload and SDK/JDK (defaults: `~/Android/Sdk`, `~/Android/jdk`). Enable USB debugging and grant microphone permission. APKs are built locally.

```bash
make android-prepare
make trainer-apk
make install-trainer-apk
```

Use the other apps' build targets and corresponding install targets, e.g. `make install-apk` or `make install-basic-apk`. Existing `practice-*` targets remain supported. See the app-specific guides.

## VoiceEngine Libraries

| Library / adapter | Purpose | Distribution |
|---|---|---|
| `VoiceEngine.Core` | Realtime transport, audio DSP, AEC/VAD | NuGet / bundled in Unity / source |
| `VoiceEngine.Speech` | TTS HTTP, MP3/WAV decoding, level normalization | Source |
| `VoiceEngine.Desktop` | Desktop audio via PortAudio | Source |
| `VoiceEngine.Android` | Android audio and native AEC | Source |
| `VoiceEngine.StereoKit` | StereoKit integration | NuGet / source |
| Unity adapter | Unity integration (`VoiceEngine.Runtime`) | UPM |

NuGet files are GitHub release assets, not published on NuGet.org. Speech does not have a separate NuGet or UPM distribution.

### Integrate with .NET

See [package download and reference commands](docs/QUICKSTART.md#net-nuget). Minimal offline AEC example:

```csharp
using VoiceEngine.Core.Audio;

var aec = new AcousticEchoCanceller();
var reference = new float[aec.ReferenceHistorySamples];
var mic = new float[AcousticEchoCanceller.FrameSamples];
var output = new float[mic.Length];
aec.Process(reference, mic, output);
```

Supply time-aligned playback reference history for each 10 ms frame in real use. For voice chat, use `RealtimeEngine` and the appropriate audio adapter.

### Integrate with Unity

Package Manager → Add package from git URL:

```text
https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.4.0
```

[Minimal MonoBehaviour and settings](docs/QUICKSTART.md#unity) · [StereoKit](docs/QUICKSTART.md#stereokit). Do not combine with older MotionAI UPM packages embedding VoiceEngine.

## Documentation and development

[API examples](docs/QUICKSTART.md) · [Realtime](docs/UCHAT.md) · [AEC](docs/AEC.md) · [Android Chat (Japanese)](docs/CHAT-MARKDOWN-DEV.ja.md) · [Technical notes](TECHNICAL_NOTES.md) · [Changelog](CHANGELOG.md)

```bash
make audit build test stereokit
make pack unity-pack verify-dist
```

Full duplex, double talk and TTS streaming are experimental. Android uses native AEC, not the managed AEC. LanguageTrainer uses half-duplex for regular responses and playback. Device acoustics and backend compatibility vary. Unity Editor, Quest/IL2CPP, Windows and direct OpenAI integration need separate validation. Do not publish API keys, recordings or device settings.
