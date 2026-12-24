using System.Text.Json.Serialization;

namespace VoiceEngine.Speech;

// Only combinations supported by the current decoders are offered.
[JsonConverter(typeof(JsonStringEnumConverter<TtsDelivery>))]
public enum TtsDelivery { Mp3, Wav, SseWave, PcmWaveStream }

public sealed class TtsConfig
{
    public TtsConfig() { }
    public string Url { get; set; } = "";
    public string Model { get; set; } = "";
    public string Voice { get; set; } = "";
    public string ApiKey { get; set; } = "";
    // Null identifies a pre-delivery settings file. New settings default to MP3.
    public TtsDelivery? Delivery { get; set; }
    public TtsDelivery ResolveDelivery(TtsDelivery legacyDefault = TtsDelivery.Mp3)
    {
        var mode = Delivery ?? legacyDefault;
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(Delivery));
        return mode;
    }
    public int VolumePercent { get; set; } = 100;
}
