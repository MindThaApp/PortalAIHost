using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Backends;

/// <summary>External model ids: <c>&lt;backend&gt;/&lt;the model's id in that app&gt;</c> (docs/design/external-backends.md 2.4.1).</summary>
public static class ExternalModelIds
{
    /// <summary>Longest id accepted from an app. Longer ids are left out of every list (never cut, since the app needs the exact id).</summary>
    public const int MaxRawIdLength = 200;

    /// <summary>Longest form shown in the Settings page.</summary>
    public const int MaxDisplayLength = 120;

    /// <summary>An id an app reported may be used only when it is short and has no control or format characters.</summary>
    public static bool IsUsableRawId(string? id) =>
        id is { Length: > 0 and <= MaxRawIdLength } && BackendText.IsDisplaySafe(id) && id.Trim().Length == id.Length;

    public static string Compose(string backendId, string rawId) => backendId + "/" + rawId;

    /// <summary>Splits at the first "/". False when there is none or either side is empty.</summary>
    public static bool TrySplit(string? model, out string backendId, out string rawId)
    {
        backendId = rawId = "";
        var slash = model?.IndexOf('/') ?? -1;
        if (slash <= 0 || slash == model!.Length - 1)
        {
            return false;
        }

        backendId = model[..slash];
        rawId = model[(slash + 1)..];
        return true;
    }
}

/// <summary>What an app reported about a model (or unknown), before the user's ticks.</summary>
public sealed record ReportedFeatures(
    string Tools = FeatureSupport.Unknown,
    string JsonSchema = FeatureSupport.Unknown,
    string Vision = FeatureSupport.Unknown,
    string Reasoning = FeatureSupport.Unknown,
    string Embeddings = FeatureSupport.Unknown)
{
    public static ReportedFeatures AllUnknown { get; } = new();

    public ExternalModelFeatures ToWire() => new()
    {
        Tools = Tools, JsonSchema = JsonSchema, Vision = Vision, Reasoning = Reasoning, Embeddings = Embeddings,
    };

    /// <summary>The user's ticks turn a feature on; they never turn a reported one off. Unknown stays unknown otherwise.</summary>
    public ReportedFeatures With(StoredBackendModel? manual) => manual is null ? this : new(
        manual.Tools ? FeatureSupport.Yes : Tools,
        manual.JsonSchema ? FeatureSupport.Yes : JsonSchema,
        manual.Vision ? FeatureSupport.Yes : Vision,
        manual.Reasoning ? FeatureSupport.Yes : Reasoning,
        manual.Embeddings ? FeatureSupport.Yes : Embeddings);
}

/// <summary>One model as the last refresh of its backend found it. Every string came from the app: untrusted.</summary>
public sealed record ExternalModel(
    string BackendId,
    string RawId,
    string? ReportedKind,
    bool? Loaded,
    int? ContextTokens,
    ReportedFeatures Reported)
{
    public string Id => ExternalModelIds.Compose(BackendId, RawId);
}

/// <summary>A model a request may use, with the user's settings applied.</summary>
public sealed record ResolvedExternalModel(
    string BackendId,
    string BackendName,
    BackendProfile Profile,
    BackendAddress Address,
    ExternalModel Model,
    ReportedFeatures Features,
    string Kind)
{
    public string Id => Model.Id;
}
