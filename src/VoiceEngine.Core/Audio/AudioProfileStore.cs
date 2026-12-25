using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace VoiceEngine.Core.Audio;

/// <summary>Shared persistence for the existing on-disk profile format. No device or network access.</summary>
public static class AudioProfileStore
{
    public static string PathFor(string directory,string deviceKey)
    {
        using var sha=SHA256.Create();
        string key=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(deviceKey))).Replace("-","");
        return Path.Combine(directory,"profile-"+key+".json");
    }
    public static AecProfile? Read(string path)
    {
        if(string.IsNullOrEmpty(path))return null;
        var info=new FileInfo(path);
        if(!info.Exists||info.Length>100000)return null;
        return JsonSerializer.Deserialize<AecProfile>(File.ReadAllText(path));
    }
    internal static bool ValidTuning(AecProfile p)=>p.SetupVersion==1&&AudioProcessingDefaults.ValidSensitivity(p.SetupVadSensitivity)&&AudioProcessingDefaults.ValidLookahead(p.SetupLookaheadMs);
    // Snapshot the actual tuning for diagnostics without mutating the loaded profile.
    internal static AecProfile WithAppliedTuning(AecProfile p,float sensitivity,int lookahead)=>new AecProfile{
        Version=p.Version,Taps=p.Taps,MaxDelaySamples=p.MaxDelaySamples,Delay=p.Delay,PeakLag=p.PeakLag,
        NoisePower=p.NoisePower,VoicePower=p.VoicePower,Weights=(float[])p.Weights.Clone(),SetupVersion=p.SetupVersion,
        SetupVadSensitivity=sensitivity,SetupLookaheadMs=lookahead,SetupReport=p.SetupReport};
    public static void Save(string path,AecProfile profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(profile));if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static string Describe(string path)
    {
        try{
            var p=Read(path);
            if(p==null)return "未調整：音声自動調整をおすすめします．";
            if(!ValidTuning(p)||!AudioProcessingDefaults.ValidTaps(p.Taps)||!AudioProcessingDefaults.ValidDelay(p.MaxDelaySamples/24)||p.MaxDelaySamples%24!=0)return "調整結果の形式を確認してください．";
            var f=new AcousticEchoCanceller(p.Taps,p.MaxDelaySamples/24);
            if(AudioProfileLoader.Apply(f,p)==null)return "調整結果が無効です．再調整してください．";
            return $"保存済み：{File.GetLastWriteTime(path):yyyy-MM-dd HH:mm}\n遅延 {p.PeakLag/24.0:F1} ms / VAD {p.SetupVadSensitivity:F2} / 測定時の先読み {p.SetupLookaheadMs} ms\n{p.SetupReport}";
        }catch(Exception){return "調整結果を読み込めません．再調整してください．";}
    }
}
