using System.Security.Cryptography;

namespace PhotoFilter.Tests;

/// <summary>A generated folder tree in %TEMP% with photos, people, cache and output folders. Nothing of the real PC is read.</summary>
internal sealed class Fixture : IDisposable
{
    public Fixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "pf-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Photos);
    }

    public string Root { get; }

    public string Photos => Path.Combine(Root, "photos");

    public string People => Path.Combine(Root, "people");

    public string Cache => Path.Combine(Root, "cache");

    public string Out => Path.Combine(Root, "out");

    public static DateTime BaseTime { get; } = new(2019, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    public string AddPhoto(string relative, string marker, int size = 25_000, string kind = "jpg", int mtimeDays = 0)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, FakeHost.MakePicture(marker, relative, size, kind));
        File.SetLastWriteTimeUtc(path, BaseTime.AddDays(mtimeDays));
        return path;
    }

    public string AddBytes(string relative, byte[] bytes)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, BaseTime);
        return path;
    }

    /// <summary>Hash, size and time of every file and the name of every folder below a directory.</summary>
    public static List<string> Snapshot(string directory)
    {
        var lines = new List<string>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(directory, entry);
            if (Directory.Exists(entry))
            {
                lines.Add("D " + rel);
            }
            else
            {
                var info = new FileInfo(entry);
                lines.Add($"F {rel} {info.Length} {info.LastWriteTimeUtc.Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry)))}");
            }
        }

        return lines;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The standard family fixture: Mum, Dad and Sara among strangers and damaged files.</summary>
    public static Fixture Family()
    {
        var f = new Fixture();
        f.AddPhoto("photos/a/m1.jpg", "PF:Mum;", mtimeDays: 1);
        f.AddPhoto("photos/a/m2.jpg", "PF:Mum;", mtimeDays: 2);
        f.AddPhoto("photos/a/d1.jpg", "PF:Dad;", mtimeDays: 3);
        f.AddPhoto("photos/b/md.jpg", "PF:Mum,Dad;", mtimeDays: 4);
        f.AddPhoto("photos/b/s1.png", "PF:Sara;", kind: "png", mtimeDays: 5);
        f.AddPhoto("photos/b/x1.webp", "PF:Stranger1;", kind: "webp", mtimeDays: 6);
        f.AddPhoto("photos/b/x2.JPG", "PF:Stranger2,Stranger3;", mtimeDays: 7);
        f.AddPhoto("photos/b/none.jpg", "no faces here", mtimeDays: 8);
        f.AddPhoto("photos/b/bad.jpg", "BAD", mtimeDays: 9);
        f.AddBytes("photos/b/notimage.jpg", new byte[30_000]);
        f.AddPhoto("photos/c/tiny.jpg", "PF:Mum;", size: 5_000);
        f.AddBytes("photos/c/readme.txt", [1, 2, 3]);
        f.AddBytes("photos/c/clip.mp4", new byte[30_000]);
        f.AddPhoto("photos/c/dup/m1.jpg", "PF:Mum;", mtimeDays: 10);
        f.AddPhoto("people/Mum/ref1.jpg", "PF:Mum;", size: 25_000);
        f.AddPhoto("people/Mum/ref2.jpg", "PF:Mum;", size: 25_000);
        f.AddPhoto("people/Mum/ref3.jpg", "PF:Mum;", size: 25_000);
        f.AddPhoto("people/Dad/ref1.jpg", "PF:Dad;");
        f.AddPhoto("people/Dad/ref2.jpg", "PF:Dad;");
        f.AddPhoto("people/Sara/two-faces.jpg", "PF:Sara*80,Stranger9*20;");
        return f;
    }
}
