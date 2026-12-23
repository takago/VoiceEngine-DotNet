using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Net.Http;
using Bitmap = Avalonia.Media.Imaging.Bitmap;
using Button = Avalonia.Controls.Button;
using Image = Avalonia.Controls.Image;
using StackPanel = Avalonia.Controls.StackPanel;
using TextBlock = Avalonia.Controls.TextBlock;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using TextWrapping = Avalonia.Media.TextWrapping;

namespace VoiceEngine.Chat;

// Separate media client. Never share the Realtime client's credentials,
// use cookies, fetch file/data URIs, or execute remote HTML. Redirects are
// followed manually; TLS exceptions are scoped to explicitly approved origins.
internal sealed class MarkdownImage : StackPanel
{
    const int MaxBytes=5*1024*1024;
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false}){Timeout=TimeSpan.FromSeconds(20)};
    static readonly SemaphoreSlim Concurrent=new(2);
    readonly Uri uri;
    internal static bool AllowHttp {get;set;}=true;
    internal static bool AutoLoad {get;set;}
    static readonly object TrustLock=new();
    static readonly HashSet<string> TrustedOrigins=new(StringComparer.OrdinalIgnoreCase);
    static string? trustPath;
    static string Origin(Uri uri)=>uri.GetLeftPart(UriPartial.Authority);
    internal static string TrustSummary(){lock(TrustLock)return TrustedOrigins.Count==0?"証明書検証の省略：なし": "証明書検証の省略：\n"+string.Join("\n",TrustedOrigins.OrderBy(x=>x));}
    static bool IsTrusted(Uri uri){lock(TrustLock)return uri.Scheme==Uri.UriSchemeHttps&&TrustedOrigins.Contains(Origin(uri));}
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
    static void Trust(Uri uri){lock(TrustLock){if(uri.Scheme!=Uri.UriSchemeHttps)return;if(TrustedOrigins.Count>=256&&!TrustedOrigins.Contains(Origin(uri)))throw new InvalidOperationException("許可リストが上限に達しました．設定から消去してください．");var added=TrustedOrigins.Add(Origin(uri));try{SaveTrust();}catch{if(added)TrustedOrigins.Remove(Origin(uri));throw;}}}
    sealed class MediaTlsException(Uri target,Exception cause):Exception("TLS handshake failed",cause){internal Uri Target{get;}=target;}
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
    readonly Button load;
    readonly Button trustButton;
    Uri? failedOrigin;
    bool autoAttempted;
    readonly TextBlock status;
    readonly Image image=new(){MaxHeight=300,MaxWidth=640,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left,IsVisible=false};
    CancellationTokenSource? pending;
    Bitmap? bitmap;
    internal static Uri? SafeHttps(string? value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.Scheme==Uri.UriSchemeHttps&&uri.Host.Length>0&&string.IsNullOrEmpty(uri.UserInfo)?uri:null;
    internal MarkdownImage(Uri uri,string label)
    {
        this.uri=uri;Spacing=4;
        status=new TextBlock{Text=$"{label}（{uri.Scheme}://{uri.Authority}）",TextWrapping=TextWrapping.Wrap,FontSize=12};
        load=new Button{Content="外部画像を読み込む",HorizontalAlignment=HorizontalAlignment.Left};
        trustButton=new Button{Content="このサーバーを許可して再試行（証明書検証省略）",HorizontalAlignment=HorizontalAlignment.Stretch,IsVisible=false};
        Children.Add(status);Children.Add(load);Children.Add(trustButton);Children.Add(image);load.Click+=async(_,_)=>await Load();
        trustButton.Click+=async(_,_)=>{
            if(failedOrigin is not Uri target)return;
            try{Trust(target);}catch(Exception ex){status.Text="許可の保存に失敗しました："+ex.GetType().Name;return;}
            trustButton.IsVisible=false;await Load();
        };
        AttachedToVisualTree+=async(_,_)=>{if(AutoLoad&&!autoAttempted){autoAttempted=true;await Load();}};
        DetachedFromVisualTree+=(_,_)=>{pending?.Cancel();image.Source=null;bitmap?.Dispose();bitmap=null;image.IsVisible=false;load.IsEnabled=true;load.IsVisible=true;};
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
    static string ErrorTypes(Exception error)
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
    async Task Load()
    {
        if(pending!=null||bitmap!=null)return;
        var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20));pending=cts;load.IsEnabled=false;trustButton.IsVisible=false;failedOrigin=null;status.Text="画像を読み込み中…";
        try{
            var decoded=await Task.Run(async()=>{
                await Concurrent.WaitAsync(cts.Token).ConfigureAwait(false);
                try{
                    using var fetched=await Fetch(uri,cts.Token).ConfigureAwait(false);
                    var response=fetched.Response;
                    var type=response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
                    if(type is not (null or "image/png" or "image/jpeg" or "image/webp" or "image/gif" or "application/octet-stream"))
                        throw new InvalidDataException($"画像形式が対象外です：{type??"不明"}（SVGは未対応）．");
                    if(response.Content.Headers.ContentLength>MaxBytes)throw new InvalidDataException("画像が5 MiBを超えています．");
                    using var input=await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
                    using var output=new MemoryStream();var buffer=new byte[16384];int n;
                    while((n=await input.ReadAsync(buffer.AsMemory(),cts.Token).ConfigureAwait(false))>0){if(output.Length+n>MaxBytes)throw new InvalidDataException("画像が5 MiBを超えています．");output.Write(buffer,0,n);}
                    var bytes=output.ToArray();
                    if(!SupportedSignature(bytes))throw new InvalidDataException("PNG・JPEG・WebP・GIFの画像データではありません．");
                    using var bounds=new global::Android.Graphics.BitmapFactory.Options{InJustDecodeBounds=true};
                    global::Android.Graphics.BitmapFactory.DecodeByteArray(bytes,0,bytes.Length,bounds)?.Dispose();
                    if(bounds.OutWidth<=0||bounds.OutHeight<=0)throw new InvalidDataException("Androidで画像の寸法を取得できませんでした．");
                    if(bounds.OutWidth>4096||bounds.OutHeight>4096||(long)bounds.OutWidth*bounds.OutHeight>12000000)throw new InvalidDataException("画像の寸法制限（4096px/辺・1200万画素）を超えています．");
                    cts.Token.ThrowIfCancellationRequested();
                    output.Position=0;
                    try{return Bitmap.DecodeToWidth(output,Math.Min(bounds.OutWidth,640));}
                    catch(Exception ex) when(ex is not OperationCanceledException){throw new InvalidDataException("Avaloniaの画像デコードに失敗しました．",ex);}
                }finally{Concurrent.Release();}
            });
            if(cts.IsCancellationRequested){decoded.Dispose();return;}
            bitmap=decoded;image.Source=bitmap;image.IsVisible=true;load.IsVisible=false;status.Text=$"画像（{uri.Scheme}://{uri.Authority}）";
        }catch(MediaTlsException ex){
            failedOrigin=ex.Target;
            status.Text=$"TLS接続エラー：{Origin(ex.Target)}（{ErrorTypes(ex.InnerException??ex)}）．証明書検証を省略すると中間者攻撃を検出できません．信頼できる開発用サーバーに限り許可してください．";
            trustButton.IsVisible=!IsTrusted(ex.Target);
        }catch(InvalidDataException ex){status.Text=ex.Message;}
        catch(OperationCanceledException){status.Text="画像取得が中断されたか，20秒の制限時間を超えました．";}
        catch(HttpRequestException ex){status.Text=$"画像通信エラー：{ex.HttpRequestError}（{ErrorTypes(ex)}）．HTTPSの場合は証明書・端末時刻・TLS設定を確認してください．";}
        catch(Exception ex){status.Text=$"画像処理エラー：{ErrorTypes(ex)}．";}
        finally{pending=null;cts.Dispose();load.IsEnabled=true;}
    }
}
