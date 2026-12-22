using System;
namespace MotionAI.DotNet;

/// <summary>Capture-thread send policy for verified setup profiles. DTD alone never opens the gate.
/// Confirm sparse independent evidence in a bounded window, then tolerate short speech gaps.
/// </summary>
public sealed class AecSendGuard
{
    const int VoteMask=63, HoldFrames=15;
    public const float ProtectedGainLimit=2f;
    int tail,voiceHang,hang,vadVotes,strongVotes;
    public bool Protected {get;private set;}
    public bool Allow {get;private set;}=true;
    public bool Candidate {get;private set;}
    public bool Confirmed {get;private set;}
    public float Gain {get;private set;}=1;
    static int Count(int bits){int n=0;while(bits!=0){bits&=bits-1;n++;}return n;}
    public void Reset(){tail=voiceHang=hang=vadVotes=strongVotes=0;Protected=Candidate=Confirmed=false;Allow=true;Gain=1;}
    public void Step(bool playbackOrReference,bool candidate,bool echoDominant,
        double micPower,double noisePower,double voicePower,float speechGain,bool independentVoice=false,bool strongVoice=false)
    {
        if(playbackOrReference)tail=8;else tail=Math.Max(0,tail-1);
        Protected=playbackOrReference||tail>0;
        if(Protected){
            voiceHang=0;
            bool vad=candidate&&independentVoice&&!echoDominant;
            bool strong=strongVoice&&!echoDominant;
            Candidate=vad||strong;
            vadVotes=((vadVotes<<1)|(vad?1:0))&VoteMask;
            strongVotes=((strongVotes<<1)|(strong?1:0))&VoteMask;
            // 2 VAD hits or 3 strong hits in 60 ms; no need for consecutive voiced frames.
            bool onset=Candidate&&(Count(vadVotes)>=2||Count(strongVotes)>=3);
            bool continuing=hang>0;
            Confirmed=Candidate&&(onset||continuing);
            if(Confirmed)hang=HoldFrames;else if(hang>0)hang--;
            // Never pass an explicitly echo-dominant frame, even during hangover.
            // A short detector gap in actual speech does not close the turn.
            Allow=!echoDominant&&(Confirmed||(continuing&&micPower>noisePower*3));
            Gain=Allow?Math.Min(ProtectedGainLimit,speechGain):Math.Min(1,speechGain);
        }else{
            hang=vadVotes=strongVotes=0;Candidate=Confirmed=false;Allow=true;
            double threshold=Math.Max(1e-9,Math.Max(noisePower*4,voicePower*.006));
            if(micPower>threshold)voiceHang=12;else voiceHang=Math.Max(0,voiceHang-1);
            Gain=voiceHang>0&&micPower>noisePower*2?speechGain:Math.Min(1,speechGain);
        }
    }
}
