# VoiceEngine-DotNet v0.2.4 — development prerelease

- Remove automatic post-AEC amplification; use continuous near-end evidence in the existing send decision.
- Default onset lookahead: 200 ms; explicit settings take precedence over stored lookahead. Default near-end VAD sensitivity: 0.50; valid device-specific profiles remain usable. FIR length, DTD, fixed coefficients and onset recovery are retained.
- Tester: clearer calibration result comparison, simpler session lifecycle, stable waveform area with scrolling conversation, and aligned color legends for Far, near VAD, DTD and local send.
- Add deterministic replay and seven synthetic stress scenarios. Synthetic frame metrics are not speech recognition accuracy or a guarantee of real-world echo rejection.

**Compatibility:** low-level `AecSendGuard` gain API removed; direct callers must update and rebuild. Existing UChat settings and audio profiles remain readable. Recalibration is recommended if the device or room changes; low microphone levels may require OS/device adjustment.

Unity UPM: `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.2.4`. Do not combine with MotionAI packages that embed VoiceEngine. Full duplex / double talk remain experimental. Unity Editor, Quest/IL2CPP, Android device runtime, Windows and direct OpenAI interoperability require separate verification. Android APKs are not attached. NuGet packages are GitHub release assets, not a NuGet.org publication.

日本語：[README.ja.md](https://github.com/takago/VoiceEngine-DotNet/blob/v0.2.4/README.ja.md)．
