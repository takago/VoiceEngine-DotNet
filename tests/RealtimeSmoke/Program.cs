using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;

static void Need(bool ok,string msg){if(!ok)throw new Exception(msg);}
var fifo=new AudioBuffer(1);fifo.Append(new byte[]{0,0,0,64,0,128});var f=new float[4];Need(fifo.Read(f)==3&&f[1]==.5f&&f[2]==-1&&f[3]==0,"PCM playback");int epoch=fifo.Epoch;fifo.Clear();Need(fifo.Count==0&&fifo.Epoch==epoch+1,"Cancel playback");
var frames=new List<byte[]>();var encoder=new VoicePcmEncoder(48000,1,24000);encoder.Feed(new float[48000],frames.Add);Need(frames.Sum(a=>a.Length)==48000,"24k resample");
var ws=new FakeSocket();var s=new RealtimeSettings{Url="ws://localhost:1234/v1/realtime",Model="test"};using var chat=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(ws));
int invoked=0;using var schema=JsonDocument.Parse("{\"type\":\"object\"}");chat.Register(new RealtimeTool("test","test",schema.RootElement.Clone(),(a,c)=>{Interlocked.Increment(ref invoked);return Task.FromResult<object>(new{ok=true});}));
var connect=chat.ConnectAsync();await ws.Expect("session.update");ws.Push("{\"type\":\"session.updated\"}");await connect.WaitAsync(TimeSpan.FromSeconds(5));Need(chat.Connected,"connected");chat.SendPcm(new byte[960]);await ws.Expect("input_audio_buffer.append");Need(chat.SendText("hello"),"send text");await ws.Expect("input_audio_buffer.clear");await ws.Expect("conversation.item.create");await ws.Expect("response.create");
ws.Push("{\"type\":\"response.created\",\"response\":{\"id\":\"r1\"}}");ws.Push("{\"type\":\"response.output_audio.delta\",\"response_id\":\"r1\",\"delta\":\"AAAAQA==\"}");
ws.Push("""{"type":"response.output_audio_transcript.delta","response_id":"r1","delta":"こんにちは！"}""");
ws.Push("""{"type":"response.audio_transcript.delta","response_id":"r1","delta":"こんにちは！"}""");
ws.Push("""{"type":"response.output_item.added","response_id":"r1","item":{"type":"function_call","name":"test"}}""");
Need(SpinWait.SpinUntil(()=>chat.ResponseSnapshot.Tools.Contains("test"),TimeSpan.FromSeconds(5)),"tool observation");
var snapshot=chat.ResponseSnapshot;Need(snapshot.Text=="こんにちは！"&&snapshot.ResponseId=="r1"&&!snapshot.Completed,"speech snapshot / alias dedup");
const string done="{\"type\":\"response.done\",\"response\":{\"id\":\"r1\",\"status\":\"completed\",\"output\":[{\"type\":\"function_call\",\"status\":\"completed\",\"name\":\"test\",\"call_id\":\"c1\",\"arguments\":\"{}\"}]}}";
ws.Push(done);ws.Push(done);await ws.Expect("conversation.item.create");await ws.Expect("response.create");Need(invoked==1,"duplicate tool call");Need(chat.Audio.Count==2,"audio received");int staleEpoch=chat.Audio.Epoch;chat.Interrupt();Need(chat.Audio.Count==0,"interrupt cleared audio");chat.MarkAudioDelivered(24000,1,staleEpoch);Need(!chat.PlaybackActive,"stale device callback restored cancelled playback");Need(chat.ResponseSnapshot.Epoch>snapshot.Epoch&&chat.ResponseSnapshot.Text=="","speech epoch invalidation");Console.WriteLine("RealtimeSmoke PASS");

// Proactive application guard: protect the VAD -> ASR -> response-created gap.
var idleWs=new FakeSocket();
using(var idleChat=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(idleWs))){
    var opening=idleChat.ConnectAsync();await idleWs.Expect("session.update");idleWs.Push("""{"type":"session.updated"}""");await opening.WaitAsync(TimeSpan.FromSeconds(5));
    var observed=idleChat.ResponseSnapshot;
    idleWs.Push("""{"type":"input_audio_buffer.speech_started"}""");
    Need(SpinWait.SpinUntil(()=>idleChat.InputPending,TimeSpan.FromSeconds(5)),"speech pending");
    Need(!idleChat.TryHoldMicrophoneWhenIdle(observed.Epoch,observed.ResponseId),"cannot hold during speech");
    idleWs.Push("""{"type":"input_audio_buffer.speech_stopped"}""");
    idleWs.Push("""{"type":"conversation.item.input_audio_transcription.completed","transcript":"hello"}""");
    Need(SpinWait.SpinUntil(()=>idleChat.UserText=="hello",TimeSpan.FromSeconds(5)),"transcript complete");
    Need(idleChat.InputPending&&!idleChat.TryHoldMicrophoneWhenIdle(observed.Epoch,observed.ResponseId),"ASR to response gap protected");
    idleWs.Push("""{"type":"response.created","response":{"id":"idle-test"}}""");
    Need(SpinWait.SpinUntil(()=>idleChat.Busy,TimeSpan.FromSeconds(5)),"translation busy");
    Need(!idleChat.TryHoldMicrophoneWhenIdle(observed.Epoch,observed.ResponseId),"busy guard");
    idleWs.Push("""{"type":"response.done","response":{"id":"idle-test","status":"completed","output":[]}}""");
    Need(SpinWait.SpinUntil(()=>idleChat.ResponseSnapshot.Completed,TimeSpan.FromSeconds(5)),"translation complete");
    Need(!idleChat.InputPending&&!idleChat.TryHoldMicrophoneWhenIdle(observed.Epoch,observed.ResponseId),"stale snapshot guard");
    var current=idleChat.ResponseSnapshot;Need(idleChat.TryHoldMicrophoneWhenIdle(current.Epoch,current.ResponseId)&&idleChat.MicMuted,"atomic idle hold");
    await idleWs.Expect("input_audio_buffer.clear");idleChat.MicMuted=false;
}

// Unplayed audio must be truncated even after response.done.
var truncSocket=new FakeSocket();
using(var truncChat=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(truncSocket))){
    var opening=truncChat.ConnectAsync();await truncSocket.Expect("session.update");truncSocket.Push("""{"type":"session.updated"}""");await opening.WaitAsync(TimeSpan.FromSeconds(5));
    truncSocket.Push("""{"type":"response.created","response":{"id":"r-trunc"}}""");
    truncSocket.Push("""{"type":"response.output_audio.delta","response_id":"r-trunc","item_id":"audio-item","content_index":0,"delta":"AAAAQA=="}""");
    truncSocket.Push("""{"type":"response.done","response":{"id":"r-trunc","status":"completed","output":[]}}""");
    Need(SpinWait.SpinUntil(()=>truncChat.Audio.Count==2&&!truncChat.Busy,TimeSpan.FromSeconds(5)),"completed queued audio");
    truncSocket.Push("""{"type":"input_audio_buffer.speech_started","item_id":"user-next"}""");
    var cut=await truncSocket.ReadEvent("conversation.item.truncate");
    Need(cut.GetProperty("item_id").GetString()=="audio-item"&&cut.GetProperty("audio_end_ms").GetInt32()==0&&truncChat.Audio.Count==0,"truncate unplayed completed response");
}

// Manual cancellation must precede truncation, including fully delivered but unfinished audio.
var cancelSocket=new FakeSocket();
using(var cancelChat=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(cancelSocket))){
    var opening=cancelChat.ConnectAsync();await cancelSocket.Expect("session.update");cancelSocket.Push("""{"type":"session.updated"}""");await opening.WaitAsync(TimeSpan.FromSeconds(5));
    cancelSocket.Push("""{"type":"response.created","response":{"id":"r-manual"}}""");
    cancelSocket.Push("""{"type":"response.output_audio.delta","response_id":"r-manual","item_id":"audio-manual","content_index":0,"delta":"AAAAQA=="}""");
    Need(SpinWait.SpinUntil(()=>cancelChat.Audio.Count==2,TimeSpan.FromSeconds(5)),"received active audio");
    var pcm=new float[2];Need(cancelChat.Audio.Read(pcm)==2,"read audio");cancelChat.MarkAudioDelivered(2,0);await Task.Delay(25);
    cancelChat.Interrupt();await cancelSocket.Expect("response.cancel");
    var cut=await cancelSocket.ReadEvent("conversation.item.truncate");Need(cut.GetProperty("item_id").GetString()=="audio-manual","unfinished audio not truncated");
    await cancelSocket.Expect("input_audio_buffer.clear");
}
// An older STT completion must not clear a newer utterance's input guard.
var staleSocket=new FakeSocket();
using(var staleChat=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(staleSocket))){
    var opening=staleChat.ConnectAsync();await staleSocket.Expect("session.update");staleSocket.Push("""{"type":"session.updated"}""");await opening.WaitAsync(TimeSpan.FromSeconds(5));
    staleSocket.Push("""{"type":"input_audio_buffer.speech_started","item_id":"old"}""");
    staleSocket.Push("""{"type":"input_audio_buffer.speech_started","item_id":"new"}""");
    staleSocket.Push("""{"type":"conversation.item.input_audio_transcription.completed","item_id":"old","transcript":"obsolete"}""");
    staleSocket.Push("""{"type":"conversation.item.input_audio_transcription.completed","item_id":"new","transcript":"latest"}""");
    Need(SpinWait.SpinUntil(()=>staleChat.UserText=="latest",TimeSpan.FromSeconds(5)),"latest recognition lost");
    staleSocket.Push("""{"type":"conversation.item.input_audio_transcription.failed","item_id":"old"}""");
    await Task.Delay(25);Need(staleChat.InputPending,"old recognition cleared current guard");
}

// Grouping must not change the Realtime session.update payload.
foreach(bool legacy in new[]{true,false})
{
    var flat=new RealtimeSettings{Url="ws://localhost:1234/v1/realtime",Model="test",TranscriptionModel="stt-test",VadThreshold=.32f,HalfDuplex=true};
    var saved=JsonSerializer.Serialize(flat);
    var grouped=JsonSerializer.Deserialize<RealtimeSettings>(saved)!;
    var old=JsonSerializer.Deserialize<RealtimeSettings>("{\"gatewayExtensions\":"+(legacy?"true":"false")+",\"transcriptionModel\":\"whisper-1\"}")!;
    Need(old.TranscriptionModel==(legacy?"":"whisper-1"),"legacy STT migration");
    Need(!saved.Contains("gatewayExtensions")&&!saved.Contains("speechStartMs"),"legacy fields not saved");
    var oldGrouped=JsonSerializer.Deserialize<RealtimeSettings>("{\"OpenAI_RealtimeAPI_Param\":{\"gatewayExtensions\":"+(legacy?"true":"false")+",\"speechStartMs\":64,\"transcriptionModel\":\"whisper-1\",\"transcriptionLanguage\":\"en\"}}")!;
    Need(oldGrouped.TranscriptionModel==(legacy?"":"whisper-1")&&oldGrouped.TranscriptionLanguage=="en","grouped legacy STT migration");
    var migratedJson=JsonSerializer.Serialize(oldGrouped);
    Need(!migratedJson.Contains("gatewayExtensions")&&!migratedJson.Contains("speechStartMs"),"grouped legacy fields not saved");
    async Task<JsonElement> Wire(RealtimeSettings cfg){
        var sock=new FakeSocket();using var engine=new RealtimeEngine(cfg,(_,_,_,_)=>Task.FromResult<WebSocket>(sock));
        var opening=engine.ConnectAsync();var evt=await sock.ReadEvent("session.update");sock.Push("{\"type\":\"session.updated\"}");await opening.WaitAsync(TimeSpan.FromSeconds(5));return evt;
    }
    var original=await Wire(flat);var migrated=await Wire(grouped);
    Need(original.GetRawText()==migrated.GetRawText(),"grouped settings changed Realtime wire payload");
    var input= migrated.GetProperty("session").GetProperty("audio").GetProperty("input");
    var detection=input.GetProperty("turn_detection");
    Need(!detection.TryGetProperty("speech_start_ms",out _)&&!detection.GetProperty("interrupt_response").GetBoolean()&&input.GetProperty("transcription").GetProperty("model").GetString()=="stt-test","standard STT and half-duplex semantics");
}

// Text-only tool continuations retain the request modality, and stale results
// from cancellation-insensitive tools do not reach the next conversation.
var toolSocket = new FakeSocket();
using (var toolChat = new RealtimeEngine(s, (_,_,_,_) => Task.FromResult<WebSocket>(toolSocket)))
{
    var late = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
    var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    toolChat.Register(new RealtimeTool("quick", "quick", schema.RootElement.Clone(), (_,_) => Task.FromResult<object>(new { ok=true })));
    toolChat.Register(new RealtimeTool("late", "late", schema.RootElement.Clone(), (_,_) => { entered.TrySetResult(true); return late.Task; }));
    var connecting = toolChat.ConnectAsync();
    await toolSocket.Expect("session.update"); toolSocket.Push("{\"type\":\"session.updated\"}");
    await connecting.WaitAsync(TimeSpan.FromSeconds(5));
    Need(toolChat.SendText("text only", audio:false), "text-only request");
    await toolSocket.Expect("input_audio_buffer.clear"); await toolSocket.Expect("conversation.item.create");
    var create = await toolSocket.ReadEvent("response.create");
    Need(create.GetProperty("response").GetProperty("output_modalities")[0].GetString()=="text", "initial text modality");
    toolSocket.Push("""{"type":"response.created","response":{"id":"text1"}}""");
    toolSocket.Push("""{"type":"response.done","response":{"id":"text1","status":"completed","output":[{"type":"function_call","status":"completed","name":"quick","call_id":"quick1","arguments":"{}"}]}}""");
    await toolSocket.Expect("conversation.item.create");
    create = await toolSocket.ReadEvent("response.create");
    Need(create.GetProperty("response").GetProperty("output_modalities")[0].GetString()=="text", "tool continuation changed modality");
    toolSocket.Push("""{"type":"response.created","response":{"id":"text2"}}""");
    toolSocket.Push("""{"type":"response.done","response":{"id":"text2","status":"completed","output":[{"type":"function_call","status":"completed","name":"late","call_id":"late1","arguments":"{}"}]}}""");
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
    toolChat.Interrupt(); await toolSocket.Expect("input_audio_buffer.clear");
    late.TrySetResult(new { ok=true, value="stale-success" });
    var output = await toolSocket.ReadEvent("conversation.item.create");
    using var result = JsonDocument.Parse(output.GetProperty("item").GetProperty("output").GetString()!);
    Need(!result.RootElement.GetProperty("ok").GetBoolean() && result.RootElement.GetProperty("error").GetString()=="cancelled", "stale success published");
    Need(SpinWait.SpinUntil(()=>!toolChat.Busy,TimeSpan.FromSeconds(5)), "cancelled tool did not settle");
    Need(toolChat.SendText("next"), "cancelled tool blocked next response");
    // No stale response.create may appear before the new request's clear event.
    await toolSocket.Expect("input_audio_buffer.clear"); await toolSocket.Expect("conversation.item.create"); await toolSocket.Expect("response.create");
    toolChat.Dispose(); await toolChat.Completion.WaitAsync(TimeSpan.FromSeconds(5));
}
Console.WriteLine("Realtime cancellation and modality PASS");

// Device adapter entry point: the three local modes retain the same wire PCM format
// and only half duplex changes server interruption and suppresses outgoing capture.
foreach(var mode in Enum.GetValues<RealtimeAudioMode>())
{
    var modeSocket=new FakeSocket();
    using var modeChat=new RealtimeEngine(s.WithAudioMode(mode),(_,_,_,_)=>Task.FromResult<WebSocket>(modeSocket));
    var connecting=modeChat.ConnectAsync();
    var session=(await modeSocket.ReadEvent("session.update")).GetProperty("session");
    var audioInput=session.GetProperty("audio").GetProperty("input");
    Need(audioInput.GetProperty("format").GetProperty("rate").GetInt32()==24000,"AEC wire sample rate");
    var vad=audioInput.GetProperty("turn_detection");
    Need(vad.GetProperty("type").GetString()=="server_vad"&&vad.GetProperty("interrupt_response").GetBoolean()==(mode!=RealtimeAudioMode.HalfDuplex),"AEC mode server VAD");
    modeSocket.Push("{\"type\":\"session.updated\"}");await connecting.WaitAsync(TimeSpan.FromSeconds(5));
    byte[] capture=new byte[960];capture[0]=23;modeChat.AudioProcessing.BeginCapture(1000000);modeChat.SendCapturedPcm(capture);
    var append=await modeSocket.ReadEvent("input_audio_buffer.append");
    Need(Convert.FromBase64String(append.GetProperty("audio").GetString()!).SequenceEqual(capture)&&capture[0]==23,"AEC PCM transport / silent reference");
    modeSocket.Push("{\"type\":\"response.created\",\"response\":{\"id\":\"mode1\"}}");
    Need(SpinWait.SpinUntil(()=>modeChat.Busy,TimeSpan.FromSeconds(5)),"mode response active");
    modeChat.AudioProcessing.BeginCapture(1000480);modeChat.SendCapturedPcm(capture);
    if(mode!=RealtimeAudioMode.HalfDuplex)await modeSocket.Expect("input_audio_buffer.append");
    // Mute sends an ordered clear; a half-duplex PCM event must never precede it.
    // First let the sender settle to avoid testing only the local DropMic implementation.
    await Task.Delay(100);modeChat.MicMuted=true;await modeSocket.Expect("input_audio_buffer.clear");
    modeChat.Dispose();await modeChat.Completion.WaitAsync(TimeSpan.FromSeconds(5));
}
Console.WriteLine("Realtime AEC modes PASS");

// Long TTS bursts used to close the Realtime session at 30 queued seconds.
var longSocket=new FakeSocket();
using(var longChat=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(longSocket))){
    var connecting=longChat.ConnectAsync();await longSocket.Expect("session.update");longSocket.Push("{\"type\":\"session.updated\"}");await connecting.WaitAsync(TimeSpan.FromSeconds(5));
    longSocket.Push("{\"type\":\"response.created\",\"response\":{\"id\":\"long\"}}");
    var delta=JsonSerializer.Serialize(new{type="response.audio.delta",response_id="long",delta=Convert.ToBase64String(new byte[4800])});
    for(int i=0;i<450;i++)longSocket.Push(delta);
    longSocket.Push("{\"type\":\"response.done\",\"response\":{\"id\":\"long\",\"status\":\"completed\",\"output\":[]}}");
    Need(SpinWait.SpinUntil(()=>longChat.Audio.Count==45*24000&&!longChat.Busy,TimeSpan.FromSeconds(10)),"long audio burst disconnected or truncated");
    Need(longChat.Connected&&longChat.Audio.CapacitySamples==300*24000,"long audio buffer");
    longChat.Dispose();await longChat.Completion.WaitAsync(TimeSpan.FromSeconds(5));
}
Console.WriteLine("Realtime long playback PASS");

var progressSocket=new FakeSocket();
var progressSettings=new RealtimeSettings{Url="ws://localhost:1234/v1/realtime",Model="test",ResponseTimeoutSeconds=5};
using(var progressChat=new RealtimeEngine(progressSettings,(_,_,_,_)=>Task.FromResult<WebSocket>(progressSocket))){
    var connecting=progressChat.ConnectAsync();await progressSocket.Expect("session.update");progressSocket.Push("{\"type\":\"session.updated\"}");await connecting.WaitAsync(TimeSpan.FromSeconds(5));
    progressSocket.Push("{\"type\":\"response.created\",\"response\":{\"id\":\"progress\"}}");
    Need(SpinWait.SpinUntil(()=>progressChat.Busy,TimeSpan.FromSeconds(5)),"progress response start");
    for(int i=0;i<3;i++){
        await Task.Delay(2000);
        progressSocket.Push("{\"type\":\"response.text.delta\",\"response_id\":\"progress\",\"delta\":\"a\"}");
        int length=i+1;Need(SpinWait.SpinUntil(()=>progressChat.AssistantText.Length==length,TimeSpan.FromSeconds(2)),"active response timed out");
    }
    Need(progressChat.Connected&&progressChat.Busy,"progress did not extend deadline");
    progressSocket.Push("{\"type\":\"response.done\",\"response\":{\"id\":\"progress\",\"status\":\"completed\",\"output\":[]}}");
    Need(SpinWait.SpinUntil(()=>!progressChat.Busy,TimeSpan.FromSeconds(2))&&progressChat.Connected,"long response completion");
    progressChat.Dispose();await progressChat.Completion.WaitAsync(TimeSpan.FromSeconds(5));
}
Console.WriteLine("Realtime response inactivity timeout PASS");


// Touch speech uses an isolated response, with no tool or chat-history injection.
var touchSocket=new FakeSocket();
using(var touchChat=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(touchSocket))){
    var opening=touchChat.ConnectAsync();await touchSocket.Expect("session.update");touchSocket.Push("{\"type\":\"session.updated\"}");await opening.WaitAsync(TimeSpan.FromSeconds(5));
    var before=touchChat.ResponseSnapshot;
    Need(touchChat.TrySpeakTouch("えへへ"),"touch response accepted");
    var evt=await touchSocket.ReadEvent("response.create");var req=evt.GetProperty("response");
    Need(req.GetProperty("conversation").GetString()=="none"&&req.GetProperty("tool_choice").GetString()=="none"&&req.GetProperty("tools").GetArrayLength()==0&&req.GetProperty("input").GetArrayLength()==0,"isolated request");
    Need(req.GetProperty("instructions").GetString()!.Contains("えへへ")&&req.GetProperty("output_modalities")[0].GetString()=="audio","voice request");
    Need(!touchChat.TrySpeakTouch("わっ")&&!touchChat.SendText("busy"),"busy admission");
    touchSocket.Push("""{"type":"response.created","response":{"id":"reaction"}}""");
    touchSocket.Push("""{"type":"response.output_audio.delta","response_id":"reaction","delta":"AAAAQA=="}""");
    touchSocket.Push("""{"type":"response.output_audio_transcript.delta","response_id":"reaction","delta":"えへへ"}""");
    touchSocket.Push("""{"type":"response.done","response":{"id":"reaction","status":"completed","output":[]}}""");
    Need(SpinWait.SpinUntil(()=>!touchChat.Busy&&touchChat.Audio.Count==2,TimeSpan.FromSeconds(5)),"touch audio / completion");
    Need(touchChat.ResponseSnapshot==before&&touchChat.AssistantText==""&&touchChat.UserText=="","touch contaminated conversation or analyzer");
    Need(!touchChat.TrySpeakTouch("わっ"),"playback guard");touchChat.Audio.Clear();
    Need(touchChat.TrySpeakTouch("ん？"),"second touch accepted");evt=await touchSocket.ReadEvent("response.create");
    touchSocket.Push(JsonSerializer.Serialize(new {type="error",error=new {event_id=evt.GetProperty("event_id").GetString(),message="unsupported"}}));
    Need(SpinWait.SpinUntil(()=>!touchChat.Busy,TimeSpan.FromSeconds(5))&&touchChat.Connected,"touch rejection must not disconnect");
    Need(touchChat.SendText("normal"),"normal conversation after rejected touch");
    await touchSocket.Expect("input_audio_buffer.clear");await touchSocket.Expect("conversation.item.create");await touchSocket.Expect("response.create");
    touchChat.Dispose();await touchChat.Completion.WaitAsync(TimeSpan.FromSeconds(5));
}
Console.WriteLine("Realtime isolated touch speech PASS");

// Repeated sessions, shutdown before ready, and stale receive/render after disposal.
for(int i=0;i<4;i++){
    var socket=new FakeSocket();using var engine=new RealtimeEngine(s,(_,_,_,_)=>Task.FromResult<WebSocket>(socket));
    var opening=engine.ConnectAsync();await socket.Expect("session.update");
    if(i%2==0){socket.Push("{\"type\":\"session.updated\"}");await opening.WaitAsync(TimeSpan.FromSeconds(5));Need(engine.Connected,"new connection");}
    int oldEpoch=engine.Audio.Epoch;engine.Dispose();engine.Dispose();
    socket.Push("{\"type\":\"session.updated\"}");engine.MarkAudioDelivered(24000,1,oldEpoch);
    try{await opening.WaitAsync(TimeSpan.FromSeconds(5));}catch(OperationCanceledException){}
    await engine.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    Need(!engine.Connected&&!engine.Busy&&!engine.PlaybackActive&&engine.Status=="Disconnected","disposed session resurrected");
    bool cannotReuse=false;try{_ = engine.ConnectAsync();}catch(InvalidOperationException){cannotReuse=true;}Need(cannotReuse,"disposed session reused");
}
using(var neverStarted=new RealtimeEngine(s)){neverStarted.Dispose();Need(!neverStarted.Connected&&!neverStarted.Busy,"dispose before connect");}
Console.WriteLine("Realtime repeated session lifecycle PASS");

// Opt-in session text responses do not affect the default audio session.
var interpreterSocket=new FakeSocket();
var interpreterSettings=s.WithAudioMode(RealtimeAudioMode.HalfDuplex);
interpreterSettings.TextOnlyOutput=true;interpreterSettings.HoldMicrophoneForTextResponse=true;
interpreterSettings.TranscriptionLanguage="";
using(var interpreter=new RealtimeEngine(interpreterSettings,(_,_,_,_)=>Task.FromResult<WebSocket>(interpreterSocket)))
{
    var opening=interpreter.ConnectAsync();var session=(await interpreterSocket.ReadEvent("session.update")).GetProperty("session");
    Need(session.GetProperty("output_modalities")[0].GetString()=="text","text session modality");
    Need(!session.GetProperty("audio").TryGetProperty("output",out _),"text session must not configure audio output");
    Need(session.GetProperty("audio").GetProperty("input").GetProperty("transcription").GetProperty("language").ValueKind==JsonValueKind.Null,"STT auto language");
    Need(session.GetProperty("tool_choice").GetString()=="none","text interpreter tools disabled");
    interpreterSocket.Push("{\"type\":\"session.updated\"}");await opening.WaitAsync(TimeSpan.FromSeconds(5));
    Need(interpreter.TrySendRawPcm(new byte[960]),"capture admitted while idle");await interpreterSocket.Expect("input_audio_buffer.append");
    interpreterSocket.Push("""{"type":"response.created","response":{"id":"interpret1","output_modalities":["text"]}}""");
    Need(SpinWait.SpinUntil(()=>interpreter.MicMuted,TimeSpan.FromSeconds(5)),"hold capture for text response");
    Need(!interpreter.TrySendRawPcm(new byte[960]),"capture withheld during text response");
    interpreterSocket.Push("""{"type":"response.output_text.delta","response_id":"interpret1","delta":"Hello"}""");
    interpreterSocket.Push("""{"type":"response.done","response":{"id":"interpret1","status":"completed","output":[]}}""");
    Need(SpinWait.SpinUntil(()=>interpreter.ResponseSnapshot.Completed,TimeSpan.FromSeconds(5)),"text response completed");
    Need(interpreter.ResponseSnapshot.Text=="Hello"&&interpreter.MicMuted,"external playback owns capture hold");
    interpreter.MicMuted=false;Need(interpreter.TrySendRawPcm(new byte[960]),"capture resumed");await interpreterSocket.Expect("input_audio_buffer.append");
    interpreter.Dispose();await interpreter.Completion.WaitAsync(TimeSpan.FromSeconds(5));
}
Console.WriteLine("Realtime opt-in interpreter text session PASS");

// LanguageTrainer: receive STT directly, with no Realtime LLM response.
var sttSocket=new FakeSocket();var sttSettings=s.WithAudioMode(RealtimeAudioMode.HalfDuplex);sttSettings.TranscriptionOnly=true;sttSettings.TextOnlyOutput=true;
using(var stt=new RealtimeEngine(sttSettings,(_,_,_,_)=>Task.FromResult<WebSocket>(sttSocket)))
{
    var opening=stt.ConnectAsync();var session=(await sttSocket.ReadEvent("session.update")).GetProperty("session");
    Need(!session.GetProperty("audio").GetProperty("input").GetProperty("turn_detection").GetProperty("create_response").GetBoolean(),"STT mode disables auto response");
    sttSocket.Push("""{"type":"session.updated"}""");await opening.WaitAsync(TimeSpan.FromSeconds(5));
    Need(!stt.SendText("not an STT request"),"STT only forbids manual dialogue response");
    sttSocket.Push("""{"type":"input_audio_buffer.speech_started","item_id":"u1"}""");
    Need(SpinWait.SpinUntil(()=>stt.InputPending,TimeSpan.FromSeconds(5)),"speech blocks proactive");
    sttSocket.Push("""{"type":"input_audio_buffer.committed","item_id":"u1"}""");
    Need(SpinWait.SpinUntil(()=>stt.MicMuted,TimeSpan.FromSeconds(5)),"commit holds microphone");
    sttSocket.Push("""{"type":"conversation.item.input_audio_transcription.completed","item_id":"stale","transcript":"ignore"}""");
    sttSocket.Push("""{"type":"input_audio_buffer.committed","item_id":"u2"}""");
    sttSocket.Push("""{"type":"conversation.item.input_audio_transcription.completed","item_id":"u1","transcript":"Hello there"}""");
    await sttSocket.Expect("input_audio_buffer.clear");
    Need(SpinWait.SpinUntil(()=>stt.HasPendingTranscription,TimeSpan.FromSeconds(5)),"completed transcript available");
    Need(stt.InputPending&&stt.MicMuted&&!stt.TrySendRawPcm(new byte[960]),"pending transcript cannot be interrupted");
    Need(stt.TryTakeTranscription(out var result)&&result=="Hello there"&&!stt.TryTakeTranscription(out _),"take matching result exactly once");
    Need(!stt.InputPending&&stt.MicMuted,"caller owns hold after take");
    stt.MicMuted=false;
    sttSocket.Push("""{"type":"input_audio_buffer.committed","item_id":"u3"}""");
    Need(SpinWait.SpinUntil(()=>stt.MicMuted,TimeSpan.FromSeconds(5)),"second hold");
    sttSocket.Push("""{"type":"conversation.item.input_audio_transcription.failed","item_id":"u3"}""");
    await sttSocket.Expect("input_audio_buffer.clear");
    Need(SpinWait.SpinUntil(()=>!stt.InputPending,TimeSpan.FromSeconds(5))&&!stt.HasPendingTranscription,"failed STT releases pending state");
    stt.MicMuted=false;
    sttSocket.Push("""{"type":"response.created","response":{"id":"unexpected"}}""");
    await stt.Completion.WaitAsync(TimeSpan.FromSeconds(5));Need(!stt.Connected,"fail closed if auto response is not disabled");
}
Console.WriteLine("Realtime transcription-only mode PASS");

sealed class FakeSocket:WebSocket
{
    readonly Channel<byte[]> rx=Channel.CreateUnbounded<byte[]>(),tx=Channel.CreateUnbounded<byte[]>();WebSocketState state=WebSocketState.Open;
    public void Push(string e)=>rx.Writer.TryWrite(Encoding.UTF8.GetBytes(e));
    public async Task<JsonElement> ReadEvent(string type){using var c=new CancellationTokenSource(TimeSpan.FromSeconds(5));var b=await tx.Reader.ReadAsync(c.Token);using var j=JsonDocument.Parse(b);if(j.RootElement.GetProperty("type").GetString()!=type)throw new Exception("Expected "+type+" got "+Encoding.UTF8.GetString(b));return j.RootElement.Clone();}
    public async Task Expect(string type){_ = await ReadEvent(type);}
    public override WebSocketCloseStatus? CloseStatus=>null;public override string? CloseStatusDescription=>null;public override WebSocketState State=>state;public override string? SubProtocol=>null;
    public override void Abort(){state=WebSocketState.Aborted;rx.Writer.TryComplete();}public override void Dispose()=>Abort();
    public override Task CloseAsync(WebSocketCloseStatus s,string? d,CancellationToken c){Abort();return Task.CompletedTask;}public override Task CloseOutputAsync(WebSocketCloseStatus s,string? d,CancellationToken c)=>CloseAsync(s,d,c);
    public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer,CancellationToken c){var b=await rx.Reader.ReadAsync(c);b.CopyTo(buffer.Array!,buffer.Offset);return new WebSocketReceiveResult(b.Length,WebSocketMessageType.Text,true);}
    public override Task SendAsync(ArraySegment<byte> buffer,WebSocketMessageType t,bool end,CancellationToken c){tx.Writer.TryWrite(buffer.ToArray());return Task.CompletedTask;}
}
