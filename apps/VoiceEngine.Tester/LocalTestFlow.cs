namespace VoiceEngine.Tester;

internal enum LocalTestAction { Wait, Play, Finish }

// UI policy only: the underlying diagnostic owns all recording/playback timing.
internal static class LocalTestFlow
{
    internal static LocalTestAction Next(string kind,string phase,bool playbackPending)
    {
        if(kind=="preview"||kind.Length==0)return LocalTestAction.Wait;
        if(phase=="Failed")return LocalTestAction.Finish;
        if(phase!="Done")return LocalTestAction.Wait;
        return kind=="Mic"&&playbackPending?LocalTestAction.Play:LocalTestAction.Finish;
    }
    internal static bool FinishSetup(bool busy,bool canRetry)=>!busy&&!canRetry;
}
