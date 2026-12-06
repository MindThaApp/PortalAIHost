using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Abstractions;

/// <summary>
/// Local face analysis of a picture file (docs/api-v1.md, "Faces"). Everything runs on this PC. Faces are biometric
/// data: implementations never log boxes, embeddings or file paths and never send them anywhere.
/// </summary>
public interface IFaceAnalyser
{
    /// <summary>Null when faces can be analysed now; otherwise why not, as an api-v1 error code (engine_missing or model_not_installed).</summary>
    string? Blocker { get; }

    /// <summary>The vision models installed on this PC (built-in and the owner's custom ones).</summary>
    IReadOnlyList<VisionModelInfo> ListModels();

    /// <summary>
    /// Finds the faces of the picture at <paramref name="imagePath"/> (a host-owned upload file, opened read-only) and
    /// describes each with an embedding of <paramref name="modelId"/> (null: the default face model). Throws
    /// <see cref="ApiException"/> with model_not_installed, request_too_large, unsupported_media, decode_failed or
    /// engine_missing.
    /// </summary>
    Task<FaceAnalyseResponse> AnalyseAsync(string imagePath, string? modelId, CancellationToken ct);
}
