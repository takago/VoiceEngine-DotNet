using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Button = Avalonia.Controls.Button;
using Orientation = Avalonia.Layout.Orientation;

using VoiceEngine.Speech;

namespace VoiceEngine.ConversationUi;

internal static class ConversationUi
{
    internal static TextBox Field(string hint,bool secret=false)=>new(){Watermark=hint,PasswordChar=secret?'●':'\0'};
    internal static IBrush Color(string s)=>SolidColorBrush.Parse(s);
    internal static TextBlock Label(string text)=>new(){Text=text,FontSize=13,TextWrapping=TextWrapping.Wrap};
    internal static StackPanel Stack(params Control[] controls){var p=new StackPanel{Spacing=8};foreach(var c in controls)p.Children.Add(c);return p;}
    internal static void TextButton(Button button,string title,double height=48)
    {
        button.Content=title;button.MinHeight=height;button.Padding=new Thickness(5,2);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment=HorizontalAlignment.Center;button.VerticalContentAlignment=VerticalAlignment.Center;
        button.FontSize=14;
        Avalonia.Automation.AutomationProperties.SetName(button,title);
    }
    internal static TextBlock ResultText()=>new(){FontSize=13,TextWrapping=TextWrapping.Wrap,Text="未試験"};
    internal static Control LabeledField(string caption,Control field){var group=Stack(new TextBlock{Text=caption,FontSize=12,Foreground=Color("#B8C6D5")},field);group.Spacing=3;field.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;return group;}
    internal static Control Section(string title,string description,params Control[] items){
        var contents=Stack(Label(description));
        foreach(var item in items)contents.Children.Add(item);
        return new Border{Background=Color("#252F3C"),BorderBrush=Color("#425064"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(4),Child=new Expander{Header=new TextBlock{Text=title,FontSize=17,FontWeight=FontWeight.SemiBold},IsExpanded=title=="リアルタイム通信",HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,Content=new Border{Padding=new Thickness(8),Child=contents}}};
    }
    internal static Control ResultBox(TextBlock result)=>new Border{Background=Color("#192330"),CornerRadius=new CornerRadius(8),Padding=new Thickness(9),Child=result};
    internal sealed class TtsFields
    {
        readonly TextBox url=Field("https://…/v1/audio/speech"),model=Field("モデル名"),voice=Field("音声名"),key=Field("APIキー",true);
        readonly ComboBox delivery=new(){ItemsSource=new[]{"通常・MP3（推奨）","通常・WAV","SSE・WAV（試験機能）","WAVストリーム（試験機能）"},SelectedIndex=0};
        bool explicitDelivery;
        // Preserve the old experimental switch only for an endpoint without a new setting.
        public void ApplyLegacyDelivery(TtsDelivery mode){if(!explicitDelivery)delivery.SelectedIndex=(int)mode;}
        int volumePercent=100;
        readonly TextBlock volumeText=new(){Text="100%",FontSize=12,FontWeight=FontWeight.SemiBold,Foreground=Brushes.White,MinWidth=41,TextAlignment=TextAlignment.Center};
        readonly Button volumeDown=new(),volumeUp=new();
        public int VolumePercent {get=>volumePercent;set{volumePercent=Math.Clamp(value,0,200);volumeText.Text=$"{volumePercent}%";volumeDown.IsEnabled=volumePercent>0;volumeUp.IsEnabled=volumePercent<200;}}
        public Control Layout()=>Stack(LabeledField("URL",url),LabeledField("モデル名",model),LabeledField("音声名",voice),LabeledField("APIキー",key),LabeledField("音声形式・転送方式",delivery),Label("通常・MP3を推奨します．試験機能は接続先の対応が必要です．"));
        public void SetEditable(bool value){url.IsEnabled=model.IsEnabled=voice.IsEnabled=key.IsEnabled=delivery.IsEnabled=value;}
        public Control VolumeLayout(Action changed,bool english){
            TextButton(volumeDown,"−",36);TextButton(volumeUp,"+",36);
            foreach(var button in new[]{volumeDown,volumeUp}){
                button.Width=36;button.FontSize=19;button.Padding=new Thickness(0);
                button.Background=Brushes.Transparent;button.Foreground=Brushes.White;button.BorderThickness=new Thickness(0);button.CornerRadius=new CornerRadius(12);
            }
            Avalonia.Automation.AutomationProperties.SetName(volumeDown,english?"Decrease volume":"音量を下げる");
            Avalonia.Automation.AutomationProperties.SetName(volumeUp,english?"Increase volume":"音量を上げる");
            volumeDown.Click+=(_,_)=>{VolumePercent-=10;changed();};volumeUp.Click+=(_,_)=>{VolumePercent+=10;changed();};
            VolumePercent=volumePercent;
            var readout=volumeText;readout.VerticalAlignment=VerticalAlignment.Center;
            Avalonia.Automation.AutomationProperties.SetName(readout,english?"Volume":"音量");
            var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,Auto,Auto")};
            grid.Children.Add(volumeDown);Grid.SetColumn(readout,1);grid.Children.Add(readout);Grid.SetColumn(volumeUp,2);grid.Children.Add(volumeUp);
            return new Border{Background=Color("#192C3A"),BorderBrush=Color("#526777"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Child=grid};
        }
        public void Set(TtsConfig c){url.Text=c.Url;model.Text=c.Model;voice.Text=c.Voice;key.Text=c.ApiKey;VolumePercent=c.VolumePercent;explicitDelivery=c.Delivery.HasValue;delivery.SelectedIndex=(int)c.ResolveDelivery();}
        public TtsConfig Read(){var c=new TtsConfig{Url=url.Text?.Trim()??"",Model=model.Text?.Trim()??"",Voice=voice.Text?.Trim()??"",ApiKey=key.Text??"",VolumePercent=VolumePercent,Delivery=(TtsDelivery)Math.Clamp(delivery.SelectedIndex,0,3)};if(!Uri.TryCreate(c.Url,UriKind.Absolute,out var u)||u.Scheme!="https"||u.UserInfo.Length!=0||u.Fragment.Length!=0||c.Model.Length==0||c.Voice.Length==0||c.ApiKey.Any(ch=>ch<33||ch>126))throw new FormatException("TTS configuration");
            if(u.AbsolutePath=="/"||u.AbsolutePath.TrimEnd('/')=="/v1")c.Url=new UriBuilder(u){Path="/v1/audio/speech"}.Uri.AbsoluteUri;
            return c;}
    }
}
