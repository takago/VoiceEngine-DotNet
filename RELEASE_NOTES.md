Development prerelease focused on Android VoiceEngine Chat.

- Streaming Markdown, colored text, tables, code, images (including HTTP and optional per-origin certificate exceptions), and external audio links.
- Independent settings, four themes, keyboard-aware layout, user-priority scrolling, clear local history, synthesized notifications and Android-native emoji.
- Fix Paint.SetTypeface compilation and duplicate text bubbles in shared ChatView.
- Core DSP and defaults unchanged; desktop Tester and Basic Chat remain available.

Full duplex/double talk remain experimental. Standalone Unity Editor, Quest/IL2CPP, Windows and direct OpenAI interoperability require separate validation. SVG and in-app media playback are not supported. Prefer valid TLS certificates; image certificate exceptions are intended for trusted development servers only.

Unity: https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.2.1

NuGet and UPM artifacts are attached; Android APKs are built and retained locally for device verification, not published as debug-signed binaries.
