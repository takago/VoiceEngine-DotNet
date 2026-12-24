using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;

internal static class TtsClientSmoke
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("TTS client: " + message);
    }

    static HttpResponseMessage Response(byte[] bytes, string media, HttpStatusCode status = HttpStatusCode.OK)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(media);
        return new HttpResponseMessage(status) { Content = content };
    }

    static HttpClient Fake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        => new(new FakeHandler(respond));

    static HttpClient FakeResponse(byte[] bytes, string media, HttpStatusCode status = HttpStatusCode.OK)
        => Fake((_, _) => Task.FromResult(Response(bytes, media, status)));

    static async Task Reject<T>(Func<Task> action, string message) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name + ": " + message);
    }

    public static async Task Run()
    {
        var config = new TtsConfig
        {
            Url = "https://example.invalid/v1/audio/speech",
            Model = "test-model", Voice = "test-voice", ApiKey = "test-key"
        };
        var pcm = new byte[4800];
        for (int i = 0; i < pcm.Length; i += 2)
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i, 2), 1200);
        var wav = PcmWave.PcmToWav(pcm, 24000);
        var token = CancellationToken.None;

        // Regular HTTP request, headers, body and decoded PCM.
        using (var client = Fake(async (req, ct) =>
        {
            Check(req.Method == HttpMethod.Post && req.RequestUri?.AbsoluteUri == config.Url, "endpoint");
            Check(req.Headers.Authorization?.Scheme == "Bearer" && req.Headers.Authorization.Parameter == "test-key", "authorization");
            using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var root = json.RootElement;
            Check(root.GetProperty("model").GetString() == config.Model && root.GetProperty("voice").GetString() == config.Voice, "model/voice");
            Check(root.GetProperty("input").GetString() == "hello" && root.GetProperty("response_format").GetString() == "mp3", "request format");
            return Response(wav, "audio/wav");
        }))
        {
            var result = await TtsClient.SynthesizeDetailed(config, "hello", false, false, token, client);
            Check(result.Pcm.SequenceEqual(pcm), "regular WAV decoding");
        }
        var mp3 = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "tone.mp3"));
        using (var client = FakeResponse(mp3, "audio/mpeg"))
        {
            var result = await TtsClient.SynthesizeDetailed(config, "hello", false, false, token, client);
            Check(result.Pcm.SequenceEqual(TtsLevel.Apply(TtsAudioDecoder.Decode(mp3).Pcm, 100, false).Pcm), "regular MP3 decoding");
        }
        using (var client = FakeResponse(Encoding.UTF8.GetBytes("<html>wrong endpoint</html>"), "text/html"))
            await Reject<DiagnosticFault>(() => TtsClient.SynthesizeDetailed(config, "hello", false, false, token, client), "HTML response rejected");
        using (var client = FakeResponse(Array.Empty<byte>(), "application/json", HttpStatusCode.Unauthorized))
            await Reject<HttpRequestException>(() => TtsClient.SynthesizeDetailed(config, "hello", false, false, token, client), "HTTP status rejected");

        // SSE: independently decodable audio, strictly ordered chunks, completion marker.
        string Chunk(int index) => "event: audio_chunk\ndata: " + JsonSerializer.Serialize(new { index, audio_base64 = Convert.ToBase64String(wav) }) + "\n\n";
        string Done(int chunks) => "event: done\ndata: " + JsonSerializer.Serialize(new { chunks }) + "\n\n";
        using (var client = Fake(async (req, ct) =>
        {
            Check(req.Headers.Accept.Any(x => x.MediaType == "text/event-stream"), "SSE accept");
            using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            Check(json.RootElement.GetProperty("stream_format").GetString() == "sse", "SSE request");
            return Response(Encoding.UTF8.GetBytes(Chunk(0) + Chunk(1) + Done(2)), "text/event-stream");
        }))
        {
            var received = new List<byte[]>();
            await TtsClient.StreamSpeech(config, "hello", TtsStreamFormat.SseAudioFiles, false, false, x => { received.Add(x); return Task.CompletedTask; }, token, client);
            Check(received.Count == 2 && received.All(x => x.SequenceEqual(pcm)), "SSE PCM order");
        }
        using (var client = FakeResponse(Encoding.UTF8.GetBytes(Chunk(1) + Done(1)), "text/event-stream"))
            await Reject<FormatException>(() => TtsClient.StreamSpeech(config, "hello", TtsStreamFormat.SseAudioFiles, false, false, _ => Task.CompletedTask, token, client), "SSE order rejected");
        using (var client = FakeResponse(Encoding.UTF8.GetBytes(Chunk(0)), "text/event-stream"))
            await Reject<DiagnosticFault>(() => TtsClient.StreamSpeech(config, "hello", TtsStreamFormat.SseAudioFiles, false, false, _ => Task.CompletedTask, token, client), "SSE missing done rejected");
        using (var client = FakeResponse(Encoding.UTF8.GetBytes(Chunk(0) + Done(2)), "text/event-stream"))
            await Reject<FormatException>(() => TtsClient.StreamSpeech(config, "hello", TtsStreamFormat.SseAudioFiles, false, false, _ => Task.CompletedTask, token, client), "SSE count rejected");

        // WAV: known length and streaming sentinel, with a deliberately short final block.
        foreach (bool unknown in new[] { false, true })
        {
            var bytes = wav.ToArray();
            if (unknown)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), uint.MaxValue);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40, 4), uint.MaxValue);
            }
            using var client = Fake(async (req, ct) =>
            {
                Check(req.Headers.Accept.Any(x => x.MediaType == "audio/wav"), "WAV accept");
                using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                Check(json.RootElement.GetProperty("stream").GetBoolean(), "WAV stream request");
                return Response(bytes, "audio/wav");
            });
            var received = new List<byte>();
            await TtsClient.StreamSpeech(config, "hello", TtsStreamFormat.PcmWave, false, false, x => { received.AddRange(x); return Task.CompletedTask; }, token, client);
            Check(received.SequenceEqual(pcm), "WAV stream exact PCM");
        }
        using (var client = FakeResponse(wav[..^2], "audio/wav"))
            await Reject<FormatException>(() => TtsClient.StreamSpeech(config, "hello", TtsStreamFormat.PcmWave, false, false, _ => Task.CompletedTask, token, client), "WAV truncation rejected");
        using (var client = FakeResponse(wav, "audio/wav"))
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            await Reject<OperationCanceledException>(() => TtsClient.StreamSpeech(config, "hello", TtsStreamFormat.PcmWave, false, false, _ => Task.CompletedTask, cancelled.Token, client), "stream cancellation");
        }
        // Per-endpoint delivery, old JSON compatibility, and the same dispatch path
        // used by conversation playback and by the diagnostics.
        var legacy = JsonSerializer.Deserialize<TtsConfig>("{}")!;
        Check(legacy.Delivery == null && legacy.ResolveDelivery() == TtsDelivery.Mp3, "legacy default MP3");
        Check(legacy.ResolveDelivery(TtsDelivery.SseWave) == TtsDelivery.SseWave, "legacy streaming migration");
        foreach (var mode in Enum.GetValues<TtsDelivery>())
        {
            config.Delivery = mode;
            var roundTrip = JsonSerializer.Deserialize<TtsConfig>(JsonSerializer.Serialize(config))!;
            Check(roundTrip.ResolveDelivery(TtsDelivery.PcmWaveStream) == mode, "explicit delivery survives JSON and migration");
            using var client = Fake(async (req, ct) =>
            {
                using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                var root = json.RootElement;
                Check(root.GetProperty("response_format").GetString() == (mode == TtsDelivery.Mp3 ? "mp3" : "wav"), "selected format");
                if (mode == TtsDelivery.SseWave)
                {
                    Check(root.GetProperty("stream_format").GetString() == "sse", "selected SSE");
                    return Response(Encoding.UTF8.GetBytes(Chunk(0) + Chunk(1) + Done(2)), "text/event-stream");
                }
                if (mode == TtsDelivery.PcmWaveStream)
                    Check(root.GetProperty("stream").GetBoolean(), "selected WAV stream");
                else
                    Check(!root.TryGetProperty("stream", out _) && !root.TryGetProperty("stream_format", out _), "regular transfer");
                // Deliberately return WAV even when MP3 was requested: actual payload is authoritative.
                return Response(wav, "audio/wav");
            });
            var received = new List<byte>();
            await TtsClient.SynthesizeTo(roundTrip, "hello", false, false, x => { received.AddRange(x); return Task.CompletedTask; }, token, client);
            Check(received.SequenceEqual(mode == TtsDelivery.SseWave ? pcm.Concat(pcm) : pcm), "delivery PCM");
        }
        Console.WriteLine("Shared TTS HTTP, SSE and WAV streaming smoke tests PASS");
    }

    sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return respond(request, cancellationToken);
        }
    }
}
