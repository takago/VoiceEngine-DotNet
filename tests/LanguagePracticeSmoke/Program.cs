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
var aiTurn=PracticeProtocol.Reply("Where are you going?",practiceOptions);
Assert(aiTurn.IsLearner==false&&aiTurn.SourceLanguage=="en"&&aiTurn.TargetLanguage=="ja"&&aiTurn.Text==""&&aiTurn.Feedback=="","reply is independent of auxiliary output");
var practiceHistory=new ConversationHistory();var learnerId=practiceHistory.AppendTracked(learnerTurn);var aiId=practiceHistory.AppendTracked(aiTurn);practiceHistory.FinishRun();
Assert(practiceHistory.Cards.Count==2,"same language distinct practice speakers");
Assert(practiceHistory.Enrich(aiId,translation:"どこへ行きますか？"),"async translation updates existing turn");
Assert(practiceHistory.Enrich(learnerId,feedback:"改善案"),"async feedback updates learner turn");
Assert(practiceHistory.Cards[1].Texts(true)[0]=="どこへ行きますか？"&&practiceHistory.Cards[0].Turns[0].Feedback=="改善案","updated projection");
Assert(practiceHistory.Cards[1].Texts(false)[0]==aiTurn.SourceText,"original never changed");
var practiceMessages=PracticeProtocol.Messages(practiceOptions,practiceHistory.GetCards(HistoryMode.Individual).SelectMany(c=>c.Turns));
Assert(practiceMessages.Select(m=>m.Role).SequenceEqual(new[]{"system","user","assistant"}),"practice conversation roles");
Assert(practiceMessages[0].Content.Contains("beginner")&&practiceMessages[0].Content.Contains("travel")&&practiceMessages[0].Content.Contains("plain text"),"practice prompt settings");
Assert(!practiceMessages.Any(m=>m.Content.Contains("改善案")||m.Content.Contains("どこへ行きますか？")),"auxiliary results excluded from conversation history");
Assert(PracticeProtocol.Reply("<think>internal</think> Hello!",practiceOptions).SourceText=="Hello!","reasoning wrapper");
Reject(()=>PracticeProtocol.Reply("<think>unfinished",practiceOptions));
Reject(()=>PracticeProtocol.Reply("{\"reply\":\"Hi\"}",practiceOptions));
Reject(()=>PracticeProtocol.Reply("   ",practiceOptions));
Assert(PracticeProtocol.Learner("I like sushi.").SourceLanguage=="en"&&PracticeProtocol.Learner("映画が好きです．").SourceLanguage=="ja","STT language heuristic");
Assert(PracticeProtocol.Learner("Hello 日本").SourceText=="Hello 日本","mixed transcript preserved");
var mergedHistory=new ConversationHistory();var first=mergedHistory.AppendTracked(aiTurn);var second=mergedHistory.AppendTracked(aiTurn);mergedHistory.FinishRun();
Assert(mergedHistory.Enrich(second,translation:"翻訳")&&mergedHistory.Cards[0].Turns[1].Text=="翻訳"&&mergedHistory.Cards[0].Id==first,"merged update preserves ID");
Assert(mergedHistory.Remove(mergedHistory.Cards[0])&&!mergedHistory.Enrich(second,translation:"遅延"),"deleted cards cannot reappear");
practiceHistory.Clear();Assert(!practiceHistory.Enrich(aiId,translation:"late"),"clear ignores late results");
practiceOptions.ReasoningEffort="high";
foreach(var feedback in new[]{false,true}){
    var aux=PracticeProtocol.AuxiliaryBody(practiceOptions,learnerTurn,feedback);
    Assert(!aux.ContainsKey("reasoning_effort"),"auxiliary uses auto");
    var wire=System.Text.Json.JsonSerializer.Serialize(aux);Assert(wire.Contains(feedback?"NATURAL":"Translate this utterance"),"separate auxiliary purpose");
}
practiceOptions.ReasoningEffort="auto";
var repair=PracticeProtocol.RequestBody(practiceOptions,new[]{learnerTurn},retryFormat:true);
Assert(System.Text.Json.JsonSerializer.Serialize(repair).Contains("spoken sentence"),"format retry prompt");
using(var envelope=System.Text.Json.JsonDocument.Parse("""{"choices":[{"finish_reason":"stop","message":{"content":"hello","reasoning_content":"ignored"}}]}"""))
    Assert(PracticeProtocol.ReadCompletion(envelope.RootElement)=="hello","completion content only");
using(var envelope=System.Text.Json.JsonDocument.Parse("""{"choices":[{"finish_reason":"length","message":{"content":"partial"}}]}"""))
    Reject(()=>PracticeProtocol.ReadCompletion(envelope.RootElement));
using(var envelope=System.Text.Json.JsonDocument.Parse("""{"choices":[{"message":{"content":null,"reasoning_content":"not a reply"}}]}"""))
    Reject(()=>PracticeProtocol.ReadCompletion(envelope.RootElement));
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
Assert(PracticeProtocol.Reply("Hi",practiceOptions).Feedback=="","no unsolicited correction");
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

// Advice is a small text contract; malformed output must never create a false rating.
foreach(var rating in new[]{"NATURAL","IMPROVE","CORRECT"}){
    var assessment=PracticeAssessment.Parse(rating+"\nI went shopping.\n自然な表現のお手本です．");
    Assert(assessment.Rating==rating&&assessment.Example=="I went shopping."&&assessment.Explanation.Length>0,"advice "+rating);
}
Reject(()=>PracticeAssessment.Parse("NO_FEEDBACK"));
Reject(()=>PracticeAssessment.Parse("UNKNOWN\nExample\nExplanation"));
Reject(()=>PracticeAssessment.Parse("NATURAL\nExample"));
Assert(old.TrainingMode&&old.DisplayMode==0&&old.PartnerRole.Length>0,"new options default for legacy settings");
practiceOptions.PartnerRole="restaurant waiter";
Assert(PracticeProtocol.Messages(practiceOptions,new[]{learnerTurn})[0].Content.Contains("restaurant waiter"),"partner role in system prompt");
Assert(PracticeDisplay.Initial(0)==(true,true)&&PracticeDisplay.Initial(1)==(true,false)&&PracticeDisplay.Initial(2)==(false,false),"display modes");
var hidden=PracticeDisplay.Text(new[]{"secret original"},new[]{"secret translation"},false,false);
Assert(hidden=="","hidden text has no placeholder or leak");
Assert(PracticeDisplay.Text(new[]{"hello"},new[]{""},true,true)=="hello","missing translation does not add placeholder");
Assert(PracticeDisplay.Text(new[]{"hello"},new[]{""},false,true)=="","missing translation alone is empty");
Assert(PracticeDisplay.Text(new[]{"hello"},new[]{"こんにちは"},true,false)=="hello","original reveal only");
Assert(PracticeDisplay.Text(new[]{"hello"},new[]{"こんにちは"},false,true)=="こんにちは","translation reveal only");
Assert(PracticeDisplay.Text(new[]{"hello"},new[]{"こんにちは"},true,true)=="hello\nこんにちは","both visible");
Console.WriteLine("LanguageTrainer advice and listening display PASS");

// Review retains the whole session independently of the rolling 24-turn display.
var sessionLog=new PracticeSessionLog();var rollingHistory=new ConversationHistory();
for(int i=0;i<40;i++){
    var t=(i%2==0?learnerTurn:aiTurn) with {SourceText=$"Turn {i}"};
    sessionLog.Add(rollingHistory.AppendTracked(t),t);
}
Assert(rollingHistory.GetCards(HistoryMode.Individual).Count==24&&sessionLog.Snapshot().Length==40,"review retains early session turns");
var segments=PracticeSessionLog.Chunks(sessionLog.Snapshot());
Assert(segments.Length>1&&segments.All(c=>c.Length<=4000)&&string.Join("",segments).Contains("Learner: Turn 0")&&string.Join("",segments).Contains("AI: Turn 39"),"review chunk coverage");
var longTurn=learnerTurn with {SourceText=new string('x',3989)+"😀"+new string('y',4200)};
var longChunks=PracticeSessionLog.Chunks(new[]{longTurn});
Assert(longChunks.All(c=>c.Length<=4000)&&string.Concat(longChunks.Select(c=>c[9..].TrimEnd('\n')))==longTurn.SourceText,"split long utterance without losing surrogate pairs");
var snap=sessionLog.Snapshot();sessionLog.Remove(new long[]{1,2});
Assert(sessionLog.Snapshot().Length==38&&snap.Length==40,"deleted turns excluded; snapshot immutable by removal");
sessionLog.Clear();Assert(sessionLog.Snapshot().Length==0,"new session resets review log");
Assert(PracticeAssessment.IsCached(PracticeAssessment.Parse("NATURAL\nHello.\n自然です．").Summary)&&!PracticeAssessment.IsCached("評価未取得（再試行できます）"),"only successful assessment is cached");
practiceOptions.ReasoningEffort="high";
foreach(bool combine in new[]{false,true}){
    var reviewBody=PracticeSessionLog.ReviewBody(practiceOptions,"Learner: Hello",combine);
    Assert(!reviewBody.ContainsKey("reasoning_effort"),"review uses auto");
    var json=System.Text.Json.JsonSerializer.Serialize(reviewBody);
    Assert(json.Contains("No JSON")&&json.Contains(combine?"Combine the supplied":"Evaluate only the learner"),"review text prompt");
}
Console.WriteLine("LanguageTrainer on-demand assessment and session review PASS");

var sections=PracticeSessionLog.ReviewSections("概要\n## 良かった点\n自然な回答\n**改善点**：時制\n復習したい表現\nI went shopping.");
Assert(sections.Count==4&&sections[0].Body=="概要"&&sections[1].Heading=="良かった点"&&sections[2].Body=="時制"&&sections[3].Body=="I went shopping.","review headings and content preserved");
Assert(PracticeSessionLog.ReviewSections("取得失敗").Single().Body=="取得失敗","unstructured review retained");
