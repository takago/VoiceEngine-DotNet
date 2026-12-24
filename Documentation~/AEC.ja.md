# 音響エコーキャンセル（AEC）— VoiceEngine v0.1.0

[English](AEC.md)

Unity・StereoKitは共通のPure C#音声処理を使用する．追加のネイティブAECライブラリは不要．全二重とダブルトークは試験的機能であり，実機の音響環境に応じて半二重を選択できる．GatewayのVADとRealtime APIの形式は変更しない．

## 音声モードと設定

`Client_Internal_Param` に設定する．

| 項目 | 意味・既定値 |
|---|---|
| `audioMode` | `aecFullDuplex`（既定），`halfDuplex`，`fullDuplex` |
| `aecAutoTune` | 保存済みVAD感度を適用する（既定true） |
| `aecTaps` | FIRタップ数，既定1024，128〜4096 |
| `aecMaxDelayMs` | 遅延探索範囲，アプリ既定500ms，20〜500ms |
| `aecNearEndVadEnabled` | 近端VADの有効化，既定true |
| `aecNearEndVadSensitivity` | 手動感度，アプリ既定0.50，0〜1 |
| `aecOnsetLookaheadMs` | 手動先読み時間，アプリ既定200ms，0〜1000ms（10ms刻み） |
| `aecHoldAdaptationOnDoubleTalk` | 同時発話時の適応停止，既定true |
| `aecRecordWav` | 診断録音，既定false |
| `aecLogEvents` | イベントログ，既定true |

音声モードや調整値を変更する場合は切断してから再接続する．先読みは設定欄の値を使用し，旧プロファイルの測定時の先読み値では上書きしない．音声自動調整も設定された先読みで評価する．自動増幅は行わない．

## 音声自動調整

Connectは保存済みの現行プロファイルを無音で読み込むだけで，測定を開始しない．未調整・無効なプロファイルの場合はローカル半二重保護へ移行する．切断状態で「音声自動調整」を開始し，TTSの案内と画面の指示に従う．環境雑音・発話・音響経路・同時発話・AI発話直後の測定を取得し，GCC-PHATと音響経路推定を行い，通常会話と同じ音声処理で最終PCMを評価する．成功時のみ現行プロファイル（SetupVersion=1）を保存する．通常会話では学習済み係数を保護する．失敗・中止時に既存ファイルを削除しない．

旧3段階測定方式とそのSDK APIは元のMotionAI v0.9.12で廃止した．旧方式のプロファイルは読み込まない．v0.9.11の現行音声自動調整で作成したプロファイルは引き続き使用できる．

## 共通音声処理

24kHz mono PCMを10ms単位で処理し，Realtime APIには従来の20msチャンクで送信する．再生参照は単調クロックに対応するリングバッファへ格納する．Unityのミキサー時刻・マイク位置とStereoKitのキュー推定を用いるため，表示遅延は物理DAC/ADC時刻そのものではない．再生中断では未再生の参照を無効化し，学習済み係数を維持する．

AECの適応制御用DTDと送信許可判定を分離し，残留エコー抑制・先読みを適用する．ERLEは適切な遠端単独発話の区間で解釈する．送信保護による無音化はAEC性能の改善とは区別する．先読みは設定された時間の追加遅延を生じる．低レベルの同時発話，非線形エコー，長い残響，クロックドリフトは実機確認が必要．

## 診断・検証

`aecRecordWav` を明示的にtrueにすると通常会話の直近60秒を保持する．保存操作またはアダプターの終了処理で `aec/traces` にマイク原音，参照，AEC出力，最終PCM，フレームCSV，イベントJSONL，プロファイルとメタデータを保存する．録音には個人の発話が含まれるため必要時だけ有効化する．

```sh
make test-aec
make audit
make test
~/.dotnet/dotnet run -c Release --project tests/AecSmoke -- --replay-setup /path/to/aec-stem /path/to/profile.json
```

録音の共通パスから `-mic.wav` 等の接尾辞を除く．オフライン再現は記録開始前のDSP内部状態を完全には復元しない．実機では既存プロファイルで接続，誤割り込みとユーザの割り込み，自動調整，中止・再試行，切断・再接続，診断保存，接続状態と音声処理を確認する．Questは別途実機検証が必要．
