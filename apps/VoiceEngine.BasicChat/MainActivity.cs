using Android.App;
using Android.Content.PM;
using Android.OS;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace VoiceEngine.Chat;
[Activity(Label=ChatApp.Title,MainLauncher=true,Exported=true,Theme="@style/Theme.AppCompat.DayNight.NoActionBar",ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.UiMode
#if VOICEENGINE_STYLED
    ,WindowSoftInputMode=global::Android.Views.SoftInput.AdjustResize
#endif
)]
public sealed class MainActivity : AvaloniaMainActivity<ChatApp>
{
    internal static MainActivity? Current {get;private set;}
    protected override void OnCreate(Bundle? state){Current=this;base.OnCreate(state);}
    protected override void OnPause(){ChatApp.View?.Suspend();base.OnPause();}
    protected override void OnDestroy(){ChatApp.View?.Suspend();if(Current==this)Current=null;base.OnDestroy();}
    internal bool EnsureMicrophone(){if(CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio)==Permission.Granted)return true;RequestPermissions(new[]{global::Android.Manifest.Permission.RecordAudio},701);return false;}
}
public sealed class ChatApp : Avalonia.Application
{
    internal static ChatView? View {get;private set;}
#if VOICEENGINE_STYLED
    internal const string Title="VoiceEngine Chat";
#else
    internal const string Title="VoiceEngine Basic Chat";
#endif
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
#if VOICEENGINE_STYLED
        RequestedThemeVariant=Avalonia.Styling.ThemeVariant.Dark;
#endif
    }
    public override void OnFrameworkInitializationCompleted(){if(ApplicationLifetime is ISingleViewApplicationLifetime single){View=new ChatView();single.MainView=View;}base.OnFrameworkInitializationCompleted();}
}
