# VoiceEngine-DotNet

[日本語](README.ja.md)

A UI-independent C# realtime voice conversation engine with client-side acoustic echo cancellation. Extracted from MotionAI-DotNet v0.9.12. Core has no VRM, MotionAI, Unity or StereoKit dependency.

- 24 kHz PCM, resampling, adaptive AEC, delay tracking, near-end VAD, double talk, gain, onset buffering and send protection.
- OpenAI-compatible Realtime WebSocket client (OpenAI-Compat-Gateway is the integration target).
- Explicit audio setup using a user-provided TTS endpoint, profile management, opt-in rolling diagnostics and deterministic regression tests.
- Optional Unity and StereoKit device adapters. No platform-specific UI. No distributed speech assets. General noise suppression is not yet implemented.

## Build and use

Use the Microsoft SDK at `~/.dotnet/dotnet` (`make setup` if needed).

```sh
make audit build test stereokit
make pack           # local NuGet packages
make unity-pack     # standalone Unity package and tarball
make verify-dist    # inspect both distributions and run a NuGet consumer smoke test
```

See [API quick start](docs/QUICKSTART.md), [AEC](docs/AEC.md) and [Realtime API](docs/UCHAT.md). `settings.example.json` describes a standalone UChatSettings object; `audio-setup-tts.example.json` is the optional explicit setup configuration. Never commit keys or recordings.

Unity: install `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.1.0` or the generated `dist/Unity/package.json` or the local `.tgz` using Package Manager. **Do not install the standalone UPM alongside a MotionAI UPM that embeds VoiceEngine.** Use the embedded version there. StereoKit: use the `VoiceEngine.StereoKit` NuGet package or a ProjectReference. Both keep the existing C# namespaces (`MotionAI.DotNet`, `MotionAI.DotNet.UChat`, and adapter namespaces) for this extraction; the assembly/package identities are VoiceEngine.

## Status

0.1.0 development prerelease. Phase 2 regression and distribution checks and MotionAI Linux Unity/StereoKit runtime checks passed. Standalone UPM compilation, IL2CPP/Quest, other operating systems and direct OpenAI interoperability need separate verification. Full duplex/double talk are experimental. DSP math and defaults are unchanged. Avalonia Tester, LLM/TTS test generation, virtual acoustic simulation and calibration-free adaptation are future work.

MIT license: [LICENSE](LICENSE).
