# VoiceEngine-DotNet v0.3.1 — development prerelease

- KonnyakuTalk 0.2.0: compact face-to-face interpretation UI, independent volume/language levels, three history layouts, card deletion and microphone pause.
- LanguagePractice 0.1.0: independent Android sample for AI conversation, optional corrections and translations, with its own application ID.
- Optional `VoiceEngine.Speech` source library: HTTP synthesis, MP3/WAV decoding, normalization and experimental streaming, without UI or platform dependencies. MP3 is the default; delivery can be configured independently for each endpoint. No separate Speech NuGet or UPM package in this release.
- Shared sample helpers are separated from app-specific cards and conversation control. Unused standalone STT diagnostics are removed; Realtime speech recognition remains in use.
- Core, AEC and existing adapter behavior are unchanged apart from version metadata. Existing Android application IDs remain unchanged; updates require the same signing key.

Experimental: actual acoustic performance and server compatibility depend on the environment. LanguagePractice uses half-duplex during AI response and playback. Streaming is experimental; existing explicit delivery choices are preserved. TLS verification should remain enabled. No server, model, credentials or Android APKs are included. Build Android apps locally. Unity Editor / IL2CPP and target-device verification remain separate from package checks.

Unity UPM: `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.3.1`. Do not combine with MotionAI packages embedding VoiceEngine. Core and StereoKit NuGet files are GitHub release assets, not NuGet.org publication.

[日本語README](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.1/README.ja.md) · [KonnyakuTalk](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.1/docs/KONNYAKUTALK.ja.md) · [LanguagePractice](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.1/docs/LANGUAGE_PRACTICE.ja.md)
