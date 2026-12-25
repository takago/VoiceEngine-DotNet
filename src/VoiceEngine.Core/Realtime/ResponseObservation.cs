using System.Text.Json;

namespace VoiceEngine.Core.Realtime;

/// <summary>Response transcript and tool observations. Access under the session gate only.</summary>
internal sealed class ResponseObservation
{
    long epoch;
    string response = "", text = "", channel = "";
    bool completed;
    readonly HashSet<string> tools = new(StringComparer.Ordinal);
    RealtimeResponseSnapshot? snapshot;
    public string ResponseId => response;
    public RealtimeResponseSnapshot Snapshot => snapshot ??= new(epoch, response, text, completed, Array.AsReadOnly(tools.ToArray()));
    public void Boundary()
    {
        epoch++; response = text = channel = ""; completed = false; tools.Clear(); snapshot = null;
    }
    public void Begin(string id)
    {
        response = id; text = channel = ""; completed = false; snapshot = null;
    }
    public void Complete() { completed = true; snapshot = null; }
    public void ObserveTool(JsonElement item)
    {
        if (Read(item, "type") != "function_call") return;
        string name = Read(item, "name");
        if (name.Length != 0 && tools.Count < 64 && tools.Add(name)) snapshot = null;
    }
    public void ObserveText(string type, string value, bool final = false)
    {
        if (response.Length == 0 || value.Length == 0) return;
        string source = type.EndsWith(".done", StringComparison.Ordinal) ? type.Substring(0, type.Length - 5) + ".delta" : type;
        if (channel.Length == 0) channel = source;
        if (channel != source) return;
        if (final)
        {
            if (text.Length == 0) { text = value.Substring(0, Math.Min(value.Length, 4000)); snapshot = null; }
            return;
        }
        int n = Math.Min(4000 - text.Length, value.Length);
        if (n > 0) { text += value.Substring(0, n); snapshot = null; }
    }
    static string Read(JsonElement j, string key) => j.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
