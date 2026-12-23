namespace VoiceEngine.Tester;

internal enum SessionKind { None, Conversation, Preview, Mic, Speaker, Setup }

// Derived permissions; no mutable copy of the window's state.
internal readonly record struct SessionAccess(SessionKind Kind, bool PreviewReady, bool Working,
    bool VolumeWriting, bool TestWaiting, bool Closing, bool PendingProfile, bool DeviceChanged)
{
    bool Available => !Working && !Closing && !PendingProfile;
    bool IdleDevice => Kind == SessionKind.None || PreviewReady;
    internal bool Exclusive => Available && !VolumeWriting && !TestWaiting;
    internal bool Idle => Exclusive && Kind == SessionKind.None;
    internal bool SwitchDevice => Idle || (Exclusive && PreviewReady && !DeviceChanged);
    // Tests may wait for one in-flight volume write; the write itself must be allowed to finish.
    internal bool Test => Available && !TestWaiting && !DeviceChanged && IdleDevice;
    internal bool Volume => Available && !DeviceChanged && IdleDevice;
}

internal enum LocalTestAction { Wait, Play, Finish }

// UI policy only: the underlying diagnostic owns all recording/playback timing.
internal static class LocalTestFlow
{
    internal static LocalTestAction Next(SessionKind kind,string phase,bool playbackPending)
    {
        if(kind is not (SessionKind.Mic or SessionKind.Speaker))return LocalTestAction.Wait;
        if(phase=="Failed")return LocalTestAction.Finish;
        if(phase!="Done")return LocalTestAction.Wait;
        return kind==SessionKind.Mic&&playbackPending?LocalTestAction.Play:LocalTestAction.Finish;
    }
    internal static bool FinishSetup(bool busy,bool canRetry)=>!busy&&!canRetry;
}
