using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Button = Avalonia.Controls.Button;
using ProgressBar = Avalonia.Controls.ProgressBar;
using Orientation = Avalonia.Layout.Orientation;
using ScrollViewer = Avalonia.Controls.ScrollViewer;

using VoiceEngine.ConversationShared;
using static VoiceEngine.ConversationUi.ConversationUi;

namespace VoiceEngine.LanguagePractice;

// App-specific card presentation; deliberately independent of the other sample.
internal static class PracticeCards
{
    internal static void PositionHistoryCard(Border card,bool chat,bool translated)
    {
        // Source utterances belong to this viewer: right. Translations from the other speaker: left.
        var (column,span)=ConversationHistory.HistoryPlacement(chat,translated);
        Grid.SetColumn(card,column);Grid.SetColumnSpan(card,span);
    }
    internal sealed record HistoryView(ConversationHistory.Card Card, Grid Row, Func<bool> ShowingTranslation, Func<(bool Original,bool Translation)> Reveals, Action RefreshStatus);

    internal static void RefreshPanel(StackPanel panel, ScrollViewer scroll, Dictionary<long,HistoryView> views, HistoryMode mode, ConversationHistory conversation, bool english, bool scrollToEnd, Func<ConversationHistory.Card,bool> isPartner, Func<ConversationHistory.Card,bool,bool> initialTranslation, Func<ConversationHistory.Card,bool,bool,bool,(bool Original,bool Translation)?,HistoryView> buildCard)
    {
        var cards=conversation.GetCards(mode);
        var ids=cards.Select(c=>c.Id).ToHashSet();
        foreach(var id in views.Keys.Where(id=>!ids.Contains(id)).ToArray()){panel.Children.Remove(views[id].Row);views.Remove(id);}
        for(int i=0;i<cards.Count;i++){
            var item=cards[i];bool translated=isPartner(item);
            if(!views.TryGetValue(item.Id,out var view)||!view.Card.TurnIds.SequenceEqual(item.TurnIds)||!view.Card.Turns.SequenceEqual(item.Turns)){
                bool show=view?.ShowingTranslation()??initialTranslation(item,translated);
                if(view!=null)panel.Children.Remove(view.Row);
                view=buildCard(item,english,translated,show,view?.Reveals());views[item.Id]=view;panel.Children.Insert(i,view.Row);
            }
            var card=(Border)view.Row.Children[0];PositionHistoryCard(card,mode==HistoryMode.Chat,translated);bool latest=i==cards.Count-1;
            // Keep the speaker's color even when the displayed language changes.
            // Blue = self / learner; neutral gray = partner / AI.
            card.Background=Color(latest?(translated?"#606060":"#2E6593"):(translated?"#414141":"#214E78"));
            card.BorderBrush=Color(translated?"#999999":"#9ACBF5");
            card.BorderThickness=new Thickness(latest?1:0);view.RefreshStatus();
        }
        if(scrollToEnd)Dispatcher.UIThread.Post(()=>scroll.ScrollToEnd(),DispatcherPriority.Background);
    }

    internal static HistoryView BuildHistoryCard(Control owner, ConversationHistory.Card item, bool english, bool translated, bool showTranslation, bool chat, Func<bool,string> caption, Func<string,IReadOnlyList<string>,Task> replayCard, Action delete, int displayMode=0,(bool Original,bool Translation)? reveals=null,Func<Task<string?>>? evaluate=null,bool assessmentOpen=false,Action<bool>? setAssessmentOpen=null,string practiceLanguage="en",Func<Task>? fetchTranslation=null,Func<bool>? translating=null,Func<bool>? evaluating=null)
    {
        var (originalVisible,translationVisible)=reveals??PracticeDisplay.Initial(displayMode);
        string Display()=>PracticeDisplay.Text(item.Texts(false),item.Texts(true),originalVisible,translationVisible);
        string Language()=>item.Language(showTranslation);
        var label=new TextBlock{FontSize=11,Foreground=Color("#F1F5F9"),VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
        var text=new TextBlock{IsHitTestVisible=false,TextWrapping=TextWrapping.Wrap,FontSize=18,Foreground=Brushes.White};
        Button Small(string title){var button=new Button();TextButton(button,title,34);button.FontSize=11;button.MinWidth=0;button.Padding=new Thickness(3,1);button.HorizontalAlignment=HorizontalAlignment.Right;button.CornerRadius=new CornerRadius(5);return button;}
        var swap=Small("翻訳");var original=Small("原文");var replay=Small("再生");var remove=Small("削除");var assess=Small("評価");
        var retryTranslation=Small("翻訳を取得");
        var translationProgress=new ProgressBar{IsIndeterminate=true,Height=4,Foreground=Color("#99F6E4"),IsVisible=false};
        var assessmentProgress=new ProgressBar{IsIndeterminate=true,Height=4,Foreground=Color("#99F6E4"),IsVisible=false};
        var assessmentWaiting=new TextBlock{Text="評価中…",FontSize=12,Foreground=Brushes.White,IsVisible=false};
        bool missingTranslation=item.Turns.Any(t=>string.IsNullOrWhiteSpace(t.Text));
        void ToggleColor(Button b,bool active){b.Background=Color(active?"#147D75":"#293746");b.Foreground=Brushes.White;b.BorderBrush=Color(active?"#A7F3D0":"#738699");b.BorderThickness=new Thickness(1);}
        Action? feedbackTextRefresh=null;
        void RefreshStatus(){
            bool busy=evaluating?.Invoke()==true;
            assess.IsEnabled=!busy;ToggleColor(assess,assessmentOpen||busy);
            assessmentProgress.IsVisible=assessmentWaiting.IsVisible=busy;
            feedbackTextRefresh?.Invoke();
            bool translatingNow=translating?.Invoke()==true;
            translationProgress.IsVisible=translationVisible&&missingTranslation&&translatingNow;
            retryTranslation.IsVisible=translationVisible&&missingTranslation&&!translatingNow&&fetchTranslation!=null;
        }

        bool cached=item.Turns.All(t=>PracticeAssessment.IsCached(t.Feedback));
        var feedbackText=new TextBlock{Text=string.Join("\n\n",item.Turns.Select(t=>t.Feedback).Where(x=>x.Length>0)),FontSize=13,Foreground=Color(item.Turns.Any(t=>t.Feedback.StartsWith("修正が必要",StringComparison.Ordinal))?"#FCA5A5":item.Turns.Any(t=>t.Feedback.StartsWith("改善できます",StringComparison.Ordinal))?"#FDE68A":cached?"#86EFAC":"#F1F5F9"),TextWrapping=TextWrapping.Wrap,IsVisible=assessmentOpen&&evaluate!=null};
        var examples=item.Turns.Where(t=>PracticeAssessment.IsCached(t.Feedback)).Select(t=>t.Feedback.Split('\n')[1]).Where(t=>t.Length>0).ToArray();
        var exampleReplay=Small("お手本再生");exampleReplay.IsVisible=assessmentOpen&&examples.Length>0&&evaluate!=null;
        exampleReplay.Click+=async(_,_)=>await replayCard(practiceLanguage,examples);
        assess.IsVisible=evaluate!=null;
        feedbackTextRefresh=()=>{bool busy=evaluating?.Invoke()==true;feedbackText.IsVisible=assessmentOpen&&evaluate!=null&&!busy&&!string.IsNullOrWhiteSpace(feedbackText.Text);exampleReplay.IsVisible=assessmentOpen&&examples.Length>0&&evaluate!=null&&!busy;};
        assess.Click+=async(_,_)=>{
            if(evaluate==null)return;
            if(cached){assessmentOpen=!assessmentOpen;setAssessmentOpen?.Invoke(assessmentOpen);RefreshStatus();return;}
            assessmentOpen=true;setAssessmentOpen?.Invoke(true);feedbackText.Text="";
            try{var message=await evaluate();if(message!=null)feedbackText.Text=message;}finally{RefreshStatus();}
        };
        var cancel=Small(english?"Cancel":"取消");var confirm=Small(english?"Delete?":"削除する");
        confirm.Background=Color("#963D42");confirm.Foreground=Brushes.White;
        var tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,Children={original,swap,replay,assess,remove}};
        var confirmation=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,Children={cancel,confirm},IsVisible=false};
        var actions=new Grid{Children={tools,confirmation}};
        void Confirming(bool value){tools.IsVisible=!value;confirmation.IsVisible=value;}
        var touch=new Border{Background=Brushes.Transparent,Child=text};
        void Refresh(){
            label.Text=caption(false);
            ToggleColor(original,originalVisible);ToggleColor(swap,translationVisible);
            Avalonia.Automation.AutomationProperties.SetName(original,originalVisible?"原文を隠す":"原文を表示");
            Avalonia.Automation.AutomationProperties.SetName(swap,translationVisible?"翻訳を隠す":"翻訳を表示");
            swap.IsEnabled=true;
            replay.IsEnabled=item.Texts(false).Any(p=>p.Length>0);
            text.Text=Display();touch.IsVisible=!string.IsNullOrWhiteSpace(text.Text);RefreshStatus();
        }
        Refresh();
        async Task Copy(){try{var clipboard=TopLevel.GetTopLevel(owner)?.Clipboard;if(clipboard==null)throw new InvalidOperationException();if(!originalVisible&&!translationVisible)return;await clipboard.SetTextAsync(Display());label.Text=(english?"Copied":"コピー済み")+" · "+Language().ToUpperInvariant();}catch{label.Text=english?"Copy failed":"コピー失敗";}}
        Avalonia.Input.Gestures.SetIsHoldingEnabled(touch,true);
        touch.Holding+=async(_,args)=>{if(args.HoldingState==Avalonia.Input.HoldingState.Started){args.Handled=true;await Copy();}};
        swap.Click+=async(_,_)=>{translationVisible=!translationVisible;Refresh();if(translationVisible&&missingTranslation&&translating?.Invoke()!=true&&fetchTranslation!=null)await fetchTranslation();};
        retryTranslation.Click+=async(_,_)=>{if(fetchTranslation!=null)await fetchTranslation();};
        original.Click+=(_,_)=>{originalVisible=!originalVisible;Refresh();};
        replay.Click+=async(_,_)=>await replayCard(item.SourceLanguage,item.Texts(false).Where(p=>p.Length>0).ToArray());
        remove.Click+=(_,_)=>Confirming(true);
        cancel.Click+=(_,_)=>Confirming(false);
        confirm.Click+=(_,_)=>delete();
        var header=new StackPanel{Spacing=1,Children={label,actions}};
        var content = new StackPanel { Spacing=1, Children={header,touch} };
        content.Children.Add(translationProgress);content.Children.Add(retryTranslation);
        if(evaluate!=null){content.Children.Add(assessmentWaiting);content.Children.Add(assessmentProgress);content.Children.Add(feedbackText);content.Children.Add(exampleReplay);}
        var card=new Border{Tag=translated,BorderBrush=Color("#8297A7"),CornerRadius=new CornerRadius(7),Padding=new Thickness(6,2),Child=content};
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions("*,7*,*")};
        PositionHistoryCard(card,chat,translated);row.Children.Add(card);
        return new HistoryView(item,row,()=>showTranslation,()=>(originalVisible,translationVisible),RefreshStatus);
    }

}
