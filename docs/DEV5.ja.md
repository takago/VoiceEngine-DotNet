# v0.2.4-dev5（開発候補）

## 採用内容

exp8のC（自動ゲインなし，near-evidence）と先読み200msを採用する．
AEC本体のFIR，DTD，遅延推定，固定係数，冒頭復元，送信ゲートは維持する．
exp1の変更，corroborated，4096 tapsの標準化，VAD感度の一律変更は採用しない．
`InputGainController`，ゲイン決定用の状態，復元時のゲイン引数を削除した．
`AecSendGuard` の `Gain`，`ProtectedGainLimit` と `Step` のゲイン専用引数を削除したため，この低レベルAPIの直接利用者は再コンパイル・変更が必要．通常のUChatエンジン設定形式は維持する．診断CSVの `input_gain` と既存モニターAPIの `Gain` は従来の形式を維持し，通常の処理では1を記録する．

## 設定と音声調整

新規設定の `aecOnsetLookaheadMs` は200．既存のJSONで明示された値は尊重する．
会話では設定欄の先読みが優先され，過去のプロファイルの先読みで上書きしない．
`aecAutoTune` は音声自動調整でVAD感度を探索し，接続時に保存済みVAD感度を適用するための設定．先読みは自動探索せず，設定された値で評価する．保存済みプロファイルの係数・雑音・発話電力は維持し，読み込むだけではファイルを変更しない．過去のレポートは測定時の参考値であり，dev5での品質を保証しない．必要に応じて再調整する．

試験パッケージの起動スクリプトは `VOICEENGINE_TESTER_PROFILE_DIR` を指定し，exp8のプロファイル（あれば優先）と通常の保存済みプロファイルを試験専用ディレクトリへコピーする．通常のTester起動では従来の保存先を使用する．実機比較時のローカル設定はCの再現のため `aecAutoTune=false` としていた．fix2では通常運用に戻し，ローカル設定の `aecAutoTune=true`，先読み200ms，基本感度0.50を指定する．有効なデバイス別プロファイルのVAD感度と係数を優先し，未調整時は半二重保護を維持する．taps・最大遅延，接続設定，調整済みプロファイルは変更しない．プロファイルの保存先は従来どおりであり，通常起動と試験専用起動の保存先を混同しないこと．

## Testerモニター

会話テキストを固定100 DIPのスクロール領域に配置し，長文によって4波形の描画領域が縮む問題を修正した．末尾を表示している場合は新しいテキストに追従する．Far・近端VAD・DTD・ローカル送信許可の各状態帯に色付き凡例と説明を表示する．

## 合成・診断再現試験

```
make test
~/.dotnet/dotnet run -c Release --project tests/ReplaySmoke -- stress multipath /tmp/ve-multi 200 4096 fitted
~/.dotnet/dotnet run -c Release --project tests/ReplaySmoke -- stress weak /tmp/ve-weak 200 1024 nominal
~/.dotnet/dotnet run -c Release --project tests/ReplaySmoke -- synthetic - /tmp/ve-ideal -
```

`stress` は bursts, weak, multipath, delay-shift, noise, nonlinear, combined を選べる．`fitted` は独立の合成校正信号を使う．既知の近端信号・時刻補正によるフレーム指標であり，ASR精度・実機誤割り込み率ではない．出力先のprefixは新規を指定する．実録音の比較も `trace STEM PREFIX SETTINGS_B [SETTINGS_A]` で可能だが，開始前のDSP状態やすべての制御イベントは再現されない．

配布試験では整理前C相当（exp5＋near-evidence）とdev5で，同一の合成入力，プロファイル生成，VAD感度0.50，先読み200msを使用し，MIC/REF/NEAR/ラベルと出力WAV・集計CSVを照合する．Cの実機動作そのものの完全一致や，新しい音声調整の合格率を保証するものではない．実機では音声調整の成功・再調整，誤割り込み，小声，長時間会話，Android/Unity/StereoKitを別途確認する．
