using System.Runtime.InteropServices;

namespace PhotoFilter;

/// <summary>A picture file found by the scan.</summary>
internal sealed record ScanItem(string Path, long Size, long MtimeTicks);

/// <summary>One face of a picture, as the cache keeps it.</summary>
internal sealed class FaceRecord
{
    public float X { get; init; }
    public float Y { get; init; }
    public float W { get; init; }
    public float H { get; init; }
    public float Score { get; init; }
    public float Quality { get; init; }

    /// <summary>L2-normalised, so the cosine of two faces is their dot product.</summary>
    public required float[] Embedding { get; init; }

    public float Area => W * H;
}

/// <summary>What the cache knows about one picture file (path, size and time identify the version that was read).</summary>
internal sealed class FileRecord
{
    public required string Path { get; init; }
    public long Size { get; init; }
    public long MtimeTicks { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>Null when the picture was analysed; otherwise a short code such as <c>decode_failed</c>.</summary>
    public string? Error { get; init; }

    /// <summary>The face model, <c>id|version|dim</c>. Null for failures.</summary>
    public string? Model { get; init; }

    public IReadOnlyList<FaceRecord> Faces { get; init; } = [];

    public DateTime MtimeUtc => new(MtimeTicks, DateTimeKind.Utc);
}

/// <summary>Result of analysing one file.</summary>
internal sealed class AnalyseOutcome
{
    public string? Error { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string? Model { get; init; }
    public IReadOnlyList<FaceRecord> Faces { get; init; } = [];

    public bool Ok => Error is null;

    public static AnalyseOutcome Fail(string code) => new() { Error = code };
}

/// <summary>Something that turns a picture file into faces. The real one talks to Portal AI Host.</summary>
internal interface IFaceAnalyser
{
    /// <summary>The face model this analyser uses, as <c>id|version</c>. Cached results of another model are stale.</summary>
    string ModelKey { get; }

    /// <param name="item">The picture.</param>
    /// <param name="cancellationToken">Cancels what is running now (requests in flight).</param>
    /// <param name="noNewWork">Once cancelled, no new upload or retry is started, but requests already running may finish.</param>
    Task<AnalyseOutcome> AnalyseAsync(ScanItem item, CancellationToken cancellationToken, CancellationToken noNewWork = default);
}

/// <summary>Stops the whole run (token revoked, no face model, host gone). The cache is already consistent.</summary>
internal sealed class RunAbortedException(string message, int exitCode) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

/// <summary>A wrong command line or an unsafe folder choice.</summary>
internal sealed class UsageException(string message) : Exception(message);

internal static class ModelKeys
{
    /// <summary><c>id|version</c> of a stored <c>id|version|dim</c> model string.</summary>
    public static string? Key(string? model)
    {
        if (model is null)
        {
            return null;
        }

        var parts = model.Split('|');
        return parts.Length >= 2 ? parts[0] + "|" + parts[1] : model;
    }

    /// <summary>The most common model key among analysed records, or null for none.</summary>
    public static string? Primary(IEnumerable<FileRecord> records) =>
        records.Where(r => r.Error is null && r.Model is not null)
            .GroupBy(r => Key(r.Model)!, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

    /// <summary>"sface 1 (1,200), other 2 (30)" for a message.</summary>
    public static string Describe(IEnumerable<FileRecord> records) =>
        string.Join(", ", records.Where(r => r.Error is null && r.Model is not null)
            .GroupBy(r => Key(r.Model)!, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key.Replace('|', ' ')} ({g.Count():N0})"));
}

internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Usage = 2;
    public const int HostUnavailable = 3;
    public const int FacesUnavailable = 4;
    public const int Interrupted = 5;
    public const int RunFailed = 6;
}

internal static class Embeddings
{
    /// <summary>Decodes the host's base64 little-endian float32 vector, re-normalises it, and rejects bad data.</summary>
    public static float[]? Decode(string base64, int expectedDim)
    {
        if (!BitConverter.IsLittleEndian)
        {
            throw new PlatformNotSupportedException("Big-endian machines are not supported.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length == 0 || bytes.Length % sizeof(float) != 0 || (expectedDim > 0 && bytes.Length != expectedDim * sizeof(float)))
        {
            return null;
        }

        var values = MemoryMarshal.Cast<byte, float>(bytes).ToArray();
        return Normalise(values);
    }

    public static string Encode(float[] values) => Convert.ToBase64String(MemoryMarshal.AsBytes<float>(values));

    /// <summary>Scales to length 1. Returns null for NaN, infinity or an all-zero vector.</summary>
    public static float[]? Normalise(float[] values)
    {
        double sum = 0;
        foreach (var v in values)
        {
            if (!float.IsFinite(v))
            {
                return null;
            }

            sum += (double)v * v;
        }

        if (sum < 1e-12)
        {
            return null;
        }

        var inv = (float)(1.0 / Math.Sqrt(sum));
        var result = new float[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            result[i] = values[i] * inv;
        }

        return result;
    }

    public static float Dot(float[] a, float[] b)
    {
        var n = Math.Min(a.Length, b.Length);
        return Dot(a.AsSpan(0, n), b.AsSpan(0, n));
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var n = a.Length;
        var i = 0;
        var acc = System.Numerics.Vector<float>.Zero;
        var width = System.Numerics.Vector<float>.Count;
        for (; i <= n - width; i += width)
        {
            acc += new System.Numerics.Vector<float>(a.Slice(i, width)) * new System.Numerics.Vector<float>(b.Slice(i, width));
        }

        var total = System.Numerics.Vector.Sum(acc);
        for (; i < n; i++)
        {
            total += a[i] * b[i];
        }

        return total;
    }
}
