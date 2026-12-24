# VoiceEngine-DotNet v0.3.2

- Unified app names: VE App. Tester, Chat, BasicChat, KonnyakuTalk and LanguageTrainer (formerly LanguagePractice).
- LanguageTrainer 0.2.0: AI-initiated conversation, level-aware questions, configurable silence assistance, conservative activity checks and cancellation, and optional reasoning effort for its Chat Completions model. Auto omits `reasoning_effort`.
- LanguageTrainer consumes committed STT transcripts directly (`create_response=false`), generates plain-text replies, and updates translations and optional feedback independently of TTS. Auxiliary calls omit reasoning effort; incomplete auxiliary results never block a reply. Realtime backend must support STT completion events.
- LanguageTrainer separates session setup from system settings, supports continuous conversation, on-demand per-card assessment with three ratings, and end-of-session review of the retained transcript. Original-only and listening-only display remain available. Assessment failures do not prevent continuing.
- Compact conversation UI and separated dialogue client / conversation policy. The speech library and AEC algorithms are unchanged. KonnyakuTalk 0.2.1 retains its interpreter pipeline; its JSON parser accepts common model-output wrappers.
- Existing Android IDs, package names, namespaces, project paths and settings are retained. APK updates require the same signing key. Existing `practice-*` make targets still work; `trainer-*` aliases are available.
- Reorganized English/Japanese documentation and added regression cases for request parameters, idle policy and Realtime input guard.

LanguageTrainer uses half-duplex for normal responses and playback. Its proactive questions are guarded by local PCM activity and server state, but detection and network timing cannot guarantee perfect interruption avoidance. Full-duplex AEC, TTS streaming and backend compatibility remain experimental. Unity Editor / IL2CPP and target-device validation remain separate from package checks. No server, models, credentials or Android APKs are included; build Android apps locally.

Unity UPM: `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.3.2`. Do not combine with MotionAI packages embedding VoiceEngine. Core and StereoKit NuGet files are GitHub release assets, not NuGet.org publication.

[日本語README](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.2/README.ja.md) · [KonnyakuTalk](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.2/docs/KONNYAKUTALK.ja.md) · [LanguageTrainer](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.2/docs/LANGUAGE_PRACTICE.ja.md)
