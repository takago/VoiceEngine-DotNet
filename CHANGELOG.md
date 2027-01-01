# Changelog

## v0.4.1

- Use standard GA Realtime WebSocket session and interruption events without Gateway-specific flags.
- Support explicit transcription model selection and preserve language/prompt settings. Empty model and voice values use compatible server defaults.
- Preserve legacy settings migration, client-side AEC and near-end VAD. Improve playback cancellation and conversation truncation.
- Update Tester settings, regression tests and migration documentation.

## v0.4.0 (development candidate)

- Breaking source/binary API change: move audio types to `VoiceEngine.Core.Audio`, realtime types to `VoiceEngine.Core.Realtime`, and device adapters to `VoiceEngine.Unity` / `VoiceEngine.StereoKit`. Rename UChat types to Realtime.
- Keep package IDs, Unity assembly identity, Android application IDs, settings JSON and audio profile paths. Recompile clients. No intentional DSP or protocol changes.


## v0.3.3

- Align executable app directories and project filenames with VEApp.* names. Move shared app sources to shared/.
- Preserve assembly names, root namespaces, Android IDs, resource URIs, settings and existing make targets.
- Update build references, packaging versions, docs and structural audits. No audio or conversation algorithm changes.

## v0.3.2

- LanguageTrainer: separate session setup, on-demand card assessment with three ratings and end-of-session review, and listening-only display with individual reveals.
- Standardize application display names as VE App. …; rename LanguagePractice to LanguageTrainer without changing Android IDs, project paths or settings.
- Add opening questions, level-aware prompts, optional silence assistance (5–60 seconds, up to three attempts) and cancellation on learner activity.
- Add Chat Completions reasoning effort (auto/none/low/medium/high), preserving omission for auto.
- Separate dialogue HTTP client and local conversation policy; add conservative input-state and microphone admission guards.
- Use direct STT and plain-text conversation replies; translate and correct separately without blocking playback.
- Keep speech delivery and AEC algorithms unchanged; tolerate common JSON wrappers in the interpreter. Android acoustic and backend interoperability require device testing.
- Restructure documentation and add policy/wire/transport regression cases.

## v0.3.1 (development prerelease)

- Improve KonnyakuTalk UI, history layouts, per-language volume and language levels, and microphone pause.
- Add LanguagePractice as an independent Android sample.
- Separate optional VoiceEngine.Speech from sample UI and platform code; prefer MP3 and configure delivery per endpoint.
- Remove unused standalone STT diagnostics, share generic helpers, retain app-specific cards and conversation control.
- Add mock HTTP speech regression coverage and dependency-boundary checks.

## v0.3.0 (development prerelease)

- Add KonnyakuTalk 0.1.0, an experimental Android Japanese/English interpreter.
- Opt-in Realtime text-only responses, raw microphone admission API and Android capture callback; existing audio-mode defaults unchanged.
- Separate TTS, MP3/WAV, optional SSE/WAV streaming, per-language volume, input buffering, VAD controls, native AEC and independent diagnostics.
- Preserve Android application ID and existing settings from Interpreter previews.
- NLayer and fetched Noto Sans fonts are confined to KonnyakuTalk; Core and Unity dependency boundaries are unchanged.
- Device and backend interoperability still require verification.

## v0.2.4 (development prerelease)

- Integrate C: no automatic post-AEC gain, near-evidence send policy, 200 ms default lookahead.
- Keep configured lookahead during profile load and calibration; keep saved coefficients and VAD sensitivity.
- Retain deterministic offline replay and stress tests; no experimental comparison UI.
- Keep four waveform panels stable as conversation text grows; add aligned color legends for Far, near VAD, DTD and local send.
- Simplify Tester session lifecycle and improve profile review. Full duplex and double talk remain experimental.
- Low-level AecSendGuard gain API removed; direct users must update and rebuild.

## v0.2.4-dev2 (development candidate)

- Consolidate Tester session kinds and command permissions; remove obsolete text-only quality assessment.
- Share device/session cleanup and observe timer-driven asynchronous transitions. Cancel Realtime connection/replay waits on window close.
- Keep fix11 setup layout, profile approval, grading thresholds and DSP unchanged. Add permission regression cases; local build and device verification required.

## v0.2.4-dev1 (development)

- Timestamp-based Tester waveforms, gap indicators, per-frame RMS/peak, effective tuning, memory and bounded event histories.
- Regression coverage for telemetry, gaps, backward reanchors, PCM parity and existing reference-missing CSV fields.
- No DSP/default or platform adapter audio changes. Runtime/build verification required.

## v0.2.3 (development)

- Expose existing Unity microphone capture and bounded PCM frame queue APIs for independent UPM consumers.
- No DSP algorithm or default changes. Runtime validation pending.

- Refactor Android Chat presentation, theme, settings, keyboard layout and media actions.
- Extract external media URL/TLS policy and fetch logic; share history and local settings with Basic Chat.
- Reduce unnecessary bubble rebuilds; cancel detached image requests, manage bitmap/emoji lifetimes and UI timers.
- Extend ChatMediaSmoke with history and media policy regression coverage; update documentation.
- No new user-facing features or DSP/default/protocol changes. Full duplex/double talk remain experimental.

# v0.2.1 (development prerelease)

- Android Styled Chat: streaming Markdown, colored text, tables, code, external raster images and audio links; optional origin-scoped TLS exceptions for images.
- Independent settings page, four persistent themes, keyboard-aware layout, manual-scroll priority and jump to latest.
- Local display history clearing, synthesized message sound, Android-native emoji rendering.
- Fix Android Paint.SetTypeface binding and duplicate text messages in shared ChatView.
- No DSP algorithm or default changes. Full duplex/double talk remain experimental; standalone Unity/Quest and Windows validation remain open.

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
