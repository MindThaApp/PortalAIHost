namespace Portal.AiHost.Core.Voice;

/// <summary>The fixed dashboard labels of the voice engine (kinds and the model id; never any text or file name).</summary>
internal static class VoiceDashboard
{
    public const string SpeechKind = "speech";
    public const string TranscriptionKind = "transcription";

    /// <summary>The voice helper serves both speech and transcription; it has no catalogue id of its own.</summary>
    public const string ModelId = "portal-voice";
}
