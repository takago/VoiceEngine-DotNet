using VoiceEngine.ConversationShared;
using System.Text.Json;

namespace VoiceEngine.ConversationAndroid;

internal static class ConversationSettings
{
    internal static string PrivatePath(string name)=>System.IO.Path.Combine(global::Android.App.Application.Context.FilesDir!.AbsolutePath,name);
    internal static readonly JsonSerializerOptions JsonOptions=new(){PropertyNameCaseInsensitive=true};
    internal static void SaveJson<T>(string filename,T value)
    {
        var path=PrivatePath(filename);var tmp=path+".tmp";
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(value,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true}));File.Move(tmp,path,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}

// Preserve the old JaChat/EnChat fields for existing installations.
internal sealed class PanelVolumes
{
    public PanelVolumes() { }
    public int Ja { get; set; } = 100;
    public int En { get; set; } = 100;
    public bool JaChat { get; set; }
    public bool EnChat { get; set; }
    public HistoryMode? JaMode { get; set; }
    public HistoryMode? EnMode { get; set; }
}
