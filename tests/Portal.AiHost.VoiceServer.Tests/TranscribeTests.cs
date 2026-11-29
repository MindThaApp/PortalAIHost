using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Portal.AiHost.Core.Voice;
using Portal.AiHost.VoiceServer;

namespace Portal.AiHost.VoiceServer.Tests;

/// <summary>The helper's speech to text route with a fake recogniser (the real model is not needed).</summary>
public sealed class TranscribeTests
{
    private sealed class FakeTranscriber : ITranscriber
    {
        public bool Available { get; set; } = true;
        public int LastCount;
        public int LastRate;
        public string? LastLanguage;

        public string Transcribe(float[] samples, int sampleRate, string? language)
        {
            LastCount = samples.Length;
            LastRate = sampleRate;
            LastLanguage = language;
            return "good morning";
        }

        public void Dispose()
        {
        }
    }

    private sealed class NoSynth : ISpeechSynthesizer
    {
        public SynthResult Synthesize(SpeechRequest request, Action<int, int>? progress, CancellationToken ct) =>
            throw new SpeechException("not used");

        public void Dispose()
        {
        }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static byte[] Wav24k(double seconds) =>
        WavAudio.WritePcm16(new PcmAudio(Enumerable.Range(0, (int)(24000 * seconds)).Select(i => (short)(Math.Sin(i * 0.05) * 6000)).ToArray(), 24000));

    [Fact]
    public void BodyBecomesSixteenKilohertzFloats()
    {
        var samples = TranscribeBody.ToSamples(Wav24k(1));
        Assert.InRange(samples.Length, 15990, 16010);
        Assert.All(samples, s => Assert.InRange(s, -1f, 1f));
    }

    [Fact]
    public void ABodyThatIsNotAWavIsRefused()
    {
        Assert.Throws<FormatException>(() => TranscribeBody.ToSamples("not audio at all"u8.ToArray()));
    }

    [Fact]
    public void ResultIsJsonWithText()
    {
        using var doc = JsonDocument.Parse(TranscribeBody.ResultJson("say \"hi\""));
        Assert.Equal("say \"hi\"", doc.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task TranscribeRoundTripNeedsTheKeyAndAnInstalledModel()
    {
        var port = FreePort();
        var fake = new FakeTranscriber();
        using var server = new VoiceHttpServer(port, "secret", new NoSynth(), TextWriter.Null, fake);
        server.Start();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            using (var anon = new ByteArrayContent(Wav24k(1)))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync("/v1/transcribe", anon)).StatusCode);
            }

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret");
            using var content = new ByteArrayContent(Wav24k(1));
            content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            using var resp = await http.PostAsync("/v1/transcribe?language=en", content);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Equal("good morning", doc.RootElement.GetProperty("text").GetString());
            Assert.Equal(16000, fake.LastRate);
            Assert.InRange(fake.LastCount, 15990, 16010);
            Assert.Equal("en", fake.LastLanguage);

            using var junk = new ByteArrayContent("not a wav file"u8.ToArray());
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/v1/transcribe", junk)).StatusCode);

            fake.Available = false;
            using var again = new ByteArrayContent(Wav24k(1));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.PostAsync("/v1/transcribe", again)).StatusCode);
        }
        finally
        {
            await server.StopAsync();
        }
    }
}
