using VoiceEngine.Core.Audio;
using System.Buffers.Binary;
var p=new VoicePcm(1,false); var samples=Enumerable.Repeat(.25f,48000).ToArray();
p.Push(samples,1); p.Push(samples,47999); var wav=p.Finish();
if(!p.Complete || wav.Length!=32044 || BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24))!=16000 || BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44))!=8192) throw new Exception("WAV conversion");
var v=new VoicePcm(5); var silence=new float[960]; var voice=Enumerable.Repeat(.2f,960).ToArray();
for(int i=0;i<60;i++)v.Push(silence,960); v.Push(voice,960); for(int i=0;i<30;i++)v.Push(silence,960);
if(!v.Complete || v.Finish().Length!=80*640+44)throw new Exception("VAD / pre-roll");
var n=new VoicePcm(1); n.Push(new float[48000],48000); bool rejected=false; try{n.Finish();}catch(IOException){rejected=true;} if(!rejected)throw new Exception("Silence accepted");
// Verify that reuse of the frame buffer preserves the final partial frame and sample order.
var partial=new VoicePcm(2,false);var alternating=Enumerable.Range(0,4803).Select(i=>i/3%2==0?.5f:-.5f).ToArray();
partial.Push(alternating,4803);var partialWav=partial.Finish();
if(partial.SampleCount!=1601||partialWav.Length!=44+1601*2)throw new Exception("Partial WAV frame");
for(int i=0;i<1601;i++)if(BinaryPrimitives.ReadInt16LittleEndian(partialWav.AsSpan(44+i*2))!=(i%2==0?16384:-16384))throw new Exception("PCM order");
// Continuous listening must survive arbitrarily long silence, retain pre-roll,
// and return the unused part of the final microphone buffer.
var listening=new VoicePcm(2,true,true);
for(int i=0;i<500;i++)
    if(listening.Push(silence,0,silence.Length)!=silence.Length || listening.Complete)
        throw new Exception("Continuous listener timed out in silence");
listening.Push(voice,0,voice.Length);
var tail=new float[31*960]; Array.Fill(tail,.2f,30*960,960);
int used=listening.Push(tail,0,tail.Length);
if(!listening.Complete || used!=30*960 || listening.Finish().Length!=80*640+44)
    throw new Exception("Continuous VAD boundary or pre-roll");
var nextVoice=new VoicePcm(2,true,true);
if(nextVoice.Push(tail,used,tail.Length-used)!=960)throw new Exception("Unconsumed tail lost");
for(int i=0;i<30;i++)nextVoice.Push(silence,960);
if(!nextVoice.Complete || nextVoice.Finish().Length!=31*640+44)
    throw new Exception("Second utterance lost");
var capped=new VoicePcm(1,true,true);
for(int i=0;i<200;i++)capped.Push(silence,960);
var longSpeech=Enumerable.Repeat(.2f,48000+960).ToArray();
if(capped.Push(longSpeech,0,longSpeech.Length)!=48000 || !capped.Complete || capped.SampleCount!=31680)
    throw new Exception("Continuous speech duration cap");
// Both existing public WAV producers must preserve their complete byte layout.
byte[] expectedHeader={82,73,70,70,40,0,0,0,87,65,86,69,102,109,116,32,16,0,0,0,1,0,1,0,128,62,0,0,0,125,0,0,2,0,16,0,100,97,116,97,4,0,0,0};
byte[] known={0,128,255,127};
if(!VoicePcmEncoder.Wav(known).SequenceEqual(expectedHeader.Concat(known)))throw new Exception("PCM WAV header/payload parity");
if(!VoicePcmEncoder.Wav(wav.Skip(44).ToArray()).SequenceEqual(wav))throw new Exception("VoicePcm WAV writer parity");
Console.WriteLine("VoiceSmoke OK");
