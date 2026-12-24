using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Color = Avalonia.Media.Color;
using StackPanel = Avalonia.Controls.StackPanel;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;

namespace VoiceEngine.Chat;

public sealed partial class ChatView
{
    // Theme palettes, shared brushes and persistent theme selection.
    static SolidColorBrush Ink(string hex)=>new(Color.Parse(hex));
    static readonly SolidColorBrush WaitingInk=Ink("#E6B86C");
    static readonly SolidColorBrush CanvasInk=Ink("#111B24"),SurfaceInk=Ink("#1B2A36"),OutlineInk=Ink("#314655"),
        ForegroundInk=Ink("#EFF6F8"),MutedInk=Ink("#A6BBC6"),AccentInk=Ink("#83E0CE"),
        UserInk=Ink("#22554F"),AiInk=Ink("#263B49"),DangerInk=Ink("#80404B");
    // Mutable shared brushes keep existing bubbles and loaded images intact on a theme change.
    sealed record ChatPalette(string Name,bool Light,string Canvas,string Surface,string Outline,string Foreground,string Muted,string Accent,string User,string Ai,string Danger,string Waiting,string Code,string Red,string Green,string Blue,string Yellow,string Purple);
    static readonly ChatPalette[] Palettes={
        new("ダーク",false,"#111B24","#1B2A36","#526775","#EFF6F8","#A6BBC6","#83E0CE","#22554F","#263B49","#80404B","#E6B86C","#F5CD88","#FFA5AC","#83E0AE","#9DD1FF","#F5CD88","#D8B3FF"),
        new("ライト",true,"#F0F4F7","#FFFFFF","#AABBC5","#192C38","#495F6D","#00695C","#CBEAE3","#E1EDF4","#F4D0D5","#855415","#754700","#9C2335","#17683F","#175A9F","#805300","#753E9A"),
        new("ミッドナイトブルー",false,"#10172C","#19243C","#52678A","#F0F4FF","#B8C6E2","#A9CAFF","#30466E","#273653","#783F58","#EBC582","#F4CB8A","#FFABB7","#A0E5BD","#A9CAFF","#F4CB8A","#D9BBFF"),
        new("セピア",true,"#F5EBDD","#FFF8EC","#B6A38F","#392D24","#675343","#765020","#E7D3B3","#F0E2CE","#F0C9C1","#815211","#74450D","#942C34","#37633D","#315D86","#805300","#754A88")
    };
    static void ApplyPalette(int index)
    {
        var p=Palettes[Math.Clamp(index,0,Palettes.Length-1)];
        var brushes=new[]{CanvasInk,SurfaceInk,OutlineInk,ForegroundInk,MutedInk,AccentInk,UserInk,AiInk,DangerInk,WaitingInk};
        var values=new[]{p.Canvas,p.Surface,p.Outline,p.Foreground,p.Muted,p.Accent,p.User,p.Ai,p.Danger,p.Waiting};
        for(int i=0;i<brushes.Length;i++)brushes[i].Color=Color.Parse(values[i]);
        MarkdownBubble.ApplyPalette(p.Foreground,p.Muted,p.Accent,p.Code,p.Canvas,p.Outline,p.Red,p.Green,p.Blue,p.Yellow,p.Purple);
        if(Avalonia.Application.Current is { } app)app.RequestedThemeVariant=p.Light?Avalonia.Styling.ThemeVariant.Light:Avalonia.Styling.ThemeVariant.Dark;
    }

    void BuildThemeSettings(StackPanel settingsPanel)
    {
        settingsPanel.Children.Add(Label("カラーテーマ"));
        var themeStatus=Label("");
        string? themePath=null;
        int themeIndex=0;
        try{
            themePath=ChatLocalSettings.PathFor("chat-theme.txt");
            var lines=ChatLocalSettings.ReadLines(themePath);
            if(lines.Length>0&&int.TryParse(lines[0],out var saved)&&saved>=0&&saved<Palettes.Length)themeIndex=saved;
        }catch(Exception){themeStatus.Text="テーマ設定を読み込めませんでした．";}
        ApplyPalette(themeIndex);
        var themeSelect=new ComboBox{ItemsSource=Palettes.Select(p=>p.Name).ToArray(),SelectedIndex=themeIndex,HorizontalAlignment=HorizontalAlignment.Stretch};
        themeSelect.SelectionChanged+=(_,_)=>{
            int index=themeSelect.SelectedIndex;if(index<0||index>=Palettes.Length)return;
            ApplyPalette(index);
            try{ChatLocalSettings.WriteLines(themePath,new[]{index.ToString(System.Globalization.CultureInfo.InvariantCulture)});themeStatus.Text="テーマを適用しました．";}
            catch(Exception){themeStatus.Text="テーマを適用しましたが，保存に失敗しました．";}
        };
        settingsPanel.Children.Add(themeSelect);settingsPanel.Children.Add(themeStatus);
    }
}
