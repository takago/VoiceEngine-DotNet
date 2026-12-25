# VoiceEngine-DotNet v0.4.0 — development candidate

Breaking C# API naming migration. No intentional changes to DSP, audio algorithms, transport events, JSON settings or audio profile storage. All consumers must be recompiled against the new namespaces and type names.

- `VoiceEngine.Core.Audio` and `VoiceEngine.Core.Realtime` replace the old MotionAI namespaces.
- Unity and StereoKit adapter namespaces are `VoiceEngine.Unity` and `VoiceEngine.StereoKit`.
- UChat types become Realtime types; test project `RealtimeSmoke` replaces `UChatSmoke`.
- Maintain NuGet/UPM package IDs, Unity assembly name, Android application IDs, existing app settings and signing requirements.
- Android version codes increase; display versions are aligned to 0.4.0.

See [API migration](docs/API-MIGRATION-v040.md). Validate all desktop/Android builds, distribution packages, Unity Editor and device operation before release.
