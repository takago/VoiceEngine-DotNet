using VoiceEngine.Core.Realtime;
using VoiceEngine.ConversationShared;
using static VoiceEngine.LanguagePractice.PracticeDialogueClient;
namespace VoiceEngine.LanguagePractice;

public sealed partial class PracticeView
{
    CancellationTokenSource? enrichmentLife,manualTranslationLife;
    readonly HashSet<long> automaticTranslationIds=new(),manualTranslationIds=new();
    bool IsTranslationPending(long id)=>automaticTranslationIds.Contains(id)||manualTranslationIds.Contains(id);
    void CancelEnrichment(){enrichmentLife?.Cancel();automaticTranslationIds.Clear();RefreshHistory(false);}
    void CancelManualTranslation(){manualTranslationLife?.Cancel();manualTranslationLife=null;manualTranslationIds.Clear();}
    async Task RetryTranslation(ConversationHistory.Card card){
        if(engine is not {} e||practiceSession is not {} options||lifetime==null||transitioning)return;
        if(manualTranslationLife!=null){notice="別の翻訳を取得中です．";return;}
        var history=conversation;
        var ids=card.TurnIds.Where(id=>!IsTranslationPending(id)&&history.GetCards(HistoryMode.Individual).Any(c=>c.Id==id&&string.IsNullOrWhiteSpace(c.Turns[0].Text))).ToArray();
        if(ids.Length==0)return;
        using var job=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);manualTranslationLife=job;manualTranslationIds.UnionWith(ids);RefreshHistory(false);
        bool Current()=>ReferenceEquals(engine,e)&&ReferenceEquals(history,conversation)&&ReferenceEquals(manualTranslationLife,job)&&!job.IsCancellationRequested;
        try{
            foreach(var id in ids){
                if(!Current())break;
                var current=history.GetCards(HistoryMode.Individual).FirstOrDefault(c=>c.Id==id);if(current==null||!string.IsNullOrWhiteSpace(current.Turns[0].Text))continue;
                try{var value=await RequestAuxiliary(options,current.Turns[0],false,sessionSkipHttpTls,job.Token);if(Current()&&history.Enrich(id,translation:value))RefreshHistory(false);}
                catch(OperationCanceledException)when(job.IsCancellationRequested){break;}
                catch(Exception ex){if(Current()){notice="翻訳を取得できませんでした．カードから再試行できます．";System.Diagnostics.Debug.WriteLine("LanguageTrainer manual translation: "+ex.GetType().Name);}}
            }
        }finally{if(ReferenceEquals(manualTranslationLife,job)){manualTranslationLife=null;manualTranslationIds.Clear();RefreshHistory(false);}}
    }
    // UI-thread owned. A single cancellable job prioritizes AI translation, then learner
    // translation. It never controls the microphone or playback.
    void BeginEnrichment(RealtimeEngine e,PracticeOptions options,long replyId,TranslationProtocol.Translation reply,long? learnerId=null,TranslationProtocol.Translation? learner=null)
    {
        CancelEnrichment();
        var job=CancellationTokenSource.CreateLinkedTokenSource(lifetime!.Token);
        enrichmentLife=job;automaticTranslationIds.Add(replyId);if(learnerId is long id&&learner!=null&&learner.Text.Length==0)automaticTranslationIds.Add(id);RefreshHistory(false);
        _=EnrichTurn(e,options,conversation,sessionSkipHttpTls,job,replyId,reply,learnerId,learner);
    }
    async Task EnrichTurn(RealtimeEngine e,PracticeOptions options,ConversationHistory history,bool skipTls,CancellationTokenSource job,long replyId,TranslationProtocol.Translation reply,long? learnerId,TranslationProtocol.Translation? learner)
    {
        var ct=job.Token;
        bool Current()=>!ct.IsCancellationRequested&&ReferenceEquals(engine,e)&&ReferenceEquals(enrichmentLife,job)&&ReferenceEquals(conversation,history);
        async Task Fetch(long id,TranslationProtocol.Translation turn)
        {
            if(!Current()||manualTranslationIds.Contains(id)||!history.GetCards(HistoryMode.Individual).Any(c=>c.Id==id&&string.IsNullOrWhiteSpace(c.Turns[0].Text)))return;
            try{
                var value=await RequestAuxiliary(options,turn,false,skipTls,ct);
                if(Current()&&history.Enrich(id,translation:value))RefreshHistory(false);
            }catch(OperationCanceledException)when(ct.IsCancellationRequested){}
            catch(Exception ex){if(Current())System.Diagnostics.Debug.WriteLine("LanguageTrainer translation: "+ex.GetType().Name);}
        }
        try{
            await Fetch(replyId,reply);
            if(learnerId is long id&&learner!=null){if(learner.Text.Length==0)await Fetch(id,learner);}
        }finally{if(ReferenceEquals(enrichmentLife,job)){enrichmentLife=null;automaticTranslationIds.Clear();RefreshHistory(false);}job.Dispose();}
    }
}
