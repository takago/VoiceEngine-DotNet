# VoiceEngine-DotNet

> v0.2.3 development: expose the existing Unity microphone capture and PCM frame queue APIs. MotionAI v0.9.14 uses the separate UPM. Do not combine it with older MotionAI packages embedding VoiceEngine. DSP and defaults are unchanged.

[日本語](README.ja.md)

A UI-independent C# realtime voice conversation engine with client-side acoustic echo cancellation. Extracted from MotionAI-DotNet v0.9.12. Core has no VRM, MotionAI, Unity or StereoKit dependency.

- 24 kHz PCM, resampling, adaptive AEC, delay tracking, near-end VAD, double talk, gain, onset buffering and send protection.
- OpenAI-compatible Realtime WebSocket client (OpenAI-Compat-Gateway is the integration target).
- Explicit audio setup using a user-provided TTS endpoint, profile management, opt-in rolling diagnostics and deterministic regression tests.
- Optional Unity and StereoKit device adapters, Avalonia desktop Tester and two Android Chat applications. No distributed speech assets. General noise suppression is not yet implemented.

## Build and use

Use the Microsoft SDK at `~/.dotnet/dotnet` (`make setup` if needed).

```sh
make audit build test stereokit
make pack           # local NuGet packages
make unity-pack     # standalone Unity package and tarball
make verify-dist    # inspect both distributions and run a NuGet consumer smoke test
```

See [API quick start](docs/QUICKSTART.md), [AEC](docs/AEC.md) and [Realtime API](docs/UCHAT.md). `settings.example.json` describes a standalone UChatSettings object; `audio-setup-tts.example.json` is the optional explicit setup configuration. Never commit keys or recordings.

Unity: install `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.2.3` or the generated `dist/Unity/package.json` or the local `.tgz` using Package Manager. **Do not install the standalone UPM alongside a MotionAI UPM that embeds VoiceEngine.** Use the embedded version there. StereoKit: use the `VoiceEngine.StereoKit` NuGet package or a ProjectReference. Both keep the existing C# namespaces (`MotionAI.DotNet`, `MotionAI.DotNet.UChat`, and adapter namespaces) for this extraction; the assembly/package identities are VoiceEngine.

## v0.2.2 development prerelease

Android VoiceEngine Chat retains streaming Markdown, external images and audio links, four themes, keyboard-aware layout, user-priority scrolling, local history clearing, notification sounds and native emoji rendering. Basic Chat shares the duplicate-text fix. See [Chat guide](docs/CHAT-MARKDOWN-DEV.ja.md) and [technical notes](TECHNICAL_NOTES.md).

Build Android apps with `make apk` / `make basic-apk`; install using `make install-apk` / `make install-basic-apk`. The Avalonia desktop Tester remains available via `make run`. Core DSP and defaults are unchanged. Full duplex/double talk are experimental. Standalone Unity Editor, Quest/IL2CPP, Windows and direct OpenAI interoperability still require verification. External audio opens an external player; SVG and in-app audio playback are not supported. Certificate exceptions for images are opt-in and origin-scoped; prefer valid certificates.

v0.2.2 refactors Chat UI responsibilities, shared history and local settings, external media access and image/emoji lifecycle management. It avoids unnecessary bubble rebuilds. Core DSP, defaults, app IDs and protocol are unchanged.

Development: Android Chat internals, shared history and media policy are described in [the Chat guide](docs/CHAT-MARKDOWN-DEV.ja.md). Run `make test-chat-media` for desktop regression tests without the Android workload.

MIT license: [LICENSE](LICENSE).
