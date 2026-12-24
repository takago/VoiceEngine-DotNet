using VoiceEngine.Speech;

namespace VoiceEngine.ConversationShared;

// Keep the serialized property names compatible with interpreter-tts.json.
internal sealed class TtsPair
{
    public TtsPair() { }
    public TtsConfig? Ja { get; set; }
    public TtsConfig? En { get; set; }
}
