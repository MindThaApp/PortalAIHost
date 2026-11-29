using System.Text.Json;
using Portal.AiHost.Core.Voice;
using SherpaOnnx;

namespace Portal.AiHost.VoiceServer;

/// <summary>Turns 16 kHz mono samples into text.</summary>
public interface ITranscriber : IDisposable
{
    /// <summary>True when the speech to text model folder is installed.</summary>
    bool Available { get; }

    /// <summary>Reads the samples (floats in -1..1). Throws <see cref="SpeechException"/> when the model is missing.</summary>
    string Transcribe(float[] samples, int sampleRate, string? language);
}

/// <summary>
/// Whisper (MIT, OpenAI) through sherpa-onnx on the processor. The "stt" model folder holds the int8 encoder and decoder
/// and the tokens file. The model loads on the first recording and stays loaded until the helper stops.
/// </summary>
public sealed class SherpaTranscriber : ITranscriber
{
    public const int SampleRate = 16000;
    private readonly string _dir;
    private readonly int _threads;
    private readonly object _gate = new();
    private OfflineRecognizer? _recognizer;

    public SherpaTranscriber(string modelRoot, int threads)
    {
        _dir = Path.Combine(modelRoot, "stt");
        _threads = threads;
    }

    public bool Available => Directory.Exists(_dir);

    public string Transcribe(float[] samples, int sampleRate, string? language)
    {
        lock (_gate)
        {
            var recognizer = _recognizer ??= Load();
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(sampleRate, samples);
            recognizer.Decode(stream);
            return stream.Result.Text?.Trim() ?? "";
        }
    }

    private OfflineRecognizer Load()
    {
        if (!Directory.Exists(_dir))
        {
            throw new SpeechException("The speech to text model is not installed.", 503);
        }

        var config = new OfflineRecognizerConfig();
        config.ModelConfig.NumThreads = _threads;
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.Debug = 0;
        config.ModelConfig.Tokens = Find("-tokens.txt");
        config.ModelConfig.Whisper.Encoder = Find("-encoder.int8.onnx", "-encoder.onnx");
        config.ModelConfig.Whisper.Decoder = Find("-decoder.int8.onnx", "-decoder.onnx");
        config.ModelConfig.Whisper.Language = "en"; // base.en listens to English only.
        config.ModelConfig.Whisper.Task = "transcribe";
        return new OfflineRecognizer(config);
    }

    private string Find(params string[] suffixes)
    {
        foreach (var suffix in suffixes)
        {
            var hit = Directory.EnumerateFiles(_dir, "*" + suffix).FirstOrDefault();
            if (hit is not null)
            {
                return hit;
            }
        }

        throw new SpeechException("A speech to text model file is missing: " + suffixes[0], 503);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _recognizer?.Dispose();
            _recognizer = null;
        }
    }
}

/// <summary>Reads the body of the helper call <c>POST /v1/transcribe</c>: a WAV file, any rate, 16-bit.</summary>
public static class TranscribeBody
{
    public const int MaxBodyBytes = 6 * 1024 * 1024;

    /// <summary>Converts the WAV to 16 kHz mono floats. Throws <see cref="FormatException"/> when it is not a readable WAV.</summary>
    public static float[] ToSamples(byte[] wav)
    {
        PcmAudio pcm;
        try
        {
            pcm = WavAudio.ConvertToMono(wav, SherpaTranscriber.SampleRate);
        }
        catch (AudioFormatException)
        {
            throw new FormatException("The recording is not a WAV file the engine can read.");
        }

        var result = new float[pcm.Samples.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = pcm.Samples[i] / 32768f;
        }

        return result;
    }

    public static byte[] ResultJson(string text)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("text", text);
            w.WriteEndObject();
        }

        return ms.ToArray();
    }
}
