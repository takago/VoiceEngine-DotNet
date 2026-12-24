using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Button = Avalonia.Controls.Button;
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
    internal sealed record HistoryView(ConversationHistory.Card Card, Grid Row, Func<bool> ShowingTranslation);

    internal static void RefreshPanel(StackPanel panel, ScrollViewer scroll, Dictionary<long,HistoryView> views, HistoryMode mode, ConversationHistory conversation, bool english, bool scrollToEnd, Func<ConversationHistory.Card,bool> isPartner, Func<ConversationHistory.Card,bool,bool> initialTranslation, Func<ConversationHistory.Card,bool,bool,bool,HistoryView> buildCard)
    {
        var cards=conversation.GetCards(mode);
        var ids=cards.Select(c=>c.Id).ToHashSet();
        foreach(var id in views.Keys.Where(id=>!ids.Contains(id)).ToArray()){panel.Children.Remove(views[id].Row);views.Remove(id);}
        for(int i=0;i<cards.Count;i++){
            var item=cards[i];bool translated=isPartner(item);
            if(!views.TryGetValue(item.Id,out var view)||!view.Card.TurnIds.SequenceEqual(item.TurnIds)){
                bool show=view?.ShowingTranslation()??initialTranslation(item,translated);
                if(view!=null)panel.Children.Remove(view.Row);
                view=buildCard(item,english,translated,show);views[item.Id]=view;panel.Children.Insert(i,view.Row);
            }
            var card=(Border)view.Row.Children[0];PositionHistoryCard(card,mode==HistoryMode.Chat,translated);bool latest=i==cards.Count-1;
            // Keep the speaker's color even when the displayed language changes.
            // Blue = self / learner; neutral gray = partner / AI.
            card.Background=Color(latest?(translated?"#606060":"#2E6593"):(translated?"#414141":"#214E78"));
            card.BorderBrush=Color(translated?"#999999":"#9ACBF5");
            card.BorderThickness=new Thickness(latest?1:0);
        }
        if(scrollToEnd)Dispatcher.UIThread.Post(()=>scroll.ScrollToEnd(),DispatcherPriority.Background);
    }

    internal static HistoryView BuildHistoryCard(Control owner, ConversationHistory.Card item, bool english, bool translated, bool showTranslation, bool chat, Func<bool,string> caption, Func<string,IReadOnlyList<string>,Task> replayCard, Action delete, string? feedback = null)
    {
        string[] Parts()=>item.Texts(showTranslation);
        string Display()=>string.Join("\n",Parts());
        string Language()=>item.Language(showTranslation);
        var label=new TextBlock{FontSize=11,Foreground=Color("#F1F5F9"),VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
        var text=new TextBlock{IsHitTestVisible=false,TextWrapping=TextWrapping.Wrap,FontSize=18,Foreground=Brushes.White};
        Button Small(string title){var button=new Button();TextButton(button,title,34);button.FontSize=12;button.MinWidth=0;button.Padding=new Thickness(5,1);button.HorizontalAlignment=HorizontalAlignment.Right;button.CornerRadius=new CornerRadius(5);return button;}
        var swap=Small("");var replay=Small(english?"Replay":"再生");var remove=Small(english?"Delete":"削除");
        var cancel=Small(english?"Cancel":"取消");var confirm=Small(english?"Delete?":"削除する");
        confirm.Background=Color("#963D42");confirm.Foreground=Brushes.White;
        var tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,Children={swap,replay,remove}};
        var confirmation=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,Children={cancel,confirm},IsVisible=false};
        var actions=new Grid{Children={tools,confirmation}};
        void Confirming(bool value){tools.IsVisible=!value;confirmation.IsVisible=value;}
        void Refresh(){
            label.Text=caption(showTranslation);
            swap.Content=english?(showTranslation?"Original":"Translate"):(showTranslation?"原文":"翻訳");
            Avalonia.Automation.AutomationProperties.SetName(swap,(string)swap.Content);
            text.Text=Display();
        }
        Refresh();
        async Task Copy(){try{var clipboard=TopLevel.GetTopLevel(owner)?.Clipboard;if(clipboard==null)throw new InvalidOperationException();await clipboard.SetTextAsync(Display());label.Text=(english?"Copied":"コピー済み")+" · "+Language().ToUpperInvariant();}catch{label.Text=english?"Copy failed":"コピー失敗";}}
        var touch=new Border{Background=Brushes.Transparent,Child=text};
        Avalonia.Input.Gestures.SetIsHoldingEnabled(touch,true);
        touch.Holding+=async(_,args)=>{if(args.HoldingState==Avalonia.Input.HoldingState.Started){args.Handled=true;await Copy();}};
        swap.Click+=(_,_)=>{showTranslation=!showTranslation;Refresh();};
        replay.Click+=async(_,_)=>await replayCard(Language(),Parts());
        remove.Click+=(_,_)=>Confirming(true);
        cancel.Click+=(_,_)=>Confirming(false);
        confirm.Click+=(_,_)=>delete();
        var header=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=3};header.Children.Add(label);Grid.SetColumn(actions,1);header.Children.Add(actions);
        var content = new StackPanel { Spacing=1, Children={header,touch} };
        if (feedback != null) content.Children.Add(new TextBlock { Text="改善案："+feedback, IsVisible=feedback.Length>0, FontSize=13, Foreground=Color("#E0F0CE"), TextWrapping=TextWrapping.Wrap });
        var card=new Border{Tag=translated,BorderBrush=Color("#8297A7"),CornerRadius=new CornerRadius(7),Padding=new Thickness(6,2),Child=content};
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions("*,7*,*")};
        PositionHistoryCard(card,chat,translated);row.Children.Add(card);
        return new HistoryView(item,row,()=>showTranslation);
    }

}
