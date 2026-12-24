namespace VoiceEngine.Chat;

public sealed partial class ChatView
{
    // External audio launch; stops the realtime session before handing off.
    async Task<string> OpenAudioLink(Uri target)
    {
        if(busy)return "接続処理中です．完了後に再試行してください．";
        if(!ExternalMediaAccess.Allowed(target))return "許可されていない音声URLです．";
        try{
            if(engine!=null)await Stop();
            var activity=MainActivity.Current;
            if(activity==null)return "Androidの画面を取得できませんでした．";
            using var intent=new global::Android.Content.Intent(global::Android.Content.Intent.ActionView,global::Android.Net.Uri.Parse(target.AbsoluteUri));
            activity.StartActivity(intent);
            return "外部ブラウザ・プレーヤーを開きました．";
        }catch(Exception ex){return "音声リンクを開けませんでした："+ex.GetType().Name;}
    }
}
