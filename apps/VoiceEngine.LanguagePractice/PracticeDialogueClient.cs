using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;
using static VoiceEngine.Speech.SpeechHttp;
namespace VoiceEngine.LanguagePractice;

internal static class PracticeDialogueClient
{
    public static async Task<TranslationProtocol.Translation> RequestPractice(PracticeOptions c,IEnumerable<TranslationProtocol.Translation> turns,bool skipTls,CancellationToken ct,PracticeTrigger trigger=PracticeTrigger.Reply,int idleAttempt=0)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));ct=deadline.Token;
        var history=turns.ToArray();
        for(int attempt=0;attempt<2;attempt++){
            var raw=await RequestText(c,PracticeProtocol.RequestBody(c,history,trigger,idleAttempt,attempt!=0),skipTls,ct,true);
            try{ct.ThrowIfCancellationRequested();return PracticeProtocol.Reply(raw,c);}
            catch(FormatException){if(attempt==1)throw new DiagnosticFault("AI会話文がプレーンテキストではありません（再試行済み）．");}
        }
        throw new InvalidOperationException("Unreachable AI request state");
    }
    public static async Task<string> RequestAuxiliary(PracticeOptions c,TranslationProtocol.Translation turn,bool feedback,bool skipTls,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(25));
        var raw=await RequestText(c,PracticeProtocol.AuxiliaryBody(c,turn,feedback),skipTls,deadline.Token,false);
        var text=PracticeProtocol.PlainText(raw,feedback?1000:8000);
        return text;
    }
    public static async Task<PracticeAssessment> RequestAssessment(PracticeOptions c,TranslationProtocol.Translation turn,bool skipTls,CancellationToken ct)
        =>PracticeAssessment.Parse(await RequestAuxiliary(c,turn,true,skipTls,ct));
    public static async Task<string> RequestReview(PracticeOptions c,string text,bool combine,bool skipTls,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(25));
        var raw=await RequestText(c,PracticeSessionLog.ReviewBody(c,text,combine),skipTls,deadline.Token,false);
        return PracticeProtocol.PlainText(raw,1200);
    }
    static async Task<string> RequestText(PracticeOptions c,Dictionary<string,object> body,bool skipTls,CancellationToken ct,bool dialogue)
    {
        ct.ThrowIfCancellationRequested();
        using var req=new HttpRequestMessage(HttpMethod.Post,c.Url){Content=JsonContent.Create(body)};
        if(c.ApiKey.Length>0)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",c.ApiKey);
        using var res=await HttpFor(skipTls).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!res.IsSuccessStatusCode&&dialogue&&c.ReasoningEffort!="auto"&&((int)res.StatusCode is 400 or 422))throw new DiagnosticFault($"AI HTTP {(int)res.StatusCode}．モデルのReasoning effort対応値を確認し，非対応の場合はautoを選択してください．");
        res.EnsureSuccessStatusCode();
        using var stream=await res.Content.ReadAsStreamAsync(ct);using var data=new MemoryStream();var buffer=new byte[8192];int n;
        while((n=await stream.ReadAsync(buffer.AsMemory(),ct))>0){if(data.Length+n>128*1024)throw new DiagnosticFault("AI API応答が大きすぎます．");data.Write(buffer,0,n);}
        try{using var json=JsonDocument.Parse(data.ToArray());return PracticeProtocol.ReadCompletion(json.RootElement);}
        catch(JsonException){throw new DiagnosticFault("AI API応答そのものがJSONではありません．URL・Gatewayログを確認してください．");}
        catch(FormatException ex){throw new DiagnosticFault("AI API応答: "+ex.Message);}
    }
}
