using System.Net.Http;

namespace VoiceEngine.Chat;

// Transport and trust policy, independent of Avalonia/Android. No shared session credentials.
internal static class ExternalMediaAccess
{
    const int MaxBytes=5*1024*1024;
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false}){Timeout=TimeSpan.FromSeconds(20)};
    internal static bool AllowHttp {get;set;}=true;
    static readonly object TrustLock=new();
    static readonly HashSet<string> TrustedOrigins=new(StringComparer.OrdinalIgnoreCase);
    static string? trustPath;
    internal static string Origin(Uri uri)=>uri.GetLeftPart(UriPartial.Authority);
    internal static string TrustSummary(){lock(TrustLock)return TrustedOrigins.Count==0?"証明書検証の省略：なし": "証明書検証の省略：\n"+string.Join("\n",TrustedOrigins.OrderBy(x=>x));}
    internal static bool IsTrusted(Uri uri){lock(TrustLock)return uri.Scheme==Uri.UriSchemeHttps&&TrustedOrigins.Contains(Origin(uri));}
    internal static void InitializeTrust(string? path,Uri? legacy)
    {
        lock(TrustLock){
            trustPath=path;TrustedOrigins.Clear();
            if(path!=null&&System.IO.File.Exists(path)){
                foreach(var line in System.IO.File.ReadLines(path).Take(256))if(ParseBase(line) is Uri u&&u.Scheme==Uri.UriSchemeHttps)TrustedOrigins.Add(Origin(u));
            }else if(legacy?.Scheme==Uri.UriSchemeHttps){TrustedOrigins.Add(Origin(legacy));SaveTrust();}
        }
    }
    static void SaveTrust(){if(trustPath!=null){var temp=trustPath+".tmp";System.IO.File.WriteAllLines(temp,TrustedOrigins.OrderBy(x=>x));System.IO.File.Move(temp,trustPath,true);}}
    internal static void ClearTrust(){lock(TrustLock){TrustedOrigins.Clear();SaveTrust();}}
    internal static void Trust(Uri uri){lock(TrustLock){if(uri.Scheme!=Uri.UriSchemeHttps)return;if(TrustedOrigins.Count>=256&&!TrustedOrigins.Contains(Origin(uri)))throw new InvalidOperationException("許可リストが上限に達しました．設定から消去してください．");var added=TrustedOrigins.Add(Origin(uri));try{SaveTrust();}catch{if(added)TrustedOrigins.Remove(Origin(uri));throw;}}}
    internal sealed class MediaTlsException(Uri target,Exception cause):Exception("TLS handshake failed",cause){internal Uri Target{get;}=target;}
    static bool IsTlsFailure(Exception ex)
    {
        if(ex is HttpRequestException request&&request.HttpRequestError==HttpRequestError.SecureConnectionError)return true;
        for(Exception? e=ex;e!=null;e=e.InnerException)if(e is System.Security.Authentication.AuthenticationException||e.GetType().Name.Contains("SSLHandshakeException",StringComparison.OrdinalIgnoreCase)||e.GetType().Name.Contains("CertificateException",StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    internal static Uri? ParseBase(string? value)=>
        Uri.TryCreate(value?.Trim(),UriKind.Absolute,out var parsed)&&
        (parsed.Scheme==Uri.UriSchemeHttps||parsed.Scheme==Uri.UriSchemeHttp)&&
        parsed.Host.Length>0&&string.IsNullOrEmpty(parsed.UserInfo)&&string.IsNullOrEmpty(parsed.Fragment)&&string.IsNullOrEmpty(parsed.Query)?parsed:null;
    internal static bool Allowed(Uri value)=>value.IsAbsoluteUri&&value.Host.Length>0&&string.IsNullOrEmpty(value.UserInfo)&&
        (value.Scheme==Uri.UriSchemeHttps||(value.Scheme==Uri.UriSchemeHttp&&AllowHttp));
    internal static Uri? Resolve(string? value,Uri? trusted)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        value=value.Trim();
        // Absolute paths and protocol-relative paths must be resolved with the article/base URL.
        Uri result;
        if(Uri.TryCreate(value,UriKind.Absolute,out var absolute)&&(absolute.Scheme is "http" or "https"))result=absolute;
        else if(trusted!=null&&Uri.TryCreate(trusted,value,out var relative))result=relative;
        else if(value.StartsWith("//",StringComparison.Ordinal)&&Uri.TryCreate("https:"+value,UriKind.Absolute,out var network))result=network;
        else return null;
        return Allowed(result)?result:null;
    }
    // A fresh, unauthenticated request for each hop. HTTP is controlled by the user setting.
    sealed class MediaResponse(HttpResponseMessage response,HttpClient? client):IDisposable
    {
        internal HttpResponseMessage Response{get;}=response;
        public void Dispose(){Response.Dispose();client?.Dispose();}
    }
    static async Task<MediaResponse> Fetch(Uri original,CancellationToken token)
    {
        if(!Allowed(original))throw new InvalidDataException("画像URLが許可されていません．");
        var current=original;
        for(int hop=0;;hop++){
            using var request=new HttpRequestMessage(HttpMethod.Get,current);
            request.Headers.UserAgent.ParseAdd("VoiceEngineChat/0.2");
            request.Headers.Accept.ParseAdd("image/png, image/jpeg, image/webp, image/gif, application/octet-stream;q=0.5");
            // Check the actual target at every hop, including redirects.
            var relaxed=CreateRelaxedClient(current,IsTrusted(current));
            HttpResponseMessage response;
            try{response=await (relaxed??Client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);}
            catch(Exception ex) when(current.Scheme==Uri.UriSchemeHttps&&IsTlsFailure(ex)){relaxed?.Dispose();throw new MediaTlsException(current,ex);}
            catch{relaxed?.Dispose();throw;}
            int code=(int)response.StatusCode;
            if(code is 301 or 302 or 303 or 307 or 308){
                using(relaxed)using(response){
                    var location=response.Headers.Location;
                    if(hop>=5)throw new InvalidDataException("リダイレクト回数の上限（5回）を超えました．");
                    if(location==null||!Uri.TryCreate(current,location.OriginalString,out var next)||!Allowed(next)||(current.Scheme==Uri.UriSchemeHttps&&next.Scheme!=Uri.UriSchemeHttps))
                        throw new InvalidDataException($"HTTP {code}：許可されていないリダイレクト先です．");
                    current=next;
                }
                continue;
            }
            if(!response.IsSuccessStatusCode){
                response.Dispose();relaxed?.Dispose();
                throw new InvalidDataException($"HTTP {code}："+(code switch{
                    401=>"認証が必要です．",403=>"アクセスが拒否されました．",404=>"画像が見つかりません．",
                    429=>"アクセス回数制限です．",407=>"プロキシ認証が必要です．",_=>"画像サーバーがエラーを返しました．"}));
            }
            return new MediaResponse(response,relaxed);
        }
    }
    // A separate handler per load, scoped to the user-selected HTTPS origin.
    // Do not accept missing certificates, send credentials, or disable checks globally.
    static HttpClient? CreateRelaxedClient(Uri? origin,bool enabled)
    {
        if(!enabled||origin==null||origin.Scheme!=Uri.UriSchemeHttps)return null;
        var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false};
        handler.ServerCertificateCustomValidationCallback=(request,certificate,chain,errors)=>
            errors==System.Net.Security.SslPolicyErrors.None ||
            (certificate!=null&&request.RequestUri is Uri target&&string.Equals(Origin(target),Origin(origin),StringComparison.OrdinalIgnoreCase)&&
             (errors&System.Net.Security.SslPolicyErrors.RemoteCertificateNotAvailable)==0);
        return new HttpClient(handler){Timeout=TimeSpan.FromSeconds(20)};
    }
    internal static string ErrorTypes(Exception error)
    {
        var names=new List<string>();
        for(Exception? e=error;e!=null&&names.Count<5;e=e.InnerException)names.Add(e.GetType().Name);
        return string.Join(" → ",names);
    }
    static bool SupportedSignature(byte[] data)=>
        (data.Length>=8&&data[0]==0x89&&data[1]==0x50&&data[2]==0x4e&&data[3]==0x47&&data[4]==0x0d&&data[5]==0x0a&&data[6]==0x1a&&data[7]==0x0a)||
        (data.Length>=3&&data[0]==0xff&&data[1]==0xd8&&data[2]==0xff)||
        (data.Length>=6&&data[0]==0x47&&data[1]==0x49&&data[2]==0x46&&data[3]==0x38&&(data[4]==0x37||data[4]==0x39)&&data[5]==0x61)||
        (data.Length>=12&&data[0]==0x52&&data[1]==0x49&&data[2]==0x46&&data[3]==0x46&&data[8]==0x57&&data[9]==0x45&&data[10]==0x42&&data[11]==0x50);
    internal static async Task<byte[]> DownloadImage(Uri uri,CancellationToken token)
    {
        using var fetched=await Fetch(uri,token).ConfigureAwait(false);
        var response=fetched.Response;
        var type=response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
        if(type is not (null or "image/png" or "image/jpeg" or "image/webp" or "image/gif" or "application/octet-stream"))
            throw new InvalidDataException($"画像形式が対象外です：{type??"不明"}（SVGは未対応）．");
        if(response.Content.Headers.ContentLength>MaxBytes)throw new InvalidDataException("画像が5 MiBを超えています．");
        using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output=new MemoryStream();var buffer=new byte[16384];int n;
        while((n=await input.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false))>0){if(output.Length+n>MaxBytes)throw new InvalidDataException("画像が5 MiBを超えています．");output.Write(buffer,0,n);}
        var bytes=output.ToArray();
        if(!SupportedSignature(bytes))throw new InvalidDataException("PNG・JPEG・WebP・GIFの画像データではありません．");
        return bytes;
    }
}
