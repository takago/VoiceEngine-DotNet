Development prerelease focused on refactoring Android VoiceEngine Chat and shared Basic Chat components.

- Separate chat presentation, settings, theme, keyboard and media actions.
- Share history and local settings, isolate external media access, reduce unnecessary redraws and improve image/emoji lifecycle handling.
- Add history and media policy regression coverage. Existing chat features and settings formats are retained.
- No Core DSP, default, protocol or app identity changes. Desktop Tester remains available.

Full duplex/double talk remain experimental. Standalone Unity Editor, Quest/IL2CPP, Windows and direct OpenAI interoperability require separate validation. SVG and in-app media playback remain unsupported. Image certificate exceptions are opt-in and origin-scoped; prefer valid TLS certificates.

Unity: https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.2.2

NuGet and UPM artifacts are attached; Android APKs are built and retained locally for device verification, not published as debug-signed binaries.
