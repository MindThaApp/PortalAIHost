using System.Buffers.Binary;

namespace Portal.AiHost.Core.Music;

/// <summary>The header facts of a WAV file.</summary>
public readonly record struct WavInfo(int Format, int Channels, int SampleRate, int BitsPerSample, long DataOffset, long DataBytes)
{
    public const int Pcm = 1;
    public const int Float = 3;

    public int BlockAlign => Channels * (BitsPerSample / 8);

    public long Frames => BlockAlign == 0 ? 0 : DataBytes / BlockAlign;

    public double DurationS => SampleRate == 0 ? 0 : (double)Frames / SampleRate;
}

/// <summary>
/// The small amount of audio work the Host does itself: reading WAV headers (an upload's length, an output's length) and
/// turning the worker's 32-bit float WAV into the 24-bit PCM WAV that apps get, with the peak held at -1 dBFS. Every file
/// it writes is new (FileMode.CreateNew); it never opens an existing file for writing. flac and mp3 come with the ffmpeg
/// pipeline (design phase 4).
/// </summary>
public static class MusicAudio
{
    private const int BlockFrames = 16384;

    /// <summary>Reads the header of a PCM (16, 24 or 32 bit) or float (32 bit) WAV file; null when it is anything else.</summary>
    public static WavInfo? ReadWavInfo(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadWavInfo(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static WavInfo? ReadWavInfo(Stream f)
    {
        ArgumentNullException.ThrowIfNull(f);
        Span<byte> head = stackalloc byte[12];
        if (f.Read(head) != 12 || !head[..4].SequenceEqual("RIFF"u8) || !head[8..12].SequenceEqual("WAVE"u8))
        {
            return null;
        }

        int format = 0, channels = 0, rate = 0, bits = 0;
        Span<byte> chunk = stackalloc byte[8];
        Span<byte> fmt = stackalloc byte[40];
        while (f.Read(chunk) == 8)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            var start = f.Position;
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                if (size < 16)
                {
                    return null;
                }

                var n = f.Read(fmt[..(int)Math.Min(size, 40)]);
                format = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(fmt[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
                if (format == 0xFFFE && n >= 26)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(fmt[24..]); // WAVE_FORMAT_EXTENSIBLE: the sub-format.
                }
            }
            else if (chunk[..4].SequenceEqual("data"u8))
            {
                var available = f.Length - start;
                var bytes = size == uint.MaxValue || size > available ? available : size;
                var ok = format switch
                {
                    WavInfo.Pcm => bits is 16 or 24 or 32,
                    WavInfo.Float => bits == 32,
                    _ => false,
                };
                return ok && channels is >= 1 and <= 8 && rate is >= 8000 and <= 192000
                    ? new WavInfo(format, channels, rate, bits, start, bytes)
                    : null;
            }

            f.Position = start + size + (size & 1);
        }

        return null;
    }

    /// <summary>Writes interleaved float samples as a new 32-bit float WAV file (fails if the file exists).</summary>
    public static void WriteFloatWav(string path, ReadOnlySpan<float> interleaved, int sampleRate, int channels)
    {
        using var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var dataBytes = (long)interleaved.Length * 4;
        WriteHeader(f, WavInfo.Float, channels, sampleRate, 32, dataBytes);
        var buffer = new byte[Math.Min(interleaved.Length, BlockFrames * channels) * 4];
        for (var i = 0; i < interleaved.Length;)
        {
            var n = Math.Min(buffer.Length / 4, interleaved.Length - i);
            for (var k = 0; k < n; k++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(k * 4), interleaved[i + k]);
            }

            f.Write(buffer, 0, n * 4);
            i += n;
        }
    }

    /// <summary>
    /// Writes <paramref name="output"/> (a new file) as 24-bit PCM from the WAV <paramref name="input"/>, lowering the
    /// level only when a sample peak is above <paramref name="peakLimitDbfs"/>. No loudness normalisation. Returns the
    /// header of the written file.
    /// </summary>
    public static WavInfo EncodePcm24(string input, string output, double peakLimitDbfs, CancellationToken ct)
    {
        using var src = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        var info = ReadWavInfo(src) ?? throw new InvalidDataException("The worker's output is not a WAV file the Host can read.");
        var limit = Math.Pow(10, peakLimitDbfs / 20);

        // NaN and infinite samples are skipped here and written as silence below: one +Inf must not turn the gain to zero.
        double peak = 0;
        long samples = 0, finite = 0;
        ForEachBlock(src, info, ct, block =>
        {
            samples += block.Length;
            foreach (var v in block)
            {
                if (!float.IsFinite(v))
                {
                    continue;
                }

                finite++;
                var a = Math.Abs(v);
                if (a > peak)
                {
                    peak = a;
                }
            }
        });
        if (samples > 0 && finite == 0)
        {
            throw new InvalidDataException("The worker's output holds no finite samples.");
        }

        var gain = peak > limit ? limit / peak : 1.0;

        using var dst = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
        WriteHeader(dst, WavInfo.Pcm, info.Channels, info.SampleRate, 24, info.Frames * info.Channels * 3);
        var outBuffer = new byte[BlockFrames * info.Channels * 3];
        ForEachBlock(src, info, ct, block =>
        {
            for (var i = 0; i < block.Length; i++)
            {
                var v = float.IsFinite(block[i]) ? Math.Clamp(block[i] * gain, -1.0, 1.0) : 0;
                var s = (int)Math.Round(v * 8388607);
                outBuffer[i * 3] = (byte)s;
                outBuffer[(i * 3) + 1] = (byte)(s >> 8);
                outBuffer[(i * 3) + 2] = (byte)(s >> 16);
            }

            dst.Write(outBuffer, 0, block.Length * 3);
        });
        dst.Flush();
        return new WavInfo(WavInfo.Pcm, info.Channels, info.SampleRate, 24, 44, info.Frames * info.Channels * 3);
    }

    /// <summary>Number of waveform slices in <see cref="MusicOutput.Peaks"/>.</summary>
    public const int PeakCount = 200;

    /// <summary>
    /// The loudest absolute sample (all channels) of each of <paramref name="buckets"/> equal slices of a WAV file, rounded to
    /// 3 decimals. Reads the file once and never writes.
    /// </summary>
    public static List<float> Peaks(string wavPath, int buckets, CancellationToken ct)
    {
        using var src = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        var info = ReadWavInfo(src) ?? throw new InvalidDataException("Not a WAV file the Host can read.");
        var peaks = new float[buckets];
        var frames = Math.Max(1, info.Frames);
        long frame = 0;
        ForEachBlock(src, info, ct, block =>
        {
            for (var i = 0; i < block.Length; i += info.Channels)
            {
                var bucket = (int)Math.Min(buckets - 1, frame * buckets / frames);
                for (var c = 0; c < info.Channels && i + c < block.Length; c++)
                {
                    var a = Math.Abs(block[i + c]);
                    if (float.IsFinite(a) && a > peaks[bucket])
                    {
                        peaks[bucket] = a;
                    }
                }

                frame++;
            }
        });
        return [.. peaks.Select(v => MathF.Round(Math.Min(1f, v), 3))];
    }

    private delegate void BlockAction(ReadOnlySpan<float> block);

    private static void ForEachBlock(Stream src, WavInfo info, CancellationToken ct, BlockAction action)
    {
        var bytesPerSample = info.BitsPerSample / 8;
        var raw = new byte[BlockFrames * info.BlockAlign];
        var samples = new float[BlockFrames * info.Channels];
        src.Position = info.DataOffset;
        var left = info.Frames * info.BlockAlign;
        while (left > 0)
        {
            ct.ThrowIfCancellationRequested();
            var want = (int)Math.Min(raw.Length, left);
            src.ReadExactly(raw, 0, want);
            left -= want;
            var count = want / bytesPerSample;
            for (var i = 0; i < count; i++)
            {
                var o = i * bytesPerSample;
                samples[i] = (info.Format, info.BitsPerSample) switch
                {
                    (WavInfo.Float, _) => BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(o)),
                    (_, 16) => BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(o)) / 32768f,
                    (_, 24) => ((raw[o] | (raw[o + 1] << 8) | (raw[o + 2] << 16)) << 8 >> 8) / 8388608f,
                    _ => BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(o)) / 2147483648f,
                };
            }

            action(samples.AsSpan(0, count));
        }
    }

    private static void WriteHeader(Stream f, int format, int channels, int rate, int bits, long dataBytes)
    {
        Span<byte> h = stackalloc byte[44];
        var data = (uint)Math.Min(dataBytes, uint.MaxValue - 36);
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], data + 36);
        "WAVEfmt "u8.CopyTo(h[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(h[20..], (ushort)format);
        BinaryPrimitives.WriteUInt16LittleEndian(h[22..], (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], rate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], rate * channels * (bits / 8));
        BinaryPrimitives.WriteUInt16LittleEndian(h[32..], (ushort)(channels * (bits / 8)));
        BinaryPrimitives.WriteUInt16LittleEndian(h[34..], (ushort)bits);
        "data"u8.CopyTo(h[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], data);
        f.Write(h);
    }
}
