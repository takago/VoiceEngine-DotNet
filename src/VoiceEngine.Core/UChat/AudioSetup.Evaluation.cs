using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace MotionAI.DotNet.UChat;

// Offline analysis only. Session state, device I/O and TTS are kept in AudioSetup.cs.
public sealed partial class AudioSetup
{
    static AecProfile Evaluate(AudioSetupTake[] t,int taps,int maxDelay,bool nearVad,bool hold,double noise,double voice,bool autoTune,float configuredSensitivity,int configuredLookahead,CancellationToken ct){
        // Actual echo-only acquisition. Estimate lag in several disjoint windows; reject inconsistent/negative lag.
        var echo=t[2];if(echo.Clipped>24)throw new InvalidOperationException("試験音でマイクが飽和しました．");int split=(echo.Count*2/3/Frame)*Frame;var lags=new List<int>();double bestCorr=0;var evalLog=new StringBuilder();echo.EvaluationOutput=null;echo.EvaluationStart=0;echo.EvaluationReport="";
        for(int i=Rate;i+2*Rate<=split;i+=2*Rate){ct.ThrowIfCancellationRequested();var e=EchoPathEstimator.Estimate(echo.Mic,echo.Ref,i,2*Rate);
            double local=EchoPathEstimator.SetupLocalCorrelation(echo.Mic,echo.Ref,i,2*Rate,e.lag);
            evalLog.AppendLine($"Window {i/(double)Rate:F1}s: lag {e.lag/24.0:F2} ms, corr {e.corr:F4}, local corr {local:F4}, PHAT {e.phat:F4}");echo.EvaluationReport=evalLog.ToString();
            if(e.lag>=0&&e.lag<=maxDelay*24&&e.phat>=.08&&local>=.18){lags.Add(e.lag);bestCorr=Math.Max(bestCorr,local);}}
        if(lags.Count<2)throw new InvalidOperationException("スピーカー音との対応を十分に確認できませんでした．音量やマイクを確認し，診断データを保存してください．");lags.Sort();int lag=lags[lags.Count/2];if(lags.Count(x=>Math.Abs(x-lag)<=240)<Math.Max(2,(lags.Count+1)/2))throw new InvalidOperationException("音声の遅延が安定しません．音声デバイスを確認してください．");
        evalLog.AppendLine($"Selected lag {lag/24.0:F2} ms; taps {taps}; max delay {maxDelay} ms");echo.EvaluationReport=evalLog.ToString();
        // Retain the existing GCC-PHAT / frequency-domain fit. Evaluation below uses live capture code,
        // including delay tracking, send protection, gain and lookahead. No offline-only filter switches.
        var filter=new AcousticEchoCanceller(taps,maxDelay){HoldAdaptationOnDoubleTalk=hold,NearEndVadEnabled=nearVad};filter.SeedSetupDelay(lag);filter.SetNoisePower(noise);filter.SetVoicePower(voice);
        var learned=filter.ExportProfile();learned.Weights=EchoPathEstimator.FitSetupWeights(echo.Mic,echo.Ref,split,learned.Delay,taps,ct);
        learned.NoisePower=noise;learned.VoicePower=voice;learned.SetupVersion=1;learned.SetupVadSensitivity=AudioProcessingDefaults.ApplicationVadSensitivity;learned.SetupLookaheadMs=AudioProcessingDefaults.ApplicationLookaheadMs;
        evalLog.AppendLine($"Learned weight power {learned.Weights.Sum(x=>(double)x*x):G6}; peak lag {learned.PeakLag/24.0:F2} ms");
        echo.EvaluationReport=evalLog.ToString();
        // Echo-only held-out suffix: pre-send AEC output measures the filter, not silence from the gate.
        var verify=new AudioSetupReplay(learned,nearVad,hold);verify.PrimeReference(echo.Ref,split);
        double raw=0,clean=0;int frames=0;
        for(int i=split;i+Frame<=echo.Count;i+=Frame){ct.ThrowIfCancellationRequested();verify.Feed(echo.Mic,echo.Ref,echo.Count,i,Playback(echo,i));var f=verify.Processor;
            if(f.Diagnostics.FarEndActive&&f.LastPredictedPower>noise*2){raw+=Power(echo.Mic,i,Frame);clean+=f.LastAecOutputPower;frames++;}}
        double erle=Db(raw)-Db(clean),corrected=Db(Math.Max(1e-12,raw-frames*noise))-Db(Math.Max(frames*noise*.1,clean-frames*noise));
        evalLog.AppendLine($"Live pipeline AEC evaluation: {frames} frames, ERLE {erle:F2}, noise corrected {corrected:F2} dB");echo.EvaluationReport=evalLog.ToString();
        if(frames<50||raw<frames*noise*4)throw new InvalidOperationException("測定条件が不十分です．スピーカー音が周囲の雑音に埋もれています．");
        if(erle<10)throw new InvalidOperationException($"エコー除去が不足しています（ERLE {erle:F1} dB，雑音補正参考値 {corrected:F1} dB）．");
        // Known source labels from a synthetic mixture; tuning data are not independent validation.
        var mixed=new AudioSetupTake();mixed.Reserve(echo.Count);mixed.Count=echo.Count;Array.Copy(echo.Ref,mixed.Ref,echo.Count);Array.Copy(echo.Mic,mixed.Mic,echo.Count);
        var speech=t[1];int onset=2*Rate;int n=Math.Min(speech.Count,Math.Min(3*Rate,mixed.Count-onset-Rate/2));n=n/Frame*Frame;
        if(n<Rate)throw new InvalidOperationException("同時発話評価に必要な録音が不足しています．");
        for(int i=0;i<n;i++)mixed.Mic[onset+i]=Math.Max(-1,Math.Min(1,mixed.Mic[onset+i]+speech.Mic[i]*.5f));
        bool Playback(AudioSetupTake take,int at){int from=Math.Max(0,at-Rate/5);return at<take.Count&&Power(take.Ref,from,Math.Min(at+Frame,take.Count)-from)>1e-7;}
        // Compare final PCM at source timestamp after compensating the configured fixed delay.
        // Frame energy is a proxy for audible speech, not ASR accuracy or an exact voice label.
        (double score,double recall,double falseRate,int onsetLoss,int positive,int negative) Score(float sensitivity,int lookahead){
            learned.SetupVadSensitivity=sensitivity;learned.SetupLookaheadMs=lookahead;
            var run=new AudioSetupReplay(learned,nearVad,hold);
            int positive=0,negative=0,hit=0,fp=0,firstVoice=-1,firstHit=-1;int delay=lookahead*24;
            int evaluationCount=Math.Min(mixed.Count,9*Rate);
            for(int i=0;i+Frame<=evaluationCount+delay;i+=Frame){ct.ThrowIfCancellationRequested();var pcm=run.Feed(mixed.Mic,mixed.Ref,mixed.Count,i,Playback(mixed,i));int source=i-delay;if(source<0||source+Frame>evaluationCount)continue;
                bool active=source>=onset&&source+Frame<=onset+n&&Power(speech.Mic,source-onset,Frame)>noise*4;
                bool far=Playback(mixed,source);double p=AudioSetupReplay.Power(pcm);
                if(active&&far){positive++;if(firstVoice<0)firstVoice=source;double projection=0;for(int j=0;j<Frame;j++)projection+=unchecked((short)(pcm[2*j]|pcm[2*j+1]<<8))/32768.0*speech.Mic[source-onset+j];projection/=Frame;
                    if(p>=Math.Max(noise*4,Power(speech.Mic,source-onset,Frame)*.0125)&&projection>=Power(speech.Mic,source-onset,Frame)*.05){hit++;if(firstHit<0)firstHit=source;}}
                else if((source<onset||source>=onset+n)&&far){negative++;if(p>=Math.Max(noise*4,voice*.006))fp++;}
            }
            double recall=hit/(double)Math.Max(1,positive),falseRate=fp/(double)Math.Max(1,negative);int loss=firstHit<0||firstVoice<0?10000:(firstHit-firstVoice)/24;
            double score=positive<30||negative<50||recall<.35||falseRate>.05?double.NegativeInfinity:recall-3*falseRate-loss*.001-lookahead*.0005;
            return (score,recall,falseRate,loss,positive,negative);
        }
        // Bounded search: tune sensitivity with current default lookahead, then compare three actual delays.
        float chosen=.5f;int look=800;double best=double.NegativeInfinity;string details="";
        int initialLook=autoTune?800:configuredLookahead;
        foreach(float sensitivity in autoTune?new[]{.25f,.40f,.55f,.70f,.85f}:new[]{configuredSensitivity}){var r=Score(sensitivity,initialLook);evalLog.AppendLine($"VAD {sensitivity:F2}, lookahead {initialLook}: retained {r.recall:P0}, echo leakage {r.falseRate:P0}, onset loss {r.onsetLoss} ms");if(r.score>best){best=r.score;chosen=sensitivity;}}
        if(double.IsNegativeInfinity(best)){echo.EvaluationReport=evalLog.ToString();throw new InvalidOperationException("最終送信音声の安全な設定を見つけられませんでした．同時発話の測定条件を確認してください．");}
        best=double.NegativeInfinity;
        foreach(int ms in autoTune?new[]{80,300,800}:new[]{configuredLookahead}){var r=Score(chosen,ms);evalLog.AppendLine($"VAD {chosen:F2}, lookahead {ms}: retained {r.recall:P0}, echo leakage {r.falseRate:P0}, onset loss {r.onsetLoss} ms");if(r.score>best){best=r.score;look=ms;details=$"最終PCMの発話保持 {r.recall:P0} / エコー漏れ {r.falseRate:P0} / 冒頭欠落 {r.onsetLoss} ms（合成評価）";}}
        learned.SetupVadSensitivity=chosen;learned.SetupLookaheadMs=look;
        int CheckActual(AudioSetupTake take,int from,int to){var replay=new AudioSetupReplay(learned,nearVad,hold);int hits=0,delay=look*24;for(int i=0;i+Frame<=take.Count+delay;i+=Frame){ct.ThrowIfCancellationRequested();var pcm=replay.Feed(take.Mic,take.Ref,take.Count,i,Playback(take,i));int source=i-delay;if(source>=from&&source+Frame<=to&&AudioSetupReplay.Power(pcm)>Math.Max(noise*4,voice*.006))hits++;}return hits;}
        int actualHits=CheckActual(t[3],3*Rate,Math.Min(t[3].Count,9*Rate));
        if(actualHits<20)throw new InvalidOperationException("実際の同時発話を最終PCMで十分に確認できませんでした．");
        if(t[4].Count<Rate||CheckActual(t[4],Math.Max(t[4].SpeechStart, t[4].Count-4*Rate),t[4].Count)<20)throw new InvalidOperationException("AI発話直後の声が最終PCMで十分に確認できませんでした．");
        // Diagnostic WAV contains the final local PCM at processing time; source labels are offset by lookahead.
        var final=new AudioSetupReplay(learned,nearVad,hold);final.PrimeReference(echo.Ref,split);
        echo.EvaluationStart=split;echo.EvaluationOutput=new float[echo.Count-split];
        for(int i=split;i+Frame<=echo.Count;i+=Frame){ct.ThrowIfCancellationRequested();var pcm=final.Feed(echo.Mic,echo.Ref,echo.Count,i,Playback(echo,i));for(int j=0;j<Frame;j++)echo.EvaluationOutput[i-split+j]=unchecked((short)(pcm[2*j]|pcm[2*j+1]<<8))/32768f;}
        echo.EvaluationReport=evalLog.ToString();
        learned.SetupReport=$"ERLE {erle:F1} dB（雑音補正参考 {corrected:F1} dB） / 遅延 {lag/24.0:F1} ms / 相関 {bestCorr:F2}\nVAD感度 {chosen:F2} / 先読み {look} ms / {details}\n同時発話区間の有音 {actualHits*10} ms（実測，正解ラベルなし）";return learned;
    }
}
