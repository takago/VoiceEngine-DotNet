# VE App. KonnyakuTalk / VE App. LanguageTrainer の責務と依存関係

音声合成をアプリや UI から分離し，`src/VoiceEngine.Speech` を独立した .NET 10 ライブラリとして両アプリから参照します．Avalonia・Android・Core・アダプタへの依存はなく，MP3 デコード用 NLayer の依存はこのライブラリだけが持ちます．既存 Core / Unity / StereoKit / Chat には依存を追加しません．現段階では新規 NuGet / UPM の配布対象にせず，ソースから ProjectReference で利用する試験的なライブラリです．

| 所在 | 役割 |
|---|---|
| `src/VoiceEngine.Speech/TtsClient.cs` | HTTP 音声合成・SSE/WAV ストリーミング，PCM の取得 |
| `src/VoiceEngine.Speech/TtsConfig.cs` | 単一の音声合成接続設定 |
| `src/VoiceEngine.Speech/SpeechHttp.cs` | HTTP クライアント・通信エラーの説明（会話生成でも利用） |
| `src/VoiceEngine.Speech/PcmWave.cs` | PCM16 WAV の変換（翻訳プロトコルから分離） |
| `src/VoiceEngine.Speech/TtsAudioDecoder.cs` / `TtsLevel.cs` | MP3/WAV デコード・音量補正 |
| `shared/VoiceEngine.ConversationShared` | 履歴のデータ構造・集約，翻訳プロトコル，マイク保留，日英音声設定の組 |
| `shared/VoiceEngine.ConversationUi` | 汎用の設定欄，音量ボタン，フォールド等（Avalonia） |
| `shared/VoiceEngine.ConversationAndroid` | Android の設定ファイル保存，試聴用 MediaPlayer |
| `apps/VEApp.KonnyakuTalk/InterpreterCards.cs` | 対面通訳固有のカード表示 |
| `apps/VEApp.LanguageTrainer/PracticeCards.cs` | 会話練習固有のカード表示・添削 |

アプリ用の共通ファイルは引き続き各アプリへリンクしてコンパイルします．会話カードは各アプリ固有の責務なので，意図的に類似コードを残し，独立して変更できます．対面レイアウト，話者判定，マイク保留・再送と，会話生成・添削・半二重制御は従来どおり分離しています．

音声ライブラリのストリーミング API は言語ではなく `TtsStreamFormat` (`SseAudioFiles` / `PcmWave`) で方式を指定します．SSE は Irodori 互換の音声ファイルチャンク形式，WAV は Kokoro 互換の PCM16 ストリームを想定しています．各接続先の `TtsConfig.Delivery` により `Mp3`（既定），`Wav`，`SseWave`，`PcmWaveStream` を選択し，`SynthesizeTo` で処理を振り分けます．SSE・WAV ストリームは試験機能です．MP3 の逐次デコードは未対応です．音量，配色，カード寸法，ApplicationId，設定ファイル名と JSON キーは維持しています．

## 試験

`make audit` で依存関係の境界を確認します．`make konnyaku-test practice-test` で既存の履歴・マイク保留・音量補正と，独立ライブラリの模擬 HTTP 応答（MP3/WAV，SSE/WAV，異常応答，キャンセル）を確認します．実サーバや API キーは不要です．

`make konnyaku-apk practice-apk` の後，実機で設定保存，言語切替，通訳・練習，カードの翻訳・再生・削除，音量，マイク停止，通常と試験的ストリーミングの再生を確認してください．

## v0.3.2の追加構成

LanguageTrainer固有の `PracticeDialogueClient`（Chat Completions），`PracticeConversationController`（会話支援ポリシー・PCM活動判定），`PracticeProactive`（UIとの連携）を追加しました．`VoiceEngine.Speech` は変更せず，音声合成・デコードを引き続き担当します．Coreの `InputPending` と `TryHoldMicrophoneWhenIdle` は任意のローカル自動発話に利用できる状態確認・排他的マイク保護です．既存の `Busy` の意味と通常の送受信動作は変更していません．
