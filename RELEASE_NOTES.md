# VoiceEngine-DotNet v0.4.1

- Standard GA Realtime WebSocket session and interruption handling; `gatewayExtensions` is no longer required.
- Select the transcription model explicitly, or omit it to use the Gateway profile default (OpenAI-Compat-Gateway v1.6.0).
- Preserve existing language settings, AEC and near-end VAD; improve playback cancellation and conversation history truncation.
- Legacy configuration migration retains compatible settings and drops obsolete extension fields. Review `voice`, `transcriptionModel` and UTF-8 `instructions` before connecting.
- NuGet and UPM IDs, Android application IDs and the v0.4.0 namespace layout are retained. Android version codes are increased.

Unity UPM: `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.4.1`

NuGet packages are GitHub release assets. Android APKs are development-signed; check signing compatibility before installing over an existing application. Unity and Android hardware behavior requires separate device testing. Full OpenAI Realtime API compatibility is not claimed.
