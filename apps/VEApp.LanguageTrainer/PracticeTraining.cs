using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using Button = Avalonia.Controls.Button;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using VoiceEngine.Core.Realtime;
using VoiceEngine.ConversationShared;
using static VoiceEngine.ConversationUi.ConversationUi;
using static VoiceEngine.ConversationAndroid.ConversationSettings;
using static VoiceEngine.LanguagePractice.PracticeDialogueClient;
namespace VoiceEngine.LanguagePractice;

public sealed partial class PracticeView
{
    readonly Button displayButton=new();
    Action? updatePages;
    int CurrentDisplay=>practiceSession?.DisplayMode??Math.Clamp(practiceDisplay.SelectedIndex,0,2);
    string DisplayName=>CurrentDisplay switch{1=>"原文のみ",2=>"文字なし",_=>"通常表示"};
    Control StartLayout(){
        var panel=Stack(new TextBlock{Text=PracticeApp.Title,FontSize=22,FontWeight=FontWeight.SemiBold},Label("今日の練習内容を選び，開始してください．"),
            LabeledField("練習する言語",practiceLanguage),LabeledField("言語レベル",practiceLevel),LabeledField("会話場面",practiceScene),LabeledField("相手の役割",practiceRole),LabeledField("文字表示",practiceDisplay),Label("会話中はカードの評価ボタンで確認できます．終了時に総合評価を表示します．前回の練習条件を引き継ぎます．"));
        panel.Margin=new Thickness(12);panel.Spacing=8;return new ScrollViewer{Content=panel};
    }
    void ResetCardViews(){jpCards.Clear();enCards.Clear();jpHistory.Children.Clear();enHistory.Children.Clear();RefreshHistory(false);}
    void CycleDisplay(){
        int next=(CurrentDisplay+1)%3;practiceDisplay.SelectedIndex=next;if(practiceSession is {} options)options.DisplayMode=next;
        displayButton.Content=DisplayName;if(next==2)openAssessments.Clear();ResetCardViews();
        try{SaveJson("practice-options.json",ReadPractice());}catch{notice="表示設定の保存に失敗しました．";}
    }
}
