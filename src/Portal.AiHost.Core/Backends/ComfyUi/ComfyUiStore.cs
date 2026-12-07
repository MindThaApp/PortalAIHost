using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>Persisted ComfyUI settings and imported workflows (<c>comfyui.json</c>).</summary>
public sealed class ComfyUiStoreData
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = ComfyUiGuard.DefaultUrl;
    public List<StoredComfyUiWorkflow> Workflows { get; set; } = new();

    public ComfyUiStoreData Copy() => new()
    {
        Enabled = Enabled,
        Url = Url,
        Workflows = Workflows.Select(w => w.Copy()).ToList(),
    };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ComfyUiStoreData))]
internal sealed partial class ComfyUiJsonContext : JsonSerializerContext
{
}

/// <summary>Atomic persistent store for ComfyUI URL and imported workflows.</summary>
public sealed class ComfyUiStore
{
    public const string FileName = "comfyui.json";
    public const int SchemaVersion = 1;

    private readonly SettingsStore<ComfyUiStoreData> _file;
    private readonly Lock _gate = new();
    private ComfyUiStoreData _data;

    public ComfyUiStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _file = new SettingsStore<ComfyUiStoreData>(
            Path.Combine(dataDirectory, FileName),
            ComfyUiJsonContext.Default.ComfyUiStoreData,
            SchemaVersion,
            static () => new ComfyUiStoreData());
        _data = Sanitize(_file.Load());
    }

    public string FilePath => _file.FilePath;

    public ComfyUiStoreData Snapshot()
    {
        lock (_gate)
        {
            return _data.Copy();
        }
    }

    public ComfyUiStoreData Update(Action<ComfyUiStoreData> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var next = _data.Copy();
            change(next);
            if (next.Workflows.Count > ComfyUiWorkflowHelper.MaxWorkflows)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, $"At most {ComfyUiWorkflowHelper.MaxWorkflows} ComfyUI workflows can be imported.");
            }

            try
            {
                _file.Save(next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                throw new ApiException(ErrorCodes.InternalError, "ComfyUI settings could not be saved.");
            }

            _data = next;
            return _data.Copy();
        }
    }

    private static ComfyUiStoreData Sanitize(ComfyUiStoreData data)
    {
        var parsedUrl = ComfyUiGuard.Parse(data.Url, out _)?.Origin ?? ComfyUiGuard.DefaultUrl;
        var clean = new ComfyUiStoreData
        {
            Enabled = data.Enabled,
            Url = parsedUrl,
        };

        foreach (var w in data.Workflows ?? [])
        {
            if (w is null || !BackendIds.IsValid(w.Id) || clean.Workflows.Any(x => x.Id == w.Id))
            {
                continue;
            }

            var copy = w.Copy();
            copy.Name = BackendText.Clean(copy.Name, BackendProfileValidator.MaxNameLength);
            if (copy.Name.Length == 0)
            {
                copy.Name = copy.Id;
            }

            copy.Kind = copy.Kind == ModelKinds.Video ? ModelKinds.Video : ModelKinds.Image;
            clean.Workflows.Add(copy);
            if (clean.Workflows.Count >= ComfyUiWorkflowHelper.MaxWorkflows)
            {
                break;
            }
        }

        return clean;
    }
}
