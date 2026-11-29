using System.Globalization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Generation;

// Video director inputs: a start picture, an end picture, a clip to extend and reference pictures
// (docs/api-v1.md, "Video director modes"). Everything is read and checked at POST; the pictures are then copied into
// the job's own work folder as new files, so a deleted or expired upload cannot change a queued job.
public sealed partial class GenerationService
{
    private static void ValidateDirectorInputs(GenerationJobRequest r, bool video)
    {
        static ApiException Bad(string param, string message) => new(ErrorCodes.InvalidRequest, message, param);
        if (!video)
        {
            var param = r.EndImage is not null ? "end_image" : r.ExtendFrom is not null ? "extend_from"
                : r.JoinPrevious is not null ? "join_previous" : r.ReferenceImages is not null ? "reference_images" : null;
            if (param is not null)
            {
                throw new ApiException(ErrorCodes.UnsupportedParameter, $"{param} is for video jobs.", param);
            }

            return;
        }

        if (r.InitImage is { Length: 0 })
        {
            throw Bad("init_image", "init_image is empty.");
        }

        if (r.EndImage is { Length: 0 })
        {
            throw Bad("end_image", "end_image is empty.");
        }

        if (r.ExtendFrom is { Length: 0 })
        {
            throw Bad("extend_from", "extend_from is empty.");
        }

        if (r.ExtendFrom is not null && r.InitImage is not null)
        {
            throw Bad("extend_from", "extend_from takes the last frame of a clip as the start picture: do not give init_image as well.");
        }

        if (r.EndImage is not null && r.InitImage is null && r.ExtendFrom is null)
        {
            throw Bad("end_image", "end_image needs init_image (or extend_from).");
        }

        if (r.JoinPrevious is not null && r.ExtendFrom is null)
        {
            throw Bad("join_previous", "join_previous is for extend_from.");
        }

        if (r.ReferenceImages is { } refs)
        {
            if (refs.Count > GenerationLimits.MaxReferenceImages)
            {
                throw Bad("reference_images", $"reference_images takes at most {GenerationLimits.MaxReferenceImages} pictures.");
            }

            for (var i = 0; i < refs.Count; i++)
            {
                if (string.IsNullOrEmpty(refs[i]))
                {
                    throw Bad($"reference_images[{i.ToString(CultureInfo.InvariantCulture)}]", "A reference picture is empty.");
                }
            }
        }
    }

    /// <summary>The input pictures of a job, read and checked at POST (nothing is written until the job exists).</summary>
    private sealed record JobInputs(
        (byte[] Bytes, string Ext)? Init, (byte[] Bytes, string Ext)? End, List<(byte[] Bytes, string Ext)> References,
        string? ExtendId, string? ExtendClipPath, bool JoinPrevious);

    private static ApiException Unsupported(string message, string param) => new(ErrorCodes.UnsupportedParameter, message, param);

    /// <summary>
    /// Checks the input pictures against the model's abilities and reads them. For <c>extend_from</c> it also takes the
    /// last frame of the clip (ffmpeg) as the start picture and, when the request gives no size, adopts the clip's size.
    /// </summary>
    private async Task<JobInputs> ResolveInputsAsync((string AppId, string DeviceId) owner, GenerationJobRequest request,
        GenerationModel model, bool video, CancellationToken ct)
    {
        if (!video)
        {
            return new JobInputs(request.InitImage is null ? null : ReadInputImage(owner, request.InitImage, "init_image"), null, [], null, null, false);
        }

        var caps = VideoCapsOf(model);
        var refs = request.ReferenceImages is { Count: > 0 } given ? given : [];
        var hasEnd = request.EndImage is not null;
        var hasStart = request.InitImage is not null || request.ExtendFrom is not null;

        if (refs.Count > 0)
        {
            if (caps.References == 0)
            {
                throw Unsupported("This model does not take reference pictures.", "reference_images");
            }

            if (refs.Count > caps.References)
            {
                throw new ApiException(ErrorCodes.InvalidRequest,
                    $"This model takes at most {caps.References.ToString(CultureInfo.InvariantCulture)} reference picture(s).", "reference_images");
            }
        }

        if (caps.References > 0 && (hasStart || hasEnd))
        {
            throw Unsupported("This model uses a reference picture as the subject of the clip, not as its first or last frame.",
                request.ExtendFrom is not null ? "extend_from" : hasStart ? "init_image" : "end_image");
        }

        if (hasEnd && !caps.Flf2v)
        {
            throw Unsupported("This model cannot end a clip on a picture.", "end_image");
        }

        if (request.ExtendFrom is not null && !caps.I2v)
        {
            throw Unsupported("This model cannot continue a clip (it cannot start from a picture).", "extend_from");
        }

        if (request.InitImage is not null && !caps.I2v && !(caps.Flf2v && hasEnd))
        {
            throw Unsupported(caps.Flf2v
                ? "This model needs both a start and an end picture."
                : "This model cannot start a clip from a picture.", "init_image");
        }

        (byte[] Bytes, string Ext)? init = null;
        string? extendId = null;
        string? extendPath = null;
        if (request.ExtendFrom is { } extend)
        {
            if (_o.Media is not { Available: true } media)
            {
                throw new ApiException(ErrorCodes.EngineMissing, "Extending a clip needs ffmpeg, which is not installed on this PC.");
            }

            extendId = extend.Trim();
            extendPath = ResolveClip(owner, extendId, 0, "extend_from");
            try
            {
                await _frameGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var frame = await media.ExtractLastFramePngAsync(extendPath, ct).ConfigureAwait(false);
                    init = (frame, ".png");
                    if (request.Width is null && request.Height is null && await media.ProbeSizeAsync(extendPath, ct).ConfigureAwait(false) is { } size)
                    {
                        var w = size.Width / GenerationLimits.SideMultiple * GenerationLimits.SideMultiple;
                        var h = size.Height / GenerationLimits.SideMultiple * GenerationLimits.SideMultiple;
                        var maxSide = Math.Min(model.Entry?.Generation?.MaxSide ?? GenerationLimits.MaxSide, GenerationLimits.MaxSide);
                        if (w >= GenerationLimits.MinSide && h >= GenerationLimits.MinSide && w <= maxSide && h <= maxSide)
                        {
                            request.Width = w;
                            request.Height = h;
                        }
                    }
                }
                finally
                {
                    _frameGate.Release();
                }
            }
            catch (EngineException e)
            {
                throw new ApiException(e.ErrorCode, e.Message, "extend_from");
            }
        }
        else if (request.InitImage is { } start)
        {
            init = ReadInputImage(owner, start, "init_image");
        }

        (byte[] Bytes, string Ext)? end = hasEnd ? ReadInputImage(owner, request.EndImage!, "end_image") : null;
        var references = new List<(byte[] Bytes, string Ext)>(refs.Count);
        for (var i = 0; i < refs.Count; i++)
        {
            references.Add(ReadInputImage(owner, refs[i], $"reference_images[{i.ToString(CultureInfo.InvariantCulture)}]"));
        }

        return new JobInputs(init, end, references, extendId, extendPath, extendId is not null && request.JoinPrevious != false);
    }

    /// <summary>Copies the checked pictures into the job's work folder (new files) and records the job's extend source.</summary>
    private void WriteInputs(Job job, JobInputs inputs)
    {
        var work = job.WorkDir!;
        if (inputs.Init is { } init)
        {
            job.InitPath = _o.Output.WriteInputImage(work, GenerationOutputFolder.InitStem, init.Bytes, init.Ext);
        }

        if (inputs.End is { } end)
        {
            job.EndPath = _o.Output.WriteInputImage(work, GenerationOutputFolder.EndStem, end.Bytes, end.Ext);
        }

        for (var i = 0; i < inputs.References.Count; i++)
        {
            var stem = GenerationOutputFolder.ReferenceStem + i.ToString(CultureInfo.InvariantCulture);
            job.ReferencePaths.Add(_o.Output.WriteInputImage(work, stem, inputs.References[i].Bytes, inputs.References[i].Ext));
        }

        job.ExtendFromId = inputs.ExtendId;
        job.ExtendClipPath = inputs.ExtendClipPath;
        job.JoinPrevious = inputs.JoinPrevious;
    }

    /// <summary>
    /// A picture input: base64 PNG or JPEG, or the id of one of the caller's finished picture uploads (read only; the
    /// upload stays where it is). At most <see cref="GenerationLimits.MaxInputImageBytes"/>.
    /// </summary>
    private (byte[] Bytes, string Ext) ReadInputImage((string AppId, string DeviceId) owner, string text, string param)
    {
        var trimmed = text.Trim();
        if (!UploadService.IsUploadId(trimmed))
        {
            return DecodeImage(text, param);
        }

        var path = _o.Uploads?.ResolveImage(owner, trimmed)
            ?? throw new ApiException(ErrorCodes.NotFound, "No picture upload with that id.", param);
        try
        {
            if (new FileInfo(path).Length > GenerationLimits.MaxInputImageBytes)
            {
                throw new ApiException(ErrorCodes.InvalidRequest,
                    $"{param} is larger than {(GenerationLimits.MaxInputImageBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture)} MiB.", param);
            }

            var bytes = File.ReadAllBytes(path);
            return (bytes, SniffImage(bytes, param));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ApiException(ErrorCodes.NotFound, "The picture upload is no longer on this PC.", param);
        }
    }

    /// <summary>A picture input given as base64 (a data URL prefix is accepted): its bytes and extension.</summary>
    internal static (byte[] Bytes, string Ext) DecodeImage(string text, string param)
    {
        var comma = text.StartsWith("data:", StringComparison.Ordinal) ? text.IndexOf(',', StringComparison.Ordinal) : -1;
        var b64 = comma >= 0 ? text[(comma + 1)..] : text;
        if (b64.Length > (long)GenerationLimits.MaxInputImageBytes * 4 / 3 + 8)
        {
            throw TooBig(param);
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, $"{param} must be base64 PNG or JPEG.", param);
        }

        return (bytes, SniffImage(bytes, param));
    }

    private static ApiException TooBig(string param) => new(ErrorCodes.InvalidRequest,
        $"{param} is larger than {(GenerationLimits.MaxInputImageBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture)} MiB.", param);

    /// <summary>The file extension of a PNG or JPEG by its first bytes; anything else (WebP, GIF, empty) is refused.</summary>
    private static string SniffImage(byte[] bytes, string param)
    {
        if (bytes.Length > GenerationLimits.MaxInputImageBytes)
        {
            throw TooBig(param);
        }

        if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ".jpg";
        }

        throw new ApiException(ErrorCodes.InvalidRequest, $"{param} must be a PNG or JPEG picture.", param);
    }

    /// <summary>
    /// Extend with <c>join_previous</c>: joins the extended clip and the new part (a cut) into one new MP4 in the job's
    /// work folder and returns its path. The extended clip is only read. When the join cannot run (the old clip is gone,
    /// ffmpeg fails) the new part is kept alone and the job still succeeds (<c>result.joined</c> is false).
    /// </summary>
    private async Task<string> JoinExtendedAsync(Job job, string newClipPartial, CancellationToken ct)
    {
        if (_o.Media is not { Available: true } media || job.ExtendClipPath is not { } previous || !File.Exists(previous))
        {
            _o.Log?.Invoke("Extend: the earlier clip is not available; the new part is kept alone.");
            return await ConvertIfAskedAsync(job, newClipPartial, ct).ConfigureAwait(false);
        }

        job.Update(j =>
        {
            j.Stage = GenerationStages.Converting;
            j.Step = null;
            j.Steps = null;
        });
        Raise(job);
        var temp = GenerationOutputFolder.ConvertingPath(job.WorkDir!);
        try
        {
            var plan = new MediaJoinPlan([previous, newClipPartial], [new MediaTransition(MediaTransitions.Cut, 0)], [], false, job.Settings.Encode);
            await media.JoinAsync(plan, temp, null, ct).ConfigureAwait(false);
            var mp4 = GenerationOutputFolder.PartialPath(job.WorkDir!, ".mp4");
            File.Move(temp, mp4, overwrite: false); // Same folder, a new name.
            _o.Output.DeletePartial(newClipPartial); // The job's own AVI; the joined MP4 contains it.
            job.Update(j => j.Joined = true);
            return mp4;
        }
        catch (Exception e) when (e is EngineException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _o.Log?.Invoke("Extend: the join failed; the new part is kept alone: " + e.GetType().Name);
            return await ConvertIfAskedAsync(job, newClipPartial, ct).ConfigureAwait(false);
        }
    }
}
