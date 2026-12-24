# Repository layout and migration (v0.3.3)

[日本語](REPOSITORY_LAYOUT.ja.md) · [README](../README.md)

| Directory | Purpose |
|---|---|
| `apps/` | Executable VE Apps |
| `shared/` | App-only shared sources, linked at compile time |
| `src/` | Platform-independent libraries |
| `adapters/` | Android, Desktop, StereoKit and Unity integration |
| `tests/` | Smoke and regression tests |
| `mk/`, `tools/` | Build, distribution and validation tools |
| `docs/` | User guides and technical notes |

## VE Apps

Each app directory matches its `.csproj` basename.

| App | Source | Build |
|---|---|---|
| VE App. BasicChat | [VEApp.BasicChat](../apps/VEApp.BasicChat/) | `make basic-apk` |
| VE App. Chat | [VEApp.Chat](../apps/VEApp.Chat/) | `make apk` |
| VE App. KonnyakuTalk | [VEApp.KonnyakuTalk](../apps/VEApp.KonnyakuTalk/) | `make konnyaku-apk` |
| VE App. LanguageTrainer | [VEApp.LanguageTrainer](../apps/VEApp.LanguageTrainer/) | `make trainer-apk` |
| VE App. Tester | [VEApp.Tester](../apps/VEApp.Tester/) | `make tester` |

`shared/VoiceEngine.ConversationShared` contains common conversation data and processing, `shared/VoiceEngine.ConversationAndroid` Android settings and diagnostics, and `shared/VoiceEngine.ConversationUi` reusable UI helpers. They are not separate packages. Chat continues to link its existing BasicChat sources.

## Migration from v0.3.2

Update external scripts that reference old app directories to the paths above. Existing `practice-*`, `interpreter-*` and installation make targets remain available.

Android IDs, assembly names, namespaces, resource URIs, settings filenames and public library APIs are unchanged. The project files explicitly preserve assembly names. Updating an APK with the same signing key retains existing settings.

A new checkout does not automatically copy ignored local settings, fonts or build outputs. Build targets acquire fonts; use `make prepare` as needed to import local Tester settings. Android device settings need not be transferred again.

Run `make audit` to check layout, project references, linked sources and app identities. Actual builds and device tests are separate.
