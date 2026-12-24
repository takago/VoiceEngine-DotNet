namespace VoiceEngine.LanguagePractice;

// UI-thread policy, clock injected by caller. Time only accumulates while safe to listen.
internal sealed class PracticeConversationController
{
    bool opening;
    int attempts;
    double since;
    public int Attempts=>attempts;
    public void Start(double now,bool aiStarts){opening=aiStarts;attempts=0;since=now;}
    public void ResetWait(double now)=>since=now;
    public void LearnerTurn(double now){opening=false;attempts=0;since=now;}
    public void Suppress(double now){opening=false;attempts=3;since=now;}
    public void InputStarted(double now){opening=false;since=now;}
    public PracticeTrigger? Poll(double now,bool safe,bool idleEnabled,int idleSeconds)
    {
        if(!safe){since=now;return null;}
        if(opening){if(now-since<0.7)return null;opening=false;since=now;return PracticeTrigger.Opening;}
        if(!idleEnabled||attempts>=3||now-since<idleSeconds)return null;
        attempts++;since=now;return PracticeTrigger.IdlePrompt;
    }
}

// Conservative local activity guard, not a replacement for server VAD.
// PCM callback and proactive playback admission are serialized via Gate.
internal sealed class PracticeSpeechActivity
{
    public object Gate {get;}=new();
    double lastFrame=double.NegativeInfinity,lastVoice=double.NegativeInfinity;
    long revision;
    public long Revision=>revision;
    public void Observe(byte[] pcm,double now)
    {
        lastFrame=now;
        double sum=0;int count=pcm.Length/2;
        if(count==0)return;
        for(int i=0;i+1<pcm.Length;i+=2){int v=(short)(pcm[i]|pcm[i+1]<<8);sum+=(double)v*v;}
        // ~ -50 dBFS RMS. Noisy rooms may suppress proactive speech (safe failure).
        if(sum/count>=10000){lastVoice=now;revision++;}
    }
    public bool Quiet(double now)=>now-lastFrame<=0.25&&now-lastVoice>=0.65;
}
