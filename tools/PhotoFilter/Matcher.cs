namespace PhotoFilter;

/// <summary>A person to look for: every reference face plus their average.</summary>
internal sealed class Person
{
    public required string Name { get; init; }
    public required IReadOnlyList<float[]> References { get; init; }
    public required float[] Centroid { get; init; }
    public required string Model { get; init; }
}

internal sealed record PersonHit(Person Person, float BestScore);

internal sealed class PhotoMatch
{
    public required FileRecord Photo { get; init; }
    public required IReadOnlyList<PersonHit> Hits { get; init; }

    /// <summary>Faces of good enough quality that matched somebody.</summary>
    public int MatchedFaces { get; init; }

    /// <summary>Faces of good enough quality that matched nobody.</summary>
    public int UnknownFaces { get; init; }

    public int LowQualityFaces { get; init; }
}

internal sealed class MatchSettings
{
    public float Threshold { get; init; } = 0.363f;
    public float MinQuality { get; init; } = 0.3f;

    /// <summary>A face that matches several people goes to the best one and to any other within this many points of it.</summary>
    public float TieMargin { get; init; } = 0.05f;
}

/// <summary>Builds the people from reference folders and matches cached faces against them.</summary>
internal static class Matcher
{
    /// <summary>
    /// Reads the reference photos of each person folder from the cache. A photo with several faces gives its largest face.
    /// Returns the people that have at least one usable reference.
    /// </summary>
    public static List<Person> BuildPeople(string peopleFolder, FaceCache cache, TextWriter log, float minQuality)
    {
        var people = new List<Person>();
        foreach (var dir in Directory.EnumerateDirectories(peopleFolder).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            var refs = new List<float[]>();
            var weak = new List<(FaceRecord Face, string File, string? Model)>();
            string? model = null;
            var photos = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Where(Scanner.IsPicture)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var file in photos)
            {
                var record = cache.Get(Path.GetFullPath(file));
                if (record is null)
                {
                    log.WriteLine($"  {name}: {Path.GetFileName(file)} was not analysed (too small or unreadable); skipped.");
                    continue;
                }

                if (record.Error is not null)
                {
                    log.WriteLine($"  {name}: {Path.GetFileName(file)} could not be read ({record.Error}); skipped.");
                    continue;
                }

                if (record.Faces.Count == 0)
                {
                    log.WriteLine($"  WARNING {name}: no face found in {Path.GetFileName(file)}; use a clearer photo.");
                    continue;
                }

                var face = record.Faces.OrderByDescending(f => f.Area).First();
                if (record.Faces.Count > 1)
                {
                    log.WriteLine($"  {name}: {Path.GetFileName(file)} has {record.Faces.Count} faces; using the largest one. Make sure it is {name}.");
                }

                if (face.Quality < minQuality)
                {
                    log.WriteLine($"  WARNING {name}: the face in {Path.GetFileName(file)} is small, blurred or turned away (quality {face.Quality:0.00}, below {minQuality:0.##}); it is not used if better references exist.");
                    weak.Add((face, file, record.Model));
                    continue;
                }

                model ??= record.Model;
                if (!string.Equals(ModelKeys.Key(model), ModelKeys.Key(record.Model), StringComparison.Ordinal))
                {
                    log.WriteLine($"  {name}: {Path.GetFileName(file)} was made with a different face model; skipped.");
                    continue;
                }

                refs.Add(face.Embedding);
            }

            if (refs.Count == 0 && weak.Count > 0)
            {
                var best = weak.OrderByDescending(w => w.Face.Quality).First();
                log.WriteLine($"  WARNING {name}: no reference reaches the minimum quality, so the best one ({Path.GetFileName(best.File)}, quality {best.Face.Quality:0.00}) is used. Matches may be poor; add clearer photos.");
                refs.Add(best.Face.Embedding);
                model = best.Model;
            }

            if (refs.Count == 0)
            {
                log.WriteLine($"WARNING: {name} has no usable reference face and will not be searched for.");
                continue;
            }

            var sum = new float[refs[0].Length];
            foreach (var r in refs)
            {
                for (var i = 0; i < sum.Length && i < r.Length; i++)
                {
                    sum[i] += r[i];
                }
            }

            people.Add(new Person
            {
                Name = name,
                References = refs,
                Centroid = Embeddings.Normalise(sum) ?? refs[0],
                Model = model ?? "",
            });
            log.WriteLine($"  {name}: {refs.Count} reference face{(refs.Count == 1 ? "" : "s")}.");
        }

        return people;
    }

    /// <summary>The score of a face against a person, and whether it counts as that person.</summary>
    public static (float Score, bool IsMatch) Compare(float[] face, Person person, float threshold)
    {
        var best = float.NegativeInfinity;
        foreach (var r in person.References)
        {
            best = Math.Max(best, Embeddings.Dot(face, r));
        }

        var centroid = Embeddings.Dot(face, person.Centroid);
        return (Math.Max(best, centroid), best >= threshold || centroid >= threshold);
    }

    /// <summary>Matches the given pictures against the people. Only pictures with at least one matching face are returned.</summary>
    public static List<PhotoMatch> Match(IEnumerable<FileRecord> photos, IReadOnlyList<Person> people, MatchSettings settings)
    {
        var result = new List<PhotoMatch>();
        foreach (var photo in photos)
        {
            if (photo.Error is not null || photo.Faces.Count == 0)
            {
                continue;
            }

            var best = new Dictionary<Person, float>();
            var matched = 0;
            var unknown = 0;
            var lowQuality = 0;
            foreach (var face in photo.Faces)
            {
                if (face.Quality < settings.MinQuality)
                {
                    lowQuality++;
                    continue;
                }

                var scores = new List<(Person Person, float Score)>();
                foreach (var person in people)
                {
                    if (!string.Equals(ModelKeys.Key(person.Model), ModelKeys.Key(photo.Model), StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var (score, isMatch) = Compare(face.Embedding, person, settings.Threshold);
                    if (isMatch)
                    {
                        scores.Add((person, score));
                    }
                }

                if (scores.Count == 0)
                {
                    unknown++;
                    continue;
                }

                matched++;
                var top = scores.Max(s => s.Score);
                foreach (var (person, score) in scores)
                {
                    if (score >= top - settings.TieMargin)
                    {
                        best[person] = Math.Max(best.GetValueOrDefault(person, float.NegativeInfinity), score);
                    }
                }
            }

            if (best.Count > 0)
            {
                result.Add(new PhotoMatch
                {
                    Photo = photo,
                    Hits = [.. best.Select(kv => new PersonHit(kv.Key, kv.Value)).OrderBy(h => h.Person.Name, StringComparer.OrdinalIgnoreCase)],
                    MatchedFaces = matched,
                    UnknownFaces = unknown,
                    LowQualityFaces = lowQuality,
                });
            }
        }

        return result;
    }
}
