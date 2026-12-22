# VoiceEngine-DotNet

[日本語](README.ja.md)

Managed C# voice processing and an OpenAI-compatible Realtime WebSocket client, extracted from MotionAI-DotNet v0.9.12. Local 0.1.0 candidate; not yet verified after extraction.

- 24 kHz PCM, resampling, adaptive AEC, delay tracking, near-end VAD, double talk and send protection.
- Explicit audio setup using user-provided OpenAI-compatible TTS; profile load, opt-in rolling diagnostics, deterministic test harnesses.
- No dependency on MotionAI, VRM, Unity or StereoKit in `VoiceEngine.Core`. The optional StereoKit project uses StereoKit; the Unity source adapter is staged by the MotionAI package builder in this first integration.
- Existing C# namespaces (`MotionAI.DotNet` and `MotionAI.DotNet.UChat`) are deliberately kept for the first extraction. There are no wrapper copies of the DSP.

## Build and test

Use the Microsoft SDK installed at `~/.dotnet/dotnet` (see `make setup` if not installed).

```sh
make audit
make build
make test
make stereokit
```

`make pack` creates local NuGet packages. `make test` does not need microphones, TTS, Gateway or VRM. For Realtime integration and setup use the [Realtime guide](docs/UCHAT.md) and [AEC guide](docs/AEC.md). `settings.example.json` contains a standalone serialized UChatSettings object, not the MotionAI outer settings. `audio-setup-tts.example.json` documents the separate TTS config; copy it to `audio-setup-tts.json` and supply your own API settings only when needed. Never commit credentials or recorded speech.

## Next steps

Standalone Unity UPM packaging, a minimal interactive test app, LLM/TTS-generated test corpora, a CLI simulation runner, Avalonia Tester, and calibration-free adaptive learning are follow-up work. Full duplex/double talk remain experimental; direct OpenAI compatibility and Quest/IL2CPP require independent validation. The initial extraction intentionally leaves DSP math, calibration and default values unchanged.

License: MIT; see [LICENSE](LICENSE).
