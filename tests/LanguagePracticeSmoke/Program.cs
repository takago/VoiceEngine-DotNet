using VoiceEngine.ConversationShared;
using VoiceEngine.LanguagePractice;
static void Assert(bool ok,string msg){if(!ok)throw new Exception(msg);}
static void Reject(Action a){try{a();}catch(FormatException){return;}catch(System.Text.Json.JsonException){return;}throw new Exception("Expected rejection");}
static byte[] Frame(int value){var frame=new byte[960];frame[0]=(byte)value;return frame;}
var ja=TranslationProtocol.Parse("""{"source_language":"en","target_language":"ja","source_text":"Hello","text":"こんにちは"}""");
// Practice protocol: separate speakers even when both speak English.
var practiceOptions=new PracticeOptions{Language="en",Level=0,Scene="travel",Feedback=true,Url="https://example.test/v1/chat/completions",Model="test"};
practiceOptions.Validate();
var learnerTurn=ja with {IsLearner=true};
var aiTurn=PracticeProtocol.Parse("""{"reply":"Where are you going?","translation":"どこへ行きますか？","feedback":"Try a full sentence."}""",practiceOptions);
Assert(aiTurn.IsLearner==false&&aiTurn.SourceLanguage=="en"&&aiTurn.TargetLanguage=="ja","practice response languages and role");
Assert(aiTurn.Feedback.Length>0,"practice feedback");
var practiceHistory=new ConversationHistory();practiceHistory.Append(learnerTurn);practiceHistory.Append(aiTurn);practiceHistory.FinishRun();
Assert(practiceHistory.Cards.Count==2,"same language distinct practice speakers");
var practiceMessages=PracticeProtocol.Messages(practiceOptions,practiceHistory.GetCards(HistoryMode.Individual).SelectMany(c=>c.Turns));
Assert(practiceMessages.Select(m=>m.Role).SequenceEqual(new[]{"system","user","assistant"}),"practice conversation roles");
Assert(practiceMessages[0].Content.Contains("beginner")&&practiceMessages[0].Content.Contains("travel"),"practice prompt settings");
practiceOptions.Feedback=false;Assert(PracticeProtocol.Parse("""{"reply":"Hi","translation":"こんにちは","feedback":"hidden"}""",practiceOptions).Feedback=="","feedback opt out");
Reject(()=>PracticeProtocol.Parse("""{"reply":"","translation":"x","feedback":""}""",practiceOptions));
Console.WriteLine("Practice protocol PASS");

var practiceQueue=new InterpreterCaptureBuffer(false,4);var practiceSent=new List<int>();
practiceQueue.Feed(Frame(31),_=>false);practiceQueue.SetPlaying(true,discardPending:true);
practiceQueue.Feed(Frame(32),_=>false);practiceQueue.SetPlaying(false);
practiceQueue.Feed(Frame(33),x=>{practiceSent.Add(x[0]);return true;});
Assert(practiceSent.SequenceEqual(new[]{33}),"practice turn drops stale and playback capture");

// Legacy settings acquire safe defaults; auto must omit the wire field, not send null/auto.
var old=System.Text.Json.JsonSerializer.Deserialize<PracticeOptions>("{}")!;
Assert(old.ReasoningEffort=="auto"&&old.AiStartsConversation&&old.IdlePromptEnabled&&old.IdlePromptSeconds==15,"legacy defaults");
foreach(var effort in new[]{"auto","none","low","medium","high"}){
    practiceOptions.ReasoningEffort=effort;practiceOptions.Validate();
    var body=PracticeProtocol.RequestBody(practiceOptions,new[]{learnerTurn});
    using var wire=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(body));
    bool present=wire.RootElement.TryGetProperty("reasoning_effort",out var value);
    Assert(effort=="auto"?!present:present&&value.GetString()==effort,"effort wire "+effort);
    Assert(wire.RootElement.GetProperty("messages")[0].GetProperty("role").GetString()=="system","message role wire casing");
}
practiceOptions.ReasoningEffort="unsupported";Reject(practiceOptions.Validate);practiceOptions.ReasoningEffort="auto";
practiceOptions.IdlePromptSeconds=0;Reject(practiceOptions.Validate);practiceOptions.IdlePromptSeconds=15;
practiceOptions.Feedback=true;
var consecutive=PracticeProtocol.Messages(practiceOptions,new[]{aiTurn,aiTurn,learnerTurn});
Assert(consecutive.Select(m=>m.Role).SequenceEqual(new[]{"system","user","assistant","user"}),"alternating template compatibility");
Assert(consecutive[2].Content.Contains("\n"),"combined consecutive AI turns for wire only");
var opening=PracticeProtocol.Messages(practiceOptions,Array.Empty<TranslationProtocol.Translation>(),PracticeTrigger.Opening);
Assert(opening[0].Content.Contains("Initiate")&&opening[^1].Content.Contains("Conversation control"),"opening instruction");
for(int i=1;i<=3;i++){
    var m=PracticeProtocol.Messages(practiceOptions,new[]{aiTurn},PracticeTrigger.IdlePrompt,i);
    Assert(m[0].Content.Contains(i==1?"Rephrase":i==2?"example answer":"new, easy topic"),"idle prompt instruction");
}
Assert(PracticeProtocol.Parse("""{"reply":"Hi","translation":"こんにちは","feedback":"not a real learner utterance"}""",practiceOptions,PracticeTrigger.Opening).Feedback=="","no unsolicited correction");
var policy=new PracticeConversationController();policy.Start(0,true);
Assert(policy.Poll(.6,true,true,15)==null&&policy.Poll(.8,true,true,15)==PracticeTrigger.Opening,"opening once");
policy.ResetWait(10);Assert(policy.Poll(24,true,true,15)==null&&policy.Poll(25,true,true,15)==PracticeTrigger.IdlePrompt,"timer starts after playback");
Assert(policy.Poll(40,false,true,15)==null&&policy.Poll(54,true,true,15)==null&&policy.Poll(55,true,true,15)==PracticeTrigger.IdlePrompt,"blocked time excluded");
Assert(policy.Poll(70,true,true,15)==PracticeTrigger.IdlePrompt&&policy.Poll(100,true,true,15)==null,"idle limit");
policy.LearnerTurn(101);Assert(policy.Attempts==0&&policy.Poll(116,true,true,15)==PracticeTrigger.IdlePrompt,"learner resets limit");
policy.Start(0,false);Assert(policy.Poll(100,true,false,15)==null,"disabled");
policy.Start(0,true);policy.InputStarted(.1);Assert(policy.Poll(1,true,true,15)==null,"learner wins opening");
policy.Suppress(1);Assert(policy.Poll(100,true,true,15)==null,"failure suppresses retries");
var activity=new PracticeSpeechActivity();Assert(!activity.Quiet(0),"unknown mic not quiet");
var loud=new byte[960];for(int i=0;i<loud.Length;i+=2){loud[i]=0; loud[i+1]=4;}
activity.Observe(loud,1);long rev=activity.Revision;Assert(!activity.Quiet(1)&&rev>0,"local voice guard");
activity.Observe(new byte[960],1.7);Assert(activity.Quiet(1.7)&&activity.Revision==rev,"quiet and fresh PCM");
Assert(!activity.Quiet(2.1),"stale microphone blocks proactive playback");
Console.WriteLine("LanguageTrainer policy and effort PASS");
