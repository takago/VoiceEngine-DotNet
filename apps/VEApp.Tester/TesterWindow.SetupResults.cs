using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VoiceEngine.Tester;

public sealed partial class TesterWindow
{
    readonly TextBlock profileStatus=Label("保存済み調整結果：未確認");
    readonly TextBlock resultSummary=Label("");
    readonly StackPanel resultTable=new(){Spacing=0,IsVisible=false};
    string savedReport="",comparisonReport="",comparisonPrevious="",comparisonState="";
    bool hasComparison;

    void ClearResultComparison()
    {
        hasComparison=false;comparisonReport=comparisonPrevious=comparisonState="";
        RenderResultTable();
    }
    void ShowResultComparison(string report)
    {
        hasComparison=true;comparisonPrevious=savedReport;comparisonReport=report;comparisonState="未保存";
        RenderResultTable();
    }
    void RenderResultTable()
    {
        // Rebuilt only on a profile refresh or result transition, never on the 100 ms tick.
        var before=SetupQuality.Rows(hasComparison?comparisonPrevious:savedReport);
        var after=SetupQuality.Rows(comparisonReport);
        resultTable.Children.Clear();
        resultTable.IsVisible=hasComparison||!string.IsNullOrWhiteSpace(savedReport);
        resultSummary.IsVisible=resultTable.IsVisible;
        if(!resultTable.IsVisible){resultSummary.Text="";return;}
        var evaluated=hasComparison?after:before;
        resultSummary.Text=(hasComparison?"今回の測定結果（"+comparisonState+"）":"保存済み結果")+"："+(SetupQuality.Overall(evaluated)??"参考評価なし（測定値不足）");
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions(hasComparison?"1.6*,1.25*,1.25*,1.15*":"1.6*,1.5*,1.15*")};
        void Cell(int row,int column,string text,bool bold=false)
        {
            var label=Label(text);label.Margin=new Thickness(6,3);
            if(bold)label.FontWeight=FontWeight.SemiBold;
            var border=new Border{Child=label,BorderThickness=new Thickness(column==0?1:0,row==0?1:0,1,1),BorderBrush=Brushes.Gray};
            Grid.SetRow(border,row);Grid.SetColumn(border,column);grid.Children.Add(border);
        }
        void AddRow()=>grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        string Value(SetupQuality.Metric m)=>m.Grade.Length==0?m.Value:m.Value+" / "+m.Grade;
        AddRow();Cell(0,0,"測定項目",true);Cell(0,1,hasComparison?"測定前の保存値":"保存済み",true);
        if(hasComparison)Cell(0,2,"今回（"+comparisonState+"）",true);
        Cell(0,hasComparison?3:2,"良好の目安・区分",true);
        for(int i=0;i<before.Length;i++){
            AddRow();int row=i+1;Cell(row,0,before[i].Name,i<4);Cell(row,1,Value(before[i]));
            if(hasComparison)Cell(row,2,Value(after[i]));Cell(row,hasComparison?3:2,before[i].Target);
        }
        resultTable.Children.Add(grid);
        resultTable.Children.Add(Label("—：未保存・測定値なし・未対応形式．良好の目安は暫定の開発用指標です．合成評価は実会話の品質を保証しません．"));
        // Preserve unrecognized/partial reports verbatim, instead of silently dropping information.
        if(SetupQuality.Overall(before)==null&&!string.IsNullOrWhiteSpace(hasComparison?comparisonPrevious:savedReport))
            resultTable.Children.Add(new Expander{Header="測定前・保存済みの原文",Content=Label(hasComparison?comparisonPrevious:savedReport)});
        if(hasComparison&&SetupQuality.Overall(after)==null&&!string.IsNullOrWhiteSpace(comparisonReport))
            resultTable.Children.Add(new Expander{Header="今回の測定結果の原文",Content=Label(comparisonReport)});
    }
}
