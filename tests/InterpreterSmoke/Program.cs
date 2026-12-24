using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;
using System.Text;
static void Assert(bool ok,string msg){if(!ok)throw new Exception(msg);}
static void Reject(Action a){try{a();}catch(FormatException){return;}catch(System.Text.Json.JsonException){return;}throw new Exception("Expected rejection");}
var en=TranslationProtocol.Parse("""{"source_language":"ja","target_language":"en","source_text":"こんにちは","text":"Hello"}""");
Assert(en.TargetLanguage=="en"&&en.Text=="Hello","ja-en");
var ja=TranslationProtocol.Parse("""{"source_language":"en","target_language":"ja","source_text":"Hello","text":"こんにちは"}""");
Assert(ja.TargetLanguage=="ja","en-ja");
Reject(()=>TranslationProtocol.Parse("""{"source_language":"ja","target_language":"ja","source_text":"a","text":"b"}"""));
Reject(()=>TranslationProtocol.Parse("not JSON"));
const string translationJson="""{"source_language":"en","target_language":"ja","source_text":"Hello","text":"こんにちは"}""";
Assert(TranslationProtocol.Parse("```json\n"+translationJson+"\n```").Text=="こんにちは","fenced translation");
Assert(TranslationProtocol.Parse("<think>reasoning</think>\n"+translationJson).Text=="こんにちは","wrapped translation");
Reject(()=>TranslationProtocol.Parse(translationJson+translationJson));
Reject(()=>TranslationProtocol.Parse("""{"source_language":"ja","target_language":"en","text":"Hello"}"""));

static byte[] Wav(int rate,int channels){using var ms=new MemoryStream();using var w=new BinaryWriter(ms);void Tag(string s)=>w.Write(Encoding.ASCII.GetBytes(s));int frames=rate/10, n=frames*channels*2;Tag("RIFF");w.Write(36+n);Tag("WAVE");Tag("fmt ");w.Write(16);w.Write((short)1);w.Write((short)channels);w.Write(rate);w.Write(rate*channels*2);w.Write((short)(channels*2));w.Write((short)16);Tag("data");w.Write(n);for(int i=0;i<frames;i++)for(int c=0;c<channels;c++)w.Write((short)1000);return ms.ToArray();}
foreach(int rate in new[]{16000,22050,24000,44100,48000})foreach(int ch in new[]{1,2}){var pcm=PcmWave.WavToPcm24(Wav(rate,ch));Assert(pcm.Length==4800,"WAV duration");Assert(BitConverter.ToInt16(pcm,0)==1000,"WAV level");}
Reject(()=>PcmWave.WavToPcm24(new byte[8]));
Console.WriteLine("Interpreter translation and WAV smoke tests PASS");
Assert(ConversationHistory.HistoryPlacement(false,false)==(0,3),"Full width original");
Assert(ConversationHistory.HistoryPlacement(false,true)==(0,3),"Full width translation");
Assert(ConversationHistory.HistoryPlacement(true,false)==(1,2),"Chat own utterance right");
Assert(ConversationHistory.HistoryPlacement(true,true)==(0,2),"Chat other utterance left");

// preview2 PCM-to-WAV round trip
var roundTrip=new byte[4800];roundTrip[0]=123;Assert(PcmWave.WavToPcm24(PcmWave.PcmToWav(roundTrip,24000)).SequenceEqual(roundTrip),"PCM WAV round trip");
Console.WriteLine("PCM WAV round trip PASS");

// INTERPRETER_MP3_TEST
var mp3=TtsAudioDecoder.Decode(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"tone.mp3")));
Assert(mp3.Format=="MP3"&&mp3.SampleRate==44100&&mp3.Channels==2,"MP3 input format");
Assert(mp3.Pcm.Length>=48000*0.2&&mp3.Pcm.Length<=48000*0.5,"MP3 duration");
Assert(mp3.Pcm.Any(b=>b!=0),"MP3 non-silent");
var wavDecoded=TtsAudioDecoder.Decode(Wav(24000,1));
Assert(wavDecoded.Format.StartsWith("WAV")&&wavDecoded.Pcm.Length==4800,"WAV fallback");
Reject(()=>TtsAudioDecoder.Decode(Encoding.UTF8.GetBytes("{error}")));
Console.WriteLine("MP3 decode and WAV fallback PASS");

// INTERPRETER_PREVIEW3_TEST
var levelInput=Enumerable.Range(0,2400).SelectMany(_=>BitConverter.GetBytes((short)1000)).ToArray();
var level=TtsLevel.Apply(levelInput,100,true);
Assert(Math.Abs(level.AfterRms-0.1)<0.001,"normalize quiet TTS");
var loud=Enumerable.Range(0,480).SelectMany(_=>BitConverter.GetBytes((short)30000)).ToArray();
Assert(TtsLevel.Apply(loud,200,false).Peak<=0.981,"gain peak protection");
Assert(TtsLevel.Apply(new byte[960],100,true).Pcm.All(b=>b==0),"silent TTS");
var queue=new InterpreterCaptureBuffer(false,4);var received=new List<int>();bool admit=false;
bool Accept(byte[] x){if(!admit)return false;received.Add(x[0]);return true;}
byte[] Frame(int id){var x=new byte[960];x[0]=(byte)id;return x;}
queue.Feed(Frame(1),Accept);queue.Feed(Frame(2),Accept);admit=true;queue.Feed(Frame(3),Accept);queue.Feed(Frame(4),Accept);
Assert(received.SequenceEqual(new[]{1,2,3,4}),"buffer replay preserves order");
queue.SetPlaying(true);queue.Feed(Frame(5),Accept);queue.SetPlaying(false);queue.Feed(Frame(6),Accept);
Assert(received.SequenceEqual(new[]{1,2,3,4,6}),"playback suppression");
var experimental=new InterpreterCaptureBuffer(true,2);experimental.SetPlaying(true);experimental.Feed(Frame(7),Accept);experimental.Feed(Frame(8),Accept);experimental.Feed(Frame(9),Accept);
Assert(experimental.State.Dropped==1&&experimental.State.Frames==2,"bounded buffering");
experimental.SetPlaying(false);experimental.Feed(Frame(10),Accept);experimental.Feed(Frame(11),Accept);
Assert(received.TakeLast(4).SequenceEqual(new[]{8,9,10,11}),"AEC playback capture replay");
Console.WriteLine("TTS level and interpreter capture buffer PASS");

// INTERPRETER_PREVIEW4_TEST
Assert(TtsLevel.Apply(loud,0,true).Pcm.All(b=>b==0),"volume zero mutes TTS");

// Manual translation level selection is independent for each target language.
var preferences=TranslationProtocol.InstructionsFor(0,2);
Assert(preferences.StartsWith(TranslationProtocol.Instructions),"translation protocol retained");
Assert(preferences.Contains("Japanese: Use common words")&&preferences.Contains("English: Use natural fluent language"),"independent levels");
Assert(TranslationProtocol.InstructionsFor(-1,99)==TranslationProtocol.InstructionsFor(1,1),"invalid levels default to standard");
Assert(preferences.Contains("never source_text")&&preferences.Contains("quantities"),"preserve original and material facts");
Console.WriteLine("Manual translation levels PASS");

// Explicit mute is independent of the automatic playback hold.
var muteQueue=new InterpreterCaptureBuffer(true,4);var mutedSent=new List<int>();
bool SendMuted(byte[] x){mutedSent.Add(x[0]);return true;}
muteQueue.Feed(Frame(20),_=>false);
muteQueue.SetUserMuted(true,()=>{});
Assert(muteQueue.State.Frames==0,"manual mute clears pending frames");
muteQueue.Feed(Frame(21),SendMuted);muteQueue.SetPlaying(true);muteQueue.Feed(Frame(22),SendMuted);muteQueue.SetPlaying(false);muteQueue.Feed(Frame(23),SendMuted);
Assert(mutedSent.Count==0&&muteQueue.State.Frames==0,"manual mute suppresses capture while playing and idle");
muteQueue.SetUserMuted(false,()=>{});muteQueue.Feed(Frame(24),SendMuted);
Assert(mutedSent.SequenceEqual(new[]{24}),"manual unmute never replays muted frames");
Console.WriteLine("Manual microphone gate PASS");

// Shared history: close runs only at a speaker switch or explicit session end.
var history=new ConversationHistory();
var j2=en with {SourceText="駅はどこですか？",Text="Where is the station?"};
history.Append(en);history.Append(j2);Assert(history.Cards.Count==2,"active turns stay separate");
var firstId=history.Cards[0].Id;history.Append(ja);
Assert(history.Cards.Count==2&&history.Cards[0].Id==firstId&&history.Cards[0].Turns.Count==2,"merge when speaker switches");
Assert(history.Cards[0].Texts(false).SequenceEqual(new[]{en.SourceText,j2.SourceText})&&history.Cards[0].Texts(true).SequenceEqual(new[]{en.Text,j2.Text}),"both views preserve paired text and order");
var grouped=history.Cards[0];
Assert(history.Remove(grouped)&&history.Cards.Count==1&&!history.Remove(grouped),"delete shared grouped card once");
history.Append(ja);history.Remove(history.Cards[0]);history.Append(en);Assert(history.Cards.Count==2&&history.Cards[0].Turns.Count==1,"deleted fragment cannot reappear");
history.FinishRun();history.Append(en);Assert(history.Cards.Count==3,"session boundary stays separate");
history.Clear();history.Append(en);Assert(history.Cards.Count==1,"clear resets active run");
var bounded=new ConversationHistory(3);bounded.Append(en);bounded.Append(j2);bounded.Append(ja);bounded.Append(ja);
Assert(bounded.Cards.Sum(c=>c.Turns.Count)==3&&bounded.Cards[0].Turns.Single()==j2,"trim oldest fragment without losing remaining group");
var separated=new ConversationHistory();separated.Append(en);separated.Append(ja);separated.Append(en);separated.Remove(separated.Cards[1]);separated.Append(en);separated.FinishRun();Assert(separated.Cards.Count==2&&separated.Cards[0].Turns.Count==1&&separated.Cards[1].Turns.Count==2,"deleted speaker run does not erase boundaries");
Console.WriteLine("Shared conversation history PASS");

// Three display modes are reversible and deletion always targets the selected original IDs.
Assert(ConversationHistory.NextMode(HistoryMode.Merged)==HistoryMode.Chat&&ConversationHistory.NextMode(HistoryMode.Chat)==HistoryMode.Individual&&ConversationHistory.NextMode(HistoryMode.Individual)==HistoryMode.Merged,"mode cycle");
Assert(ConversationHistory.RestoreMode(null,true)==HistoryMode.Chat&&ConversationHistory.RestoreMode(null,false)==HistoryMode.Merged&&ConversationHistory.RestoreMode(HistoryMode.Individual,true)==HistoryMode.Individual&&ConversationHistory.RestoreMode((HistoryMode)99,false)==HistoryMode.Merged,"legacy preference migration");
var modes=new ConversationHistory();modes.Append(en);modes.Append(j2);modes.Append(ja);
var mergedCard=modes.GetCards(HistoryMode.Merged)[0];var individual=modes.GetCards(HistoryMode.Individual).ToArray();
Assert(individual.Length==3&&mergedCard.TurnIds.SequenceEqual(individual.Take(2).Select(c=>c.Id)),"projection preserves original IDs");
Assert(modes.GetCards(HistoryMode.Chat).Count==2&&modes.GetCards(HistoryMode.Individual).Count==3,"independent display projections");
Assert(modes.Remove(individual[1])&&modes.GetCards(HistoryMode.Merged)[0].Turns.Single()==en,"individual deletion reflected in merged view");
Assert(modes.GetCards(HistoryMode.Individual).Count==2,"no deleted turn resurrection");
modes.Append(ja);modes.FinishRun();var lastGroup=modes.GetCards(HistoryMode.Chat)[1];
Assert(lastGroup.Turns.Count==2&&modes.Remove(lastGroup)&&modes.GetCards(HistoryMode.Individual).Count==1,"group deletion reflected in individual view");
Console.WriteLine("Reversible display modes and shared deletion PASS");

await TtsClientSmoke.Run();
