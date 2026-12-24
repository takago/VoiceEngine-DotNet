namespace VoiceEngine.Tester;

internal enum PreviewAction { None, Open, Close }

// A single reconciler owns automatic device opening/closing. Failures require
// explicit retry or a new visit, not a timer-driven open loop.
internal static class PreviewPolicy
{
    internal static PreviewAction Next(bool selected,bool blocked,bool active,bool preview,bool retryRequired,bool deviceChanged)
    {
        if(blocked)return PreviewAction.None;
        if(active)return preview&&(!selected||deviceChanged)?PreviewAction.Close:PreviewAction.None;
        return selected&&!retryRequired?PreviewAction.Open:PreviewAction.None;
    }
}
