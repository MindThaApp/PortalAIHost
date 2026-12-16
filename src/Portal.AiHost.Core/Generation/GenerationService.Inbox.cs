using System.Globalization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Generation;

// GET /host/inbox (docs/api-v1.md, "Inbox"): the caller's own jobs across kinds, newest first, titles only.
public sealed partial class GenerationService
{
    public const int InboxDefaultLimit = 20;
    public const int InboxMaxLimit = 100;

    private void MapInboxRoute(ApiPipeline pipeline)
    {
        pipeline.Map("GET", Routes.Inbox, c =>
        {
            var owner = Owner(c);
            var limit = InboxDefaultLimit;
            if (c.Request.Query.TryGetValue("limit", out var text) &&
                (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit < 1 || limit > InboxMaxLimit))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, $"limit must be a whole number from 1 to {InboxMaxLimit}.", "limit");
            }

            c.Request.Query.TryGetValue("before", out var before);
            var page = Inbox(owner, c.Request.Caller?.Remote?.DeniedCapabilities, limit, before);
            return c.WriteJsonAsync(200, page, AiHostJsonContext.Default.InboxList);
        });
    }

    /// <summary>
    /// One page of the owner's jobs (the same app and device keys as the job lists, so nobody else's job is ever seen),
    /// leaving out kinds the device may not use. <paramref name="before"/> is the id of the last item of the previous
    /// page, or a time (ISO 8601): only older jobs follow.
    /// </summary>
    public InboxList Inbox((string AppId, string DeviceId) owner, IReadOnlyCollection<string>? denied, int limit, string? before)
    {
        var images = RouteCapabilities.DeviceAllows(denied, DeviceCapabilities.Images);
        var video = RouteCapabilities.DeviceAllows(denied, DeviceCapabilities.Video);
        List<InboxItem> all = [];
        bool Mine(string appId, string deviceId) => appId == owner.AppId && deviceId == owner.DeviceId;

        foreach (var j in _jobs.Values)
        {
            if (!Mine(j.AppId, j.DeviceId) || !(j.Kind == ModelKinds.Image ? images : j.Kind == ModelKinds.Video && video))
            {
                continue;
            }

            var root = Routes.JobsFor(j.Kind)!;
            var s = j.Snapshot(root);
            all.Add(Item(j.Id, j.Kind == ModelKinds.Image ? InboxKinds.Image : InboxKinds.Video, s.State, s.CreatedAt, s.FinishedAt,
                ExistingResult(JobResults.ResultIfSucceeded(j)) is not null ? $"{root}/{j.Id}/result" : null));
        }

        foreach (var (storeKind, kind, root, allowed) in new[]
        {
            (GenerationJobStore.KindImage, InboxKinds.Image, Routes.ImageJobs, images),
            (GenerationJobStore.KindVideo, InboxKinds.Video, Routes.VideoJobs, video),
            (GenerationJobStore.KindImageUpscale, InboxKinds.ImageUpscale, Routes.ImageUpscales, images),
        })
        {
            if (!allowed)
            {
                continue;
            }

            foreach (var r in RestoredOf(storeKind, owner))
            {
                var s = SnapshotOf(r);
                all.Add(Item(r.Id, kind, r.State, r.CreatedAt, s.FinishedAt,
                    RestoredResult(storeKind, owner, r.Id) is not null ? $"{root}/{r.Id}/result" : null));
            }
        }

        if (images)
        {
            foreach (var j in _upscales.Values.Where(j => Mine(j.AppId, j.DeviceId)))
            {
                var s = j.Snapshot();
                all.Add(Item(j.Id, InboxKinds.ImageUpscale, s.State, j.CreatedAt, s.FinishedAt,
                    ExistingResult(j.ResultPathIfSucceeded()) is not null ? $"{Routes.ImageUpscales}/{j.Id}/result" : null));
            }
        }

        if (video)
        {
            foreach (var j in _videoUpscales.Values.Where(j => Mine(j.AppId, j.DeviceId)))
            {
                var s = j.Snapshot();
                all.Add(Item(j.Id, InboxKinds.VideoUpscale, s.State, j.CreatedAt, s.FinishedAt,
                    ExistingResult(j.ResultPathIfSucceeded()) is not null ? $"{Routes.VideoUpscales}/{j.Id}/result" : null));
            }

            foreach (var j in _joins.Values.Where(j => Mine(j.AppId, j.DeviceId)))
            {
                var s = j.Snapshot();
                all.Add(Item(j.Id, InboxKinds.VideoJoin, s.State, j.CreatedAt, s.FinishedAt,
                    ExistingResult(j.ResultPathIfSucceeded()) is not null ? $"{Routes.VideoJoins}/{j.Id}/result" : null));
            }
        }

        // Newest first; the id breaks ties so pages never skip or repeat a job.
        var ordered = all.DistinctBy(i => i.Id, StringComparer.Ordinal)
            .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id, StringComparer.Ordinal).ToList();
        var start = 0;
        if (!string.IsNullOrEmpty(before))
        {
            var at = ordered.FindIndex(i => string.Equals(i.Id, before, StringComparison.Ordinal));
            if (at >= 0)
            {
                start = at + 1;
            }
            else if (DateTimeOffset.TryParse(before, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
            {
                start = ordered.FindIndex(i => i.CreatedAt < time);
                start = start < 0 ? ordered.Count : start;
            }
            else
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "before must be the id of a job in the inbox or a time.", "before");
            }
        }

        var data = ordered.Skip(start).Take(limit).ToList();
        return new InboxList
        {
            Data = data,
            NextBefore = start + data.Count < ordered.Count && data.Count > 0 ? data[^1].Id : null,
        };
    }

    /// <summary>The fixed label of a kind. Never built from request text (no prompt, path, model file or seed).</summary>
    public static string InboxTitle(string kind) => kind switch
    {
        InboxKinds.Image => "Picture",
        InboxKinds.Video => "Video clip",
        InboxKinds.ImageUpscale => "Upscaled picture",
        InboxKinds.VideoUpscale => "Upscaled video",
        InboxKinds.VideoJoin => "Joined video",
        InboxKinds.Speech => "Speech",
        _ => "Job",
    };

    private static InboxItem Item(string id, string kind, string state, DateTimeOffset createdAt, DateTimeOffset? finishedAt, string? resultUrl) =>
        new()
        {
            Id = id,
            Kind = kind,
            Title = InboxTitle(kind),
            Status = state,
            CreatedAt = createdAt,
            FinishedAt = finishedAt,
            ResultUrl = state == GenerationJobStates.Succeeded ? resultUrl : null,
        };

    private static string? ExistingResult(string? path) => path is not null && File.Exists(path) ? path : null;
}
