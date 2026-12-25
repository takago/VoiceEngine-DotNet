using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using VoiceEngine.Core.Realtime;
using VoiceEngine.ConversationShared;
using static VoiceEngine.ConversationUi.ConversationUi;
using static VoiceEngine.LanguagePractice.PracticeDialogueClient;
using Button = Avalonia.Controls.Button;
using ProgressBar = Avalonia.Controls.ProgressBar;
using ScrollViewer = Avalonia.Controls.ScrollViewer;

namespace VoiceEngine.LanguagePractice;

public sealed partial class PracticeView
{
    readonly PracticeSessionLog sessionLog=new();
    readonly HashSet<long> openAssessments=new();
    readonly HashSet<long> pendingAssessments=new();
    double sessionStarted;
    CancellationTokenSource? cardAssessmentLife,reviewLife;
    sealed record SessionReview(PracticeOptions Options,TranslationProtocol.Translation[] Turns,double Seconds,bool SkipTls);
    SessionReview? review;
    readonly TextBlock reviewStats=new(){FontSize=18,FontWeight=FontWeight.SemiBold,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
    readonly TextBlock reviewStatus=new(){FontSize=15,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
    readonly ProgressBar reviewProgress=new(){IsIndeterminate=true,Height=7,Foreground=Color("#99F6E4"),IsVisible=false};
    readonly StackPanel reviewSections=new(){Spacing=9};
    Border? reviewWaitBox;
    static Border ReviewBox(Control child,string color)=>new(){Background=Color(color),CornerRadius=new CornerRadius(10),Padding=new Thickness(12),Child=child};
    readonly Button reviewRetry=new(),reviewClose=new();

    long TrackTurn(TranslationProtocol.Translation turn){var id=conversation.AppendTracked(turn);sessionLog.Add(id,turn);return id;}
    void CancelCardAssessment(){cardAssessmentLife?.Cancel();cardAssessmentLife=null;pendingAssessments.Clear();}
    async Task<string?> EvaluateCard(ConversationHistory.Card card)
    {
        if(engine is not {} e||practiceSession is not {} options||lifetime==null||transitioning)return "会話中に評価できます．";
        if(cardAssessmentLife!=null)return "別のカードを評価中です．しばらくしてから再試行してください．";
        var history=conversation;
        using var job=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);cardAssessmentLife=job;pendingAssessments.UnionWith(card.TurnIds);RefreshHistory(false);
        bool Current()=>ReferenceEquals(engine,e)&&ReferenceEquals(cardAssessmentLife,job)&&!job.IsCancellationRequested&&ReferenceEquals(history,conversation);
        bool failed=false;
        try{
            foreach(var id in card.TurnIds){
                if(!Current())break;
                var current=history.GetCards(HistoryMode.Individual).FirstOrDefault(c=>c.Id==id);
                if(current==null)continue;
                var turn=current.Turns[0];
                if(turn.IsLearner!=true||PracticeAssessment.IsCached(turn.Feedback))continue;
                try{
                    var result=await RequestAssessment(options,turn,sessionSkipHttpTls,job.Token);
                    if(Current()&&history.Enrich(id,feedback:result.Summary))RefreshHistory(false);
                }catch(OperationCanceledException)when(job.IsCancellationRequested){break;}
                catch(Exception ex){if(Current()){failed=true;if(history.Enrich(id,feedback:"評価未取得（再試行できます）"))RefreshHistory(false);System.Diagnostics.Debug.WriteLine("LanguageTrainer assessment: "+ex.GetType().Name);}}
            }
            return failed?"一部の評価を取得できませんでした．再試行できます．":null;
        }finally{if(ReferenceEquals(cardAssessmentLife,job)){cardAssessmentLife=null;pendingAssessments.Clear();RefreshHistory(false);}}
    }
    Control ReviewLayout(){
        TextButton(reviewRetry,"総合評価を再取得");TextButton(reviewClose,"練習開始画面に戻る");
        reviewRetry.Click+=async(_,_)=>{if(review is {} current&&reviewLife==null&&!transitioning)await GenerateReview(current);};
        reviewClose.Click+=(_,_)=>CloseReview();
        reviewWaitBox=ReviewBox(Stack(reviewStatus,reviewProgress),"#29445A");
        reviewClose.Background=Color("#28654F");reviewClose.Foreground=Brushes.White;
        var content=Stack(new TextBlock{Text="今回の練習結果",FontSize=24,FontWeight=FontWeight.Bold},ReviewBox(reviewStats,"#23465A"),reviewWaitBox,reviewSections,Label("文字起こしに基づくAIの評価です．発音の採点ではありません．"),reviewRetry,reviewClose);
        content.Margin=new Thickness(12);content.Spacing=10;return new ScrollViewer{Content=content};
    }
    void RenderReview(SessionReview data,string text,bool pending=false){
        int seconds=(int)data.Seconds;
        reviewStats.Text=$"{(data.Options.Language=="ja"?"日本語":"英語")}・{new[]{"初級","標準","上級"}[data.Options.Level]}\n{data.Options.Scene}\n練習時間 {seconds/60}分{seconds%60}秒 / 回答 {data.Turns.Count(t=>t.IsLearner==true)}回";
        reviewProgress.IsVisible=pending;reviewStatus.Text=pending?text:"";if(reviewWaitBox!=null)reviewWaitBox.IsVisible=pending;
        reviewSections.Children.Clear();reviewRetry.IsVisible=false;
        if(pending)return;
        foreach(var section in PracticeSessionLog.ReviewSections(text)){
            var (accent,background)=section.Heading switch{"良かった点"=>("#86EFAC","#203D37"),"改善点"=>("#FDE68A","#42382A"),"復習したい表現"=>("#93C5FD","#24384F"),_=>("#E2E8F0","#303B49")};
            var heading=new TextBlock{Text=section.Heading,FontSize=19,FontWeight=FontWeight.Bold,Foreground=Color(accent),TextWrapping=TextWrapping.Wrap};
            var detail=new TextBlock{Text=section.Body,FontSize=16,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,LineHeight=25};
            reviewSections.Children.Add(ReviewBox(Stack(heading,detail),background));
        }
    }
    void CloseReview(){if(review==null)return;reviewLife?.Cancel();reviewLife=null;review=null;Buttons();}
    async Task GenerateReview(SessionReview data){
        if(reviewLife!=null||!ReferenceEquals(review,data))return;
        if(!data.Turns.Any(t=>t.IsLearner==true)){RenderReview(data,"評価できる回答がありませんでした．");return;}
        using var job=new CancellationTokenSource();reviewLife=job;job.CancelAfter(TimeSpan.FromMinutes(2));
        var ct=job.Token;var chunks=PracticeSessionLog.Chunks(data.Turns);var notes=new List<string>();int success=0;
        bool Current()=>ReferenceEquals(review,data)&&ReferenceEquals(reviewLife,job);
        try{
            for(int i=0;i<chunks.Length;i++){
                if(ct.IsCancellationRequested||!Current())break;
                RenderReview(data,$"総合評価中… {i+1}/{chunks.Length} 区間",pending:true);
                try{notes.Add(await RequestReview(data.Options,chunks[i],false,data.SkipTls,ct));success++;}
                catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
                catch(Exception ex){System.Diagnostics.Debug.WriteLine("LanguageTrainer review segment: "+ex.GetType().Name);}
            }
            if(!Current())return;
            string result;
            if(notes.Count==0)result="総合評価を取得できませんでした．再取得できます．";
            else if(success!=chunks.Length)result=$"一部の区間のみ評価できました（{success}/{chunks.Length}）．\n\n"+string.Join("\n\n",notes);
            else if(notes.Count==1)result=notes[0];
            else{
                // Reduce bounded groups of notes. If synthesis fails, retain useful segment reviews.
                try{
                    RenderReview(data,"区間ごとの評価をまとめています…",pending:true);
                    var level=notes.ToArray();
                    while(level.Length>1){
                        var next=new List<string>();
                        foreach(var group in level.Chunk(4)){
                            ct.ThrowIfCancellationRequested();
                            next.Add(group.Length==1?group[0]:await RequestReview(data.Options,string.Join("\n\n",group),true,data.SkipTls,ct));
                        }
                        level=next.ToArray();
                    }
                    result=level[0];
                }catch(Exception ex){System.Diagnostics.Debug.WriteLine("LanguageTrainer review synthesis: "+ex.GetType().Name);result="全区間の評価（統合できなかったため区間別に表示）\n\n"+string.Join("\n\n",notes);}
            }
            if(Current()){RenderReview(data,result);reviewRetry.IsVisible=true;}
        }finally{if(ReferenceEquals(reviewLife,job))reviewLife=null;}
    }
}
