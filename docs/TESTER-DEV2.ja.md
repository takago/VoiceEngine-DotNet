# VoiceEngine v0.2.0 — Tester と Android Chat

プレリリース版です．v0.1.0 の Pure C# DSP は維持し，PC音声入出力，モニター，ライブVAD・DTD調整，既存診断形式の再現試験を追加しました．Androidはdev1で動作したBasic Chatと，新規デザインのChatに分離しました．dev2のビルド・実機検証は利用者環境で必要です．

## PC（Linuxを主対象）

```sh
# 必要な場合のみ（.NETはapt版を使わない）
sudo apt install libportaudio2
make setup           # ~/.dotnet がない場合のみ
make prepare
make audit build test tester
make devices
make run
```

`make prepare` は `~/Downloads/MotionAI-settings.json` の `chat` オブジェクトを `settings.json` に抽出し，`~/Downloads/audio-setup-tts.json` を同名でコピーします．どちらも既存ファイルは上書きしません．`PRIVATE_SOURCE=/path/to/settings` で引き継ぎ元を変更できます．GUIの保存先は `settings.local.json` で，保存操作時のみ更新します．元のMotionAI設定には書き込みません．Linuxでは新規私有設定ファイルを600にします．

デバイスは同一PortAudio host API内で選択します．既定の48 kHz（非対応時24 kHz），mono/stereoのfloat duplexのみです．44.1 kHzのみのデバイス・異なるhost APIの組合せは未対応です．Windowsはx64 PortAudio DLLを別途用意し，`VOICEENGINE_PORTAUDIO` にフルパスを設定できます．Linux/Windowsともドライバ固有のクロック精度は要検証です．

## Testerの試験順序

1. デバイス一覧を確認し，まずイヤホンと半二重モードで短い音声対話を試す．ミュート，手動応答停止，切断，再接続も確認する．
2. AECモードに設定し，未調整では半二重保護になることを確認する．音声自動調整は切断中に開始する．TTS設定を選び，画面の指示・残り時間に従う．
3. 調整完了後に切断して再接続する．MIC/REF/AEC/OUT，VAD，DTD，送信保護，キュー，CPU，処理時間を確認する．
4. 適用ボタンでNear-end VAD感度・有効化・DTD係数停止・ログを次の10msフレーム境界で変更する．その他のパラメータは再接続する．録音も次の接続で有効化する．プロファイルの自動調整値と手動設定の違いに注意する．
5. 診断録音を有効にして接続し，保存ボタンで最後の60秒を保存する．状態欄の出力先を確認する．個人の発話が含まれるため，公開リポジトリや共有フォルダへコピーしない．
6. 切断して診断タブに `...-mic.wav` のパスまたは共通stemを入力し，WAV再現試験を実行する．出力は別名で保存される．元のWAVは上書きしない．保存プロファイルのtaps・最大遅延と異なる設定は拒否する．
7. `make test-tester` は合成PCMでテレメトリー・ライブ設定・近似再現・上書き拒否を検証する．実機試験の代替ではない．

## 計測値の意味

- 4波形はAECモードとオフライン再現で表示．調整中はMIC/REFのみ有効（AEC/OUTはゼロ）．半二重・AECなしでは現在の4波形は無効．
- REFは実際にPortAudioコールバックへ渡した出力に由来するが，ADC/DACの実測時刻ではなくバックエンド推定時刻．OUTはローカル最終PCMで，実送信の確認ではない．送信キューへの登録・WebSocket送信完了・保留・破棄は別のカウンタ．
- 波形は最大10秒のmin/max包絡線．GUIが読み出している間はテレメトリーをスキップする場合がある（音声処理は継続）．表示上の時間軸は取得できたフレーム順で，欠落時間を正確に復元するものではない．
- AECの処理時間とCapture処理時間は異なる．画面のP95/P99は現在表示している計測窓，Capture処理時間はテレメトリー書き込みを除く．CPUは1コアを100%としたプロセスのCPU使用率．
- ローリングWAVは録音前の内部状態を持たず，REFも量子化されるため再現は近似．CSVの単調時刻と再生フラグを使用するが，WebSocketイベントやキュー状態は再現しない．RMSの差をERLEと解釈しない．
- プロファイルはPortAudioの入出力名・host API・サンプルレート・チャンネル構成ごとに識別．Unity/StereoKitの調整済み係数とは共有しない．最後に使用したプロファイルの退避は明示的な操作で行う．
- 既存のDTDは試験的．一般的な雑音除去，キャリブレーション不要の自律AECはまだ未実装．

## Android Basic Chat / Chat

Android用.NET workload，SDK，JDKが必要．PC版とは別solutionのため，PC版ビルドでAndroid workloadは要求しない．既存の `~/Android/Sdk` と `~/Android/jdk` を既定に利用する．

```sh
make android-prepare         # 必要な場合のみ
make basic-apk               # dev1と同じアプリIDの基本版
make install-basic-apk
make basic-android-settings  # 設定転送（既に設定済みなら不要）
make apk                     # 新しいChat画面・別アプリID
make install-apk
make android-settings        # 新UIへ設定転送
```

Basic Chatは `jp.takago.voiceengine.chat` を維持する．新UIのChatは `jp.takago.voiceengine.chat.styled`．両方を同一端末にインストールできる．同じ署名鍵で更新すれば既存Basic側設定を保持できる．新UI側には別途転送が必要．PCの `MotionAI-settings.json` は変更しない．ADB転送はDebug APKのみ対応し，アプリ専用領域のJSONに保存する．手入力も可能．APKにAPIキーを含めない．

両アプリは同じ会話処理とAndroid音声アダプターを使用する．初期設定は半二重，Android標準AECは試験的，Full duplexはイヤホン向け．Android Pure C# AEC・キャリブレーションは未実装．バックグラウンド移行時は切断する．新UIは濃紺のカード，ユーザ右・AI左の吹き出し，下部入力欄，折りたたみ設定，接続状態表示を備える．動作は未検証．履歴はメモリ上の最大100件でポーリングによる取りこぼしの可能性がある．

障害の切り分け，Fast Deployment，AppCompatテーマ，AudioTrackのバッファ，ADB設定転送については [TECHNICAL_NOTES.md](../TECHNICAL_NOTES.md) を参照．

## リリース前に残る作業

- Linuxビルド，既存4テスト＋TesterSmoke，PortAudioの連続・中断・調整試験．
- Android workloadでコンパイルし，実機の音声経路・権限・中断・再接続を検証．
- Windows WASAPI，独立UPM Unity Editor，Quest，MotionAIへの新Core組込み回帰試験．
- ライブLookahead/フィルタ再構築，ライブ録音切替，詳細プロファイル一覧，波形スクラブ・拡大，再現結果の定量評価の拡張．
- リリース版の番号・配布物・READMEの更新，配布テスト，APIキーおよび録音の混入検査．今回push/releaseは行わない．
