using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceEngine.Desktop;

// OS device volume, not DSP gain. No native dependency and no shell invocation.
public sealed record PulseVolumeState(string Device, int[] ChannelPercents, bool Muted)
{
    public int Percent => (int)Math.Round(ChannelPercents.Average());
}

public static class PulseAudioVolume
{
    public static bool IsDefaultDevice(DesktopDevice? d, bool input) => d!=null &&
        d.Host.Equals("PulseAudio", StringComparison.OrdinalIgnoreCase) &&
        string.Concat(d.Name.Where(c=>!char.IsWhiteSpace(c))).Equals(input?"DefaultSource":"DefaultSink",StringComparison.OrdinalIgnoreCase) &&
        (input?d.InputChannels:d.OutputChannels)>0;

    public static (DesktopDevice? Input, DesktopDevice? Output) SelectInitial(DesktopDevice[] devices, bool preferPulse)
    {
        if(preferPulse){
            var i=devices.FirstOrDefault(d=>IsDefaultDevice(d,true));
            var o=devices.FirstOrDefault(d=>IsDefaultDevice(d,false));
            if(i!=null&&o!=null)return(i,o);
        }
        var ins=devices.Where(d=>d.InputChannels>0).ToArray();
        var outs=devices.Where(d=>d.OutputChannels>0).ToArray();
        return(ins.FirstOrDefault(d=>d.DefaultInput)??ins.FirstOrDefault(),outs.FirstOrDefault(d=>d.DefaultOutput)??outs.FirstOrDefault());
    }

    public static int[] ParseChannelPercents(string value)
    {
        // LC_ALL=C is set for pactl. Only accept the percentage column, not raw units or dB.
        var values=Regex.Matches(value,@"/\s*(\d+)\s*%\s*/").Cast<Match>()
            .Select(m=>int.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture)).ToArray();
        if(values.Length==0)throw new FormatException("音量を取得できません．");
        return values;
    }

    static string Run(params string[] args)
    {
        if(!OperatingSystem.IsLinux())throw new PlatformNotSupportedException();
        var info=new ProcessStartInfo("pactl"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        info.Environment["LC_ALL"]="C";
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var p=new Process{StartInfo=info};
        try{p.Start();}catch(System.ComponentModel.Win32Exception){throw new IOException("pactl が見つかりません．pulseaudio-utils を確認してください．");}
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(3000)){try{p.Kill(true);}catch(InvalidOperationException){}throw new IOException($"pactl {args[0]} がタイムアウトしました．");}
        if(p.ExitCode!=0)throw new IOException($"PulseAudio/PipeWire: pactl {args[0]} が失敗しました（exit {p.ExitCode}）．");
        return stdout.GetAwaiter().GetResult().Trim();
    }
    static string Kind(bool input)=>input?"source":"sink";
    static string DefaultName(bool input)
    {
        var name=Run("get-default-"+Kind(input));
        if(string.IsNullOrWhiteSpace(name)||name.StartsWith("-",StringComparison.Ordinal)||name.Any(char.IsControl))throw new IOException("既定の音声デバイスを取得できません．");
        return name;
    }
    public static PulseVolumeState Read(bool input)
    {
        var kind=Kind(input);var name=DefaultName(input);
        var values=ParseChannelPercents(Run("get-"+kind+"-volume",name));
        string mute=Run("get-"+kind+"-mute",name);
        if(mute!="Mute: yes"&&mute!="Mute: no")throw new FormatException("ミュート状態を取得できません．");
        if(DefaultName(input)!=name)throw new IOException("既定デバイスが変わりました．音量を再取得してください．");
        return new PulseVolumeState(name,values,mute=="Mute: yes");
    }
    public static PulseVolumeState Set(bool input,string expectedDevice,int percent)
    {
        if(percent<0||percent>100)throw new ArgumentOutOfRangeException(nameof(percent));
        var name=DefaultName(input);
        if(name!=expectedDevice)throw new IOException("既定デバイスが変わりました．音量を再取得してください．");
        // Address the observed device, never silently redirect a write to a new default.
        Run("set-"+Kind(input)+"-volume",name,percent.ToString(CultureInfo.InvariantCulture)+"%");
        return Read(input);
    }
}
