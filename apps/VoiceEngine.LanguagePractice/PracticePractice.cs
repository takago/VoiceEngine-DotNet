using Avalonia.Controls;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MotionAI.DotNet.UChat;
using Button = Avalonia.Controls.Button;
using ComboBox = Avalonia.Controls.ComboBox;
using CheckBox = Avalonia.Controls.CheckBox;

using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;
using VoiceEngine.ConversationAndroid;
using static VoiceEngine.ConversationUi.ConversationUi;
using static VoiceEngine.ConversationAndroid.ConversationSettings;
using static VoiceEngine.Speech.SpeechHttp;

namespace VoiceEngine.LanguagePractice;

public sealed partial class PracticeView
{
    readonly ComboBox practiceLanguage=new(){ItemsSource=new[]{"英語","日本語"},SelectedIndex=0};
    readonly ComboBox practiceLevel=new(){ItemsSource=new[]{"初級","標準","上級"},SelectedIndex=1};
    readonly TextBox practiceScene=new(){Text="日常会話",Watermark="旅行，買い物，研究発表など"};
    readonly CheckBox practiceFeedback=new(){Content="表現の改善案を表示（読み上げない）"};
    readonly TextBox practiceUrl=Field("https://…/v1/chat/completions"),practiceModel=Field("モデル名"),practiceKey=Field("APIキー",true);
    readonly Button copyPractice=new(),testPractice=new();
    readonly TextBlock practiceResult=ResultText();
    PracticeOptions? practiceSession;
    string visibleLanguage="en";
    readonly ConversationHistory englishPractice=new(),japanesePractice=new();
    ConversationHistory conversation=>visibleLanguage=="ja"?japanesePractice:englishPractice;
    Action? applyPracticeLayout;
    PracticeOptions ReadPractice()=>new(){Language=practiceLanguage.SelectedIndex==1?"ja":"en",Level=TranslationProtocol.NormalizeLevel(practiceLevel.SelectedIndex),Scene=practiceScene.Text?.Trim()??"",Feedback=practiceFeedback.IsChecked==true,Url=practiceUrl.Text?.Trim()??"",Model=practiceModel.Text?.Trim()??"",ApiKey=practiceKey.Text??""};
    void LoadPractice(){try{var path=PrivatePath("practice-options.json");if(!File.Exists(path))return;if(JsonSerializer.Deserialize<PracticeOptions>(File.ReadAllText(path),JsonOptions) is not {} c)return;practiceLanguage.SelectedIndex=c.Language=="ja"?1:0;practiceLevel.SelectedIndex=TranslationProtocol.NormalizeLevel(c.Level);practiceScene.Text=c.Scene;practiceFeedback.IsChecked=c.Feedback;practiceUrl.Text=c.Url;practiceModel.Text=c.Model;practiceKey.Text=c.ApiKey;}catch{saved.Text="会話練習の設定を読み込めませんでした．";}}
    void ShowPractice(PracticeOptions options){var next=options.Language;if(next!=visibleLanguage){visibleLanguage=next;jpCards.Clear();enCards.Clear();jpHistory.Children.Clear();enHistory.Children.Clear();RefreshHistory(true);}applyPracticeLayout?.Invoke();}
    Control PracticeSettings(){
        TextButton(copyPractice,"リアルタイム通信の接続先を使用");TextButton(testPractice,"対話試験");
        copyPractice.Click+=(_,_)=>{try{var u=new Uri(url.Text??"");if(u.Scheme!="wss"||!u.AbsolutePath.EndsWith("/realtime",StringComparison.Ordinal))throw new FormatException();practiceUrl.Text=new UriBuilder(u){Scheme="https",Path=u.AbsolutePath[..^8]+"chat/completions",Query="",Fragment=""}.Uri.AbsoluteUri;practiceKey.Text=key.Text;practiceResult.Text="会話生成用のモデル名を指定してください．";}catch{practiceResult.Text="リアルタイム通信のURL（WSS）を確認してください．";}};
        testPractice.Click+=async(_,_)=>await RunInline(practiceResult,"AI対話",async ct=>{var c=ReadPractice();c.Validate();var turn=new TranslationProtocol.Translation("en","ja","Hello!","こんにちは！"){IsLearner=true};var reply=await RequestPractice(c,new[]{turn},skipHttpTls.IsChecked==true,ct);return reply.SourceText+"\n"+reply.Text;});
        return Section("会話練習","練習言語と相手の役割を設定します．会話生成用のモデルはリアルタイム通信とは別に設定してください．",LabeledField("練習する言語",practiceLanguage),LabeledField("言語レベル",practiceLevel),LabeledField("会話場面・相手の役割",practiceScene),practiceFeedback,copyPractice,LabeledField("URL（HTTPS）",practiceUrl),LabeledField("モデル名",practiceModel),LabeledField("APIキー",practiceKey),testPractice,ResultBox(practiceResult));
    }
    void PracticeEditable(bool idle){practiceLanguage.IsEnabled=practiceLevel.IsEnabled=practiceScene.IsEnabled=practiceFeedback.IsEnabled=practiceUrl.IsEnabled=practiceModel.IsEnabled=practiceKey.IsEnabled=copyPractice.IsEnabled=testPractice.IsEnabled=idle;}
    static async Task<TranslationProtocol.Translation> RequestPractice(PracticeOptions c,IEnumerable<TranslationProtocol.Translation> turns,bool skipTls,CancellationToken ct){
        using var req=new HttpRequestMessage(HttpMethod.Post,c.Url){Content=JsonContent.Create(new{model=c.Model,messages=PracticeProtocol.Messages(c,turns),stream=false})};
        if(c.ApiKey.Length>0)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",c.ApiKey);
        using var res=await HttpFor(skipTls).SendAsync(req,ct);res.EnsureSuccessStatusCode();
        using var stream=await res.Content.ReadAsStreamAsync(ct);using var data=new MemoryStream();var buffer=new byte[8192];int n;
        while((n=await stream.ReadAsync(buffer.AsMemory(),ct))>0){if(data.Length+n>128*1024)throw new IOException("AI response too large");data.Write(buffer,0,n);}
        using var json=JsonDocument.Parse(data.ToArray());
        var raw=json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()??"";
        return PracticeProtocol.Parse(raw,c);
    }
    async Task PracticeTurn(UChatEngine e,TranslationProtocol.Translation learner,PracticeOptions options){
        var token=lifetime!.Token;var input=captureBuffer;speaking=true;e.MicMuted=true;input?.SetPlaying(true,discardPending:true);notice="";
        try{
            conversation.Append(learner with{IsLearner=true});RefreshHistory(true);
            status.Text="AI応答中…";statusJp.Text="AI応答中";statusEn.Text="AI responding";
            var turns=conversation.GetCards(HistoryMode.Individual).SelectMany(c=>c.Turns).ToArray();
            var reply=await RequestPractice(options,turns,sessionSkipHttpTls,token);token.ThrowIfCancellationRequested();if(!ReferenceEquals(engine,e))return;
            conversation.Append(reply);RefreshHistory(true);
            await PlayTurn(e,reply.SourceLanguage,new[]{reply.SourceText});
        }catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception ex){if(ReferenceEquals(engine,e)){notice="AI対話失敗: "+Explain(ex);diagnostics.Text=notice;}}
        finally{input?.SetPlaying(false);if(ReferenceEquals(engine,e)){ReleaseAutomaticMute(e);speaking=false;}}
    }
}
