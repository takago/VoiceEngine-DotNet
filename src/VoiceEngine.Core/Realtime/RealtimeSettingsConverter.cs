using System.Text.Json;
using System.Text.Json.Serialization;

namespace VoiceEngine.Core.Realtime;

/// <summary>Read flat legacy or grouped settings; write only the grouped format.</summary>
public sealed class RealtimeSettingsConverter : JsonConverter<RealtimeSettings>
{
    public const string ApiSection = "OpenAI_RealtimeAPI_Param";
    public const string ClientSection = "Client_Internal_Param";
    static readonly JsonSerializerOptions GroupOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    static readonly string[] ApiFields = { "url", "model", "apiKey", "voice", "instructions", "vadThreshold", "prefixPaddingMs", "silenceDurationMs", "gatewayExtensions", "speechStartMs", "transcriptionLanguage", "transcriptionModel" };
    static readonly string[] ClientFields = { "aecAutoTune", "aecRecordWav", "aecHoldAdaptationOnDoubleTalk", "aecNearEndVadEnabled", "aecNearEndVadSensitivity", "aecLogEvents", "aecOnsetLookaheadMs", "playbackBufferSeconds", "aecTaps", "aecMaxDelayMs", "allowInsecureRemoteWs", "skipTlsVerification", "responseTimeoutSeconds", "audioMode" };
    static Dictionary<string,JsonElement> Fields(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new JsonException("Expected chat settings object");
        var fields = new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in obj.EnumerateObject())
            if (!fields.TryAdd(p.Name,p.Value)) throw new JsonException("Duplicate chat setting");
        return fields;
    }
    static Dictionary<string,JsonElement> Group(Dictionary<string,JsonElement> root, string section, string[] names)
    {
        var result = new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names) if (root.TryGetValue(name,out var v)) result[name]=v;
        if (root.TryGetValue(section,out var group))
            foreach (var p in Fields(group)) result[p.Key]=p.Value; // grouped values win
        return result;
    }
    // Legacy fields are accepted at the input boundary only. Never serialize them.
    static void MigrateLegacyApiFields(Dictionary<string, JsonElement> api)
    {
        // In old Gateway mode the saved model was never sent. Preserve the profile default.
        if (api.TryGetValue("gatewayExtensions", out var legacy) && legacy.ValueKind == JsonValueKind.True)
            api.Remove("transcriptionModel");
        api.Remove("gatewayExtensions");
        api.Remove("speechStartMs");
    }

    public override RealtimeSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = Fields(doc.RootElement);
        var api = Group(root,ApiSection,ApiFields);
        var client = Group(root,ClientSection,ClientFields);
        MigrateLegacyApiFields(api);
        var result = new RealtimeSettings {
            RealtimeAPI = JsonSerializer.Deserialize<RealtimeApiParameters>(JsonSerializer.Serialize(api),GroupOptions)!,
            ClientInternal = JsonSerializer.Deserialize<ClientInternalParameters>(JsonSerializer.Serialize(client),GroupOptions)!
        };
        if (!client.ContainsKey("audioMode"))
        {
            if (root.TryGetValue("halfDuplex",out var half)) result.HalfDuplex=half.Deserialize<bool>();
            if (root.TryGetValue("aecEnabled",out var aec)) result.AecEnabled=aec.Deserialize<bool>();
        }
        return result;
    }
    public override void Write(Utf8JsonWriter writer, RealtimeSettings value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName(ApiSection); JsonSerializer.Serialize(writer,value.RealtimeAPI,GroupOptions);
        writer.WritePropertyName(ClientSection); JsonSerializer.Serialize(writer,value.ClientInternal,GroupOptions);
        writer.WriteEndObject();
    }
}
