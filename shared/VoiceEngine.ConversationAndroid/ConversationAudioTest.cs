using VoiceEngine.Speech;
using System.Diagnostics;
using static VoiceEngine.Speech.TtsClient;

namespace VoiceEngine.ConversationAndroid;

internal static class ConversationAudioTest
{
    internal static async Task<string> TestTts(TtsConfig c,string text,bool skipTls,bool normalize,Action<string> report,CancellationToken token)
    {
        report("音声合成を要求中…");
        using var audio=new MemoryStream();
        var info=await SynthesizeTo(c,text,skipTls,normalize,chunk=>{audio.Write(chunk);return Task.CompletedTask;},token);
        var pcm=audio.ToArray();
        report(info+"\n受信完了．スピーカーで試聴中…");
        // Use a temporary WAV and native playback so this test needs neither Realtime nor a microphone.
        var path=System.IO.Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath,"interpreter-test-"+Guid.NewGuid().ToString("N")+".wav");
        try{await File.WriteAllBytesAsync(path,PcmWave.PcmToWav(pcm,24000),token);using var player=new global::Android.Media.MediaPlayer();player.SetDataSource(path);await Task.Run(player.Prepare,token);token.ThrowIfCancellationRequested();player.Start();var sw=Stopwatch.StartNew();do{await Task.Delay(80,token);if(sw.Elapsed.TotalSeconds>pcm.Length/48000.0+8)throw new DiagnosticFault("Android試聴の再生タイムアウト");}while(player.IsPlaying);}
        finally{try{File.Delete(path);}catch{}}
        return info+"\n試聴再生終了．実際に音が聞こえたか確認してください．";
    }
}
