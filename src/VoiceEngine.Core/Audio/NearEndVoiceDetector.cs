using System;

namespace VoiceEngine.Core.Audio;

/// <summary>Lightweight, echo-aware near-end activity score, not a server VAD or a probability.
/// Consumes the frozen linear residual before suppression. 30 ms history, 10 ms hop,
/// no managed allocations on the audio path. A low score never suppresses speech by itself.</summary>
internal sealed class NearEndVoiceDetector
{
    const int Decimation=4, Hop=AcousticEchoCanceller.FrameSamples/Decimation, Window=3*Hop;
    readonly float[] band=new float[Window];
    float low,high,previous;
    int count;
    float echoResidualRatio=.006f;
    public float BandRatio {get;private set;}
    public float Periodicity {get;private set;}
    public float ResidualFloor {get;private set;}
    static float Clamp(float x)=>Math.Max(0,Math.Min(1,x));
    public void Reset(bool resetFloor=false)
    {
        count=0;low=high=previous=0;BandRatio=Periodicity=ResidualFloor=0;
        Array.Clear(band,0,band.Length);
        if(resetFloor)echoResidualRatio=.006f;
    }
    public float Analyze(float[] residual,float err,float predicted,float expected,float noise,float voice,
        float residualCoherence,float residualDirect,float coherence,int farRun,float sensitivity)
    {
        // Two one-pole lowpass sections (approximately 300 Hz and 3 kHz); their
        // difference gives a speech-band feature. The 6 kHz sequence is only
        // for periodicity, not the output audio.
        Array.Copy(band,Hop,band,0,Window-Hop);
        float all=0,inBand=0,change=0;
        for(int i=0;i<residual.Length;i++){
            float x=residual[i];low+=.075f*(x-low);high+=.544f*(x-high);
            float b=high-low;all+=x*x;inBand+=b*b;float d=b-previous;change+=d*d;previous=b;
            if((i%Decimation)==Decimation-1)band[Window-Hop+i/Decimation]=b;
        }
        count=Math.Min(3,count+1);
        BandRatio=Clamp(inBand/(all+1e-20f));Periodicity=0;
        if(count==3&&inBand>1e-12f){
            // 80–400 Hz pitch range at the decimated sample rate. Use normalized
            // correlation, with a minimum overlap of 105 samples. Unvoiced speech
            // can qualify without periodicity via its band energy and change.
            for(int lag=15;lag<=75;lag++){
                float aa=0,bb=0,ab=0;
                for(int j=lag;j<Window;j++){float a=band[j],b=band[j-lag];aa+=a*a;bb+=b*b;ab+=a*b;}
                if(ab>0)Periodicity=Math.Max(Periodicity,Clamp(ab/(float)Math.Sqrt(aa*bb+1e-20f)));
            }
        }
        // Learn the residual floor only from clearly echo-correlated frames;
        // never learn it from independent residuals (possible quiet speech).
        if(farRun>5&&expected>1e-10f&&(residualCoherence>.55f||residualDirect>.65f)&&coherence>.85f){
            float ratio=Math.Min(.12f,err/expected);
            echoResidualRatio+=.025f*(ratio-echoResidualRatio);
        }
        float s=Clamp(sensitivity);
        ResidualFloor=Math.Max(Math.Max((10-6*s)*noise,voice*(.006f-.0045f*s)),
            expected*Math.Max(.009f-.006f*s,echoResidualRatio*(3-1.5f*s)));
        ResidualFloor=Math.Max(2e-10f,ResidualFloor);
        // Do not open a weak-speech path when the model has no useful aligned
        // prediction, or the residual itself resembles the far-end signal.
        if(count<3||farRun<=5||predicted<Math.Max(2*noise,expected*.20f)||
           err<=ResidualFloor||residualCoherence>.20f+.10f*s||residualDirect>.20f+.15f*s)return 0;
        float energy=Clamp((float)Math.Log10(err/ResidualFloor)*.85f+.35f);
        float independence=1-Clamp(Math.Max(residualCoherence/.40f,residualDirect/.55f));
        float speechBand=Clamp((BandRatio-.08f)/.27f);
        float shape=Math.Max(Periodicity, speechBand*Clamp(change/(inBand+1e-20f)*4));
        // High direct microphone/reference correlation alone is not a veto:
        // a weak independent voice can coexist with a much louder echo.
        // Require actual speech-like residual energy, not just decorrelation.
        if(speechBand<.12f&&Periodicity<.30f)return 0;
        return Clamp(.50f*energy+.30f*independence+.20f*shape);
    }
}
