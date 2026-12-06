namespace PhotoFilter;

/// <summary>One face to be grouped.</summary>
internal sealed record FaceRef(FileRecord Photo, FaceRecord Face);

internal sealed class FaceCluster
{
    public int Id { get; set; }
    public required List<FaceRef> Members { get; init; }

    public int PhotoCount => Members.Select(m => m.Photo.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    public double MeanQuality => Members.Count == 0 ? 0 : Members.Average(m => m.Face.Quality);

    /// <summary>The best faces, highest quality first, one per photo.</summary>
    public List<FaceRef> Representatives(int count)
    {
        var picked = new List<FaceRef>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in Members.OrderByDescending(m => m.Face.Quality).ThenBy(m => m.Photo.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (seen.Add(m.Photo.Path))
            {
                picked.Add(m);
                if (picked.Count == count)
                {
                    break;
                }
            }
        }

        return picked;
    }
}

/// <summary>
/// Groups faces by single-pass greedy clustering: every face, best quality first, joins the cluster whose centroid it is
/// closest to (cosine, at least the threshold) or starts a new cluster. That costs faces x clusters dot products, not
/// faces squared, and it runs on several cores once there are many clusters.
/// </summary>
internal static class Clusterer
{
    private const int ParallelFrom = 4096;
    private const int ChunkRows = 2048;

    public static List<FaceCluster> Cluster(IReadOnlyList<FaceRef> faces, float threshold, CancellationToken ct = default)
    {
        if (faces.Count == 0)
        {
            return [];
        }

        var dim = faces[0].Face.Embedding.Length;
        var order = faces
            .Select((f, i) => (f, i))
            .OrderByDescending(x => x.f.Face.Quality)
            .ThenBy(x => x.i)
            .Select(x => x.f)
            .ToList();

        var centroids = new float[1024 * dim]; // normalised centroid rows
        var sums = new float[centroids.Length]; // running sums
        var members = new List<List<FaceRef>>();
        var count = 0;
        var chunkBest = new int[64];
        var chunkScore = new float[64];

        foreach (var item in order)
        {
            ct.ThrowIfCancellationRequested();
            var emb = item.Face.Embedding;
            if (emb.Length != dim)
            {
                continue;
            }

            var bestIndex = -1;
            var bestScore = float.NegativeInfinity;
            if (count < ParallelFrom)
            {
                Scan(centroids, dim, 0, count, emb, ref bestIndex, ref bestScore);
            }
            else
            {
                var chunks = (count + ChunkRows - 1) / ChunkRows;
                if (chunks > chunkBest.Length)
                {
                    chunkBest = new int[chunks * 2];
                    chunkScore = new float[chunks * 2];
                }

                var cb = chunkBest;
                var cs = chunkScore;
                var snapshot = centroids;
                var total = count;
                Parallel.For(0, chunks, c =>
                {
                    var from = c * ChunkRows;
                    var to = Math.Min(total, from + ChunkRows);
                    var bi = -1;
                    var bs = float.NegativeInfinity;
                    Scan(snapshot, dim, from, to, emb, ref bi, ref bs);
                    cb[c] = bi;
                    cs[c] = bs;
                });
                for (var c = 0; c < chunks; c++)
                {
                    if (cs[c] > bestScore)
                    {
                        bestScore = cs[c];
                        bestIndex = cb[c];
                    }
                }
            }

            if (bestIndex >= 0 && bestScore >= threshold)
            {
                members[bestIndex].Add(item);
                Update(sums, centroids, dim, bestIndex, emb);
            }
            else
            {
                if ((count + 1) * dim > centroids.Length)
                {
                    Array.Resize(ref centroids, centroids.Length * 2);
                    Array.Resize(ref sums, sums.Length * 2);
                }

                members.Add([item]);
                emb.CopyTo(centroids, count * dim);
                emb.CopyTo(sums, count * dim);
                count++;
            }
        }

        var clusters = members
            .Select(m => new FaceCluster { Members = m })
            .OrderByDescending(c => c.Members.Count)
            .ThenBy(c => c.Members[0].Photo.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        for (var i = 0; i < clusters.Count; i++)
        {
            clusters[i].Id = i + 1;
        }

        return clusters;
    }

    private static void Scan(float[] centroids, int dim, int from, int to, float[] emb, ref int bestIndex, ref float bestScore)
    {
        for (var row = from; row < to; row++)
        {
            var score = Embeddings.Dot(emb, centroids.AsSpan(row * dim, dim));
            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = row;
            }
        }
    }

    private static void Update(float[] sums, float[] centroids, int dim, int row, float[] emb)
    {
        var sum = sums.AsSpan(row * dim, dim);
        double norm = 0;
        for (var i = 0; i < dim; i++)
        {
            sum[i] += emb[i];
            norm += (double)sum[i] * sum[i];
        }

        var inv = norm > 1e-12 ? (float)(1.0 / Math.Sqrt(norm)) : 1f;
        var centroid = centroids.AsSpan(row * dim, dim);
        for (var i = 0; i < dim; i++)
        {
            centroid[i] = sum[i] * inv;
        }
    }
}
