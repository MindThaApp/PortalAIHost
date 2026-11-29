using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Runtime;

/// <summary>Tells the weights of a vision chat model from its picture projector.</summary>
public static class VisionFiles
{
    /// <summary>
    /// Splits the files of an installed model into the weights and the picture projector (the catalogue file with role
    /// "mmproj", matched by file name). The projector is null for a text model, a model with no catalogue entry, or when
    /// the projector file is not among the files; the weights then keep every file, in order.
    /// </summary>
    public static (IReadOnlyList<string> Weights, string? Mmproj) Split(IReadOnlyList<string> files, CatalogueEntry? entry)
    {
        if (entry is null || !entry.IsVision)
        {
            return (files, null);
        }

        var names = entry.Files.Where(f => f.Role == FileRoles.Mmproj).Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mmproj = files.FirstOrDefault(f => names.Contains(Path.GetFileName(f)));
        return mmproj is null ? (files, null) : ([.. files.Where(f => f != mmproj)], mmproj);
    }
}
