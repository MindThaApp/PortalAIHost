namespace Portal.AiHost.Contracts;

/// <summary>Values of <see cref="VisionModelInfo.Task"/>.</summary>
public static class VisionTasks
{
    /// <summary>Finds faces (boxes and five landmarks).</summary>
    public const string FaceDetect = "face_detect";

    /// <summary>Turns an aligned 112 x 112 face into an embedding.</summary>
    public const string Face = "face";

    /// <summary>Turns a whole picture, or a text, into an embedding of one shared space (POST /host/vision/embed).</summary>
    public const string Embed = "embed";

    /// <summary>Describes a picture in words (POST /host/vision/caption).</summary>
    public const string Caption = "caption";

    /// <summary>Reads the text in a picture (POST /host/vision/ocr).</summary>
    public const string Ocr = "ocr";
}

/// <summary>Values of <see cref="CaptionRequest.Style"/>.</summary>
public static class CaptionStyles
{
    /// <summary>One short sentence (the default).</summary>
    public const string Short = "short";

    /// <summary>A few sentences.</summary>
    public const string Detailed = "detailed";
}

/// <summary>Values of <see cref="VisionCapability.Detail"/> (open set: an unknown value means not available).</summary>
public static class VisionDetailStates
{
    public const string Ready = "ready";
    public const string NoModel = "no_model";
}

/// <summary>Values of <see cref="VisionModelInfo.LicenceClass"/>.</summary>
public static class VisionLicenceClasses
{
    public const string CommercialOk = "commercial_ok";
    public const string NonCommercial = "non_commercial";
}

/// <summary>One entry of GET /host/vision/models.</summary>
public sealed class VisionModelInfo
{
    public required string Id { get; set; }
    public required string Version { get; set; }

    /// <summary>See <see cref="VisionTasks"/>.</summary>
    public required string Task { get; set; }

    /// <summary>Length of the embedding, for embedding models.</summary>
    public int? Dim { get; set; }

    /// <summary>See <see cref="VisionLicenceClasses"/>.</summary>
    public required string LicenceClass { get; set; }

    /// <summary><c>catalogue</c> (shipped or fetched by the host) or <c>custom</c> (the owner's own folder).</summary>
    public required string Source { get; set; }

    public List<string>? Languages { get; set; }
}

/// <summary>POST /host/faces/analyse.</summary>
public sealed class FaceAnalyseRequest
{
    /// <summary>The id of one of this app's picture uploads.</summary>
    public string? UploadId { get; set; }

    /// <summary>The face embedding model (an id from GET /host/vision/models with task <c>face</c>). Default: the built-in one.</summary>
    public string? Model { get; set; }
}

/// <summary>The embedding model that produced the faces' vectors.</summary>
public sealed class FaceModelRef
{
    public required string Id { get; set; }
    public required string Version { get; set; }
    public int Dim { get; set; }
}

/// <summary>One face of a picture. Coordinates are pixels of the picture as it stands (EXIF orientation applied).</summary>
public sealed class FaceInfo
{
    /// <summary>x, y, width, height.</summary>
    public required float[] Box { get; set; }

    public float Score { get; set; }

    /// <summary>Five [x, y] points: right eye, left eye, nose tip, right and left mouth corners (the subject's right is on the picture's left).</summary>
    public required float[][] Landmarks { get; set; }

    /// <summary>0-1: how useful the face is for matching (docs/api-v1.md, "Faces").</summary>
    public float Quality { get; set; }

    /// <summary>Base64 of dim little-endian float32 values, L2-normalised (cosine similarity = dot product).</summary>
    public required string Embedding { get; set; }
}

/// <summary>Answer of POST /host/faces/analyse.</summary>
public sealed class FaceAnalyseResponse
{
    public required FaceModelRef Model { get; set; }
    public required List<FaceInfo> Faces { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>POST /host/faces/embed.</summary>
public sealed class FaceEmbedRequest
{
    /// <summary>The id of one of this app's picture uploads.</summary>
    public string? UploadId { get; set; }

    /// <summary>x, y, width, height in pixels of the upright picture: the face the caller chose.</summary>
    public double[]? Box { get; set; }

    /// <summary>The face embedding model (an id from GET /host/vision/models with task <c>face</c>). Default: the built-in one.</summary>
    public string? Model { get; set; }
}

/// <summary>Answer of POST /host/faces/embed: the one face that matched the requested box.</summary>
public sealed class FaceEmbedResponse
{
    public required FaceModelRef Model { get; set; }

    /// <summary>The detected face that was embedded (its own box, score, landmarks and quality).</summary>
    public required FaceInfo Face { get; set; }

    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>One item of POST /host/vision/embed: exactly one of <see cref="UploadId"/> and <see cref="Text"/>.</summary>
public sealed class EmbedItemRequest
{
    /// <summary>The id of one of this app's picture uploads.</summary>
    public string? UploadId { get; set; }

    /// <summary>A text to embed (a search phrase, a caption).</summary>
    public string? Text { get; set; }
}

/// <summary>POST /host/vision/embed.</summary>
public sealed class EmbedRequest
{
    /// <summary>The embedding model (an id from GET /host/vision/models with task <c>embed</c>). Default: the built-in one.</summary>
    public string? Model { get; set; }

    /// <summary>1 to 32 items; their vectors come back with the index of the item.</summary>
    public List<EmbedItemRequest>? Items { get; set; }
}

/// <summary>The embedding model that produced the vectors.</summary>
public sealed class EmbedModelRef
{
    public required string Id { get; set; }
    public required string Version { get; set; }
    public int Dim { get; set; }
}

/// <summary>The vector of one item.</summary>
public sealed class EmbedVector
{
    /// <summary>Position of the item in the request.</summary>
    public int Index { get; set; }

    /// <summary>Base64 of dim little-endian float32 values, L2-normalised (cosine similarity = dot product).</summary>
    public required string Embedding { get; set; }
}

/// <summary>Answer of POST /host/vision/embed.</summary>
public sealed class EmbedResponse
{
    public required EmbedModelRef Model { get; set; }
    public required List<EmbedVector> Vectors { get; set; }
}

/// <summary>POST /host/vision/caption.</summary>
public sealed class CaptionRequest
{
    /// <summary>The id of one of this app's picture uploads.</summary>
    public string? UploadId { get; set; }

    /// <summary><see cref="CaptionStyles"/>. Missing: <c>short</c>.</summary>
    public string? Style { get; set; }

    /// <summary>A language tag such as <c>en</c> or <c>de-DE</c>. A model that cannot write it answers in its own language.</summary>
    public string? Language { get; set; }

    /// <summary>A caption model id from GET /host/vision/models with task <c>caption</c>. Default: the installed one.</summary>
    public string? Model { get; set; }
}

/// <summary>The model that produced a caption or an OCR text.</summary>
public sealed class VisionModelRef
{
    public required string Id { get; set; }
    public required string Version { get; set; }
}

/// <summary>Answer of POST /host/vision/caption.</summary>
public sealed class CaptionResponse
{
    public required VisionModelRef Model { get; set; }

    /// <summary>Plain text, at most 4000 characters, without control characters.</summary>
    public required string Text { get; set; }
}

/// <summary>POST /host/vision/ocr.</summary>
public sealed class OcrRequest
{
    /// <summary>The id of one of this app's picture uploads.</summary>
    public string? UploadId { get; set; }

    /// <summary>Up to 8 language tags to expect (a hint). Missing: the model decides.</summary>
    public List<string>? Languages { get; set; }

    /// <summary>An OCR model id from GET /host/vision/models with task <c>ocr</c>. Default: the installed one.</summary>
    public string? Model { get; set; }
}

/// <summary>One line of recognised text with its box (pixels of the upright picture).</summary>
public sealed class OcrLine
{
    public required string Text { get; set; }

    /// <summary>x, y, width, height.</summary>
    public required float[] Box { get; set; }
}

/// <summary>Answer of POST /host/vision/ocr.</summary>
public sealed class OcrResponse
{
    public required VisionModelRef Model { get; set; }

    /// <summary>All text in reading order, lines joined by a line feed; at most 100000 characters.</summary>
    public required string Text { get; set; }

    /// <summary>The lines with their boxes, when the model gives them (at most 2000).</summary>
    public List<OcrLine>? Lines { get; set; }
}

/// <summary>One of the caption or OCR parts of <see cref="VisionCapabilities"/>.</summary>
public sealed class VisionCapability
{
    public bool Available { get; set; }

    /// <summary><see cref="VisionDetailStates"/>.</summary>
    public string Detail { get; set; } = VisionDetailStates.NoModel;

    /// <summary>The installed models of the task, with their <c>licence_class</c>.</summary>
    public List<VisionModelInfo> Models { get; set; } = [];
}

/// <summary><c>vision</c> of GET /host/capabilities (additive; older Hosts leave it out).</summary>
public sealed class VisionCapabilities
{
    public VisionCapability Caption { get; set; } = new();
    public VisionCapability Ocr { get; set; } = new();
}
