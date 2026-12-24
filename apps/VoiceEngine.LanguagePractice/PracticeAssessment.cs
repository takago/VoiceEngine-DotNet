namespace VoiceEngine.LanguagePractice;

// Small text contract, independent of dialogue. Unknown responses are not rated.
internal sealed record PracticeAssessment(string Rating,string Example,string Explanation)
{
    public string Caption=>Rating switch {"NATURAL"=>"自然な表現", "IMPROVE"=>"改善できます", "CORRECT"=>"修正が必要", _=>"評価未取得"};
    public string Color=>Rating switch {"NATURAL"=>"#86EFAC", "IMPROVE"=>"#FDE68A", "CORRECT"=>"#FCA5A5", _=>"#CBD5E1"};
    public string Summary=>Caption+"\n"+Example+"\n"+Explanation;
    public static bool IsCached(string text){var lines=text.Split('\n');return lines.Length==3&&lines[0] is ("自然な表現" or "改善できます" or "修正が必要")&&lines[1].Length>0&&lines[2].Length>0;}
    public static PracticeAssessment Parse(string raw)
    {
        var lines=PracticeProtocol.PlainText(raw,1000).Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(lines.Length!=3||lines[0] is not ("NATURAL" or "IMPROVE" or "CORRECT")||lines[1].Length>400||lines[2].Length>400)
            throw new FormatException("評価の形式を取得できませんでした．");
        return new(lines[0],lines[1],lines[2]);
    }
}

internal static class PracticeDisplay
{
    public static (bool Original,bool Translation) Initial(int mode)=>(mode!=2,mode==0);
    public static string Text(IEnumerable<string> original,IEnumerable<string> translation,bool showOriginal,bool showTranslation)
        =>string.Join("\n",(showOriginal?original:Array.Empty<string>()).Concat(showTranslation?translation:Array.Empty<string>()).Where(p=>!string.IsNullOrWhiteSpace(p)));
}
