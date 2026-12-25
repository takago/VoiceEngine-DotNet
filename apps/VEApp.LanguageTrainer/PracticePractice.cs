using Avalonia.Controls;
using System.Text.Json;
using VoiceEngine.Core.Realtime;
using Button = Avalonia.Controls.Button;
using ComboBox = Avalonia.Controls.ComboBox;
using CheckBox = Avalonia.Controls.CheckBox;

using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;
using VoiceEngine.ConversationAndroid;
using static VoiceEngine.ConversationUi.ConversationUi;
using static VoiceEngine.ConversationAndroid.ConversationSettings;
using static VoiceEngine.LanguagePractice.PracticeDialogueClient;
using static VoiceEngine.Speech.SpeechHttp;

namespace VoiceEngine.LanguagePractice;

public sealed partial class PracticeView
{
    readonly ComboBox practiceLanguage=new(){ItemsSource=new[]{"英語","日本語"},SelectedIndex=0};
    readonly ComboBox practiceLevel=new(){ItemsSource=new[]{"初級","標準","上級"},SelectedIndex=1};
    readonly TextBox practiceScene=new(){Text="日常会話",Watermark="旅行，買い物，研究発表など"};
    readonly TextBox practiceRole=new(){Text="親しみやすい会話相手",Watermark="友人，先生，店員など"};
    readonly ComboBox practiceDisplay=new(){ItemsSource=new[]{"通常表示","原文のみ","文字なし（リスニング）"},SelectedIndex=0};
    readonly ComboBox practiceEffort=new(){ItemsSource=new[]{"auto","none","low","medium","high"},SelectedIndex=0};
    readonly CheckBox practiceOpening=new(){Content="AIから会話を開始する",IsChecked=true},practiceIdle=new(){Content="無言時にAIから話しかける",IsChecked=true};
    readonly ComboBox practiceWait=new(){ItemsSource=Enumerable.Range(1,12).Select(i=>i*5).ToArray(),SelectedIndex=2};
    readonly TextBox practiceUrl=Field("https://…/v1/chat/completions"),practiceModel=Field("モデル名"),practiceKey=Field("APIキー",true);
    readonly Button copyPractice=new(),testPractice=new();
    readonly TextBlock practiceResult=ResultText();
    PracticeOptions? practiceSession;
    string visibleLanguage="en";
    readonly ConversationHistory englishPractice=new(),japanesePractice=new();
    ConversationHistory conversation=>visibleLanguage=="ja"?japanesePractice:englishPractice;
    Action? applyPracticeLayout;
    PracticeOptions ReadPractice()=>new(){Language=practiceLanguage.SelectedIndex==1?"ja":"en",Level=TranslationProtocol.NormalizeLevel(practiceLevel.SelectedIndex),Scene=practiceScene.Text?.Trim()??"",PartnerRole=practiceRole.Text?.Trim()??"",DisplayMode=Math.Clamp(practiceDisplay.SelectedIndex,0,2),Url=practiceUrl.Text?.Trim()??"",Model=practiceModel.Text?.Trim()??"",ApiKey=practiceKey.Text??"",ReasoningEffort=PracticeOptions.NormalizeEffort(practiceEffort.SelectedItem as string),AiStartsConversation=practiceOpening.IsChecked==true,IdlePromptEnabled=practiceIdle.IsChecked==true,IdlePromptSeconds=practiceWait.SelectedItem is int seconds?seconds:15};
    void LoadPractice(){try{var path=PrivatePath("practice-options.json");if(!File.Exists(path))return;if(JsonSerializer.Deserialize<PracticeOptions>(File.ReadAllText(path),JsonOptions) is not {} c)return;practiceLanguage.SelectedIndex=c.Language=="ja"?1:0;practiceLevel.SelectedIndex=TranslationProtocol.NormalizeLevel(c.Level);practiceScene.Text=c.Scene;practiceRole.Text=c.PartnerRole;practiceDisplay.SelectedIndex=Math.Clamp(c.DisplayMode,0,2);practiceUrl.Text=c.Url;practiceModel.Text=c.Model;practiceKey.Text=c.ApiKey;practiceEffort.SelectedItem=PracticeOptions.NormalizeEffort(c.ReasoningEffort);practiceOpening.IsChecked=c.AiStartsConversation;practiceIdle.IsChecked=c.IdlePromptEnabled;practiceWait.SelectedIndex=Math.Clamp((c.IdlePromptSeconds+2)/5-1,0,11);}catch{saved.Text="会話練習の設定を読み込めませんでした．";}}
    void ShowPractice(PracticeOptions options){var next=options.Language;if(next!=visibleLanguage){visibleLanguage=next;jpCards.Clear();enCards.Clear();jpHistory.Children.Clear();enHistory.Children.Clear();RefreshHistory(true);}applyPracticeLayout?.Invoke();}
    Control PracticeSettings(){
        TextButton(copyPractice,"リアルタイム通信の接続先を使用");TextButton(testPractice,"対話試験");
        copyPractice.Click+=(_,_)=>{try{var u=new Uri(url.Text??"");if(u.Scheme!="wss"||!u.AbsolutePath.EndsWith("/realtime",StringComparison.Ordinal))throw new FormatException();practiceUrl.Text=new UriBuilder(u){Scheme="https",Path=u.AbsolutePath[..^8]+"chat/completions",Query="",Fragment=""}.Uri.AbsoluteUri;practiceKey.Text=key.Text;practiceResult.Text="会話生成用のモデル名を指定してください．";}catch{practiceResult.Text="リアルタイム通信のURL（WSS）を確認してください．";}};
        testPractice.Click+=async(_,_)=>await RunInline(practiceResult,"AI対話",async ct=>{var c=ReadPractice();c.Validate();var turn=(c.Language=="en"?new TranslationProtocol.Translation("en","ja","Hello!","こんにちは！"):new TranslationProtocol.Translation("ja","en","こんにちは！","Hello!")) with {IsLearner=true};var reply=await RequestPractice(c,new[]{turn},skipHttpTls.IsChecked==true,ct);return reply.SourceText+"\n"+await RequestAuxiliary(c,reply,false,skipHttpTls.IsChecked==true,ct);});
        return Section("会話用LLM","会話生成用のモデルはリアルタイム通信とは別に設定してください．",practiceOpening,practiceIdle,LabeledField("回答待ち時間（秒）",practiceWait),copyPractice,LabeledField("URL（HTTPS）",practiceUrl),LabeledField("モデル名",practiceModel),LabeledField("Reasoning effort（auto＝モデル既定）",practiceEffort),LabeledField("APIキー",practiceKey),testPractice,ResultBox(practiceResult));
    }
    void PracticeEditable(bool idle){practiceOpening.IsEnabled=practiceIdle.IsEnabled=practiceWait.IsEnabled=practiceEffort.IsEnabled=practiceLanguage.IsEnabled=practiceLevel.IsEnabled=practiceScene.IsEnabled=practiceRole.IsEnabled=practiceDisplay.IsEnabled=practiceUrl.IsEnabled=practiceModel.IsEnabled=practiceKey.IsEnabled=copyPractice.IsEnabled=testPractice.IsEnabled=idle;}
    async Task PracticeTurn(RealtimeEngine e,TranslationProtocol.Translation learner,PracticeOptions options){
        CancelProactive();CancelEnrichment();conversationController.LearnerTurn(Now);var token=lifetime!.Token;var input=captureBuffer;speaking=true;e.MicMuted=true;input?.SetPlaying(true,discardPending:true);notice="";
        try{
            var learnerId=TrackTurn(learner with{IsLearner=true});RefreshHistory(true);
            status.Text="AI応答中…";
            var turns=conversation.GetCards(HistoryMode.Individual).SelectMany(c=>c.Turns).ToArray();
            var reply=await RequestPractice(options,turns,sessionSkipHttpTls,token);token.ThrowIfCancellationRequested();if(!ReferenceEquals(engine,e))return;
            var replyId=TrackTurn(reply);RefreshHistory(true);
            var playback=PlayTurn(e,reply.SourceLanguage,new[]{reply.SourceText});
            BeginEnrichment(e,options,replyId,reply,learnerId,learner);
            await playback;
        }catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception ex){if(ReferenceEquals(engine,e)){notice="AI対話失敗: "+Explain(ex);diagnostics.Text=notice;conversationController.Suppress(Now);}}
        finally{input?.SetPlaying(false);if(ReferenceEquals(engine,e)){ReleaseAutomaticMute(e);speaking=false;conversationController.ResetWait(Now);}}
    }
}
