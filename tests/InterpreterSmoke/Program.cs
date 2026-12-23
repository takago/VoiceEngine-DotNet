using VoiceEngine.KonnyakuTalk;
using System.Text;
static void Assert(bool ok,string msg){if(!ok)throw new Exception(msg);}
static void Reject(Action a){try{a();}catch(FormatException){return;}catch(System.Text.Json.JsonException){return;}throw new Exception("Expected rejection");}
var en=TranslationProtocol.Parse("""{"source_language":"ja","target_language":"en","source_text":"こんにちは","text":"Hello"}""");
Assert(en.TargetLanguage=="en"&&en.Text=="Hello","ja-en");
var ja=TranslationProtocol.Parse("""{"source_language":"en","target_language":"ja","source_text":"Hello","text":"こんにちは"}""");
Assert(ja.TargetLanguage=="ja","en-ja");
Reject(()=>TranslationProtocol.Parse("""{"source_language":"ja","target_language":"ja","source_text":"a","text":"b"}"""));
Reject(()=>TranslationProtocol.Parse("not JSON"));
static byte[] Wav(int rate,int channels){using var ms=new MemoryStream();using var w=new BinaryWriter(ms);void Tag(string s)=>w.Write(Encoding.ASCII.GetBytes(s));int frames=rate/10, n=frames*channels*2;Tag("RIFF");w.Write(36+n);Tag("WAVE");Tag("fmt ");w.Write(16);w.Write((short)1);w.Write((short)channels);w.Write(rate);w.Write(rate*channels*2);w.Write((short)(channels*2));w.Write((short)16);Tag("data");w.Write(n);for(int i=0;i<frames;i++)for(int c=0;c<channels;c++)w.Write((short)1000);return ms.ToArray();}
foreach(int rate in new[]{16000,22050,24000,44100,48000})foreach(int ch in new[]{1,2}){var pcm=TranslationProtocol.WavToPcm24(Wav(rate,ch));Assert(pcm.Length==4800,"WAV duration");Assert(BitConverter.ToInt16(pcm,0)==1000,"WAV level");}
Reject(()=>TranslationProtocol.WavToPcm24(new byte[8]));
Console.WriteLine("Interpreter translation and WAV smoke tests PASS");

// preview2 PCM-to-WAV round trip
var roundTrip=new byte[4800];roundTrip[0]=123;Assert(TranslationProtocol.WavToPcm24(TranslationProtocol.PcmToWav(roundTrip,24000)).SequenceEqual(roundTrip),"PCM WAV round trip");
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
