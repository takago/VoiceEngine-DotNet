using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Net.Http;
using Bitmap = Avalonia.Media.Imaging.Bitmap;
using Button = Avalonia.Controls.Button;
using Image = Avalonia.Controls.Image;
using StackPanel = Avalonia.Controls.StackPanel;
using TextBlock = Avalonia.Controls.TextBlock;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using TextWrapping = Avalonia.Media.TextWrapping;

namespace VoiceEngine.Chat;

// Image control: display state, cancellation and Android/Avalonia decoding.
// HTTP transport, URL validation and certificate trust live in ExternalMediaAccess.
internal sealed class MarkdownImage : StackPanel
{
    static readonly SemaphoreSlim Concurrent=new(2);
    readonly Uri uri;
    internal static bool AutoLoad {get;set;}
    readonly Button load;
    readonly Button trustButton;
    Uri? failedOrigin;
    bool autoAttempted, attached;
    int attachmentVersion;
    readonly TextBlock status;
    readonly Image image=new(){MaxHeight=300,MaxWidth=640,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left,IsVisible=false};
    CancellationTokenSource? pending;
    Bitmap? bitmap;
    internal MarkdownImage(Uri uri,string label)
    {
        this.uri=uri;Spacing=4;
        status=new TextBlock{Text=$"{label}（{uri.Scheme}://{uri.Authority}）",TextWrapping=TextWrapping.Wrap,FontSize=12};
        load=new Button{Content="外部画像を読み込む",HorizontalAlignment=HorizontalAlignment.Left};
        trustButton=new Button{Content="このサーバーを許可して再試行（証明書検証省略）",HorizontalAlignment=HorizontalAlignment.Stretch,IsVisible=false};
        Children.Add(status);Children.Add(load);Children.Add(trustButton);Children.Add(image);load.Click+=async(_,_)=>await Load();
        trustButton.Click+=async(_,_)=>{
            if(failedOrigin is not Uri target)return;
            try{ExternalMediaAccess.Trust(target);}catch(Exception ex){status.Text="許可の保存に失敗しました："+ex.GetType().Name;return;}
            trustButton.IsVisible=false;await Load();
        };
        AttachedToVisualTree+=async(_,_)=>{attached=true;await TryAutoLoad();};
        DetachedFromVisualTree+=(_,_)=>{
            attached=false;attachmentVersion++;autoAttempted=false;
            pending?.Cancel();image.Source=null;bitmap?.Dispose();bitmap=null;
            image.IsVisible=false;load.IsEnabled=true;load.IsVisible=true;
            trustButton.IsVisible=false;failedOrigin=null;status.Text=$"{label}（{uri.Scheme}://{uri.Authority}）";
        };
    }
    async Task TryAutoLoad()
    {
        if(!attached||!AutoLoad||autoAttempted||pending!=null||bitmap!=null)return;
        autoAttempted=true;await Load();
    }
    async Task Load()
    {
        if(!attached||pending!=null||bitmap!=null)return;
        int generation=attachmentVersion;
        bool Current()=>attached&&generation==attachmentVersion;
        var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20));pending=cts;load.IsEnabled=false;trustButton.IsVisible=false;failedOrigin=null;status.Text="画像を読み込み中…";
        try{
            var decoded=await Task.Run(async()=>{
                await Concurrent.WaitAsync(cts.Token).ConfigureAwait(false);
                try{
                    var bytes=await ExternalMediaAccess.DownloadImage(uri,cts.Token).ConfigureAwait(false);
                    using var output=new MemoryStream(bytes,false);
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
            if(cts.IsCancellationRequested||!Current()){decoded.Dispose();return;}
            bitmap=decoded;image.Source=bitmap;image.IsVisible=true;load.IsVisible=false;status.Text=$"画像（{uri.Scheme}://{uri.Authority}）";
        }catch(ExternalMediaAccess.MediaTlsException ex){
            if(!Current())return;
            failedOrigin=ex.Target;
            status.Text=$"TLS接続エラー：{ExternalMediaAccess.Origin(ex.Target)}（{ExternalMediaAccess.ErrorTypes(ex.InnerException??ex)}）．証明書検証を省略すると中間者攻撃を検出できません．信頼できる開発用サーバーに限り許可してください．";
            trustButton.IsVisible=!ExternalMediaAccess.IsTrusted(ex.Target);
        }catch(InvalidDataException ex){if(Current())status.Text=ex.Message;}
        catch(OperationCanceledException){if(Current())status.Text="画像取得が中断されたか，20秒の制限時間を超えました．";}
        catch(HttpRequestException ex){if(Current())status.Text=$"画像通信エラー：{ex.HttpRequestError}（{ExternalMediaAccess.ErrorTypes(ex)}）．HTTPSの場合は証明書・端末時刻・TLS設定を確認してください．";}
        catch(Exception ex){if(Current())status.Text=$"画像処理エラー：{ExternalMediaAccess.ErrorTypes(ex)}．";}
        finally{
            pending=null;cts.Dispose();load.IsEnabled=true;
            // A detached request may finish after the control is reattached.
            // Do not publish its result; restart auto-load for the new attachment.
            if(attached&&generation!=attachmentVersion)await TryAutoLoad();
        }
    }
}
