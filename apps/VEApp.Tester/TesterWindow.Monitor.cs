using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using VoiceEngine.Core.Realtime;

namespace VoiceEngine.Tester;

public sealed partial class TesterWindow
{
    static readonly string[] WaveNames={"MIC マイク入力","REF 再生参照","AEC エコー除去後","OUT 最終ローカルPCM"};
    readonly TextBlock[] waveLabels=WaveNames.Select(Label).ToArray();
    readonly TextBlock timeAxis=Label(""),activeTuning=Label("実行中の設定：未取得"),eventText=Label("");
    // Bounded by the fixed-height row in MonitorPanel; text must never resize the wave rows.
    readonly ScrollViewer dialogScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    bool dialogFollowQueued;
    double DialogBottomGap()=>Math.Max(0,dialogScroll.Extent.Height-dialogScroll.Viewport.Height-dialogScroll.Offset.Y);
    void UpdateDialog(string text)
    {
        if(dialog.Text==text)return;
        bool follow=DialogBottomGap()<=12;
        dialog.Text=text;
        // Follow streaming text only when already reading the end. Defer until layout.
        if(!follow||dialogFollowQueued)return;
        dialogFollowQueued=true;
        Dispatcher.UIThread.Post(()=>{
            dialogFollowQueued=false;
            if(tabs.SelectedIndex==0)dialogScroll.ScrollToEnd();
        },DispatcherPriority.Background);
    }
    TimeSpan cpuBefore;
    long cpuTick,workingSet,managedHeap;
    double cpuPercent;

    void ClearMonitorView()
    {
        foreach(var wave in waves)wave.Update(null);
        flags.Update(null);
        for(int i=0;i<4;i++)waveLabels[i].Text=WaveNames[i];
        metrics.Text=transport.Text=timeAxis.Text=eventText.Text="";
        activeTuning.Text="実行中の設定：未取得";
    }
    static string OnOff(bool value)=>value?"ON":"OFF";
    static string Level(AudioSignalLevel level)=>$"RMS {level.RmsDbfs:F1} / peak {level.PeakDbfs:F1} dBFS";
    static string EventLine(AudioMonitorEvent e,long end)
    {
        double delta=(e.Timestamp-end)/24000.0;
        string offset=e.CaptureStart is long start?$" | capture {(start-end)/24000.0:+0.000;-0.000;0.000}s | {e.Samples} samples":"";
        return $"{delta:+0.000;-0.000;0.000}s  {e.Name}{offset}";
    }
    void UpdateMonitor(AudioMonitor m)
    {
        var n=double.Parse((string?)seconds.SelectedItem??"2",CultureInfo.InvariantCulture);
        var snapshot=m.Snapshot(n,600);
        foreach(var w in waves)w.Update(snapshot);
        flags.Update(snapshot);
        if(snapshot.Frames.Length>0){
            var f=snapshot.Frames[^1];var d=f.Aec;
            for(int i=0;i<4;i++)waveLabels[i].Text=WaveNames[i]+"\n"+(f.SetupMode&&i>=2?"計測対象外":Level(snapshot.LatestLevels[i]));
            timeAxis.Text=$"{(engine==null?"最終／再現データ":"表示範囲")} {(snapshot.EndTimestamp-snapshot.StartTimestamp)/24000.0:F3} s（左：過去 / 右：最新） | 欠落 {snapshot.MissingSamples/24.0:F1} ms（茶色） | 時刻再始動 {snapshot.TimelineResets}";
            if(f.SetupMode){
                metrics.Text="調整中：MIC / REFのみ有効．AEC / OUTは計測対象外．";
                activeTuning.Text="音声調整中：会話設定は未適用．";
            }else{
                metrics.Text=$"AEC {(d.DelayLocked?"locked":"search")} | delay {(d.DelayLocked?$"{d.DelayMs:F1} ms":"—")} | ERLE {(d.ErleValid?$"{d.ErleDb:F1} dB（linear {d.LinearErleDb:F1}）":"—")} | VAD {f.VadConfidence:F2} | DTD {f.Aec.DoubleTalk} | echo {f.EchoDominant} | coherence {f.Coherence:F2}\n"+
                    $"ローカル保護 {f.SendProtected} | 許可 {f.SendAllowed} | 確認 {f.SendConfirmed} | REF欠落 {f.ReferenceMissing} samples（履歴全体，無再生も含む）";
                var times=snapshot.Frames.Where(x=>!x.SetupMode).Select(x=>x.FrameMs).OrderBy(x=>x).ToArray();
                if(times.Length>0)metrics.Text+=$"\nCapture 平均 {times.Average():F2} / P95 {times[(int)Math.Ceiling(times.Length*.95)-1]:F2} / P99 {times[(int)Math.Ceiling(times.Length*.99)-1]:F2} / max {times[^1]:F2} ms | DSP最新 {d.ProcessingMs:F2} ms / 10 ms（Captureは波形計測を除く）";
                activeTuning.Text=$"実効設定（最終取得フレーム）：感度 {f.Sensitivity:F2} | VAD {OnOff(f.VadEnabled)} | DTD停止設定 {OnOff(f.HoldOnDoubleTalk)} | ログ {OnOff(f.LogEvents)}\nLookahead {f.LookaheadMs} ms | プロファイル {f.ProfileVerified} | 係数固定 {f.CoefficientsProtected}．入力欄は変更候補です．";
                metrics.Text+=$"\n感度 {f.Sensitivity:F2} | Lookahead {f.LookaheadMs} ms | profile {f.ProfileVerified} | 係数固定 {f.CoefficientsProtected}．OUTは遅延後のローカルPCM（実送信とは別）．";
            }
            if(tabs.SelectedIndex==3)eventText.Text="直近のイベント（最新計測フレーム末尾を0秒とする．記録順，PCM/発話内容なし）\n"+
                string.Join("\n",m.RecentEvents(8).Select(e=>EventLine(e,snapshot.EndTimestamp)))+"\n\n直近の送信イベント\n"+
                string.Join("\n",m.RecentEvents(5,true).Select(e=>EventLine(e,snapshot.EndTimestamp)));
        }
        string admission=engine==null?"最終／再現データ":engine.MicMuted?"マイクミュート":engine.AudioProcessing.ProfileBypassed?"診断：保存済み結果不使用・半二重保護":engine.AudioProcessing.ProfileLoadFailed?"未調整：半二重保護":engine.HalfDuplex?"半二重":"接続中";
        transport.Text=$"{admission} | PCM chunk: queue {snapshot.Queued} | sent {snapshot.Sent} | withheld {snapshot.Withheld} | drop {snapshot.Dropped} | clear {snapshot.Cleared} | monitor skip {snapshot.Skipped} | event skip {m.SkippedEvents}";
    }
    void UpdatePerformance()
    {
        long now=Stopwatch.GetTimestamp();
        if(cpuTick==0||((now-cpuTick)/(double)Stopwatch.Frequency)>=1){
            process.Refresh();var cpu=process.TotalProcessorTime;
            if(cpuTick!=0)cpuPercent=(cpu-cpuBefore).TotalSeconds/((now-cpuTick)/(double)Stopwatch.Frequency)*100;
            cpuBefore=cpu;cpuTick=now;
            workingSet=process.WorkingSet64;
            managedHeap=GC.GetTotalMemory(false); // estimate of managed live allocations, no forced collection
        }
        performance.Text=$"CPU {cpuPercent:F1}%（1コア=100%） | WS {workingSet/1048576.0:F1} MiB | managed {managedHeap/1048576.0:F1} MiB（推定） | GC {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} | capture drop {audio?.CaptureDrops??0} | callback flags {audio?.CallbackFlags??0} | render shortage {audio?.UnderrunFrames??0} | queued packets {audio?.QueuedPlaybackPackets??0} | {engine?.Status??"idle"}";
    }
}
