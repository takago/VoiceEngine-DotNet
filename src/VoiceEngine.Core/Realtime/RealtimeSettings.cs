using global::VoiceEngine.Core.Audio;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VoiceEngine.Core.Realtime;

public sealed class RealtimeApiParameters
{
    public string Url { get; set; } = "wss://localhost:18765/v1/realtime";
    public string Model { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string Voice { get; set; } = "";
    public string Instructions { get; set; } = "日本語で自然に短く応答してください．";
    public float VadThreshold { get; set; } = .45f;
    public int PrefixPaddingMs { get; set; } = 1000;
    public int SilenceDurationMs { get; set; } = 250;
    public string TranscriptionLanguage { get; set; } = "ja";
    public string TranscriptionModel { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore, Obsolete("No longer used; standard Realtime API only.")]
    public bool GatewayExtensions { get => false; set { } }
    [System.Text.Json.Serialization.JsonIgnore, Obsolete("Configure speech onset on the server.")]
    public int SpeechStartMs { get => 0; set { } }
    internal RealtimeApiParameters Copy() => (RealtimeApiParameters)MemberwiseClone();
}

public sealed class ClientInternalParameters
{
    public bool AecAutoTune { get; set; } = true;
    public bool AecRecordWav { get; set; }
    public bool AecHoldAdaptationOnDoubleTalk { get; set; } = true;
    public bool AecNearEndVadEnabled { get; set; } = true;
    public float AecNearEndVadSensitivity { get; set; } = AudioProcessingDefaults.ApplicationVadSensitivity;
    public bool AecLogEvents { get; set; } = true;
    public int AecOnsetLookaheadMs { get; set; } = AudioProcessingDefaults.ApplicationLookaheadMs;
    public int PlaybackBufferSeconds { get; set; } = 300;
    public int AecTaps { get; set; } = AcousticEchoCanceller.DefaultTaps;
    public int AecMaxDelayMs { get; set; } = AudioProcessingDefaults.MaxDelayMs;
    public bool AllowInsecureRemoteWs { get; set; }
    public bool SkipTlsVerification { get; set; }
    public int ResponseTimeoutSeconds { get; set; } = 120;
    [JsonIgnore] public bool HalfDuplex { get; set; }
    [JsonIgnore] public bool AecEnabled { get; set; } = true;
    [JsonIgnore] public RealtimeAudioMode Mode
    {
        get => HalfDuplex ? RealtimeAudioMode.HalfDuplex : AecEnabled ? RealtimeAudioMode.AecFullDuplex : RealtimeAudioMode.FullDuplex;
        set { if (!Enum.IsDefined(typeof(RealtimeAudioMode), value)) throw new ArgumentOutOfRangeException(nameof(value)); HalfDuplex = value == RealtimeAudioMode.HalfDuplex; AecEnabled = value == RealtimeAudioMode.AecFullDuplex; }
    }
    public string AudioMode
    {
        get => Mode switch { RealtimeAudioMode.HalfDuplex => "halfDuplex", RealtimeAudioMode.FullDuplex => "fullDuplex", _ => "aecFullDuplex" };
        set => Mode = value switch { "halfDuplex" => RealtimeAudioMode.HalfDuplex, "fullDuplex" => RealtimeAudioMode.FullDuplex, "aecFullDuplex" => RealtimeAudioMode.AecFullDuplex, _ => throw new JsonException("Invalid audioMode") };
    }
    internal ClientInternalParameters Copy() => (ClientInternalParameters)MemberwiseClone();
}

[JsonConverter(typeof(RealtimeSettingsConverter))]
public sealed class RealtimeSettings
{
    // Opt-in runtime flags; existing clients and serialized settings remain unchanged.
    public bool TextOnlyOutput { get; set; }
    // Runtime-only opt-in: receive committed STT results without automatic LLM responses.
    public bool TranscriptionOnly { get; set; }
    public bool HoldMicrophoneForTextResponse { get; set; }
    public RealtimeApiParameters RealtimeAPI { get; set; } = new();
    public ClientInternalParameters ClientInternal { get; set; } = new();
    // Compatibility accessors for existing SDK callers. JSON is handled by the converter.
    public string Url { get => RealtimeAPI.Url; set => RealtimeAPI.Url = value; }
    public string Model { get => RealtimeAPI.Model; set => RealtimeAPI.Model = value; }
    public string ApiKey { get => RealtimeAPI.ApiKey; set => RealtimeAPI.ApiKey = value; }
    public string Voice { get => RealtimeAPI.Voice; set => RealtimeAPI.Voice = value; }
    public string Instructions { get => RealtimeAPI.Instructions; set => RealtimeAPI.Instructions = value; }
    public bool HalfDuplex { get => ClientInternal.HalfDuplex; set => ClientInternal.HalfDuplex = value; }
    public bool AecEnabled { get => ClientInternal.AecEnabled; set => ClientInternal.AecEnabled = value; }
    public bool AecAutoTune { get => ClientInternal.AecAutoTune; set => ClientInternal.AecAutoTune = value; }
    public bool AecRecordWav { get => ClientInternal.AecRecordWav; set => ClientInternal.AecRecordWav = value; }
    public bool AecHoldAdaptationOnDoubleTalk { get => ClientInternal.AecHoldAdaptationOnDoubleTalk; set => ClientInternal.AecHoldAdaptationOnDoubleTalk = value; }
    public bool AecNearEndVadEnabled { get => ClientInternal.AecNearEndVadEnabled; set => ClientInternal.AecNearEndVadEnabled = value; }
    public float AecNearEndVadSensitivity { get => ClientInternal.AecNearEndVadSensitivity; set => ClientInternal.AecNearEndVadSensitivity = value; }
    public bool AecLogEvents { get => ClientInternal.AecLogEvents; set => ClientInternal.AecLogEvents = value; }
    public int AecOnsetLookaheadMs { get => ClientInternal.AecOnsetLookaheadMs; set => ClientInternal.AecOnsetLookaheadMs = value; }
    public int PlaybackBufferSeconds { get => ClientInternal.PlaybackBufferSeconds; set => ClientInternal.PlaybackBufferSeconds = value; }
    public int AecTaps { get => ClientInternal.AecTaps; set => ClientInternal.AecTaps = value; }
    public int AecMaxDelayMs { get => ClientInternal.AecMaxDelayMs; set => ClientInternal.AecMaxDelayMs = value; }
    public bool AllowInsecureRemoteWs { get => ClientInternal.AllowInsecureRemoteWs; set => ClientInternal.AllowInsecureRemoteWs = value; }
    public bool SkipTlsVerification { get => ClientInternal.SkipTlsVerification; set => ClientInternal.SkipTlsVerification = value; }
    public float VadThreshold { get => RealtimeAPI.VadThreshold; set => RealtimeAPI.VadThreshold = value; }
    public int PrefixPaddingMs { get => RealtimeAPI.PrefixPaddingMs; set => RealtimeAPI.PrefixPaddingMs = value; }
    public int SilenceDurationMs { get => RealtimeAPI.SilenceDurationMs; set => RealtimeAPI.SilenceDurationMs = value; }
    [Obsolete("No longer used; standard Realtime API only.")]
    public bool GatewayExtensions { get => false; set { } }
    [Obsolete("Configure speech onset on the server.")]
    public int SpeechStartMs { get => 0; set { } }
    public string TranscriptionLanguage { get => RealtimeAPI.TranscriptionLanguage; set => RealtimeAPI.TranscriptionLanguage = value; }
    public string TranscriptionModel { get => RealtimeAPI.TranscriptionModel; set => RealtimeAPI.TranscriptionModel = value; }
    public int ResponseTimeoutSeconds { get => ClientInternal.ResponseTimeoutSeconds; set => ClientInternal.ResponseTimeoutSeconds = value; }
    public RealtimeAudioMode AudioMode { get => ClientInternal.Mode; set => ClientInternal.Mode = value; }
    public RealtimeSettings WithAudioMode(RealtimeAudioMode mode)
    {
        var copy = (RealtimeSettings)MemberwiseClone();
        copy.RealtimeAPI = RealtimeAPI.Copy();
        copy.ClientInternal = ClientInternal.Copy();
        copy.AudioMode = mode;
        return copy;
    }
    public Uri Endpoint()
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || (uri.Scheme != "ws" && uri.Scheme != "wss") || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new FormatException("Invalid Realtime WebSocket URL");
        if (uri.Scheme == "ws" && !uri.IsLoopback && !AllowInsecureRemoteWs) throw new FormatException("Remote ws requires explicit opt-in");
        if (string.IsNullOrWhiteSpace(Model) || Model.Length > 256 || Model.Any(char.IsControl)) throw new FormatException("Realtime model required");
        if (ApiKey.Any(c => c < 33 || c > 126)) throw new FormatException("Invalid Realtime key");
        if (!(VadThreshold >= 0 && VadThreshold <= 1) || PrefixPaddingMs < 0 || PrefixPaddingMs > 5000 || SilenceDurationMs < 100 || SilenceDurationMs > 5000 || ResponseTimeoutSeconds < 5 || ResponseTimeoutSeconds > 600) throw new FormatException("Invalid Realtime settings");
        if(!AudioProcessingDefaults.ValidLookahead(AecOnsetLookaheadMs)||PlaybackBufferSeconds<30||PlaybackBufferSeconds>600)throw new FormatException("Invalid audio buffer settings");
        if(!AudioProcessingDefaults.ValidSensitivity(AecNearEndVadSensitivity)||!AudioProcessingDefaults.ValidTaps(AecTaps)||!AudioProcessingDefaults.ValidDelay(AecMaxDelayMs))throw new FormatException("Invalid AEC settings");
        var query = uri.Query.TrimStart('?').Split('&').Where(x => x.Length != 0 && !string.Equals(Uri.UnescapeDataString(x.Split('=')[0]), "model", StringComparison.OrdinalIgnoreCase));
        return new UriBuilder(uri) { Path = uri.AbsolutePath == "/" ? "/v1/realtime" : uri.AbsolutePath, Query = string.Join("&", query.Concat(new[]{"model="+Uri.EscapeDataString(Model)})) }.Uri;
    }
    internal object Session(IEnumerable<object> tools, string instructions)
    {
        var vad = new Dictionary<string,object> { ["type"]="server_vad", ["threshold"]=VadThreshold, ["prefix_padding_ms"]=PrefixPaddingMs, ["silence_duration_ms"]=SilenceDurationMs, ["create_response"]=!TranscriptionOnly, ["interrupt_response"]=!HalfDuplex };
        var transcription = new Dictionary<string,object?> { ["language"]=string.IsNullOrWhiteSpace(TranscriptionLanguage)?null:TranscriptionLanguage.Trim() };
        if (!string.IsNullOrWhiteSpace(TranscriptionModel)) transcription["model"]=TranscriptionModel.Trim();
        var format = new { type="audio/pcm", rate=24000 };
        var output = new Dictionary<string,object> { ["format"]=format };
        if (!string.IsNullOrWhiteSpace(Voice)) output["voice"]=Voice;
        if (TextOnlyOutput || TranscriptionOnly)
            return new { type="session.update", session=new { type="realtime", instructions, output_modalities=new[]{"text"}, audio=new { input=new { format, transcription, turn_detection=vad } }, tools=Array.Empty<object>(), tool_choice="none" } };
        return new { type="session.update", session=new { type="realtime", instructions, output_modalities=new[]{"audio"}, audio=new { input=new { format, transcription, turn_detection=vad }, output }, tools=tools.ToArray(), tool_choice="auto" } };
    }
}
