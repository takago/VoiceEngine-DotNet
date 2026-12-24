# Acoustic echo cancellation (AEC) — VoiceEngine v0.1.0

[日本語](AEC.ja.md)

Unity and StereoKit share a managed 24 kHz mono pipeline with no native AEC dependency. Full duplex and double talk remain experimental. Gateway VAD and Realtime PCM transport are unchanged.

## Configuration

Set `Client_Internal_Param.audioMode` to `aecFullDuplex` (default), `halfDuplex`, or `fullDuplex`. Disconnect before changing modes or tuning. `aecAutoTune` applies saved VAD sensitivity when enabled. Manual application defaults are sensitivity 0.50, lookahead 200 ms, 1024 taps, and maximum delay 500 ms. See the [Japanese guide](AEC.ja.md) for all settings.

## Audio setup

Connect only loads a current setup profile silently. Missing or invalid profiles activate local half-duplex protection. Start Audio Setup explicitly while disconnected and follow its TTS and visual instructions. It measures ambient noise, speech, the acoustic path, simultaneous speech and speech immediately after playback. The final PCM is evaluated by the same pipeline as live conversation. Save a profile only on success; cancellation or failure must not overwrite a previous result. Current profiles (`SetupVersion=1`) made by v0.9.11 remain supported. The retired three-stage calibration and its public SDK APIs are removed in the original MotionAI v0.9.12; old profiles require fresh setup.

## Pipeline and diagnostics

Capture is processed in 10 ms frames and transported in the existing 20 ms PCM chunks. A bounded timestamped reference buffer associates capture and playback using a monotonic clock; device timestamps are estimates. Interrupting playback invalidates future reference samples, not learned coefficients. DTD for adaptation is separate from send permission. Residual suppression and onset recovery operate in the shared pipeline. The configured lookahead takes precedence over the saved measurement value, and setup evaluates that configured delay. No automatic post-AEC amplification is applied. Lookahead adds latency; ERLE should not be confused with muting the final send stream. Device clock drift, nonlinear echo and quiet double talk require hardware testing.

Recording is disabled by default. Explicitly enable `aecRecordWav` to retain the last 60 seconds in memory. The diagnostic save action or disconnect writes local WAVs for microphone, render reference, AEC output and final PCM, with frame/event logs and profile metadata under `aec/traces`. These recordings may contain private speech.

```sh
make test-aec
make audit
make test
~/.dotnet/dotnet run -c Release --project tests/AecSmoke -- --replay-setup /path/to/aec-stem /path/to/profile.json
```

The trace stem excludes suffixes such as `-mic.wav`. Replay is approximate because it cannot reconstruct DSP state from before the trace. Test existing profiles, false interruptions, barge-in, explicit setup, cancellation/retry, reconnection, recording and audio-device lifecycle on each device. Quest requires separate verification.
