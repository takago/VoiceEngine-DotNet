# リポジトリ構成と移行（v0.3.3）

[English](REPOSITORY_LAYOUT.md) · [README](../README.ja.md)

| ディレクトリ | 内容 |
|---|---|
| `apps/` | 独立して実行できるVE Apps |
| `shared/` | アプリ間の共通ソース（コンパイル時にリンク） |
| `src/` | プラットフォーム非依存ライブラリ |
| `adapters/` | Android，Desktop，StereoKit，Unity向けの統合 |
| `tests/` | smoke試験・回帰試験 |
| `mk/`・`tools/` | ビルド，配布，検査ツール |
| `docs/` | 利用ガイド・技術資料 |

## VE Apps

各アプリのフォルダ名と `.csproj` のベース名を揃えています．

| アプリ | ソース | ビルド |
|---|---|---|
| VE App. BasicChat | [VEApp.BasicChat](../apps/VEApp.BasicChat/) | `make basic-apk` |
| VE App. Chat | [VEApp.Chat](../apps/VEApp.Chat/) | `make apk` |
| VE App. KonnyakuTalk | [VEApp.KonnyakuTalk](../apps/VEApp.KonnyakuTalk/) | `make konnyaku-apk` |
| VE App. LanguageTrainer | [VEApp.LanguageTrainer](../apps/VEApp.LanguageTrainer/) | `make trainer-apk` |
| VE App. Tester | [VEApp.Tester](../apps/VEApp.Tester/) | `make tester` |

`shared/VoiceEngine.ConversationShared` は履歴などの共通データ処理，`shared/VoiceEngine.ConversationAndroid` はAndroid固有の設定・診断，`shared/VoiceEngine.ConversationUi` は共通UI部品です．独立したNuGetパッケージではありません．ChatとBasicChatの共有ソースは既存方式（BasicChatからのリンク）を維持します．

## v0.3.2からの移行

旧フォルダを直接参照する外部ビルドスクリプトは，上表のパスへ更新してください．`make practice-*`，`make interpreter-*` と既存のインストール用ターゲットは引き続き使用できます．

Android ID，既存のアセンブリ名・名前空間，リソースURI，設定ファイル名，ライブラリの公開APIは変更しません．アセンブリ名は `.csproj` で明示しています．同一署名鍵でAPKを上書きインストールすれば，既存設定を引き継げます．

新しい作業コピーには無視対象のフォント・ビルド出力・ローカル設定は自動コピーされません．フォントはビルドターゲットで取得し，Tester等のローカル設定は必要に応じて `make prepare` で導入してください．Android端末内の設定は転送し直す必要はありません．

`make audit` で構造，プロジェクト参照，リンクされたソース，アプリIDなどを検査できます．実際のビルド・実機試験は別途必要です．
