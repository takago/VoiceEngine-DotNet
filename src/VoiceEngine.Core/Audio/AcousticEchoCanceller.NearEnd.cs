using System;

namespace VoiceEngine.Core.Audio;

// Acoustic evidence and adaptation hold only; never decides Realtime transport admission.
public sealed partial class AcousticEchoCanceller
{
    float ClassifyVerifiedNearEnd(float[] referenceHistory,float[] microphone,float micPower,float farPower,float predicted,float err,float cross,float coherence,bool trained)
    {
        // An imperfect echo prediction is not sufficient evidence of near speech.
        // Use calibrated echo strength, correlation and consecutive evidence.
        float direct=Correlation(referenceHistory,microphone,peakLag,1);LastDirectCorrelation=direct;
        float weightPower=0;for(int j=0;j<taps;j++)weightPower+=weights[j]*weights[j];
        float expected=Math.Max(predicted,farPower*weightPower);
        bool echoLike=direct>=.42f||coherence>=.72f;
        bool strongNear=err>Math.Max(Math.Max(8*noisePower,2e-9f),expected*.30f)&&
            ((coherence<.70f&&direct<.42f&&micPower>expected*1.5f)||
             (micPower>Math.Max(expected*3.0f,12*noisePower)&&coherence<.93f&&direct<.60f));
        // Calibrated voice level supplies a second, more sensitive path.
        // Independent residual energy must exceed noise and the echo model;
        // keep both correlation guards, especially at playback onset.
        float residualCross=cross-predicted;
        float residualCoherence=Clamp(residualCross*residualCross/(err*predicted+1e-20f),0,1);
        bool quietNear=voicePower>0&&trained&&farRun>5&&predicted>expected*.25f&&
            err>Math.Max(Math.Max(8*noisePower,voicePower*.015f),expected*.18f)&&
            coherence>.12f&&coherence<.86f&&direct<.90f&&micPower>expected*1.12f&&
            residualCoherence<.20f&&Correlation(referenceHistory,residual,peakLag,1)<.35f;
        if(NearEndVadEnabled&&trained){
            float residualDirect=Correlation(referenceHistory,residual,peakLag,1);
            float sensitivity=Clamp(NearEndVadSensitivity,0,1);
            LastVadConfidence=nearVad.Analyze(residual,err,predicted,expected,noisePower,voicePower,
                residualCoherence,residualDirect,coherence,farRun,sensitivity);
            LastVadCandidate=LastVadConfidence>=.74f-.23f*sensitivity;
        }
        LastNearCandidate=strongNear||quietNear||LastVadCandidate;
        nearRun=LastNearCandidate?Math.Min(100,nearRun+1):0;
        LastNearEvidence=nearRun>=2;
        LastEchoDominant=!LastNearEvidence&&(echoLike||micPower<=Math.Max(expected*2.5f,8*noisePower)||farRun<=10);
        if(LastNearEvidence)hold=5;else if(LastEchoDominant)hold=0;
        return direct;
    }
}
