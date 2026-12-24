# VoiceEngine-DotNet v0.3.3

Repository organization and maintenance release; no new conversation or DSP features.

- Align executable application directories and project filenames with `VEApp.*` names. Move app-only shared source to `shared/`.
- Preserve assembly names, root namespaces, Android IDs, resource URIs, settings and existing make targets.
- Update documentation, build references and structural audit.
- Update library/UPM version to 0.3.3; Android app versions: Chat and BasicChat 0.3.3, KonnyakuTalk 0.2.2, LanguageTrainer 0.2.1.

APK updates require the same signing key. Android APKs are built locally; NuGet packages are GitHub Release assets, not NuGet.org publication.

Unity UPM: `https://github.com/takago/VoiceEngine-DotNet.git#upm-v0.3.3`. Do not combine with MotionAI packages embedding VoiceEngine.

[日本語README](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.3/README.ja.md) · [Repository layout](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.3/docs/REPOSITORY_LAYOUT.md) · [LanguageTrainer](https://github.com/takago/VoiceEngine-DotNet/blob/v0.3.3/docs/LANGUAGE_TRAINER.ja.md)
