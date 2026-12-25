using System;
using System.Threading;
using System.IO;
using System.Threading.Tasks;
using VoiceEngine.Core.Realtime;
using VoiceEngine.Core.Audio;
using UnityEngine;

namespace VoiceEngine.Unity
{
    /// <summary>Capture on the Unity thread; playback callback reads the bounded PCM FIFO.</summary>
    public sealed class UnityRealtimeAudio : IDisposable
    {
        readonly RealtimeEngine chat;
        readonly AudioSource output;
        MicrophoneCapture capture;
        AudioClip clip;
        int epoch;
        volatile bool disposed;
        bool startAttempted;
        UnityAecRenderTap renderTap;
        readonly double latency;
        readonly Action<byte[]> send;
        readonly Action<long> beginCapture;
        public UnityRealtimeAudio(RealtimeEngine chat,AudioSource output){this.chat=chat;this.output=output;send=chat.SendCapturedPcm;beginCapture=chat.AudioProcessing.BeginCapture;AudioSettings.GetDSPBufferSize(out int size,out int buffers);latency=Math.Max(.15,(double)size*buffers/Math.Max(1,AudioSettings.outputSampleRate)+.08);}
        public static string SetupDeviceKey(string device)=>"Unity|"+(device??"default")+"|"+string.Join("|",Microphone.devices)+"|"+AudioSettings.outputSampleRate+"|"+AudioSettings.speakerMode+"|setup3";
        static string ProfileDirectory=>Path.Combine(Application.persistentDataPath,"aec");
        static string ProfilePath(string device)=>RealtimeAudioProcessor.SetupProfilePath(ProfileDirectory,SetupDeviceKey(device));
        public static bool HasSetupFile(string device)=>File.Exists(ProfilePath(device));
        public static string DescribeSetup(string device)=>AudioProfileStore.Describe(ProfilePath(device));
        public async Task StartAsync(CancellationToken ct,string device=null)
        {
            if(disposed||startAttempted)throw new InvalidOperationException("Create a new audio adapter for each session");
            startAttempted=true;
            try{
            capture=new MicrophoneCapture(device,0,24000);
            if(chat.AudioProcessing.Diagnostic is { } diag)capture.NativeObserver=diag.ObserveNative;
            await capture.StartAsync(ct);ct.ThrowIfCancellationRequested();
            if(disposed)throw new ObjectDisposedException(nameof(UnityRealtimeAudio));
            string profileDirectory=ProfileDirectory,deviceKey=SetupDeviceKey(device);
            if(chat.AudioProcessing.Diagnostic is { } diagnostic){var info=capture.Snapshot();diagnostic.SetDevice(device??"System default",$"{info.SampleRate} Hz / {info.Channels} ch -> 24000 Hz mono");diagnostic.SetSetupProfile(RealtimeAudioProcessor.SetupProfilePath(profileDirectory,deviceKey));}
            else chat.LoadAudioSetup(profileDirectory,deviceKey);
            if(chat.AudioProcessing.Mode==RealtimeAudioMode.AecFullDuplex){renderTap=output.gameObject.AddComponent<UnityAecRenderTap>();renderTap.Initialize(chat.AudioProcessing,AudioSettings.outputSampleRate);}
            clip=AudioClip.Create("uChat PCM",24000,1,24000,true,Read);output.clip=clip;output.loop=true;output.spatialBlend=0;epoch=chat.Audio.Epoch;output.Play();
            }catch{Dispose();throw;}
        }
        void Read(float[] samples){if(disposed){Array.Clear(samples,0,samples.Length);return;}if(chat.AudioProcessing.Diagnostic is { } diag){diag.Read(samples);return;}int n=chat.Audio.Read(samples,out int readEpoch);chat.MarkAudioDelivered(n,latency,readEpoch);}
        public void Tick(){if(disposed||capture==null||clip==null)return;int current=chat.Audio.Epoch;if(epoch!=current){epoch=current;output.Stop();chat.AudioProcessing.DiscardFutureRender(RealtimeAudioProcessor.NowSamples);output.Play();}capture.Poll(send,beginCapture);chat.AudioProcessing.Diagnostic?.Tick();}
        public void Dispose(){if(disposed)return;disposed=true;if(renderTap!=null){renderTap.Detach();UnityEngine.Object.Destroy(renderTap);renderTap=null;}capture?.Dispose();capture=null;if(clip!=null){if(output!=null&&output.clip==clip){output.Stop();output.clip=null;}UnityEngine.Object.Destroy(clip);clip=null;}chat.AudioProcessing.Diagnostic?.CloseSetup();chat.AudioProcessing.FlushTrace();}
    }
}
