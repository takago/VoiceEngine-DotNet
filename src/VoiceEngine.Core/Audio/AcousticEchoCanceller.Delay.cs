using System;

namespace VoiceEngine.Core.Audio;

// Delay acquisition and tracking. Shares the capture-owned filter state; no DSP arithmetic changes.
public sealed partial class AcousticEchoCanceller
{
    // Normalized, DC-removed correlation. Search every integer lag with a sparse
    // microphone window, then verify the eight best candidates on all samples.
    float Correlation(float[] x,float[] mic,int lag,int stride)
    {
        int start=maxDelay+taps-1-lag,n=0;double sx=0,sd=0,xx=0,dd=0,xd=0;
        for(int i=0;i<FrameSamples;i+=stride){double a=x[start+i],b=mic[i];sx+=a;sd+=b;xx+=a*a;dd+=b*b;xd+=a*b;n++;}
        xx-=sx*sx/n;dd-=sd*sd/n;xd-=sx*sd/n;
        if(xx<n*MinPower||dd<n*MicThreshold)return 0;
        return (float)Math.Min(1,Math.Abs(xd)/Math.Sqrt(xx*dd));
    }
    // Keep 100 ms of real, contiguous capture/reference history for weak or
    // filtered echo during the controlled calibration trial. No new allocations.
    void CollectSearch(float[] x,float[] mic)
    {
        if(searchCount==0){Array.Copy(x,0,searchReference,SearchSamples-FrameSamples,x.Length);Array.Copy(mic,0,searchMic,SearchSamples-FrameSamples,FrameSamples);}
        else{
            Array.Copy(searchReference,FrameSamples,searchReference,0,searchReference.Length-FrameSamples);
            Array.Copy(x,x.Length-FrameSamples,searchReference,searchReference.Length-FrameSamples,FrameSamples);
            Array.Copy(searchMic,FrameSamples,searchMic,0,SearchSamples-FrameSamples);
            Array.Copy(mic,0,searchMic,SearchSamples-FrameSamples,FrameSamples);
        }
        searchCount=Math.Min(SearchFrames,searchCount+1);
    }
    float LongCorrelation(int lag,int stride)
    {
        int start=maxDelay+taps-1-lag,n=0;double sx=0,sd=0,xx=0,dd=0,xd=0;
        for(int i=0;i<SearchSamples;i+=stride){double a=searchReference[start+i],b=searchMic[i];sx+=a;sd+=b;xx+=a*a;dd+=b*b;xd+=a*b;n++;}
        xx-=sx*sx/n;dd-=sd*sd/n;xd-=sx*sd/n;
        if(xx<n*MinPower||dd<n*MicThreshold)return 0;
        return (float)Math.Min(1,Math.Abs(xd)/Math.Sqrt(xx*dd));
    }
    void Estimate(float[] x,float[] mic,bool longWindow=false)
    {
        Array.Clear(scores,0,scores.Length);
        for(int lag=0;lag<=maxDelay;lag++){
            float score=longWindow?LongCorrelation(lag,8):Correlation(x,mic,lag,4);
            if(score<=scores[scores.Length-1])continue;
            int k=scores.Length-1;while(k>0&&score>scores[k-1]){scores[k]=scores[k-1];candidates[k]=candidates[k-1];k--;}
            scores[k]=score;candidates[k]=lag;
        }
        float best=0;int chosen=0;
        for(int k=0;k<scores.Length&&scores[k]>0;k++){
            int lo=Math.Max(0,candidates[k]-2),hi=Math.Min(maxDelay,candidates[k]+2);
            for(int lag=lo;lag<=hi;lag++){float score=longWindow?LongCorrelation(lag,1):Correlation(x,mic,lag,1);if(score>best){best=score;chosen=lag;}}
        }
        LastCorrelation=best;
        if(best<(longWindow ? .28f : .48f)){pendingLag=-1;confirmations=0;return;}
        // Weak long-window matches must repeat before acquisition. Short-window
        // searching is disabled during an unlocked calibration after warmup.
        if(!locked&&longWindow&&best<.48f){
            if(pendingLag<0||Math.Abs(chosen-pendingLag)>24){pendingLag=chosen;confirmations=1;return;}
            if(++confirmations<2)return;
        }
        if(locked&&chosen>=delay&&chosen<delay+taps/2){peakLag=chosen;pendingLag=-1;confirmations=0;return;}
        if(locked){
            // Do not chase a periodic pitch peak or simultaneous speech. A new delay
            // needs two consistent searches outside the useful span of the filter.
            if(best<(longWindow ? .48f : .65f))return;
            if(pendingLag<0||Math.Abs(chosen-pendingLag)>48){pendingLag=chosen;confirmations=1;return;}
            if(++confirmations<2)return;
        }
        peakLag=chosen;delay=Math.Max(0,chosen-preRoll);locked=true;
        Array.Clear(weights,0,weights.Length);
        // Seed the dominant path only when correlation is strong. This reduces the
        // initial echo burst before NLMS has learned the rest of the room response.
        if(Correlation(x,mic,chosen,1)>=.65f){
            int start=maxDelay+taps-1-chosen;double sx=0,sd=0,xx=0,xd=0;
            for(int i=0;i<FrameSamples;i++){double a=x[start+i],b=mic[i];sx+=a;sd+=b;xx+=a*a;xd+=a*b;}
            xx-=sx*sx/FrameSamples;xd-=sx*sd/FrameSamples;
            if(xx>FrameSamples*MinPower)weights[taps-1-(chosen-delay)]=Clamp((float)(xd/xx),-2,2);
        }
        learnedFrames=hold=0;pendingLag=-1;confirmations=0;gain=1;haveErle=false;
    }
    // Track short timing shifts with a 100 ms window, rather than following
    // individual pitch periods. Keep the room filter when the whole path moves.
    bool TrackLocalDelay()
    {
        float current=LongCorrelation(peakLag,12),best=current;int chosen=peakLag;
        int lo=Math.Max(0,peakLag-240),hi=Math.Min(maxDelay,peakLag+240);
        for(int lag=lo;lag<=hi;lag++){
            float score=LongCorrelation(lag,12);
            if(score>best){best=score;chosen=lag;}
        }
        // Re-evaluate using the same dense window for both candidates.
        current=LongCorrelation(peakLag,1);best=LongCorrelation(chosen,1);LastCorrelation=Math.Max(current,best);
        if(best<.55f||best<current+.15f||Math.Abs(chosen-peakLag)<2){pendingLag=-1;confirmations=0;return current>=.35f;}
        if(pendingLag<0||Math.Abs(chosen-pendingLag)>12){pendingLag=chosen;confirmations=1;return true;}
        if(++confirmations<2)return true;
        int shifted=delay+chosen-peakLag;
        if(shifted>=0&&shifted<=maxDelay&&chosen-shifted<taps){delay=shifted;peakLag=chosen;hold=nearRun=0;haveErle=false;}
        pendingLag=-1;confirmations=0;return true;
    }
    // Compare against the *predicted acoustic echo*, not the raw reference.
    // The fitted impulse response can move the raw correlation peak and invert
    // phase. Shifting the whole saved FIR preserves its learned response.
    bool TrackSetupDelay()
    {
        const int stride=4, radius=480, trim=radius/stride;
        int baseIndex=maxDelay-delay;
        int lo=Math.Max(-radius,Math.Max(-delay,Math.Max(-peakLag,setupAnchorDelay-delay-960)));
        int hi=Math.Min(radius,Math.Min(maxDelay-delay,Math.Min(maxDelay-peakLag,setupAnchorDelay-delay+960)));
        if(lo>0||hi<0)return false;
        for(int j=0;j<setupTemplate.Length;j++)setupTemplate[j]=Dot(searchReference,baseIndex+j*stride,weights,taps);
        double sy=0,yy=0;int n=setupTemplate.Length-2*trim;
        for(int j=trim;j<setupTemplate.Length-trim;j++){double y=searchMic[j*stride];sy+=y;yy+=y*y;}
        yy-=sy*sy/n;if(yy<n*MicThreshold){pendingLag=-1;confirmations=0;return false;}
        float Score(int delta,bool coarse){
            double sx=0,xx=0,xy=0;
            for(int j=trim;j<setupTemplate.Length-trim;j++){
                double x=coarse?setupTemplate[j-delta/stride]:Dot(searchReference,baseIndex+j*stride-delta,weights,taps),y=searchMic[j*stride];
                sx+=x;xx+=x*x;xy+=x*y;
            }
            xx-=sx*sx/n;xy-=sx*sy/n;
            return xx>n*MicFloor?(float)Math.Max(0,Math.Min(1,xy/Math.Sqrt(xx*yy))):0;
        }
        float current=Score(0,true),best=current;int chosen=0;
        for(int delta=-radius;delta<=radius;delta+=stride){if(delta<lo||delta>hi)continue;float score=Score(delta,true);if(score>best){best=score;chosen=delta;}}
        if(chosen!=0&&best>.45f){int coarse=chosen;for(int delta=Math.Max(lo,coarse-3);delta<=Math.Min(hi,coarse+3);delta++){if(delta%stride==0)continue;float score=Score(delta,false);if(score>best){best=score;chosen=delta;}}}
        LastCorrelation=best;
        // Require a meaningful improvement twice in disjoint 100 ms windows.
        // Never shift beyond 40 ms from the calibration; report poor paths instead.
        float threshold=nearRun>0||hold>0?.75f:.60f,improvement=nearRun>0||hold>0?.20f:.12f;
        if(best<threshold||best<current+improvement||Math.Abs(chosen)<2){pendingLag=-1;confirmations=0;return current>=.45f;}
        int proposed=peakLag+chosen;
        if(Math.Abs(proposed-setupAnchorPeak)>960){pendingLag=-1;confirmations=0;return false;}
        if(pendingLag<0||Math.Abs(pendingLag-proposed)>8){pendingLag=proposed;confirmations=1;return true;}
        if(++confirmations<2)return true;
        delay+=chosen;peakLag=proposed;pendingLag=-1;confirmations=hold=nearRun=0;haveErle=false;nearVad.Reset();return true;
    }
}
