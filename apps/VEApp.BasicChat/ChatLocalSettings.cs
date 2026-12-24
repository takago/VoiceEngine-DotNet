namespace VoiceEngine.Chat;

// Same on-device file names and formats; never writes Realtime credentials.
internal static class ChatLocalSettings
{
    internal static string? PathFor(string name)
    {
        var directory=MainActivity.Current?.FilesDir?.AbsolutePath;
        return string.IsNullOrEmpty(directory)?null:System.IO.Path.Combine(directory,name);
    }
    internal static string[] ReadLines(string? path)=>
        path!=null&&File.Exists(path)?File.ReadAllLines(path):Array.Empty<string>();

    internal static void WriteLines(string? path, string[] lines)
    {
        if(path==null)return;
        var temp=path+".tmp";
        try{File.WriteAllLines(temp,lines);File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
