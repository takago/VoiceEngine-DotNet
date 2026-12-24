using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using VoiceEngine.Desktop;

namespace VoiceEngine.Tester;
internal static class Program
{
    [STAThread] public static int Main(string[] args)
    {
        if(args.Contains("--devices")){try{foreach(var d in DesktopAudio.Devices())Console.WriteLine($"{d} in={d.InputChannels} out={d.OutputChannels} default-in={d.DefaultInput} default-out={d.DefaultOutput}");return 0;}catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+": unable to enumerate PortAudio devices");return 1;}}
        return AppBuilder.Configure<TesterApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
}
public sealed class TesterApp : Application
{
    public override void Initialize()=>Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted(){if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)desktop.MainWindow=new TesterWindow();base.OnFrameworkInitializationCompleted();}
}
