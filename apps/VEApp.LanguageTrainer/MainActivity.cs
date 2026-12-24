using Android.App;
using Android.Content.PM;
using Android.OS;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace VoiceEngine.LanguagePractice;
[Activity(Label=PracticeApp.Title,MainLauncher=true,Exported=true,Theme="@style/Theme.AppCompat.DayNight.NoActionBar",ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.UiMode
#if VOICEENGINE_STYLED
    ,WindowSoftInputMode=global::Android.Views.SoftInput.AdjustResize
#endif
)]
public sealed class MainActivity : AvaloniaMainActivity<PracticeApp>
{
    internal static MainActivity? Current {get;private set;}
    protected override void OnCreate(Bundle? state){Current=this;base.OnCreate(state);}
    protected override void OnPause(){PracticeApp.View?.Suspend();base.OnPause();}
    protected override void OnDestroy(){PracticeApp.View?.Suspend();if(Current==this)Current=null;base.OnDestroy();}
    internal bool EnsureMicrophone(){if(CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio)==Permission.Granted)return true;RequestPermissions(new[]{global::Android.Manifest.Permission.RecordAudio},701);return false;}
}
public sealed class PracticeApp : Avalonia.Application
{
    internal static PracticeView? View {get;private set;}
    internal const string Title="VE App. LanguageTrainer";
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant=Avalonia.Styling.ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted(){if(ApplicationLifetime is ISingleViewApplicationLifetime single){View=new PracticeView();single.MainView=View;}base.OnFrameworkInitializationCompleted();}
}
