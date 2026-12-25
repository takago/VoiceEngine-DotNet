using System;
using System.Threading;
using VoiceEngine.Core.Realtime;
using VoiceEngine.Core.Audio;
using UnityEngine;

namespace VoiceEngine.Unity
{
    // AudioClip PCMReaderCallback may run well ahead of playback. Tap the audio
    // mixer instead, immediately before device buffering. No Unity calls here.
    [AddComponentMenu("")]
    public sealed class UnityAecRenderTap : MonoBehaviour
    {
        RealtimeAudioProcessor processor;
        int sourceRate,previousEpoch=int.MinValue;
        WeightedSampleAccumulator resampler;
        readonly float[] reference=new float[8192];
        public void Initialize(RealtimeAudioProcessor target,int sampleRate){sourceRate=Math.Max(8000,sampleRate);resampler=new WeightedSampleAccumulator(sourceRate);Volatile.Write(ref processor,target);}
        public void Detach()=>Volatile.Write(ref processor,null);
        void OnAudioFilterRead(float[] data,int channels)
        {
            var target=Volatile.Read(ref processor);if(target==null||channels<1||sourceRate<=0)return;
            int renderEpoch=target.RenderEpoch;bool fresh=renderEpoch!=previousEpoch;
            if(fresh){resampler.Reset();previousEpoch=renderEpoch;}
            long start=RealtimeAudioProcessor.NowSamples;int count=0;
            for(int i=0;i+channels<=data.Length;i+=channels){double mono=0;for(int c=0;c<channels;c++)mono+=data[i+c];mono/=channels;
                int remaining=24000;while(remaining>0){if(resampler.Consume(mono,ref remaining,out double average)){reference[count++]=(float)average;
                        if(count==reference.Length){target.WriteRender(reference,count,start,fresh,renderEpoch);fresh=false;start+=count;count=0;}}}}
            if(count>0)target.WriteRender(reference,count,start,fresh,renderEpoch);
        }
    }
}
