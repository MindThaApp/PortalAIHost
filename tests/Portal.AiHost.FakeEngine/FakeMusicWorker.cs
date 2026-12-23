using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Music;

namespace Portal.AiHost.FakeEngine;

/// <summary>
/// Stand-in for the music and stems worker: no model, no process. Writes short sine-wave float WAV files into the job's work
/// folder, headlessly. A test can hold it at a stage, make it fail, send fractions backwards or name a bad output file.
/// </summary>
public sealed class FakeMusicWorker : IMusicWorker
{
    public static MusicModel AceStep { get; } = new("ace-step-v1", "ACE-Step", MusicModelKinds.Music, MusicLicenceClasses.NonCommercial, "catalogue", 240,
        new Dictionary<string, bool> { ["generate"] = true, ["extend"] = true, ["loop"] = true, ["remake"] = true, ["vocals"] = true, ["lyrics"] = true }, 3_500_000_000, 0.4);

    public static MusicModel Demucs4 { get; } = new("htdemucs", "Demucs 4 stems", MusicModelKinds.Stems, MusicLicenceClasses.NonCommercial, "custom", 1200,
        new Dictionary<string, bool> { ["vocals"] = true, ["drums"] = true, ["bass"] = true, ["other"] = true }, 84_000_000, 0.1);

    public static MusicModel Demucs6 { get; } = new("htdemucs_6s", "Demucs 6 stems", MusicModelKinds.Stems, MusicLicenceClasses.NonCommercial, "custom", 1200,
        new Dictionary<string, bool> { ["vocals"] = true, ["drums"] = true, ["bass"] = true, ["other"] = true, ["piano"] = true, ["guitar"] = true }, 55_000_000, 0.1);

    public bool IsAddon { get; set; } = true;
    public bool Present { get; set; } = true;
    public List<MusicModel> Models { get; } = [AceStep, Demucs4, Demucs6];

    /// <summary>Sample rate of the test tones (low, so files stay small).</summary>
    public int SampleRate { get; set; } = 8000;

    public float Amplitude { get; set; } = 0.5f;

    /// <summary>Hold at this stage (loading, generating or separating) until <see cref="Release"/> is completed.</summary>
    public string? HoldAt { get; set; }

    public TaskCompletionSource Reached { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Fail after preparing with this error code.</summary>
    public string? FailWith { get; set; }

    /// <summary>The message of the failure above (a worker's own text, which must never reach a client).</summary>
    public string FailMessage { get; set; } = "The fake worker failed.";

    /// <summary>The reason Check gives while the worker is not present.</summary>
    public string CheckReason { get; set; } = "The fake worker is off.";

    /// <summary>Check throws this.</summary>
    public Exception? CheckThrows { get; set; }

    /// <summary>ListModels throws this.</summary>
    public Exception? ListThrows { get; set; }

    private int _checkCalls;
    private int _listCalls;

    public int CheckCalls => Volatile.Read(ref _checkCalls);
    public int ListCalls => Volatile.Read(ref _listCalls);

    /// <summary>Report each output's fractions from 1 down to 0.</summary>
    public bool BackwardFractions { get; set; }

    /// <summary>Name the output with a path that leaves the work folder.</summary>
    public bool BadOutputName { get; set; }

    /// <summary>Runs after every progress report (the Host has applied it by then).</summary>
    public Action? AfterReport { get; set; }

    public List<MusicWorkRequest> Requests { get; } = [];

    public void ResetHold()
    {
        Reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public MusicWorkerCheck Check()
    {
        Interlocked.Increment(ref _checkCalls);
        return CheckThrows is { } e ? throw e : Present ? new(true) : new(false, CheckReason);
    }

    public IReadOnlyList<MusicModel> ListModels()
    {
        Interlocked.Increment(ref _listCalls);
        return ListThrows is { } e ? throw e : [.. Models];
    }

    public async Task<IReadOnlyList<MusicWorkerOutput>> RunAsync(MusicWorkRequest request, IProgress<MusicWorkerProgress> progress, CancellationToken ct)
    {
        lock (Requests)
        {
            Requests.Add(request);
        }

        void Say(string stage, double fraction, int output = 0)
        {
            progress.Report(new MusicWorkerProgress(stage, fraction, output));
            AfterReport?.Invoke();
        }

        Say(MusicStages.Loading, 0);
        await HoldIfAsync(MusicStages.Loading, ct);
        Say(MusicStages.Loading, 1);
        Say(MusicStages.Preparing, 1);
        if (FailWith is { } code)
        {
            throw new MusicWorkerException(code, FailMessage);
        }

        var main = request.Op == MusicJobKinds.Separate ? MusicStages.Separating : MusicStages.Generating;
        var seconds = request.Op switch
        {
            MusicJobKinds.Extend => SourceSeconds(request.SourcePath) + request.DurationS,
            MusicJobKinds.Remake => SourceSeconds(request.SourcePath),
            _ => request.DurationS,
        };
        var outputs = new List<MusicWorkerOutput>();
        for (var i = 0; i < request.Roles.Count; i++)
        {
            for (var step = 0; step <= 4; step++)
            {
                Say(main, BackwardFractions ? 1 - (step / 4.0) : step / 4.0, i);
                if (i == 0 && step == 2)
                {
                    await HoldIfAsync(main, ct);
                }

                ct.ThrowIfCancellationRequested();
            }

            var name = BadOutputName ? @"..\escape.wav" : $"out_{i + 1}.f32.wav";
            if (!BadOutputName)
            {
                WriteTone(Path.Combine(request.WorkDir, name), seconds, 220 * (i + 1));
            }

            outputs.Add(new MusicWorkerOutput(request.Roles[i], name));
        }

        return outputs;
    }

    private async Task HoldIfAsync(string stage, CancellationToken ct)
    {
        if (HoldAt == stage)
        {
            Reached.TrySetResult();
            await Release.Task.WaitAsync(ct);
        }
    }

    private static double SourceSeconds(string? path) => path is not null && MusicAudio.ReadWavInfo(path) is { } w ? w.DurationS : 0;

    private void WriteTone(string path, double seconds, double hz)
    {
        var frames = (int)Math.Round(Math.Max(0.1, seconds) * SampleRate);
        var samples = new float[frames * 2];
        for (var f = 0; f < frames; f++)
        {
            var v = (float)(Amplitude * Math.Sin(2 * Math.PI * hz * f / SampleRate));
            samples[f * 2] = v;
            samples[(f * 2) + 1] = v;
        }

        MusicAudio.WriteFloatWav(path, samples, SampleRate, 2);
    }

    /// <summary>A 16-bit mono PCM WAV of the given length (an upload body for tests).</summary>
    public static byte[] Wav(double seconds, int sampleRate = 8000)
    {
        var frames = (int)Math.Round(seconds * sampleRate);
        var data = frames * 2;
        var bytes = new byte[44 + data];
        void U32(int at, uint v) => BitConverter.TryWriteBytes(bytes.AsSpan(at), v);
        void U16(int at, ushort v) => BitConverter.TryWriteBytes(bytes.AsSpan(at), v);
        "RIFF"u8.CopyTo(bytes);
        U32(4, (uint)(36 + data));
        "WAVEfmt "u8.CopyTo(bytes.AsSpan(8));
        U32(16, 16);
        U16(20, 1);
        U16(22, 1);
        U32(24, (uint)sampleRate);
        U32(28, (uint)(sampleRate * 2));
        U16(32, 2);
        U16(34, 16);
        "data"u8.CopyTo(bytes.AsSpan(36));
        U32(40, (uint)data);
        for (var f = 0; f < frames; f++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(44 + (f * 2)), (short)(8000 * Math.Sin(2 * Math.PI * 440 * f / sampleRate)));
        }

        return bytes;
    }
}
