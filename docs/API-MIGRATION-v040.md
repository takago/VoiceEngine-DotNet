# VoiceEngine v0.4.0 API migration

v0.4.0 is a breaking source and binary API naming change. Rebuild dependent applications; MotionAI v0.9.19 is the matching consumer. No compatibility aliases for the old names are provided.

| Previous namespace | New namespace |
|---|---|
| `MotionAI.DotNet` | `VoiceEngine.Core.Audio` |
| `MotionAI.DotNet.UChat` | `VoiceEngine.Core.Realtime` |
| `MotionAI` (VoiceEngine Unity adapter only) | `VoiceEngine.Unity` |
| `MotionAI.StereoKit` (VoiceEngine audio adapter only) | `VoiceEngine.StereoKit` |

| Previous type | New type |
|---|---|
| `UChatEngine` | `RealtimeEngine` |
| `UChatSettings` | `RealtimeSettings` |
| `UChatSettingsConverter` | `RealtimeSettingsConverter` |
| `UChatAudioProcessor` | `RealtimeAudioProcessor` |
| `UChatAudioMode` | `RealtimeAudioMode` |
| `UChatTool` | `RealtimeTool` |
| `UChatResponseSnapshot` | `RealtimeResponseSnapshot` |
| `UnityUChatAudio` | `UnityRealtimeAudio` |
| `StereoKitUChatAudio` | `StereoKitRealtimeAudio` |

```csharp
using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;

var aec = new AcousticEchoCanceller();
using var session = new RealtimeEngine(new RealtimeSettings());
```

`VoiceEngine.Unity.VoicePcmEncoder` is the Unity adapter wrapper; `VoiceEngine.Core.Audio.VoicePcmEncoder` is the core encoder. Use a qualified name or an alias when importing both.

The NuGet IDs `VoiceEngine.Core` and `VoiceEngine.StereoKit`, the UPM ID `jp.takago.voiceengine`, Unity assembly `VoiceEngine.Runtime`, settings keys and profile paths are intentionally retained. In particular `LocalApplicationData/MotionAI/aec` remains the historical default StereoKit profile path. Unity script GUIDs are retained when files move. Custom scenes and serialized type references still need verification. Android application IDs and signing keys must stay the same to update installed apps.

`make test` now runs `tests/RealtimeSmoke`; the old test directory is retired. Historical documents and the original extraction provenance retain their original terminology.
