using System.Net.WebSockets;
using System.Text.Json;
using System.Text;
using System.Diagnostics;

namespace VoiceEngine.Core.Realtime;

public sealed record RealtimeResponseSnapshot(long Epoch,string ResponseId,string Text,bool Completed,IReadOnlyList<string> Tools);

public sealed record RealtimeTool(string Name,string Description,JsonElement Parameters,Func<JsonElement,CancellationToken,Task<object>> Execute);

/// <summary>One connection, one ordered sender, one receiver. Dispose and create a new session after disconnect.</summary>
public sealed class RealtimeEngine : IDisposable
{
    readonly RealtimeSettings settings;
    readonly Func<Uri,string,bool,CancellationToken,Task<WebSocket>> connect;
    readonly Dictionary<string,RealtimeTool> tools=new(StringComparer.Ordinal);
    readonly HashSet<string> seen=new(StringComparer.Ordinal), ignored=new(StringComparer.Ordinal);
    readonly object gate=new();
    readonly RealtimeSendQueue outgoing=new();
    readonly Action<RealtimeSendQueue.Entry> onQueueDrop,onQueueClear;
    readonly SemaphoreSlim wake=new(0,1);
    bool wakeDisposed;
    readonly CancellationTokenSource life=new();
    readonly TaskCompletionSource<bool> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Stopwatch clock=Stopwatch.StartNew();
    string responseId="", status="Disconnected", assistant="", transcript="";
    bool busy,started,disposed,micMuted,awaitingResponse,toolRunning,inputActive,suppressNextResponse;
    bool inputResponsePending;
    string transcriptionItem="", conversationInputItem="";
    string? pendingTranscript;
    public bool HasPendingTranscription { get { lock(gate) return pendingTranscript!=null; } }
    // Exactly one committed utterance; microphone remains held until the caller releases it.
    public bool TryTakeTranscription(out string text)
    { lock(gate){text=pendingTranscript??"";pendingTranscript=null;return text.Length>0;} }
    int rounds,turn,captureEpoch;
    double deadline,inputDeadline;
    readonly PlaybackTimeline playback=new();
    readonly PlaybackLedger playbackLedger=new();
    long pendingRenderStart;
    public Task Completion { get; private set; } = Task.CompletedTask;
    bool responseAudio = true;
    string touchRequest="", touchResponse="";
    CancellationTokenSource? toolCancellation;
    readonly ResponseObservation observation = new();
    public RealtimeResponseSnapshot ResponseSnapshot { get { lock (gate) return observation.Snapshot; } }
    public AudioBuffer Audio {get;}
    public RealtimeAudioProcessor AudioProcessing {get;}
    public bool Connected=>ready.Task.Status==TaskStatus.RanToCompletion && !life.IsCancellationRequested;
    public string Status {get{lock(gate)return status;}}
    public string AssistantText {get{lock(gate)return assistant;}}
    public string UserText {get{lock(gate)return transcript;}}
    public bool Busy {get{lock(gate)return busy||toolRunning||awaitingResponse;}}
    /// <summary>Server VAD, transcription, or the following automatic response has not reached response.created.</summary>
    public bool InputPending {get{lock(gate)return inputActive||inputResponsePending||pendingTranscript!=null;}}
    /// <summary>Atomically hold the mic only when no input, response or playback is active and the observed response has not changed.</summary>
    public bool TryHoldMicrophoneWhenIdle(long epoch,string observedId)
    {
        lock(gate){var snapshot=observation.Snapshot;
            if(!Connected||micMuted||busy||awaitingResponse||toolRunning||inputActive||inputResponsePending||pendingTranscript!=null||PlaybackActive||snapshot.Epoch!=epoch||snapshot.ResponseId!=observedId)return false;
            micMuted=true;DropMic();QueueEvent(new {type="input_audio_buffer.clear"});return true;
        }
    }
    public bool HalfDuplex=>settings.HalfDuplex;
    public bool MicMuted {get{lock(gate)return micMuted;}set{lock(gate){if(micMuted==value)return;micMuted=value;if(value){DropMic();if(Connected)QueueEvent(new {type="input_audio_buffer.clear"});}else{captureEpoch++;AudioProcessing.RequestCaptureReset();}}}}
    public long DroppedMicFrames {get{lock(gate)return outgoing.DroppedAudio;}}
    public bool PlaybackActive {get{lock(gate)return playback.Active(Audio.Count,clock.Elapsed.TotalSeconds);}}
    public string PlaybackState {get{lock(gate)return playback.State(Audio.Count,clock.Elapsed.TotalSeconds);}}
    public RealtimeEngine(RealtimeSettings settings,Func<Uri,string,bool,CancellationToken,Task<WebSocket>>? connect=null)
    {if(settings==null)throw new ArgumentNullException(nameof(settings));onQueueDrop=OnQueueDrop;onQueueClear=OnQueueClear;this.settings=settings.WithAudioMode(settings.AudioMode);this.connect=connect??VoiceWebSocketTransport.ConnectStandardAsync;Audio=new AudioBuffer(settings.PlaybackBufferSeconds);AudioProcessing=new RealtimeAudioProcessor(settings.AudioMode,settings.AecTaps,settings.AecMaxDelayMs,settings.AecHoldAdaptationOnDoubleTalk,settings.AecOnsetLookaheadMs,settings.AecNearEndVadEnabled,settings.AecNearEndVadSensitivity){EventLogging=settings.AecLogEvents};}
    public void Register(RealtimeTool tool){lock(gate){if(started||disposed)throw new InvalidOperationException("Register before connecting");tools.Add(tool.Name,tool);}}
    public Task ConnectAsync(string? extraInstructions=null)
    {
        lock(gate){if(AudioProcessing.Diagnostic!=null)throw new InvalidOperationException("Offline audio diagnostic cannot connect");if(disposed||started)throw new InvalidOperationException("Create a new RealtimeEngine for a new session");var uri=settings.Endpoint();started=true;status="Connecting";Completion=Task.Run(()=>Run(uri,extraInstructions??""));return ready.Task;}
    }
    void Signal(){if(!wakeDisposed&&wake.CurrentCount==0)wake.Release();}
    void DisposeWake(){if(!wakeDisposed){wakeDisposed=true;wake.Dispose();}}
    void QueueEvent(object e,bool audio=false,long? captureStart=null,int samples=0)
    {
        // Caller holds gate. Control order is never changed by dropping PCM.
        outgoing.Append(new RealtimeSendQueue.Entry(e,audio,captureStart,samples),onQueueDrop);Signal();
    }
    void OnQueueDrop(RealtimeSendQueue.Entry e)=>AudioProcessing.NoteTransport("queue_drop",e.CaptureStart,e.Samples);
    void OnQueueClear(RealtimeSendQueue.Entry e)=>AudioProcessing.NoteTransport("queue_clear",e.CaptureStart,e.Samples);
    void DropMic(){captureEpoch++;AudioProcessing.RequestCaptureReset();outgoing.DropAudio(onQueueClear);}
    // Device adapters supply timestamps and call this; SendPcm remains the raw transport API.
    public void LoadAudioSetup(string directory,string deviceKey)=>LoadAudioSetup(directory,deviceKey,false);
    public void LoadAudioSetup(string directory,string deviceKey,bool skipSavedProfile)=>AudioProcessing.LoadAudioSetup(directory,deviceKey,settings.AecRecordWav,settings.AecAutoTune,skipSavedProfile);
    public void SendCapturedPcm(byte[] pcm){
        if(AudioProcessing.Diagnostic!=null){AudioProcessing.ProcessCapture(pcm);return;}
        long renderStart=Interlocked.Exchange(ref pendingRenderStart,0);if(renderStart!=0)AudioProcessing.LogEvent("TTS render start",renderStart);
        bool canSend;int epoch;
        lock(gate){epoch=captureEpoch;canSend=Connected&&!micMuted;}
        if(!canSend)AudioProcessing.RequestCaptureReset();
        long? start=AudioProcessing.NextCaptureTimestamp;
        AudioProcessing.ProcessCapture(pcm,PlaybackActive);
        lock(gate){bool admitted=false;if(canSend&&epoch==captureEpoch)admitted=TrySendPcm(pcm,start);else AudioProcessing.RequestCaptureReset();AudioProcessing.NoteTransport(admitted?"queue_append":"capture_withheld",start,pcm.Length/2);}
    }
    public void SendPcm(byte[] pcm)=>TrySendPcm(pcm,null);
    // Return admission status for external, native-AEC PCM with a bounded replay queue.
    public bool TrySendRawPcm(byte[] pcm)=>TrySendPcm(pcm,null);
    bool TrySendPcm(byte[] pcm,long? captureStart)
    {
        if(pcm.Length==0||pcm.Length%2!=0||pcm.Length>48000)throw new ArgumentException("Invalid 24 kHz PCM chunk");
        lock(gate){if(!Connected||micMuted||((settings.HalfDuplex||AudioProcessing.ProfileLoadFailed)&&(busy||awaitingResponse||toolRunning||PlaybackActive)))return false;QueueEvent(new {type="input_audio_buffer.append",audio=Convert.ToBase64String(pcm)},true,captureStart,pcm.Length/2);return true;}
    }
    public bool SendText(string text,bool audio=true)
    {
        if(settings.TranscriptionOnly||string.IsNullOrWhiteSpace(text)||text.Length>16000)return false;
        if(settings.TextOnlyOutput)audio=false;
        lock(gate){if(!Connected||busy||awaitingResponse||toolRunning||inputActive||PlaybackActive)return false;DropMic();QueueEvent(new {type="input_audio_buffer.clear"});transcript=text;assistant="";rounds=0;turn++;observation.Boundary();responseAudio=audio;awaitingResponse=true;deadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;QueueEvent(new {type="conversation.item.create",item=new {type="message",role="user",content=new[]{new {type="input_text",text}}}});QueueEvent(new {type="response.create",response=new {output_modalities=new[]{audio?"audio":"text"}}});return true;}
    }
    /// <summary>Submit a short isolated speech reaction through the existing Realtime voice.
    /// No conversation item, tools, or performance-analysis observation. Never queue behind a busy turn.</summary>
    public bool TrySpeakTouch(string line)
    {
        if(settings.TextOnlyOutput||settings.TranscriptionOnly||string.IsNullOrWhiteSpace(line)||line.Length>100)return false;
        lock(gate){
            if(!Connected||busy||awaitingResponse||toolRunning||inputActive||PlaybackActive)return false;
            touchRequest="touch_"+Guid.NewGuid().ToString("N");
            responseAudio=true;awaitingResponse=true;deadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;
            QueueEvent(new {type="response.create",event_id=touchRequest,response=new {
                conversation="none",input=Array.Empty<object>(),tools=Array.Empty<object>(),tool_choice="none",metadata=new {motionai_touch=touchRequest},
                output_modalities=new[]{"audio"},instructions="次の短い日本語のセリフだけをそのまま自然に発声してください．説明や追加の言葉は不要です．\n"+line}});
            return true;
        }
    }
    // Called by audio adapters after delivering samples to their audio device.
    // Latency is a conservative playback guard for half duplex, not exact DAC time.
    public void MarkAudioDelivered(int samples,double deviceLatencySeconds=.15)=>MarkAudioDeliveredCore(samples,deviceLatencySeconds,null);
    // A callback may complete after Audio.Clear(). Do not resurrect playback from that old epoch.
    public void MarkAudioDelivered(int samples,double deviceLatencySeconds,int readEpoch)=>MarkAudioDeliveredCore(samples,deviceLatencySeconds,readEpoch);
    void MarkAudioDeliveredCore(int samples,double deviceLatencySeconds,int? readEpoch)
    {if(samples<=0)return;lock(gate){if(readEpoch.HasValue&&readEpoch.Value!=Audio.Epoch)return;if(disposed||life.IsCancellationRequested)return;playbackLedger.Delivered(samples,deviceLatencySeconds,clock.Elapsed.TotalSeconds);if(playback.Delivered(samples,deviceLatencySeconds,clock.Elapsed.TotalSeconds,AudioProcessing.ProfileLoadFailed)&&(AudioProcessing.EventLogging||AudioProcessing.TraceEnabled||AudioProcessing.Monitor!=null))Interlocked.Exchange(ref pendingRenderStart,RealtimeAudioProcessor.NowSamples);}}
    void ClearPlayback(){Audio.Clear();playback.Reset();playbackLedger.Reset();Interlocked.Exchange(ref pendingRenderStart,0);}
    public void Interrupt()
    {
        lock(gate){if(!Connected)return;DropMic();if(responseId.Length!=0&&busy)QueueEvent(new {type="response.cancel",response_id=responseId});else if(awaitingResponse){suppressNextResponse=true;QueueEvent(new {type="response.cancel"});}CancelLocal();QueueEvent(new {type="input_audio_buffer.clear"});status="Interrupted";}
    }
    void CancelLocal(){AudioProcessing.LogEvent("local playback cancelled");observation.Boundary();if(responseId.Length!=0)ignored.Add(responseId);foreach(var part in playbackLedger.Interrupt(clock.Elapsed.TotalSeconds))QueueEvent(new {type="conversation.item.truncate",item_id=part.Item,content_index=part.Index,audio_end_ms=part.Milliseconds});ClearPlayback();turn++;rounds=0;toolCancellation?.Cancel();}
    async Task Run(Uri uri,string extra)
    {
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(life.Token);timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var ws=await connect(uri,settings.ApiKey,settings.SkipTlsVerification,timeout.Token).ConfigureAwait(false);
            var defs=tools.Values.Select(t=>(object)new {type="function",name=t.Name,description=t.Description,parameters=t.Parameters});
            lock(gate){life.Token.ThrowIfCancellationRequested();QueueEvent(settings.Session(defs,settings.Instructions+"\n"+extra));}
            var sender=SendLoop(ws);var receiver=ReceiveLoop(ws);var watchdog=Watch();
            var first=await Task.WhenAny(sender,receiver,watchdog).ConfigureAwait(false);life.Cancel();
            try{ws.Abort();}catch{}
            try{await Task.WhenAll(sender,receiver,watchdog).ConfigureAwait(false);}catch{await first.ConfigureAwait(false);}
        }catch(OperationCanceledException)when(disposed){}catch(Exception e){string detail=ConnectionFailure(e);lock(gate){if(!disposed)status=detail;}Console.Error.WriteLine("[Realtime] "+detail);ready.TrySetException(e);}
        finally{life.Cancel();lock(gate){busy=awaitingResponse=toolRunning=inputActive=inputResponsePending=false;pendingTranscript=null;transcriptionItem="";DropMic();outgoing.Clear();ClearPlayback();toolCancellation?.Cancel();if(!status.StartsWith("Connection:",StringComparison.Ordinal))status="Disconnected";DisposeWake();}ready.TrySetCanceled();}
    }
    // Avoid printing arbitrary remote error strings or credentials. Local faults
    // carry a controlled message; remote close status is numeric only.
    static string ConnectionFailure(Exception e)
    {return e is RealtimeFault||(e is TimeoutException&&(e.Message=="session.updated timeout"||e.Message=="Realtime input timeout"||e.Message=="Realtime response timeout"))||(e is IOException&&(e.Message=="Audio playback queue overflow"||e.Message=="Realtime control queue overflow"||e.Message=="Realtime ID history limit; reconnect")) ? "Connection: "+e.Message : "Connection: "+e.GetType().Name;}
    sealed class RealtimeFault : IOException {public RealtimeFault(string reason):base(reason){}}
    async Task SendLoop(WebSocket ws)
    {
        while(!life.IsCancellationRequested){await wake.WaitAsync(life.Token).ConfigureAwait(false);while(true){RealtimeSendQueue.Entry entry;lock(gate){if(life.IsCancellationRequested||!outgoing.TryTake(out entry))break;}var bytes=JsonSerializer.SerializeToUtf8Bytes(entry.Event);await ws.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,life.Token).ConfigureAwait(false);if(entry.Audio)AudioProcessing.NoteTransport("websocket_send_completed",entry.CaptureStart,entry.Samples);}}
    }
    async Task ReceiveLoop(WebSocket ws)
    {
        var buffer=new byte[16384];using var message=new MemoryStream();
        while(!life.IsCancellationRequested){var result=await ws.ReceiveAsync(new ArraySegment<byte>(buffer),life.Token).ConfigureAwait(false);if(result.MessageType==WebSocketMessageType.Close)throw new RealtimeFault("Realtime closed (code "+(ws.CloseStatus.HasValue?((int)ws.CloseStatus.Value).ToString():"none")+")");if(result.MessageType!=WebSocketMessageType.Text)throw new RealtimeFault("Unexpected non-text Realtime event");if(message.Length+result.Count>32*1024*1024)throw new RealtimeFault("Realtime event exceeds 32 MiB");message.Write(buffer,0,result.Count);if(!result.EndOfMessage)continue;using(var doc=JsonDocument.Parse(message.ToArray()))Handle(doc.RootElement);message.SetLength(0);}
    }
    async Task Watch()
    {
        double start=clock.Elapsed.TotalSeconds;
        while(!life.IsCancellationRequested){await Task.Delay(200,life.Token).ConfigureAwait(false);lock(gate){double now=clock.Elapsed.TotalSeconds;if(!Connected&&now-start>20)throw new TimeoutException("session.updated timeout");if(inputActive&&now>inputDeadline)throw new TimeoutException("Realtime input timeout");if((busy||awaitingResponse||toolRunning)&&now>deadline)throw new TimeoutException("Realtime response timeout");}}
    }
    static string Text(JsonElement j,string key)=>j.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
    void Handle(JsonElement e)
    {
        lock(gate){if(disposed||life.IsCancellationRequested)return;string type=Text(e,"type"),id=Text(e,"response_id");if(type=="session.updated"){
                if(settings.TranscriptionOnly&&e.TryGetProperty("session",out var session)&&session.ValueKind==JsonValueKind.Object&&session.TryGetProperty("audio",out var audio)&&audio.ValueKind==JsonValueKind.Object&&audio.TryGetProperty("input",out var input)&&input.ValueKind==JsonValueKind.Object&&input.TryGetProperty("turn_detection",out var vad)&&vad.ValueKind==JsonValueKind.Object&&vad.TryGetProperty("create_response",out var auto)&&auto.ValueKind!=JsonValueKind.False)throw new RealtimeFault("Server did not disable automatic responses");
                status="Ready";ready.TrySetResult(true);return;}
            if(type=="error"){status="Realtime error";if(!Connected)throw new IOException("Realtime session rejected");if(touchRequest.Length>0&&e.TryGetProperty("error",out var err)&&(Text(err,"event_id")==touchRequest||Text(err,"event_id").Length==0)){touchRequest="";awaitingResponse=false;status="Touch speech rejected";}return;}
            if(settings.TranscriptionOnly){
                if(type=="input_audio_buffer.speech_started"||type=="input_audio_buffer.speech_stopped"||type=="input_audio_buffer.committed"){
                    // The app owns one committed utterance at a time. Late events from
                    // PCM already on the wire cannot replace a held/pending turn.
                    if(micMuted||pendingTranscript!=null||transcriptionItem.Length>0)return;
                    if(type=="input_audio_buffer.speech_started")observation.Boundary();
                    inputResponsePending=inputActive=true;inputDeadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;
                    if(type=="input_audio_buffer.committed"){
                        transcriptionItem=Text(e,"item_id");
                        if(transcriptionItem.Length==0)throw new RealtimeFault("Missing transcription item_id");
                        micMuted=true;DropMic();
                    }
                    return;
                }
                if(type=="input_audio_buffer.cleared"){
                    if(transcriptionItem.Length==0)inputActive=inputResponsePending=false;
                    return;
                }
                if(type=="conversation.item.input_audio_transcription.completed"||type=="conversation.item.input_audio_transcription.failed"){
                    if(transcriptionItem.Length==0||Text(e,"item_id")!=transcriptionItem)return;
                    transcriptionItem="";inputActive=inputResponsePending=false;
                    // Clear only the remaining uncommitted PCM, never the in-flight STT.
                    QueueEvent(new {type="input_audio_buffer.clear"});
                    var t=Text(e,"transcript").Trim();
                    if(type.EndsWith(".completed",StringComparison.Ordinal)&&t.Length>0){transcript=t;pendingTranscript=t;status="Ready";}
                    else status="Transcription failed or empty";
                    return;
                }
                if(type=="response.created")throw new RealtimeFault("Automatic response in transcription-only session");
            }
            if(type=="input_audio_buffer.speech_started"){conversationInputItem=Text(e,"item_id");AudioProcessing.LogEvent("Realtime speech_started");if(!settings.HalfDuplex){if(touchResponse.Length>0&&busy)QueueEvent(new {type="response.cancel",response_id=touchResponse});else if(touchRequest.Length>0){touchRequest="";awaitingResponse=false;}CancelLocal();assistant="";}else observation.Boundary();responseAudio=!settings.TextOnlyOutput;inputResponsePending=true;inputActive=true;inputDeadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;return;}
            if(type=="input_audio_buffer.speech_stopped"||type=="input_audio_buffer.committed"){string item=Text(e,"item_id");if(inputActive&&item.Length>0&&conversationInputItem.Length>0&&item!=conversationInputItem)return;if(item.Length>0)conversationInputItem=item;AudioProcessing.LogEvent(type=="input_audio_buffer.speech_stopped"?"Realtime speech_stopped":"Realtime input committed");inputResponsePending=true;inputActive=true;inputDeadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;return;}
            if(type=="input_audio_buffer.cleared"){conversationInputItem="";inputActive=inputResponsePending=false;return;}
            if(type=="conversation.item.input_audio_transcription.failed"){string item=Text(e,"item_id");if(item.Length>0&&conversationInputItem.Length>0&&item!=conversationInputItem)return;inputActive=inputResponsePending=false;return;}
            if(type=="conversation.item.input_audio_transcription.completed"){string item=Text(e,"item_id");if(item.Length>0&&conversationInputItem.Length>0&&item!=conversationInputItem)return;AudioProcessing.LogEvent("Realtime transcription completed");inputActive=false;string t=Text(e,"transcript");if(t.Trim().Length>0){transcript=t;rounds=0;}else inputResponsePending=false;return;}
            if(type=="response.created"&&e.TryGetProperty("response",out var created)){
                string incomingId=Text(created,"id"), marker=created.TryGetProperty("metadata",out var meta)&&meta.ValueKind==JsonValueKind.Object?Text(meta,"motionai_touch"):"";
                // Gateways that omit response metadata use the existing single-response ordering.
                // An explicitly identified stale isolated response must not replace a user turn.
                if(marker.Length>0&&marker!=touchRequest){if(incomingId.Length>0){ignored.Add(incomingId);QueueEvent(new {type="response.cancel",response_id=incomingId});}return;}
                if(touchResponse.Length>0&&incomingId!=touchResponse){ignored.Add(touchResponse);ClearPlayback();}
                // Interpreter owns external TTS. Hold capture from response creation through local playback.
                // Do not send input_audio_buffer.clear here: the committed utterance must survive.
                if(settings.TextOnlyOutput&&settings.HoldMicrophoneForTextResponse){micMuted=true;DropMic();}
                inputResponsePending=false;responseId=incomingId;if(created.TryGetProperty("output_modalities",out var modalities)&&modalities.ValueKind==JsonValueKind.Array)responseAudio=modalities.EnumerateArray().Any(m=>m.ValueKind==JsonValueKind.String&&m.GetString()=="audio");busy=true;awaitingResponse=false;bool touch=touchRequest.Length>0;touchRequest="";touchResponse=touch?responseId:"";if(!touch)assistant="";status=touch?"Touch reaction":"Responding";deadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;if(suppressNextResponse){suppressNextResponse=false;ignored.Add(responseId);QueueEvent(new {type="response.cancel",response_id=responseId});}else if(!touch){observation.Begin(responseId);}return;}
            if(type=="response.done"&&e.TryGetProperty("response",out var response)){string rid=Text(response,"id");if(rid!=responseId){ignored.Remove(rid);return;}if(response.TryGetProperty("output",out var finishedItems)&&finishedItems.ValueKind==JsonValueKind.Array)foreach(var item in finishedItems.EnumerateArray())playbackLedger.CompleteItem(Text(item,"id"));AudioProcessing.LogEvent("Realtime response.done: "+Text(response,"status"));busy=false;awaitingResponse=false;responseId="";status="Ready";if(rid.Length>0&&rid==touchResponse){touchResponse="";ignored.Remove(rid);return;}if(ignored.Remove(rid)||Text(response,"status")!="completed"){if(observation.ResponseId==rid)observation.Boundary();return;}if(observation.ResponseId==rid){observation.Complete();if(response.TryGetProperty("output",out var observedItems)&&observedItems.ValueKind==JsonValueKind.Array)foreach(var item in observedItems.EnumerateArray())observation.ObserveTool(item);}var calls=new List<JsonElement>();if(response.TryGetProperty("output",out var items)&&items.ValueKind==JsonValueKind.Array)foreach(var item in items.EnumerateArray()){string cid=Text(item,"call_id");if(Text(item,"type")=="function_call"&&Text(item,"status")=="completed"&&cid.Length>0&&seen.Add(cid))calls.Add(item.Clone());}if(seen.Count>4096||ignored.Count>4096)throw new IOException("Realtime ID history limit; reconnect");if(calls.Count>0){toolRunning=true;deadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;var c=CancellationTokenSource.CreateLinkedTokenSource(life.Token);toolCancellation?.Cancel();toolCancellation=c;int generation=turn;int round=++rounds;bool audio=responseAudio;_=Task.Run(()=>RunTools(calls,generation,round,audio,c));}return;}
            if(id.Length>0&&(ignored.Contains(id)||id!=responseId))return;
            // A valid event for the active response is progress, not inactivity.
            if(busy&&id.Length>0&&id==responseId&&type.StartsWith("response.",StringComparison.Ordinal))deadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;
            if(id.Length!=0&&id==observation.ResponseId){
                if((type=="response.output_item.added"||type=="response.output_item.done")&&e.TryGetProperty("item",out var item))observation.ObserveTool(item);
                if(type=="response.output_audio_transcript.done"||type=="response.audio_transcript.done")observation.ObserveText(type,Text(e,"transcript"),true);
                if(type=="response.output_text.done"||type=="response.text.done")observation.ObserveText(type,Text(e,"text"),true);
            }
            if(type=="response.output_audio.delta"||type=="response.audio.delta"){
                if(settings.TextOnlyOutput)throw new RealtimeFault("Server returned audio in text-only session");
                try{var pcm=Convert.FromBase64String(Text(e,"delta"));Audio.Append(pcm);string item=(touchResponse.Length>0&&id==touchResponse)?"":Text(e,"item_id");int index=e.TryGetProperty("content_index",out var ci)&&ci.TryGetInt32(out var ciValue)?ciValue:0;playbackLedger.Received(item,index,pcm.Length/2,clock.Elapsed.TotalSeconds);}catch(IOException ex) when(ex.Message=="Audio playback queue overflow"){throw new RealtimeFault($"Audio playback queue overflow ({Audio.Count/24000.0:F1}/{Audio.CapacitySamples/24000.0:F0} s queued)");}
            }
            else if(type=="response.output_audio_transcript.delta"||type=="response.audio_transcript.delta"||type=="response.output_text.delta"||type=="response.text.delta"){if(touchResponse.Length>0&&id==touchResponse)return;string delta=Text(e,"delta");if(id.Length!=0&&id==observation.ResponseId)observation.ObserveText(type,delta);assistant+=delta;if(assistant.Length>32000)assistant=assistant.Substring(assistant.Length-32000);}
        }
    }
    async Task RunTools(List<JsonElement> calls,int generation,int round,bool audio,CancellationTokenSource c)
    {
        try{int i=0;foreach(var item in calls){object result;string name=Text(item,"name");try{c.Token.ThrowIfCancellationRequested();if(round>8||++i>16)result=new {ok=false,error="tool_limit"};else if(!tools.TryGetValue(name,out var tool))result=new {ok=false,error="unknown_tool"};else{using var args=JsonDocument.Parse(Text(item,"arguments"));result=await tool.Execute(args.RootElement.Clone(),c.Token).ConfigureAwait(false);}}catch(OperationCanceledException){result=new {ok=false,error="cancelled",retryable=false};}catch(Exception ex){result=new {ok=false,error=ex.GetType().Name,retryable=false};}
            lock(gate){if(life.IsCancellationRequested)return;
                // A cancelled call still needs a terminal tool result, but must not publish stale success.
                if(turn!=generation||c.IsCancellationRequested||!ReferenceEquals(toolCancellation,c))result=new {ok=false,error="cancelled",retryable=false};
                QueueEvent(new {type="conversation.item.create",item=new {type="function_call_output",call_id=Text(item,"call_id"),output=JsonSerializer.Serialize(result)}});}}
            lock(gate){if(!life.IsCancellationRequested&&turn==generation&&!c.IsCancellationRequested&&ReferenceEquals(toolCancellation,c)&&round<=8){awaitingResponse=true;deadline=clock.Elapsed.TotalSeconds+settings.ResponseTimeoutSeconds;QueueEvent(new {type="response.create",response=new {output_modalities=new[]{audio?"audio":"text"}}});}}
        }catch(Exception){life.Cancel();}finally{lock(gate){if(ReferenceEquals(toolCancellation,c)){toolCancellation=null;toolRunning=false;}c.Dispose();}}
    }
    public void Dispose(){lock(gate){if(disposed)return;disposed=true;busy=awaitingResponse=toolRunning=inputActive=inputResponsePending=false;pendingTranscript=null;transcriptionItem="";life.Cancel();toolCancellation?.Cancel();DropMic();outgoing.Clear();ClearPlayback();ready.TrySetCanceled();status="Disconnected";if(!started)DisposeWake();}}
}
