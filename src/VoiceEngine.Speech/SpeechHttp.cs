using System.Text.Json;

namespace VoiceEngine.Speech;

public sealed class DiagnosticFault(string message) : Exception(message);

public static class SpeechHttp
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect=false }) { Timeout=TimeSpan.FromSeconds(60) };
    static readonly HttpClient HttpUnverified = new(new HttpClientHandler {
        AllowAutoRedirect=false,
        ServerCertificateCustomValidationCallback=HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
    }) { Timeout=TimeSpan.FromSeconds(60) };
    public static HttpClient HttpFor(bool skip)=>skip?HttpUnverified:Http;

    static bool HasTlsError(Exception ex)
    {
        for(Exception? e=ex;e!=null;e=e.InnerException)
            if(e is System.Security.Authentication.AuthenticationException)return true;
        return false;
    }
    public static string Explain(Exception ex)=>ex switch
    {
        DiagnosticFault d=>d.Message,
        HttpRequestException h when h.StatusCode.HasValue=>"HTTP "+(int)h.StatusCode.Value+"（モデル・音声・APIキー・権限を確認）",
        HttpRequestException h when h.HttpRequestError==System.Net.Http.HttpRequestError.SecureConnectionError || HasTlsError(h)=>"TLS接続失敗（証明書・ホスト名・TLS設定を確認）",
        HttpRequestException=>"HTTP接続失敗（URL・ネットワーク・TLS証明書を確認）",
        FormatException f=>"形式または設定エラー: "+f.Message,
        JsonException=>"JSON応答の解析失敗",
        OperationCanceledException=>"通信タイムアウト",
        TimeoutException=>"応答タイムアウト",
        _=>ex.GetType().Name+"（音声デバイスまたは接続を確認）"
    };
}
