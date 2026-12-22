# v0.2.0 (prerelease)

- Desktop PortAudio adapter and Avalonia Tester.
- Optional Core waveform telemetry and capture-thread live VAD/DTD tuning.
- Approximate offline trace replay and Android Avalonia Chat candidate.
- Consolidated Android build, standalone APK, AppCompat, private settings, speaker routing and continuous playback fixes from dev1.
- Basic Chat and Styled Chat share session logic and Android adapter; separate app IDs.
- Added TECHNICAL_NOTES.md. dev2 builds and Styled Chat hardware verification pending.

# Changelog

## v0.1.0 (development prerelease)

- Extract the managed audio pipeline, Realtime client, device adapters and regression tests from MotionAI-DotNet v0.9.12.
- Remove reverse dependencies in the transport and tests. Keep DSP math, profile format, public C# namespaces and defaults unchanged.
- Add standalone Unity UPM generation, NuGet distribution verification and API quick-start guides. Share runtime dependency and license staging with MotionAI. No duplicate device UI.
- Full duplex/double talk remain experimental. Standalone UPM and Quest validation are required before claiming support.
