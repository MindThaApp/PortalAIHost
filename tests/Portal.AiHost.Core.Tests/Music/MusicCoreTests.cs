using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Music;
using Portal.AiHost.Core.Tests.Models;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Core.Tests.Music;

/// <summary>The music folders, WAV handling, progress mapping and audio uploads, without a server.</summary>
public sealed class MusicCoreTests : IDisposable
{
    private readonly TestRoot _root = new();

    public void Dispose() => _root.Dispose();

    private const string Job = "mus_0123456789abcdef0123456789abcdef";

    [Fact]
    public void The_work_sweep_and_result_delete_touch_only_the_Hosts_own_names()
    {
        var output = new MusicOutputFolder(_root.Path);
        var own = output.CreateWorkFolder(Job);
        File.WriteAllText(Path.Combine(own, "x.wav"), "x");
        var lookAlike = _root.Sub("work", "mus_not-a-job");
        var userFile = Path.Combine(_root.Sub("work"), "notes.txt");
        File.WriteAllText(userFile, "keep");
        Assert.Equal(1, output.SweepWork());
        Assert.False(Directory.Exists(own));
        Assert.True(Directory.Exists(lookAlike));
        Assert.True(File.Exists(userFile));
        Assert.False(output.CleanWorkFolder(lookAlike));
        Assert.False(output.CleanWorkFolder(_root.Sub("elsewhere", Job)));

        // Results: a look-alike in the results folder and a real-pattern file elsewhere both stay.
        var work = output.CreateWorkFolder(Job);
        var enc = Path.Combine(work, "enc_1.wav");
        File.WriteAllText(enc, "a");
        var created = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var published = output.Publish(enc, stems: false, Job, "mix", "wav", created);
        Assert.Equal("20261206-100000-" + Job + "-mix.wav", Path.GetFileName(published));
        var stray = Path.Combine(output.MusicFolder, "my song.wav");
        File.WriteAllText(stray, "user");
        var outside = Path.Combine(_root.Sub("other"), Path.GetFileName(published));
        File.WriteAllText(outside, "user");
        Assert.False(output.DeleteResult(stray));
        Assert.False(output.DeleteResult(outside));
        Assert.True(File.Exists(stray) && File.Exists(outside));

        // Publishing never replaces a file: the same name again gets " (2)".
        File.WriteAllText(enc, "b");
        var second = output.Publish(enc, stems: false, Job, "mix", "wav", created);
        Assert.EndsWith("-mix (2).wav", second, StringComparison.Ordinal);
        Assert.Equal("a", File.ReadAllText(published));
        Assert.True(output.DeleteResult(second));
        Assert.False(File.Exists(second));

        // Only a file of the job's own work folder can be published.
        Assert.Throws<InvalidOperationException>(() => output.Publish(stray, stems: false, Job, "mix", "wav", created));
        Assert.Throws<ArgumentException>(() => output.CreateWorkFolder(@"..\mus_0123456789abcdef0123456789abcdef"));
    }

    [Fact]
    public void Float_output_becomes_24_bit_PCM_held_under_minus_one_dBFS_without_touching_the_input()
    {
        var input = Path.Combine(_root.Path, "in.wav");
        var samples = new float[8000 * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(1.5 * Math.Sin(i * 0.01)); // Clips: peak 1.5.
        }

        MusicAudio.WriteFloatWav(input, samples, 8000, 2);
        var before = File.ReadAllBytes(input);
        var output = Path.Combine(_root.Path, "out.wav");
        var info = MusicAudio.EncodePcm24(input, output, -1.0, default);
        Assert.Equal(before, File.ReadAllBytes(input));
        var read = MusicAudio.ReadWavInfo(output)!.Value;
        Assert.Equal((WavInfo.Pcm, 24, 2, 8000), (read.Format, read.BitsPerSample, read.Channels, read.SampleRate));
        Assert.Equal(1.0, read.DurationS, 3);
        Assert.Equal(info.DataBytes, read.DataBytes);
        var bytes = File.ReadAllBytes(output);
        var peak = 0;
        for (var o = 44; o + 2 < bytes.Length; o += 3)
        {
            peak = Math.Max(peak, Math.Abs((bytes[o] | (bytes[o + 1] << 8) | (bytes[o + 2] << 16)) << 8 >> 8));
        }

        Assert.InRange(peak / 8388607.0, 0.88, Math.Pow(10, -1 / 20.0) + 1e-6);
        Assert.Throws<IOException>(() => MusicAudio.EncodePcm24(input, output, -1.0, default)); // Never overwrites.
        Assert.Null(MusicAudio.ReadWavInfo(Path.Combine(_root.Path, "missing.wav")));
    }

    [Fact]
    public void Progress_shares_follow_the_stages_and_slice_several_outputs()
    {
        Assert.Equal(0.10, MusicService.MapProgress(MusicStages.Loading, 1, 0, 1)!.Value, 6);
        Assert.Equal(0.15, MusicService.MapProgress(MusicStages.Preparing, 1, 0, 1)!.Value, 6);
        Assert.Equal(0.85, MusicService.MapProgress(MusicStages.Generating, 1, 0, 1)!.Value, 6);
        Assert.Equal(0.15 + (0.70 * 0.5 / 4), MusicService.MapProgress(MusicStages.Generating, 0.5, 0, 4)!.Value, 6);
        Assert.Equal(0.15 + (0.70 * 3.5 / 4), MusicService.MapProgress(MusicStages.Separating, 0.5, 3, 4)!.Value, 6);
        Assert.Equal(0.97, MusicService.MapProgress(MusicStages.Encoding, 1, 0, 1)!.Value, 6);
        Assert.Equal(1, MusicService.MapProgress(MusicStages.Saving, 7, 0, 1)!.Value, 6); // Clamped.
        Assert.Equal(0.85, MusicService.MapProgress(MusicStages.Encoding, double.NaN, 0, 1)!.Value, 6);
        Assert.Null(MusicService.MapProgress("dreaming", 0.5, 0, 1));
    }

    [Fact]
    public async Task Audio_uploads_record_their_length_and_resolve_only_for_music()
    {
        using var uploads = new UploadService(new UploadServiceOptions { Folder = _root.Sub("uploads"), SweepInterval = TimeSpan.Zero });
        var owner = ("app", ClientPrincipal.LocalDevice);
        using var wav = new MemoryStream(FakeMusicWorker.Wav(2.5));
        var info = await uploads.CreateAsync(owner, "audio/x-wav", null, wav, default);
        Assert.Equal(2.5, info.DurationS!.Value, 3);
        Assert.Equal("audio/x-wav", info.ContentType);
        Assert.Equal(2.5, uploads.ResolveAudio(owner, info.Id)!.Value.DurationS, 3);
        Assert.Null(uploads.ResolveImage(owner, info.Id));
        Assert.Null(uploads.ResolveVideo(owner, info.Id));
        Assert.Null(uploads.ResolveAudio(("other", ClientPrincipal.LocalDevice), info.Id));

        // Not a WAV: unsupported_media, and nothing stays behind. Other audio types need ffmpeg to be measured.
        var bad = await Assert.ThrowsAsync<ApiException>(() => uploads.CreateAsync(owner, "audio/wav", null, new MemoryStream([1, 2, 3, 4]), default));
        Assert.Equal(ErrorCodes.UnsupportedMedia, bad.Code);
        var mp3 = await Assert.ThrowsAsync<ApiException>(() => uploads.CreateAsync(owner, "audio/mpeg", null, new MemoryStream("ID3xxxx"u8.ToArray()), default));
        Assert.Equal(ErrorCodes.EngineMissing, mp3.Code);
        Assert.Single(Directory.EnumerateFiles(uploads.Folder, "upl_*"));

        // A paired device may not upload audio (music and stems are same-PC only); nothing is written.
        var remote = await Assert.ThrowsAsync<ApiException>(() =>
            uploads.CreateAsync(("app", "dev_0123456789abcdef"), "audio/wav", null, new MemoryStream(FakeMusicWorker.Wav(1)), default));
        Assert.Equal(ErrorCodes.FeatureDisabled, remote.Code);
        Assert.Single(Directory.EnumerateFiles(uploads.Folder, "upl_*"));
    }

    [Fact]
    public void An_infinite_sample_does_not_silence_the_output_and_all_non_finite_data_fails()
    {
        var input = Path.Combine(_root.Path, "inf.wav");
        MusicAudio.WriteFloatWav(input, [0.5f, float.PositiveInfinity, -0.25f, float.NaN, float.NegativeInfinity, 0.5f], 8000, 2);
        var output = Path.Combine(_root.Path, "inf-out.wav");
        MusicAudio.EncodePcm24(input, output, -1.0, default);
        var bytes = File.ReadAllBytes(output);
        int Sample(int i) => (bytes[44 + (i * 3)] | (bytes[45 + (i * 3)] << 8) | (bytes[46 + (i * 3)] << 16)) << 8 >> 8;

        // The peak is 0.5 (below -1 dBFS), so the gain stays 1; the non-finite samples are written as silence.
        Assert.Equal((int)Math.Round(0.5 * 8388607), Sample(0));
        Assert.Equal(0, Sample(1));
        Assert.Equal((int)Math.Round(-0.25 * 8388607), Sample(2));
        Assert.Equal((0, 0), (Sample(3), Sample(4)));

        var junk = Path.Combine(_root.Path, "junk.wav");
        MusicAudio.WriteFloatWav(junk, [float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.NaN], 8000, 2);
        var junkOut = Path.Combine(_root.Path, "junk-out.wav");
        Assert.Throws<InvalidDataException>(() => MusicAudio.EncodePcm24(junk, junkOut, -1.0, default));
    }

    [Fact]
    public void The_disk_need_counts_the_source_copy_the_float_work_files_and_the_outputs()
    {
        var outputs = 10 * MusicService.OutputBytesPerSecond * 2;
        var expected = (long)Math.Ceiling((1_000_000 + outputs + (outputs * 4.0 / 3.0)) * MusicService.DiskSafetyFactor);
        Assert.Equal(expected, MusicService.DiskNeedBytes(1_000_000, 10, 2));
        Assert.True(MusicService.DiskNeedBytes(1_000_000, 10, 2) - MusicService.DiskNeedBytes(0, 10, 2) >= 1_000_000);
        Assert.True(MusicService.DiskSafetyFactor > 1);
        Assert.Equal(4.0 / 3.0, MusicService.WorkingFloatFactor, 9);
    }

    [Fact]
    public void Worker_text_is_logged_without_paths_and_clients_get_fixed_texts()
    {
        var redacted = MusicService.Redact(@"failed at C:\Users\someone\addon\run.py and \\server\share\x and /home/u/y");
        Assert.DoesNotContain("someone", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("server", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("home", redacted, StringComparison.Ordinal);
        Assert.Contains("and/or", MusicService.Redact("failed and/or timed out"), StringComparison.Ordinal);
        Assert.True(MusicService.Redact(new string('x', 1000)).Length <= 200);
        Assert.Equal(ErrorCodes.EngineError, MusicService.WorkerCode("python_crashed"));
        Assert.Equal(ErrorCodes.EngineError, MusicService.WorkerCode(null));
        Assert.Equal(ErrorCodes.EngineRestarting, MusicService.WorkerCode(ErrorCodes.EngineRestarting));
        foreach (var code in new[] { ErrorCodes.EngineError, ErrorCodes.EngineRestarting, ErrorCodes.EngineBlockedByWindows, ErrorCodes.InsufficientMemory, ErrorCodes.EngineMissing })
        {
            Assert.True(ErrorCatalog.TryGet(code, out _));
            Assert.False(string.IsNullOrWhiteSpace(MusicService.WorkerText(code)));
        }
    }
}
