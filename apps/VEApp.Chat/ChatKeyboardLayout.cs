using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Grid = Avalonia.Controls.Grid;
using Control = Avalonia.Controls.Control;
using StackPanel = Avalonia.Controls.StackPanel;

namespace VoiceEngine.Chat;

public sealed partial class ChatView
{
    // Android IME insets and focus visibility; uses existing UI timer.
    void ConfigureKeyboardLayout(Grid pages, StackPanel header, Grid followRow)
    {
        // Android <= 14: AdjustResize handles non-edge-to-edge windows. Android 15+
        // may force edge-to-edge, in which case Avalonia's automatic safe area
        // covers system bars but not the IME. OccludedRect is in logical units
        // and AndroidInsetsManager already subtracts the navigation bar inset.
        // Reuse the existing 100 ms UI timer to observe final/animated insets.
        // Do not change UserControl.Padding (Avalonia owns its safe area).
        bool keyboardWasOpen=false;
        double keyboardMargin=0;
        void UpdateKeyboardLayout()
        {
            var top=TopLevel.GetTopLevel(this);
            var pane=top?.InputPane;
            if(pane==null)return;
            var height=pane.OccludedRect.Height;
            bool open=pane.State==Avalonia.Controls.Platform.InputPaneState.Open||height>1;
            double bottom=top?.InsetsManager?.DisplayEdgeToEdge==true&&open&&double.IsFinite(height)
                ?Math.Max(0,height):0;
            bool changed=Math.Abs(bottom-keyboardMargin)>0.5||open!=keyboardWasOpen;
            if(!changed)return;
            keyboardMargin=bottom;keyboardWasOpen=open;
            pages.Margin=new Thickness(0,0,0,bottom);
            // Keep the composer visible even in landscape/small windows.
            // The conversation controls return when the IME closes.
            header.IsVisible=!open;
            followRow.IsVisible=!open;
            if(chatVisible)FollowEnd();
            else Dispatcher.UIThread.Post(()=>{
                if(!chatVisible&&TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused)
                    focused.BringIntoView();
            },DispatcherPriority.Background);
        }
        timer.Tick+=(_,_)=>UpdateKeyboardLayout();

    }
}
