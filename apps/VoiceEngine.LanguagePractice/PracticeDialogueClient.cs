using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;
using static VoiceEngine.Speech.SpeechHttp;
namespace VoiceEngine.LanguagePractice;

internal static class PracticeDialogueClient
{
    public static async Task<TranslationProtocol.Translation> RequestPractice(PracticeOptions c,IEnumerable<TranslationProtocol.Translation> turns,bool skipTls,CancellationToken ct,PracticeTrigger trigger=PracticeTrigger.Reply,int idleAttempt=0){
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(60));ct=deadline.Token;
        using var req=new HttpRequestMessage(HttpMethod.Post,c.Url){Content=JsonContent.Create(PracticeProtocol.RequestBody(c,turns,trigger,idleAttempt))};
        if(c.ApiKey.Length>0)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",c.ApiKey);
        using var res=await HttpFor(skipTls).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);if(!res.IsSuccessStatusCode&&c.ReasoningEffort!="auto"&&((int)res.StatusCode is 400 or 422))throw new DiagnosticFault($"AI HTTP {(int)res.StatusCode}．モデルのReasoning effort対応値を確認し，非対応の場合はautoを選択してください．");res.EnsureSuccessStatusCode();
        using var stream=await res.Content.ReadAsStreamAsync(ct);using var data=new MemoryStream();var buffer=new byte[8192];int n;
        while((n=await stream.ReadAsync(buffer.AsMemory(),ct))>0){if(data.Length+n>128*1024)throw new IOException("AI response too large");data.Write(buffer,0,n);}
        using var json=JsonDocument.Parse(data.ToArray());
        var raw=json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()??"";
        return PracticeProtocol.Parse(raw,c,trigger);
    }
}
