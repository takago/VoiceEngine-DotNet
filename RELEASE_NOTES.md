# VoiceEngine-DotNet v0.3.0 — development prerelease

- New Android application: **KonnyakuTalk 0.1.0** (Japanese/English face-to-face interpreter).
- Realtime audio input/text output, configurable Irodori and Kokoro TTS, MP3/WAV playback, optional SSE/WAV streaming, separate language volume, adjustable server VAD, native Android AEC, input buffering and diagnostics.
- Existing Chat, Basic Chat, Tester, Unity and StereoKit retain their existing behavior and dependency boundaries. Core adds opt-in text-only mode and microphone admission; Android adds an optional capture callback.
- KonnyakuTalk retains `jp.takago.voiceengine.interpreter` for upgrades from previews. Local settings and credentials are not included.

Experimental: buffered audio can still be dropped; capture during playback and streaming are disabled by default. Gateway, STT, TTS and actual Android devices require verification. TLS verification is enabled by default; disabling it is for trusted development only.

Unity UPM: `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.3.0`. Do not combine with MotionAI packages embedding VoiceEngine. Android APKs are not attached; build locally. NuGet packages are GitHub release assets, not NuGet.org publication.

[日本語README](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.0/README.ja.md) · [KonnyakuTalk guide](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.0/docs/KONNYAKUTALK.ja.md)
