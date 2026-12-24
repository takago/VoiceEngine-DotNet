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
