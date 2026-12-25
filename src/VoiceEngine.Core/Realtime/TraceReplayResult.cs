using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace VoiceEngine.Core.Realtime;

public sealed class TraceReplayMetric
{
    public string Name {get;}
    public double? Value {get;}
    public string Unit {get;}
    readonly string format;
    internal TraceReplayMetric(string name,double? value,string unit,string format){Name=name;Value=value;Unit=unit;this.format=format;}
    public string Display=>Value.HasValue?Value.Value.ToString(format,CultureInfo.InvariantCulture)+(Unit.Length==0?"":" "+Unit):"—";
}

public sealed class TraceReplayResult
{
    readonly List<TraceReplayMetric> metrics=new();
    public IReadOnlyList<TraceReplayMetric> Metrics=>metrics.AsReadOnly();
    public string OutputPath {get;}
    public bool Synthetic {get;}
    internal TraceReplayResult(string path,bool synthetic,bool profile,bool timing,int resets,int unmatched,int other,int gaps,string? stressName=null)
    {
        OutputPath=path;Synthetic=synthetic;
        Add("保存プロファイル使用",profile?1:0,"","F0");Add("時刻・再生状態あり",timing?1:0,"","F0");
        Add("capture_reset適用",resets,"","F0");Add("capture_reset未適用",unmatched,"","F0");Add("その他の未再現イベント",other,"","F0");Add("時刻不連続",gaps,"","F0");
        Summary=(stressName!=null?"合成ストレス試験："+stressName+"．既知の近端信号・固定シード・近似音響モデル．実会話品質の保証ではありません．":synthetic?"合成試験：固定の理想線形音響経路・既知の近端信号．実会話品質の保証ではありません．":"実録音：開始前DSP状態なし・近似再現．録音OUTとの差は処理時刻で比較し，先読みの差も含みます．")+"\n"+
            (profile?"保存／合成プロファイル使用．":"プロファイルなし：DSP単体試験であり，実会話の半二重保護は再現しません．")+"\n"+
            (timing?"時刻・再生状態を使用．":"CSVなし：連続時刻・参照から推定した再生状態を使用．")+" capture_resetのみ完全一致時刻で適用．その他のイベントは再現しません．\n"+path;
    }
    public string Summary {get;}
    internal void Add(string name,double? value,string unit,string format="F1")=>metrics.Add(new TraceReplayMetric(name,value,unit,format));
}

public sealed class TraceReplayComparison
{
    public TraceReplayResult? Baseline {get;}
    public TraceReplayResult Current {get;}
    public string CsvPath {get;}
    internal TraceReplayComparison(TraceReplayResult? baseline,TraceReplayResult current,string csv){Baseline=baseline;Current=current;CsvPath=csv;}
    internal void Save()
    {
        using var stream=new FileStream(CsvPath,FileMode.CreateNew,FileAccess.Write);
        using var w=new StreamWriter(stream);
        w.WriteLine("metric,unit,baseline,current");
        static string Q(string s)=>"\""+s.Replace("\"","\"\"")+"\"";
        static string V(double? x)=>x?.ToString("R",CultureInfo.InvariantCulture)??"";
        var current=Current.Metrics;var baseline=Baseline?.Metrics;
        for(int i=0;i<current.Count;i++)w.WriteLine(Q(current[i].Name)+","+Q(current[i].Unit)+","+V(baseline?[i].Value)+","+V(current[i].Value));
    }
}
