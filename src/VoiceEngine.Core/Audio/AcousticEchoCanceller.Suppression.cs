using System;

namespace VoiceEngine.Core.Audio;

public sealed partial class AcousticEchoCanceller
{
    float SuppressResidual(float[] output,float linearPower,float predicted,float coherence,bool doubleTalk,bool calibration,bool verifiedProfile)
    {
        // Broadband residual suppression, deliberately mild and disabled on double talk.
        // The linear canceller continues predicting echo, even when adaptation is frozen.
        float target=1;
        if(!doubleTalk&&learnedFrames>=20&&predicted>MicThreshold&&(calibration||coherence>.65f))
            target=Clamp((float)Math.Sqrt((linearPower+MicThreshold)/(predicted+MicThreshold)),.22f,1);
        if(verifiedProfile&&!calibration&&LastEchoDominant&&!doubleTalk){
            // Fast attack: a single 10 ms leak can trigger a remote VAD.
            // Strong near evidence releases suppression; never mute all playback.
            target=Math.Min(target,farRun<=10 ? .10f : .22f);
            // Tentative independent speech may gently relax suppression,
            // but full calibrated gain still requires confirmed near talk.
            if(LastVadCandidate)target=Math.Max(target,.22f+.13f*LastVadConfidence);
        }
        float step=target<gain ? (verifiedProfile&&!calibration ? .90f : .25f) : .85f;gain+=step*(target-gain);
        if(doubleTalk)gain=1;LastSuppressionGain=gain;
        float outPower=0;for(int i=0;i<FrameSamples;i++){float value=Clamp(residual[i]*gain,-1,1);output[i]=value;outPower+=value*value;}
        outPower/=FrameSamples;
        return outPower;
    }
}
