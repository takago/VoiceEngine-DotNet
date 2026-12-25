using System.Diagnostics;
using VoiceEngine.Core.Realtime;
using VoiceEngine.ConversationShared;
using static VoiceEngine.LanguagePractice.PracticeDialogueClient;
using static VoiceEngine.Speech.SpeechHttp;

namespace VoiceEngine.LanguagePractice;
public sealed partial class PracticeView
{
    readonly PracticeConversationController conversationController=new();
    PracticeSpeechActivity? speechActivity;
    CancellationTokenSource? proactiveLife;
    static double Now=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
    void CancelProactive()=>proactiveLife?.Cancel();
    bool SafeForProactive(RealtimeEngine e)
        =>e.Connected&&!settingsVisible&&!transitioning&&!speaking&&!userMuted&&!e.MicMuted&&!e.Busy&&!e.InputPending&&!e.PlaybackActive&&!HasPendingResponse(e)&&captureBuffer?.State.Frames==0;
    void PollProactive(RealtimeEngine e)
    {
        if(practiceSession is not {} options||speechActivity is not {} activity)return;
        if(e.InputPending)conversationController.InputStarted(Now);
        lock(activity.Gate){
            bool safe=SafeForProactive(e)&&activity.Quiet(Now);
            if(proactiveLife!=null){if(!safe)CancelProactive();conversationController.ResetWait(Now);return;}
            var trigger=conversationController.Poll(Now,safe,options.IdlePromptEnabled,options.IdlePromptSeconds);
            if(trigger is {} value)_=GenerateProactive(e,options,activity,value,activity.Revision,e.ResponseSnapshot);
        }
    }
    async Task GenerateProactive(RealtimeEngine e,PracticeOptions options,PracticeSpeechActivity activity,PracticeTrigger trigger,long revision,RealtimeResponseSnapshot observed)
    {
        CancelEnrichment();
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime!.Token);proactiveLife=request;
        var ct=request.Token;int attempt=conversationController.Attempts;bool admitted=false;
        try{
            var turns=conversation.GetCards(HistoryMode.Individual).SelectMany(c=>c.Turns).ToArray();
            status.Text="AIが質問を考えています…（発話できます）";
            var reply=await RequestPractice(options,turns,sessionSkipHttpTls,ct,trigger,attempt);
            ct.ThrowIfCancellationRequested();
            if(!ReferenceEquals(engine,e)||!ReferenceEquals(proactiveLife,request))return;
            lock(activity.Gate){
                if(!SafeForProactive(e)||!activity.Quiet(Now)||activity.Revision!=revision||!e.TryHoldMicrophoneWhenIdle(observed.Epoch,observed.ResponseId))return;
                admitted=true;speaking=true;captureBuffer?.SetPlaying(true,discardPending:true);
            }
            // Once admitted, playback owns the usual half-duplex mic hold.
            proactiveLife=null;
            var replyId=TrackTurn(reply);RefreshHistory(true);
            var playback=PlayTurn(e,reply.SourceLanguage,new[]{reply.SourceText});
            BeginEnrichment(e,options,replyId,reply);
            await playback;
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        catch(Exception ex){if(ReferenceEquals(engine,e)&&(admitted||ReferenceEquals(proactiveLife,request))){notice="AI会話支援失敗: "+Explain(ex);diagnostics.Text=notice;conversationController.Suppress(Now);}}
        finally{if(ReferenceEquals(engine,e)&&admitted&&speaking){captureBuffer?.SetPlaying(false);ReleaseAutomaticMute(e);speaking=false;conversationController.ResetWait(Now);}if(ReferenceEquals(proactiveLife,request)){proactiveLife=null;conversationController.ResetWait(Now);}}
    }
}
