using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceEngine.Tester;

// Presentation only: the profile format stores a human-readable report.
// Missing/invalid numbers never become zero or a guessed grade.
internal static class SetupQuality
{
    internal sealed record Metric(string Name,string Value,string Grade,string Target);
    const string Number=@"([+-]?\d+(?:[.,]\d+)?)";
    static double? Read(string report,string label,string unit)
    {
        var m=Regex.Match(report,Regex.Escape(label)+@"\s+"+Number+@"\s*"+Regex.Escape(unit)+@"(?=\s*(?:/|\r?\n|$|[（）()]))",RegexOptions.CultureInvariant);
        return m.Success&&double.TryParse(m.Groups[1].Value.Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double value)&&double.IsFinite(value)?value:null;
    }
    static Metric Row(string report,string name,string label,string unit,string format,string target,Func<double,string>? grade=null,double min=double.NegativeInfinity,double max=double.PositiveInfinity)
    {
        double? value=Read(report,label,unit);
        if(value is not double v||v<min||v>max)return new(name,"—","",target);
        string suffix=unit=="%"?unit:unit.Length==0?"":" "+unit;
        return new(name,v.ToString(format,CultureInfo.InvariantCulture)+suffix,grade?.Invoke(v)??"",target);
    }
    internal static Metric[] Rows(string report)=>new[]{
        Row(report,"エコー除去量 (ERLE)","ERLE","dB","F1","20 dB以上",v=>v>=20?"良好":v>=10?"要確認":"要改善"),
        Row(report,"発話保持（合成）","最終PCMの発話保持","%","F0","80%以上",v=>v>=80?"良好":v>=60?"要確認":"要改善",0,100),
        Row(report,"エコー漏れ（合成）","エコー漏れ","%","F0","1%以下",v=>v<=1?"良好":v<=5?"要確認":"要改善",0,100),
        Row(report,"冒頭欠落（合成）","冒頭欠落","ms","F0","50 ms以下",v=>v<=50?"良好":v<=100?"要確認":"要改善",0),
        Row(report,"雑音補正参考 ERLE","雑音補正参考","dB","F1","参考値"),
        Row(report,"推定遅延","遅延","ms","F1","参考値",min:0),
        Row(report,"相関","相関","","F2","参考値",min:-1,max:1),
        Row(report,"VAD感度","VAD感度","","F2","調整値",min:0,max:1),
        Row(report,"先読み","先読み","ms","F0","調整値",min:0),
        Row(report,"同時発話区間の有音","同時発話区間の有音","ms","F0","正解ラベルなし",min:0)
    };
    internal static string? Overall(Metric[] rows)
    {
        var grades=rows.Take(4).Select(r=>r.Grade).ToArray();
        if(grades.Length!=4||grades.Any(string.IsNullOrEmpty))return null;
        return grades.Contains("要改善")?"要改善（実際の会話で確認）":grades.Contains("要確認")?"要確認（実際の会話で確認）":"参考指標は良好（実際の会話で確認）";
    }
    // Keep invalid/unconfirmed profile metadata from being interpreted as a report.
    internal static string SavedReport(string description)
    {
        if(!description.StartsWith("保存済み：",StringComparison.Ordinal))return "";
        var parts=description.Split('\n',3);
        return parts.Length==3?parts[2]:"";
    }
    internal static string? Assess(string report)
    {
        var rows=Rows(report);var overall=Overall(rows);
        if(overall==null)return null;
        string[] names={"エコー除去量","発話保持","エコー漏れ","冒頭欠落"};
        return "参考評価："+overall+"\n"+string.Join("\n",rows.Take(4).Select((r,i)=>$"{names[i]} {r.Value}：{r.Grade}（{r.Target}を目安）"))+"\n発話保持・漏れ・欠落は合成評価です．実会話・音声認識の精度を保証しません．";
    }
}
