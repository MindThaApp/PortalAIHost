using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Vision;

namespace Portal.AiHost.FakeEngine;

/// <summary>Stand-in for a caption model: canned text, no process. A test can change the answer or hold the call.</summary>
public sealed class FakeCaptionWorker : ICaptionWorker
{
    public static VisionModelInfo Model { get; } = new()
    {
        Id = "fake-caption", Version = "1", Task = VisionTasks.Caption, LicenceClass = VisionLicenceClasses.CommercialOk, Source = "catalogue",
    };

    public string Detail { get; set; } = VisionDetailStates.Ready;
    public List<CaptionWork> Calls { get; } = [];

    /// <summary>Replaces the canned answer (it may throw or wait).</summary>
    public Func<CaptionWork, CancellationToken, Task<CaptionResponse>>? Handler { get; set; }

    public IReadOnlyList<VisionModelInfo> ListModels() => Detail == VisionDetailStates.Ready ? [Model] : [];

    public Task<CaptionResponse> CaptionAsync(CaptionWork work, CancellationToken ct)
    {
        lock (Calls)
        {
            Calls.Add(work);
        }

        return Handler?.Invoke(work, ct) ?? Task.FromResult(Answer(work.Style == CaptionStyles.Detailed
            ? "A brown dog runs along a sandy beach. Waves roll in behind it."
            : "A dog on a beach."));
    }

    public static CaptionResponse Answer(string text) => new() { Model = new VisionModelRef { Id = Model.Id, Version = Model.Version }, Text = text };
}

/// <summary>Stand-in for an OCR model: canned lines, no process.</summary>
public sealed class FakeOcrWorker : IOcrWorker
{
    public static VisionModelInfo Model { get; } = new()
    {
        Id = "fake-ocr", Version = "1", Task = VisionTasks.Ocr, LicenceClass = VisionLicenceClasses.CommercialOk, Source = "catalogue", Languages = ["en", "de"],
    };

    public string Detail { get; set; } = VisionDetailStates.Ready;
    public List<OcrWork> Calls { get; } = [];
    public Func<OcrWork, CancellationToken, Task<OcrResponse>>? Handler { get; set; }

    public IReadOnlyList<VisionModelInfo> ListModels() => Detail == VisionDetailStates.Ready ? [Model] : [];

    public Task<OcrResponse> RecogniseAsync(OcrWork work, CancellationToken ct)
    {
        lock (Calls)
        {
            Calls.Add(work);
        }

        return Handler?.Invoke(work, ct) ?? Task.FromResult(Answer(
            ("Invoice 42", [10f, 12f, 200f, 24f]),
            ("Total 9.99", [10f, 40f, 180f, 24f])));
    }

    public static OcrResponse Answer(params (string Text, float[] Box)[] lines) => new()
    {
        Model = new VisionModelRef { Id = Model.Id, Version = Model.Version },
        Text = string.Join('\n', lines.Select(l => l.Text)),
        Lines = [.. lines.Select(l => new OcrLine { Text = l.Text, Box = l.Box })],
    };
}
