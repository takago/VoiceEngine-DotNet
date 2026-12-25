namespace VoiceEngine.Core.Audio;

internal static class AudioProcessingDefaults
{
    public const int MinTaps=128,MaxTaps=4096,MinDelayMs=20,MaxDelayMs=500;
    public const int MaxLookaheadMs=1000,ApplicationLookaheadMs=200;
    public const float DirectVadSensitivity=.70f,ApplicationVadSensitivity=.50f;
    public static bool ValidLookahead(int ms)=>ms>=0&&ms<=MaxLookaheadMs&&ms%10==0;
    public static bool ValidSensitivity(float value)=>value>=0&&value<=1;
    public static bool ValidTaps(int taps)=>taps>=MinTaps&&taps<=MaxTaps;
    public static bool ValidDelay(int ms)=>ms>=MinDelayMs&&ms<=MaxDelayMs;
}
