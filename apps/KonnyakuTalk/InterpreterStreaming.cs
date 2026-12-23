using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
namespace VoiceEngine.KonnyakuTalk;

public sealed partial class InterpreterView
{
    // The HTTP response is consumed as it arrives. No MP3 frame guessing.
    // Irodori emits independent audio files in SSE; Kokoro emits PCM16 WAV.
    static async Task<string> StreamSpeech(TtsConfig cfg,string text,bool japanese,bool skipTls,bool normalize,Func<byte[],Task> enqueue,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(120));var token=deadline.Token;
        object body=japanese?new {model=cfg.Model,voice=cfg.Voice,input=text,response_format="wav",stream_format="sse",irodori=new {chunking_enabled=true,chunk_min_chars=1}}:(object)new {model=cfg.Model,voice=cfg.Voice,input=text,response_format="wav",stream=true};
        using var req=new HttpRequestMessage(HttpMethod.Post,cfg.Url){Content=JsonContent.Create(body)};
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(japanese?"text/event-stream":"audio/wav"));
        if(cfg.ApiKey.Length>0)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",cfg.ApiKey);
        var sw=Stopwatch.StartNew();double first=-1;long total=0;int chunks=0;double? smooth=null;
        async Task Emit(byte[] pcm){
            token.ThrowIfCancellationRequested();if(pcm.Length==0)return;
            if(pcm.Length%2!=0||total+pcm.Length>48000L*120)throw new FormatException("TTS stream exceeds PCM limit");
            // Normalize by chunk with smoothed gain and a peak ceiling. Do not boost silence.
            var level=TtsLevel.Apply(pcm,cfg.VolumePercent,normalize);
            double gain=level.Gain;
            if(normalize&&level.BeforeRms>0){gain=smooth.HasValue?0.8*smooth.Value+0.2*gain:gain;smooth=gain;}
            if(!normalize||level.BeforeRms==0)gain=level.Gain;
            double peak=0;for(int i=0;i<pcm.Length;i+=2)peak=Math.Max(peak,Math.Abs(BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i,2))/32768.0));
            if(peak>0)gain=Math.Min(gain,0.98/peak);
            for(int i=0;i<pcm.Length;i+=2){int x=BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i,2));BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i,2),(short)Math.Clamp(Math.Round(x*gain),short.MinValue,short.MaxValue));}
            if(first<0)first=sw.Elapsed.TotalSeconds;await enqueue(pcm);total+=pcm.Length;chunks++;
        }
        using var res=await HttpFor(skipTls).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token);res.EnsureSuccessStatusCode();
        string media=res.Content.Headers.ContentType?.MediaType??"unknown";
        using var stream=await res.Content.ReadAsStreamAsync(token);
        if(japanese){
            if(media!="text/event-stream")throw new DiagnosticFault("Irodori SSE未対応: "+media+"．ストリーミングをOFFにしてください．");
            using var reader=new StreamReader(stream,Encoding.UTF8);string ev="";var data=new StringBuilder();bool done=false;int expected=0;
            async Task Dispatch(){
                if(data.Length==0)return;
                using var doc=JsonDocument.Parse(data.ToString());var obj=doc.RootElement;
                if(ev=="audio_chunk"){
                    if(obj.GetProperty("index").GetInt32()!=expected++)throw new FormatException("Irodori chunk order");
                    var bytes=Convert.FromBase64String(obj.GetProperty("audio_base64").GetString()??"");
                    var decoded=await Task.Run(()=>TtsAudioDecoder.Decode(bytes,token),token);await Emit(decoded.Pcm);
                }else if(ev=="done"){if(obj.TryGetProperty("chunks",out var n)&&n.GetInt32()!=expected)throw new FormatException("Irodori chunk count");done=true;}
                else if(ev=="error")throw new DiagnosticFault("Irodori SSE error");
                data.Clear();ev="";
            }
            while(!done&&await reader.ReadLineAsync(token) is { } line){
                if(line.Length==0){await Dispatch();continue;}
                if(line.StartsWith("event:"))ev=line[6..].Trim();
                else if(line.StartsWith("data:")){if(data.Length+line.Length>20*1024*1024)throw new FormatException("SSE chunk too large");if(data.Length>0)data.Append('\n');data.Append(line[5..].TrimStart());}
            }
            if(!done&&data.Length>0)await Dispatch();if(!done)throw new DiagnosticFault("Irodori SSEが途中で終了しました．");
        }else{
            if(media!="audio/wav"&&media!="audio/x-wav"&&media!="audio/wave"&&media!="application/octet-stream")throw new DiagnosticFault("Kokoro WAVストリーム未対応: "+media+"．ストリーミングをOFFにしてください．");
            // Kokoro's streaming WAV uses an unknown length sentinel. Keep header parsing bounded.
            var head=new byte[12];await stream.ReadExactlyAsync(head,token);
            if(!head.AsSpan(0,4).SequenceEqual("RIFF"u8)||!head.AsSpan(8,4).SequenceEqual("WAVE"u8))throw new FormatException("Expected streamed RIFF WAV");
            bool fmt=false;uint remain=0;int headerBytes=12;
            while(true){var h=new byte[8];await stream.ReadExactlyAsync(h,token);uint size=BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(4));headerBytes+=8;
                if(h.AsSpan(0,4).SequenceEqual("data"u8)){if(!fmt)throw new FormatException("WAV fmt missing");remain=size;break;}
                if(size>65536||headerBytes+size>131072)throw new FormatException("WAV header too large");
                var v=new byte[(int)size+(int)(size&1)];await stream.ReadExactlyAsync(v,token);headerBytes+=v.Length;
                if(h.AsSpan(0,4).SequenceEqual("fmt "u8)){if(size<16||BinaryPrimitives.ReadUInt16LittleEndian(v)!=1||BinaryPrimitives.ReadUInt16LittleEndian(v.AsSpan(2))!=1||BinaryPrimitives.ReadInt32LittleEndian(v.AsSpan(4))!=24000||BinaryPrimitives.ReadUInt16LittleEndian(v.AsSpan(12))!=2||BinaryPrimitives.ReadUInt16LittleEndian(v.AsSpan(14))!=16)throw new FormatException("Kokoro streaming requires 24kHz mono PCM16 WAV");fmt=true;}
            }
            bool unknown=remain==uint.MaxValue||remain==0x7fffffff;var block=new byte[9600]; // 200 ms, independent of TCP packet boundaries
            while(unknown||remain>0){int want=unknown?block.Length:(int)Math.Min((uint)block.Length,remain),n=0;
                while(n<want){int r=await stream.ReadAsync(block.AsMemory(n,want-n),token);if(r==0)break;n+=r;}
                if(n==0){if(!unknown&&remain>0)throw new FormatException("Truncated WAV stream");break;}
                if(n%2!=0||(!unknown&&n<want))throw new FormatException("Truncated PCM frame");
                await Emit(block.AsSpan(0,n).ToArray());if(!unknown)remain-=(uint)n;if(n<want)break;
            }
        }
        if(total==0)throw new DiagnosticFault("TTS stream contained no audio");
        return $"HTTP {(int)res.StatusCode} / {media}\n受信チャンク {chunks} / PCM {total/48000.0:F2}秒\n最初の再生キュー投入まで {first:F2}秒 / 受信完了 {sw.Elapsed.TotalSeconds:F2}秒";
    }
}
