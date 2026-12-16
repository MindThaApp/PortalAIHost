namespace Portal.AiHost.Contracts;

/// <summary>Values of <see cref="InboxItem.Kind"/>.</summary>
public static class InboxKinds
{
    public const string Image = "image";
    public const string Video = "video";
    public const string ImageUpscale = "image_upscale";
    public const string VideoUpscale = "video_upscale";
    public const string VideoJoin = "video_join";
    public const string Speech = "speech";
}

/// <summary>
/// One job of the caller in GET /host/inbox. Titles only: never the prompt, a negative prompt, a seed, a model file or a
/// path. <see cref="ResultUrl"/> is a relative route, set only while the job succeeded and its file is still there.
/// </summary>
public sealed class InboxItem
{
    public string Id { get; set; } = "";

    /// <summary>See <see cref="InboxKinds"/>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>A short fixed label for the kind (for example "Picture"); never request text.</summary>
    public string Title { get; set; } = "";

    /// <summary>The job state, see <see cref="GenerationJobStates"/>.</summary>
    public string Status { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? ResultUrl { get; set; }
}

/// <summary>Answer of GET /host/inbox: newest first. <see cref="NextBefore"/> is the <c>before</c> value of the next page, or null.</summary>
public sealed class InboxList
{
    public string Object { get; set; } = "list";
    public List<InboxItem> Data { get; set; } = [];
    public string? NextBefore { get; set; }
}
