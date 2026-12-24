using Android.App;
using Android.Content.PM;
using Android.OS;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace VoiceEngine.KonnyakuTalk;
[Activity(Label=InterpreterApp.Title,MainLauncher=true,Exported=true,Theme="@style/Theme.AppCompat.DayNight.NoActionBar",ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.UiMode
#if VOICEENGINE_STYLED
    ,WindowSoftInputMode=global::Android.Views.SoftInput.AdjustResize
#endif
)]
public sealed class MainActivity : AvaloniaMainActivity<InterpreterApp>
{
    internal static MainActivity? Current {get;private set;}
    protected override void OnCreate(Bundle? state){Current=this;base.OnCreate(state);}
    protected override void OnPause(){InterpreterApp.View?.Suspend();base.OnPause();}
    protected override void OnDestroy(){InterpreterApp.View?.Suspend();if(Current==this)Current=null;base.OnDestroy();}
    internal bool EnsureMicrophone(){if(CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio)==Permission.Granted)return true;RequestPermissions(new[]{global::Android.Manifest.Permission.RecordAudio},701);return false;}
}
public sealed class InterpreterApp : Avalonia.Application
{
    internal static InterpreterView? View {get;private set;}
    internal const string Title="VE App. KonnyakuTalk";
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant=Avalonia.Styling.ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted(){if(ApplicationLifetime is ISingleViewApplicationLifetime single){View=new InterpreterView();single.MainView=View;}base.OnFrameworkInitializationCompleted();}
}
