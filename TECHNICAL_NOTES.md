# VoiceEngine-DotNet 技術ノート

対象：v0.2.2（過去の開発経緯を含む）．この文書は導入ガイドではなく，設計上の注意点，実機で発生した問題，原因の切り分け方法，再発防止策を記録する．

## 1．開発環境と構成

- Linuxを主開発環境とする．.NET SDKはMicrosoft公式インストーラーによる `~/.dotnet/dotnet` を使用する．apt版SDKには依存しない．`global.json` のSDK条件を満たすこと．dev1のAndroidビルド成功時のユーザ環境は .NET SDK 10.0.405．
- Android SDKは `~/Android/Sdk`，JDKは `~/Android/jdk` を既定とする．`make android-prepare` でAndroid workloadを準備する．PC版solutionにAndroidプロジェクトを含めない．
- Coreは `netstandard2.1;net10.0` を維持し，Avalonia，PortAudio，Android，Unity，StereoKitに依存しない．既存C#名前空間も維持する．
- Androidアダプターは `adapters/Android/AndroidAudio.cs`，会話・設定・状態管理は `apps/VEApp.BasicChat/ChatView.cs`．BasicLayoutとStyledLayoutは別ファイルで，双方が同じ会話コードとActivityをコンパイルする．音声処理の二重実装を避ける．
- Basic ChatのIDは既存の `jp.takago.voiceengine.chat`（dev1からの更新用）．新UIのChatは `jp.takago.voiceengine.chat.styled`．同一端末に共存できる．署名鍵が同じなら `adb install -r` で既存データを維持する．新UIは別のアプリ専用設定を持つ．

## 2．Android開発で実際に遭遇した問題（2026-12-23）

### 2.1 C#の名前空間衝突（CS0234 / CS1503 / CS0104）

Androidの型をアプリ側の名前空間として誤解決した．`Android.Media.Stream` を `global::Android.Media.Stream` として明示する．これに伴い `AudioTrack` のコンストラクタ解決エラーも解消した．

Android workloadのglobal usingとAvaloniaのGUI型が衝突した．`CheckBox`，`Button`，`ProgressBar`，`Orientation` は明示的にエイリアスを定義する．新しいGUIでも曖昧な型を避ける．

```csharp
using Button = Avalonia.Controls.Button;
using Orientation = Avalonia.Layout.Orientation;
```

`AudioTrack` の旧コンストラクタはAPI 26以降で非推奨（CA1422）．dev1でビルド成功した方式をdev2でも維持する．将来的には `AudioAttributes` / `AudioFormat` を使うBuilder APIへ移行するが，音声経路の回帰試験と同時に行う．

### 2.2 Debug APK単体インストール時に起動直後SIGABRT

実機ログ：`No assemblies found in .../.__override__/arm64-v8a ... Assuming this is part of Fast Deployment. Exiting...`．Fast Deployment用のAPKに必要な.NETアセンブリが入っていなかった．マイク許可や接続設定とは無関係．

両Androidプロジェクトに以下を設定する．Makefileからも明示する．

```xml
<EmbedAssembliesIntoApk>true</EmbedAssembliesIntoApk>
<AndroidEnableFastDeployment>false</AndroidEnableFastDeployment>
```

変更直後は該当アプリのbin/objを削除して再ビルドする．アセンブリが個別DLLではなくassembly store/blob形式で格納されることもあるため，単にDLLが見えないだけで異常と判断しない．APK単体で起動できることが最終判定．

### 2.3 AppCompatテーマの設定漏れ

実機ログ：`java.lang.IllegalStateException: You need to use a Theme.AppCompat theme (or descendant) with this activity.`

`AvaloniaMainActivity<ChatApp>` はAppCompat系のActivityである．`@android:style/Theme.Material.NoActionBar` は代替にならない．Activity属性を `Theme="@style/Theme.AppCompat.DayNight.NoActionBar"` に変更したところ，実機起動が成功した．Avalonia内の `FluentTheme` とAndroid Activityのテーマは別の設定である．

### 2.4 Incremental Installと連続クラッシュ警告

`App crashed on incremental package ... which is 100% loaded` はクラッシュ後のActivityManagerの記録であり，それ単独で原因を特定できない．実際にはAppCompatテーマの例外が原因だった．再現条件を揃えるため，通常の `adb install -r --no-incremental` を使用する．アンインストールはアプリ内設定を消すため，必要な場合だけ実施する．

### 2.5 接続設定をスマートフォンへ転送する

`tools/android_settings.py` はMotionAI設定の `chat` オブジェクト（または単体形式）からRealtime設定とクライアント設定を取得する．ADB標準入力と `run-as` で対象アプリの `files/voiceengine-import.json` へ転送し，テンポラリファイルから置換する．転送時には対象アプリを停止する．次回起動時に読み込む．PC側元ファイルは変更しない．

```sh
make basic-android-settings  # 既存IDのBasic Chat
make android-settings        # 新IDのChat
```

この方法はデバッグ署名・debuggable APKが前提．Release版の一般配布には，別途安全なインポート機能を実装する必要がある．APIキーはAPK・Git・コマンドライン・ログに含めない．端末上の転送済みJSONはアプリ専用領域にあるが，暗号化ストレージではない．ADB認可と端末の保護が必要．APIキーをスクリーンショットや診断ログに載せない．スマートフォンからはPCのlocalhostへ直接接続できないので，スマートフォンから到達可能なwss接続先を設定する．TLS検証を無効化しないこと．

## 3．Android音声入出力の注意点

### 3.1 サンプルレート，PCM，スレッド

- Realtime APIは24 kHz mono signed PCM16 LE，通信単位は通常20 ms（480 samples / 960 bytes）．C# AECの内部処理は10 ms（240 samples）．
- Androidのネイティブ入出力は48 kHzを優先し，対応しない場合は24 kHzを試す．マイクは `VoicePcmEncoder` で24 kHzへ変換する．再生は現在の簡易2倍サンプル複製（48 kHz時）．高品質リサンプリングは今後の課題．
- AudioRecordとAudioTrackには専用ワーカースレッドを設ける．GUIの更新とは分離する．ブロッキング書き込みをGUIスレッドで行わない．
- 現在のAndroidアダプターは半二重，Android標準AEC（端末依存），AECなしFull duplexを提供する．Pure C# AEC用のAndroidキャリブレーションと正確な再生参照時刻は未実装．Full duplexはイヤホン前提．端末側の前処理を完全に無効化できるとは限らない．

### 3.2 音声が聞こえない場合：AudioTrackのバッファ

**実機での重要な知見**：dev1では録音とサーバの応答は得られる一方，音が出なかった．旧実装は約40 ms分（`rate/25` samples）の書き込み済みデータがあると追加書き込みを待機していた．AudioTrackのMODE_STREAMは再生開始閾値までバッファが埋まらないと再生を始めない場合がある．再生位置が進まないまま書き込みも停止する循環待ちが起こり得る．

修正：20 ms単位のPCMを，音声がない間もゼロ埋めして供給し続ける．`AudioTrack.Write` のブロッキング動作をバックプレッシャーとして利用する．固定40 ms制限を廃止する．この変更を含むv2パッチ適用後にユーザのAndroid実機で音声出力が成功した．ただし再生開始閾値の実測はしていないため，原因の細部は推定である．

短い音声や無音区間でも供給が止まらないことが重要．一方，書き込み済みのバッファは割り込み遅延となる．実装では `Audio.Epoch` の変化で `Pause()` → `Flush()` → `Play()` を行う．古いepochの音声は破棄する．実機でキャンセル応答時間，無音時CPU負荷，アンダーランを検証する．`PlaybackHeadPosition` は32 bitカウンタなので，長時間セッションでのwrapやFlush後の基準時刻は今後の検証事項．

`MarkAudioDelivered` は実際に書き込めたサーバ音声のサンプル数だけに対して呼び出す．ゼロ埋めや試験音をサーバ応答として計上しない．物理DAC再生完了を保証するものではない．

### 3.3 出力経路と標準AEC

Android標準AECモードではAudioManagerを `InCommunication` にし，API 31以降では `SetCommunicationDevice` で内蔵スピーカーを選択する．古い端末ではSpeakerphoneOnを使用する．終了時に音声経路・AudioManagerモードを復元する．電話用受話口・通話音量とメディア音量は異なる．端末のBluetoothやイヤホン接続状態も確認する．

標準AECが利用できない端末では開始を失敗として扱う．Android標準AECと独自AECの比較時には，音量・端末位置・部屋・処理前条件を揃える必要がある．現在はAndroid Pure C# AECモードを提供していない．

### 3.4 音声診断ログの読み方

```sh
adb logcat -s VoiceEngineAudio:I
# または make android-audio-log
```

| 項目 | 意味・確認点 |
|---|---|
| `PCM読出` | Realtime受信FIFOから読んだ累積秒数．0ならサーバ音声受信の有無を調べる． |
| `書込` | AudioTrackへ書き込んだ累積秒数．無音・試験音も含む． |
| `head` | 再生ヘッド位置．書込が増えてもheadが止まるなら開始閾値やAudioTrack状態を確認． |
| `buffer` / `queued` | ネイティブバッファ容量・推定滞留サンプル数．過度な滞留は遅延につながる． |
| `speech peak` | サーバ音声の累積ピーク振幅．0なら音声内容の確認が必要． |
| `出力` | RoutedDevice．内蔵スピーカー，受話口等を確認． |
| `test` | ローカル試験音を書き込んだ累積秒数．サーバ音声とは別． |

接続中・マイクOFF・AI応答中でない状態で「出力テスト（1秒）」を押す．660 Hzの低振幅試験音を再生する．これでサーバを介さずAudioTrack経路だけを検証できる．音声ログはPCMそのものやAPIキーを出力しないが，外部共有前に他のログも含めて私有情報を確認する．

## 4．Androidのデバッグ手順

### 4.1 ビルド・更新

```sh
make basic-apk
make install-basic-apk
# または make apk && make install-apk
adb devices -l
```

デバッグ署名鍵が違うと既存アプリを更新できない．署名不一致の場合は，元の署名鍵を使用するか，設定消去を承知の上でアンインストールする．複数端末接続時は `ANDROID_SERIAL` を設定する．

### 4.2 起動クラッシュ

```sh
PKG=jp.takago.voiceengine.chat # 新UIは jp.takago.voiceengine.chat.styled
adb shell am force-stop "$PKG"
adb logcat -b all -c  # 既存ログを消してよい場合だけ実行
adb shell monkey -p "$PKG" 1
sleep 5
adb logcat -b crash -d -v threadtime
# または make basic-log / make android-log（バッファ全体）
```

`FATAL EXCEPTION`，`Caused by`，`Abort message`，ネイティブスタックを確認する．ActivityManagerのForce finishingだけでは原因は分からない．クラッシュバッファに不足する場合は絞り込み前のログも保存する．

```sh
adb logcat -b all -d -v threadtime > ~/Downloads/voiceengine-android.log
```

端末の別アプリのログや私有情報を含む可能性があるため，送付前に確認する．古いPIDで検索しない．ログクリア前に必要な記録を保存する．

### 4.3 正常起動するが会話できない

1. 接続設定のURL・モデル・音声・APIキーを確認し，スマートフォンからのネットワーク到達性を確認する．
2. マイク権限を許可する．接続ボタン押下時に要求される．入力レベル，音声認識結果を確認する．
3. 半二重＋イヤホンを最初の基準にして，テキストと音声の両方で複数往復試験する．
4. 音声認識・AI応答が表示されるが無音の場合は，ローカル出力テスト，`VoiceEngineAudio` ログ，音声経路・通話/メディア音量の順に確認する．
5. 切断・再接続・バックグラウンド移行・応答停止を試す．現在は前景アプリで，バックグラウンド会話は行わない．

## 5．PC Testerの計測と今後の拡張

4種類の波形はMIC（入力），REF（時間整列した再生参照），AEC（フィルタ後），OUT（送信制御後のローカルPCM）．OUTはWebSocket送信完了やサーバ受信確認ではない．Lookaheadの遅延を区別する．DTDは適応制御の根拠であり送信許可とは独立．ERLEは有効なエコー条件で評価し，単純な出力ミュートをエコー除去性能と見なさない．未調整時は半二重保護が働く．診断WAVは既存のローリング60秒形式で，記録開始以前のDSP状態を保持していないのでWAV再現は近似である．詳細は `docs/TESTER-DEV2.ja.md` を参照．

GUIの波形描画・保存・ファイルI/Oで音声処理スレッドを待たせない．ライブパラメータはフレーム境界で適用し，フィルタ構成変更は再構築を要する．Pure C# AECのAndroid移植では，実際にスピーカーに渡した信号とキャプチャ時刻の整合，デバイス別プロファイル，標準AECとの二重処理防止を優先する．

## 6．検証結果と未完了事項

2026-12-23のdev1＋個別修正で，Linux Testerの起動・波形・音声対話，Android APK生成・実機起動・PCからの設定転送・音声入力と音声出力がユーザ環境で確認された．dev2はその修正を統合した別作業ツリーであり，ビルド・実機試験は改めて必要．新UI，両アプリの共存・署名更新，画面サイズ・IME・長い会話の表示，Android標準AEC，長時間安定性，割り込み，音声自動調整，Windows，独立UPM，Questは未検証．会話履歴は現在メモリ上の最大100件で，同じ音声発話を繰り返した場合や短時間の状態遷移はポーリングで取りこぼす可能性がある．今後はイベント駆動の履歴取得を検討する．

GitHubへのpush・releaseは実機検証後に行う．SSH 443，ProxyCommand，insteadOf/pushInsteadOfを尊重し，実効fetch/push URLを検査する．配布物に秘密設定・録音を含めない．

## 参考資料（API確認用）

- Microsoft .NET for Android build properties: https://learn.microsoft.com/dotnet/android/building-apps/build-properties
- Android AudioTrack: https://developer.android.com/reference/android/media/AudioTrack
- Android AudioManager: https://developer.android.com/reference/android/media/AudioManager
- Android Debug Bridge: https://developer.android.com/tools/adb
- Avalonia Android: https://docs.avaloniaui.net/docs/overview/supported-platforms

## Styled Chat Markdown（次期開発候補）

Markdown描画はStyled Chat固有の `MarkdownBubble.cs` と `MarkdownImage.cs` に限定する．CoreやBasic Chatには依存を追加しない．ストリーム中はプレーンテキスト，完了後にASTを描画し，同一の吹き出しは再利用する．外部画像は明示操作時のみ別HTTPクライアントで取得し，サイズ・形式・時間を制限する．詳細と実機試験は [CHAT-MARKDOWN-DEV.ja.md](docs/CHAT-MARKDOWN-DEV.ja.md)．

Styled Chat dev2では設定画面を独立させた．Kiwix画像の証明書検証省略は初期値OFF，同一HTTPSオリジンの画像専用HTTPクライアントに限定する．Realtime接続には適用しない．画像形式・取得制限は維持する．

### Styled Chat v0.2.1-dev3

Markdownの受信中描画を250ms間隔に制限し，完了時に最終整形する．最新会話への追従はレイアウト更新後も実施し，手動で解除できる．音声リンクはAndroidの外部アプリへ渡し，既存のRealtimeセッションは事前に切断する．詳細は `docs/CHAT-MARKDOWN-DEV.ja.md`．

### Styled Chat v0.2.1-dev4

外部メディア設定を汎用化し，HTTP/HTTPSの絶対URLを基準URLなしで解決する．画像のTLS検証省略はエラー後のユーザ操作で許可したオリジン限定とし，アプリ内の許可リストに保存する．画像自動取得は初期OFF．通信の認証情報・Cookieを共有しない．詳細は `docs/CHAT-MARKDOWN-DEV.ja.md`．

### Styled Chat v0.2.1-dev5

AndroidのIME対策としてStyled ChatのみAdjustResizeとedge-to-edge時のInputPane余白を追加した．既存UIタイマーを利用し，音声処理・Basic Chatの動作は変更しない．実機確認は `docs/CHAT-MARKDOWN-DEV.ja.md` を参照．

### Styled Chat v0.2.1-dev6

履歴の `ScrollChanged` を使って末尾付近だけ追従し，手動スクロールを優先する．「最新へ」で明示的に再開できる．カラーテーマ4種は共有ブラシの更新で切り替え，設定を別ファイルに保存する．詳細・試験は `docs/CHAT-MARKDOWN-DEV.ja.md` を参照．

### Styled Chat v0.2.1-dev7

表示履歴のクリアはサーバ側の会話をリセットしない．共有ChatViewの部分メソッドで新着通知をStyled Chatに渡し，Basic Chatには実装しない．短い独自生成WAVをAndroidリソースに同梱し，マイクON中の再生は初期OFFとする．既存音声処理経路には混ぜない．詳細は `docs/CHAT-MARKDOWN-DEV.ja.md` を参照．

### Styled Chat v0.2.1-dev8

カラー絵文字はAndroidのPaint/Canvasで書記素クラスタ単位に描画し，AvaloniaのInlineUIContainerに埋め込む．外部フォント・ネットワーク・追加依存なし．未対応グリフは従来描画に戻す．Core・Tester・Basic Chatの動作は変更しない．詳細は `docs/CHAT-MARKDOWN-DEV.ja.md`．

### v0.2.1 公開候補

Android Paint.Typefaceは読み取り専用のためSetTypefaceを使う．GetFontMetricsのnullを処理する．共有ChatViewはテキスト送信成功時にlastUserを更新して履歴の二重表示を防ぐ．ユーザ環境で二重表示解消の報告あり．Core DSPは変更しない．

### v0.2.2-dev1: Chat内部の整理

- `StyledLayout.cs` は画面構成と接続表示のみを担当する．テーマ，履歴描画・スクロール・クリア，設定画面，IME，外部音声起動を個別のpartialファイルに分離した．通知音は `ChatNotifications.cs` に残す．
- `ExternalMediaAccess.cs` にURL解決，証明書例外リスト，HTTP転送・形式/サイズ検査を集約した．Avalonia・Android非依存．`MarkdownImage.cs` は取得状態とデコード・表示を担当する．
- Markdownプレビューのサンプルを `MarkdownPreview.cs` へ移動した．既存の表示設定・アプリID・音声処理・通信仕様・制限値は維持する．
- 実機検証時の `Paint.SetTypeface` とnullガード，テキスト重複表示対策を累積差分に含めた．dev1のビルドと実機回帰確認は別途必要．
- `make test-chat-media` でURLポリシーと証明書例外の保存・解除をPC上で回帰検査できる．通常の `make test` にも含めた．実際のTLS接続や画像デコードを保証する試験ではない．

### v0.2.2-dev2：Chatリファクタリング（第2段階）

履歴の共通モデル `ChatHistory` は100件を保持し，内容変更時のみVersionを増やす．Styled側は描画済みVersionとストリームの完了状態を区別し，250msの描画制限で遅延した更新を取りこぼさない．先頭削除時には対応するUI要素だけを除去する．画像は視覚ツリーの世代を確認し，切断済みの取得結果を再利用しない．通知音・テーマ・Markdown設定は `ChatLocalSettings` により既存形式で保存する．絵文字Bitmapは利用中のImageと関連付け，キャッシュからの除去と破棄を区別する．`make test-chat-media` で履歴モデルおよび既存のメディアポリシーを回帰検査する．

### v0.2.2 公開候補

dev1・dev2のリファクタリングを統合した．開発経緯の未検証記述は各時点のもの．公開準備では全回帰テストと配布物監査を行い，両Androidアプリをビルドする．実機検査は別途行う．CoreのDSPと既定値は変更しない．

### v0.2.4-dev1：Tester計測の改善

[Tester開発ノート](docs/TESTER-v024-dev1.ja.md) を参照．DSPロジックと既定値を維持し，取得時刻に基づく波形，欠落表示，信号レベル，実効設定，プロセスメモリ，直近イベントを追加する．既存の診断CSVの参照欠落数代入は正常であり，回帰試験のみ追加する．音声録音の負荷と新規計測の実機性能は要確認．

## v0.2.4-dev5 音声処理の整理

[開発ノート](docs/DEV5.ja.md)を参照．実験専用UIは統合せず，通常のTesterと開発者向け合成試験を維持する．既存プロファイルの測定時先読みと実効先読みは区別する．

## v0.3.2 — LanguageTrainerの会話支援

- 表示名のみ VE App. LanguageTrainer に変更し，アプリID・アセンブリ・`practice-options.json`・Makefileの既存ターゲットを保持．
- Chat Completions は `reasoning_effort` を明示指定時だけ送信．翻訳・添削では省略する．LanguageTrainerはRealtimeのLLMを起動しない．
- 80 msの既存UIタイマーと単調時計で回答待ちを管理．開始・無言時のLLM呼び出しは通常応答とは別の契機で，一時的制御指示は実際の会話履歴に入れない．
- サーバVADから認識完了と原文の取得までの隙間を `InputPending` で保護．発話のないことを24 kHz PCMのRMS（100 PCM16，約-50 dBFS）と直近フレームの到着でも確認する．650 msの静穏期間・250 msのフレーム鮮度を要求する．固定しきい値なので騒音環境では安全側に自動支援を抑制することがある．
- 自動質問の生成中はマイクを保持せず，発話・停止・マイク停止などが発生した場合は要求をキャンセル／結果を破棄．音声再生に移る直前にキャプチャゲートとCoreのロックで再確認し，応答スナップショットが変化していない場合のみ半二重の保持へ移行．HTTPキャンセルはサーバの計算停止を保証しない．
- 通常応答生成とTTS中は従来の半二重を維持．ネットワーク遅延・声量により境界での完全な競合排除は保証できない．Android実機で低音量発話，騒音，マイク停止，再接続，長時間会話を確認すること．
- 自動支援は最大3回，失敗時は次のユーザ発話まで抑止．待ち時間は5〜60秒（初期15秒）．

### LanguageTrainerのプレーンテキスト経路

- `RealtimeSettings.TranscriptionOnly` は実行時だけのオプトイン設定．`create_response=false` を指定し，`input_audio_buffer.committed` の `item_id` と完了イベントを照合する．コミット時にマイクを保持し，UIは原文を `TryTakeTranscription` で一度だけ取得する．既存の通常Realtime動作は変更しない．
- 会話文だけを生成し，TTSを開始してから翻訳の補助要求を順番に実行する．添削はカードの評価ボタンから独立して実行する．セッション終了時はローリング履歴とは別のセッション記録を区間分割して評価する．各カードのIDに対して `Enrich` で更新し，削除・消去済みのカードは復活させない．
- 新規会話生成で古い自動翻訳をキャンセルする．明示的な再取得は別の単一ジョブで管理し，停止・消去でキャンセルする．部分的な未取得は許容し，カードから再取得できる．Gatewayが自動応答を停止できない場合は切断する．実機と稼働Gatewayで確認が必要．

## v0.3.3 — リポジトリ構成の整理

実行可能な5アプリを `apps/VEApp.*` に配置し，通訳・語学練習の既存共通ソースを `shared/VoiceEngine.Conversation*` に移動した．共通ソースは従来どおりリンクコンパイルし，独立したライブラリは追加しない．既存アセンブリ名とRootNamespaceを明示し，AvaloniaのフォントURI，Android ID，設定ファイル名，公開APIを維持する．DSP，会話制御，UI動作の変更は行わない．詳細は [リポジトリ構成と移行](docs/REPOSITORY_LAYOUT.ja.md) を参照．
