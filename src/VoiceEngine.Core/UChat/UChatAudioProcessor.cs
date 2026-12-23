using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace MotionAI.DotNet.UChat;

public enum UChatAudioMode { AecFullDuplex, HalfDuplex, FullDuplex }

/// <summary>Common capture/render bridge. Render callbacks publish timestamped PCM into a bounded ring;
/// only the capture thread runs DSP. Time is in 24 kHz samples on a shared monotonic clock.</summary>
public sealed class UChatAudioProcessor
{
    const int Rate=AcousticEchoCanceller.SampleRate, Frame=AcousticEchoCanceller.FrameSamples;
    readonly AcousticEchoCanceller? filter;
    readonly float[]? history, microphone, output;
    readonly RenderReferenceBuffer? render;
    readonly CaptureSampleClock captureClock=new();
    long missingReferenceSamples,referenceHistorySamples;
    long captureNext=>captureClock.Next;
    public AudioDiagnostic? Diagnostic {get;set;} // configure before device start; offline sessions only
    public AudioMonitor? Monitor {get;set;} // set before audio starts; no GUI dependency
    AudioLiveTuning? pendingTuning;
    int replayLookahead=-1;
    public void RequestLiveTuning(AudioLiveTuning tuning)=>Interlocked.Exchange(ref pendingTuning,tuning??throw new ArgumentNullException(nameof(tuning)));
    internal void RequestReplayLookahead(int ms){if(!AudioProcessingDefaults.ValidLookahead(ms))throw new ArgumentOutOfRangeException(nameof(ms));replayLookahead=ms;}
    void ApplyPendingTuning(){
        var tuning=Interlocked.Exchange(ref pendingTuning,null);
        if(tuning!=null&&filter!=null){filter.NearEndVadSensitivity=tuning.VadSensitivity;filter.NearEndVadEnabled=tuning.VadEnabled;filter.HoldAdaptationOnDoubleTalk=tuning.HoldOnDoubleTalk;EventLogging=tuning.LogEvents;Monitor?.NoteEvent("live_tuning_applied",captureNext);trace?.Note("live_tuning_applied",captureNext);}
        if(replayLookahead>=0&&pipeline!=null){pipeline.SetLookahead(replayLookahead);replayLookahead=-1;}
    }
    public string TimingSummary=>$"Timing: {render?.Summary}, capture reanchors {captureClock.Reanchors} | max capture jump {captureClock.MaxJumpMs:F1} ms | reference missing {missingReferenceSamples}/{referenceHistorySamples} samples (includes no playback)";
    double frameMs,meanFrameMs,peakFrameMs;
    volatile AudioProfileLoader? appliedProfile;
    volatile bool setupLoadAttempted,profileBypassed;
    public bool ProfileBypassed=>profileBypassed;
    bool ProfileVerified=>appliedProfile!=null;
    string ProfileStatus=>profileBypassed?"診断設定：保存済み音声調整結果を使用していません．半二重保護を使用します．":!setupLoadAttempted?"":appliedProfile is { } p?"音声調整結果を読み込みました．\n"+(p.Profile.SetupReport??""):"有効な音声調整結果がありません．半二重保護を使用します．切断して音声自動調整を行えます．";
    volatile AecWaveTrace? trace;
    readonly CapturePipeline? pipeline;
    readonly int configuredLookahead;
    readonly float configuredSensitivity;
    readonly float[]? aecOutput;
    int resetCaptureRequested;
    public string SendGuardSummary=>pipeline?.SendGuardSummary??"";
    public string RuntimeSummary=>pipeline?.RuntimeSummary??"";
    public const int OnsetLookaheadMs=AudioProcessingDefaults.MaxLookaheadMs;
    public int CaptureLookaheadMs=>ProfileVerified?pipeline!.LookaheadMs:0;
    public long RecoveredOnsetFrames=>pipeline?.RecoveredFrames??0;
    public bool TraceEnabled=>trace!=null;
    internal long? NextCaptureTimestamp=>captureNext==long.MinValue?null:captureNext;
    internal void NoteTransport(string name,long? start,int samples){var recording=trace;var monitor=Monitor;if(recording==null&&monitor==null)return;var now=NowSamples;recording?.Note(name,now,start,samples);monitor?.Transport(name,now,start,samples);}
    public bool LastSendAllowed=>pipeline?.SendAllowed??true;
    public bool LastSendProtected=>pipeline?.SendProtected??false;
    public bool LastSendConfirmed=>pipeline?.SendConfirmed??false;
    public double LastAecOutputPower {get;private set;}
    public double LastPredictedPower=>filter?.LastPredictedPower??0;
    public void RequestCaptureReset()=>Interlocked.Exchange(ref resetCaptureRequested,1);
    public bool EventLogging {get;set;}
    public void LogEvent(string name,long? timestamp=null){var now=timestamp??NowSamples;trace?.Note(name,now);
        // Only fixed diagnostic event names are retained; never store transcripts or arbitrary server messages.
        if(name=="Gateway speech_started"||name=="Gateway speech_stopped"||name=="Gateway input committed"||name=="Gateway transcription completed"||name=="local playback cancelled"||name=="TTS render start")Monitor?.NoteEvent(name,now);if(EventLogging&&filter!=null)Console.WriteLine($"[AEC {(timestamp??NowSamples)/(double)Rate:F3}s] {name} | {RuntimeSummary} | {SendGuardSummary} | delay {Diagnostics.DelayMs:F1} ms / corr {filter.LastCorrelation:F2}");}
    public bool ProfileLoadFailed=>setupLoadAttempted&&appliedProfile==null;
    public static string SetupProfilePath(string directory,string deviceKey)=>AudioProfileStore.PathFor(directory,deviceKey);
    /// <summary>Load the current setup profile without playing sound or starting a measurement.</summary>
    public void LoadAudioSetup(string directory,string deviceKey,bool record=false,bool useTuning=true)=>LoadAudioSetup(directory,deviceKey,record,useTuning,false);
    /// <summary>Diagnostic-only bypass of the saved profile; keep the uncalibrated send protection.</summary>
    public void LoadAudioSetup(string directory,string deviceKey,bool record,bool useTuning,bool skipSavedProfile)
    {
        if(filter==null)return;
        render!.ResetMetrics();captureClock.ResetMetrics();
        missingReferenceSamples=referenceHistorySamples=0;
        FlushTrace();trace=null;
        pipeline!.ResetAll();
        filter.NearEndVadSensitivity=configuredSensitivity;
        if(pipeline.LookaheadMs!=configuredLookahead)pipeline.SetLookahead(configuredLookahead);
        appliedProfile=null;setupLoadAttempted=false;profileBypassed=skipSavedProfile;
        filter.Reset();captureClock.Reset();frameMs=meanFrameMs=peakFrameMs=0;
        render.Reset();
        if(!skipSavedProfile)appliedProfile=AudioProfileLoader.ReadAndApply(filter,SetupProfilePath(directory,deviceKey));
        setupLoadAttempted=true;
        if(useTuning&&appliedProfile is { } p){filter.NearEndVadSensitivity=p.Profile.SetupVadSensitivity;pipeline.SetLookahead(p.Profile.SetupLookaheadMs);}
        if(record){var recording=new AecWaveTrace(Path.Combine(directory,"traces"),"conversation");if(appliedProfile?.Profile is AecProfile loaded)recording.SetProfile(AudioProfileStore.WithAppliedTuning(loaded,filter.NearEndVadSensitivity,pipeline.LookaheadMs));trace=recording;}
    }
    internal bool LoadEvaluationProfile(AecProfile profile)
    {
        if(filter==null)return false;
        pipeline!.ResetAll();
        filter.Reset();
        appliedProfile=AudioProfileLoader.Apply(filter,profile);setupLoadAttempted=true;profileBypassed=false;
        if(appliedProfile==null)return false;
        filter.NearEndVadSensitivity=profile.SetupVadSensitivity;
        pipeline.SetLookahead(profile.SetupLookaheadMs);
        return true;
    }
    public void SaveConversationTrace()=>trace?.Flush(true);
    public void FlushTrace(){trace?.Flush(true);}
    public UChatAudioMode Mode {get;}
    public AecDiagnostics Diagnostics=>filter?.Diagnostics??default;
    public static long NowSamples=>CaptureSampleClock.Now;
    public UChatAudioProcessor(UChatAudioMode mode,int taps=AcousticEchoCanceller.DefaultTaps,int maxDelayMs=AcousticEchoCanceller.DefaultMaxDelayMs,bool holdAdaptationOnDoubleTalk=true,int onsetLookaheadMs=OnsetLookaheadMs,bool nearEndVadEnabled=true,float nearEndVadSensitivity=AudioProcessingDefaults.DirectVadSensitivity)
    {
        if(!AudioProcessingDefaults.ValidLookahead(onsetLookaheadMs))throw new ArgumentOutOfRangeException(nameof(onsetLookaheadMs));
        if(!AudioProcessingDefaults.ValidSensitivity(nearEndVadSensitivity))throw new ArgumentOutOfRangeException(nameof(nearEndVadSensitivity));
        configuredLookahead=onsetLookaheadMs;configuredSensitivity=nearEndVadSensitivity;
        Mode=mode;if(mode!=UChatAudioMode.AecFullDuplex)return;
        filter=new AcousticEchoCanceller(taps,maxDelayMs){HoldAdaptationOnDoubleTalk=holdAdaptationOnDoubleTalk,NearEndVadEnabled=nearEndVadEnabled,NearEndVadSensitivity=nearEndVadSensitivity};
        render=new RenderReferenceBuffer();
        history=new float[filter.ReferenceHistorySamples];microphone=new float[Frame];output=new float[Frame];
        aecOutput=new float[Frame];pipeline=new CapturePipeline(filter,onsetLookaheadMs,message=>LogEvent(message),()=>EventLogging||TraceEnabled);
    }
    // Render and capture owners share a sample clock, not callback counts.
    public void WriteRender(float[] samples,int count,long estimatedStart,bool newSegment=false)=>render?.Write(samples,count,estimatedStart,newSegment);
    public int RenderEpoch=>render?.Epoch??0;
    public void WriteRender(float[] samples,int count,long estimatedStart,bool newSegment,int renderEpoch)=>render?.Write(samples,count,estimatedStart,newSegment,renderEpoch);
    public void DiscardFutureRender(long now){render?.DiscardFuture(now);trace?.Note("render_discard_future",now);}
    public void BeginCapture(long estimatedStart)
    {
        if(filter==null)return;
        if(captureClock.Begin(estimatedStart) is double jump){
            filter.RecheckTiming();pipeline!.ResetTransient();
            trace?.Note("capture_reanchor",estimatedStart);Monitor?.NoteEvent("capture_reanchor",estimatedStart);
            LogEvent($"Capture clock reanchor {jump:F1} ms",estimatedStart);
        }
    }
    /// <summary>Process PCM16 LE in-place, in 10 ms frames; preserve the existing wire chunk size.</summary>
    public void ProcessCapture(byte[] pcm)=>ProcessCapture(pcm,false);
    public void ProcessCapture(byte[] pcm,bool playbackActive)
    {
        if(filter==null)return;
        if(pcm==null||pcm.Length==0||pcm.Length%(Frame*2)!=0)throw new ArgumentException("AEC requires whole 10 ms PCM frames");
        if(captureNext==long.MinValue)throw new InvalidOperationException("BeginCapture must precede PCM");
        for(int offset=0;offset<pcm.Length;offset+=Frame*2){
            long begin=Stopwatch.GetTimestamp();
            ApplyPendingTuning();
            if(Interlocked.Exchange(ref resetCaptureRequested,0)!=0){pipeline!.ResetTransient();trace?.Note("capture_reset",captureNext);Monitor?.NoteEvent("capture_reset",captureNext);}
            missingReferenceSamples+=render!.Read(captureNext,history!,out int absent);
            referenceHistorySamples+=history!.Length;
            for(int i=0;i<Frame;i++){int k=offset+i*2;microphone![i]=unchecked((short)(pcm[k]|pcm[k+1]<<8))/32768f;}
            if(Diagnostic is { } diagnostic){
                diagnostic.Observe(microphone!,history,absent,captureNext);
                if(Monitor is { } diagnosticMonitor){Array.Clear(aecOutput!,0,Frame);Array.Clear(output!,0,Frame);diagnosticMonitor.Publish(microphone!,history,aecOutput!,output!,new AudioMonitorState(captureNext,default,diagnostic.NeedsRender,false,false,false,false,false,false,true,0,0,0,1,0,0,absent,0));}
                captureClock.Advance(Frame);continue;
            }
            bool verified=ProfileVerified;
            filter.Process(history,microphone!,output!,false,verified);
            var d=filter.Diagnostics;
            double aecPower=0;for(int i=0;i<Frame;i++)aecPower+=output![i]*output[i];LastAecOutputPower=aecPower/Frame;
            var recording=trace;
            var monitor=Monitor;
            if(recording!=null||monitor!=null)Array.Copy(output!,aecOutput!,Frame);
            pipeline!.Process(microphone!,output!,playbackActive,verified,appliedProfile?.InputGain??1,appliedProfile?.NoisePower??0,appliedProfile?.VoicePower??0);
            recording?.Add(microphone!,history,history.Length-Frame,aecOutput!,output!,captureNext,playbackActive,d,filter.LastCorrelation,filter.LastVadConfidence,pipeline.SendProtected,pipeline.SendAllowed,pipeline.AppliedInputGain,absent);
            for(int i=0;i<Frame;i++){float v=output![i];int value=(int)Math.Round(Math.Max(-1,Math.Min(32767f/32768,v))*32768);int k=offset+i*2;pcm[k]=(byte)(value&255);pcm[k+1]=(byte)((value>>8)&255);}
            captureClock.Advance(Frame);
            frameMs=(Stopwatch.GetTimestamp()-begin)*1000.0/Stopwatch.Frequency;
            monitor?.Publish(microphone!,history,aecOutput!,output!,new AudioMonitorState(captureNext-Frame,d,playbackActive,filter.LastVadCandidate,filter.LastEchoDominant,pipeline.SendProtected,pipeline.SendAllowed,pipeline.SendConfirmed,verified,false,filter.LastVadConfidence,filter.LastCorrelation,filter.LastCoherence,pipeline.AppliedInputGain,filter.NearEndVadSensitivity,frameMs,absent,CaptureLookaheadMs,filter.NearEndVadEnabled,filter.HoldAdaptationOnDoubleTalk,EventLogging,filter.SetupProfileProtected));
            meanFrameMs=filter.Diagnostics.Frames==1?frameMs:.95*meanFrameMs+.05*frameMs;peakFrameMs=Math.Max(peakFrameMs,frameMs);
        }
    }
    public string Status
    {
        get{
            if(filter==null)return Mode==UChatAudioMode.HalfDuplex?"Half duplex (AEC off)":"Full duplex (AEC off)";
            var d=Diagnostics;
            string state=d.DelayLocked?(d.DoubleTalk?"double talk":d.FarEndActive?"tracking":"idle"):"searching";
            string delay=d.DelayLocked?$"{d.DelayMs:F1} ms":"--";
            string erle=d.ErleValid?$"{d.ErleDb:F1} dB (linear {d.LinearErleDb:F1})":"--";
            string extra=(setupLoadAttempted?ProfileStatus+"\n":"")+(trace==null?"":trace.Status+"\n")+(pipeline!.ProfileWarning?"AEC cancellation weak: disconnect and run audio setup\n":"");
            return extra+$"AEC {state} | delay {delay} | corr {filter.LastCorrelation:F2}\nAEC {frameMs:F2} ms / 10 ms (avg {meanFrameMs:F2}, peak {peakFrameMs:F2})\nDSP {d.ProcessingMs:F2} ms\nERLE {erle} | SIMD {(System.Numerics.Vector.IsHardwareAccelerated?"on":"scalar")}\nEcho {filter.LastEchoDominant} | near {filter.LastNearEvidence} | coherence {filter.LastCoherence:F2} | gain {pipeline!.AppliedInputGain:F2}x | candidate {filter.LastNearCandidate}\nNear VAD {(filter.NearEndVadEnabled?"on":"off")} | score {filter.LastVadConfidence:F2} | sensitivity {filter.NearEndVadSensitivity:F2} | band {filter.LastVadBandRatio:F2} | periodicity {filter.LastVadPeriodicity:F2}\nOnset buffer {CaptureLookaheadMs} ms | recovered {pipeline!.RecoveredFrames} frames\n{RuntimeSummary}\n{SendGuardSummary} | 学習済み係数 {(filter.SetupProfileProtected?"固定":"未調整")}\n{TimingSummary}";
        }
    }
}
