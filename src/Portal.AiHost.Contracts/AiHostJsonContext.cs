using System.Text.Json;
using System.Text.Json.Serialization;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Contracts;

/// <summary>
/// Source-generated serializer metadata for every contract type. NativeAOT-safe: no reflection
/// serialisation anywhere. snake_case wire names, nulls omitted unless a property opts in.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(DiscoveryFile))]
[JsonSerializable(typeof(PingResponse))]
[JsonSerializable(typeof(AuthRequestCreate))]
[JsonSerializable(typeof(AuthRequestCreated))]
[JsonSerializable(typeof(AuthRequestStatus))]
[JsonSerializable(typeof(HostStatus))]
[JsonSerializable(typeof(StatusRemote))]
[JsonSerializable(typeof(HostUsage))]
[JsonSerializable(typeof(MemoryBudgetStatus))]
[JsonSerializable(typeof(EngineMemoryStatus))]
[JsonSerializable(typeof(ResidentModelInfo))]
[JsonSerializable(typeof(ResidencyStatus))]
[JsonSerializable(typeof(ModelNegotiateRequest))]
[JsonSerializable(typeof(ModelNegotiateResponse))]
[JsonSerializable(typeof(NegotiationDownloadRequest))]
[JsonSerializable(typeof(ModelLeaseInfo))]
[JsonSerializable(typeof(ModelLeaseList))]
[JsonSerializable(typeof(NegotiationSnapshot))]
[JsonSerializable(typeof(CancelNegotiationCommand))]
[JsonSerializable(typeof(ForceReleaseLeaseCommand))]
[JsonSerializable(typeof(HostCapabilities))]
[JsonSerializable(typeof(HardwareCapabilities))]
[JsonSerializable(typeof(HardwareView))]
[JsonSerializable(typeof(LlamaEngineFeatureCapabilities))]
[JsonSerializable(typeof(LlamaFeatureSettings))]
[JsonSerializable(typeof(EngineFlavourStatus))]
[JsonSerializable(typeof(FlavourCommand))]
[JsonSerializable(typeof(MediaEncodePreferences))]
[JsonSerializable(typeof(PerformanceInfo))]
[JsonSerializable(typeof(GpuPressureInfo))]
[JsonSerializable(typeof(HealthReport))]
[JsonSerializable(typeof(EaseOffRequest))]
[JsonSerializable(typeof(PerformanceView))]
[JsonSerializable(typeof(ModelList))]
[JsonSerializable(typeof(BackendsView))]
[JsonSerializable(typeof(WarmupRequest))]
[JsonSerializable(typeof(WarmupResponse))]
[JsonSerializable(typeof(TokenizeRequest))]
[JsonSerializable(typeof(TokenizeResponse))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(PortalProgressEvent))]
[JsonSerializable(typeof(ChatCompletionRequest))]
[JsonSerializable(typeof(ChatCompletionResponse))]
[JsonSerializable(typeof(ChatCompletionChunk))]
[JsonSerializable(typeof(EmbeddingsRequest))]
[JsonSerializable(typeof(EmbeddingsResponse))]
[JsonSerializable(typeof(RerankRequest))]
[JsonSerializable(typeof(RerankResponse))]
[JsonSerializable(typeof(VoiceCreateRequest))]
[JsonSerializable(typeof(VoiceRenameRequest))]
[JsonSerializable(typeof(VoiceInfo))]
[JsonSerializable(typeof(VoiceList))]
[JsonSerializable(typeof(TranscriptionRequest))]
[JsonSerializable(typeof(TranscriptionResponse))]
[JsonSerializable(typeof(SpeechJobRequest))]
[JsonSerializable(typeof(SpeechJobInfo))]
[JsonSerializable(typeof(ControlEnvelope))]
[JsonSerializable(typeof(PairStartRequest))]
[JsonSerializable(typeof(PairStartResponse))]
[JsonSerializable(typeof(PairFinishRequest))]
[JsonSerializable(typeof(PairFinishResponse))]
[JsonSerializable(typeof(RemoteStatus))]
[JsonSerializable(typeof(PairingOfferInfo))]
[JsonSerializable(typeof(RemoveDeviceCommand))]
[JsonSerializable(typeof(SetModelControlCommand))]
[JsonSerializable(typeof(SetDeviceCapabilityCommand))]
[JsonSerializable(typeof(TakeBackCommand))]
[JsonSerializable(typeof(PauseDeviceCommand))]
[JsonSerializable(typeof(SetDeviceSettingsCommand))]
[JsonSerializable(typeof(RenameDeviceCommand))]
[JsonSerializable(typeof(DeviceAlert))]
[JsonSerializable(typeof(DeviceModelList))]
[JsonSerializable(typeof(DeviceLoadRequest))]
[JsonSerializable(typeof(DeviceUnloadRequest))]
[JsonSerializable(typeof(DeviceModelState))]
[JsonSerializable(typeof(DevicePlacementRequest))]
[JsonSerializable(typeof(DevicePlacementList))]
[JsonSerializable(typeof(SetModeCommand))]
[JsonSerializable(typeof(SetFallbackCommand))]
[JsonSerializable(typeof(SetRelayModeCommand))]
[JsonSerializable(typeof(UseRelayCommand))]
[JsonSerializable(typeof(ClientModeStatus))]
[JsonSerializable(typeof(PairCommand))]
[JsonSerializable(typeof(PairResult))]
[JsonSerializable(typeof(RemotePlacementCommand))]
[JsonSerializable(typeof(RemoteModelsAnswer))]
[JsonSerializable(typeof(AppModelCommand))]
[JsonSerializable(typeof(AppModelList))]
[JsonSerializable(typeof(ShowRequest))]
[JsonSerializable(typeof(ControlError))]
[JsonSerializable(typeof(ApprovalList))]
[JsonSerializable(typeof(ApprovalDecision))]
[JsonSerializable(typeof(CloudJobConfirm))]
[JsonSerializable(typeof(ClientList))]
[JsonSerializable(typeof(ClientRevoke))]
[JsonSerializable(typeof(ToolAccessCommand))]
[JsonSerializable(typeof(HomeLabServiceInfo))]
[JsonSerializable(typeof(HomeLabServiceStatusInfo))]
[JsonSerializable(typeof(HomeLabListing))]
[JsonSerializable(typeof(HomeLabSaveCommand))]
[JsonSerializable(typeof(ToolTokenCreate))]
[JsonSerializable(typeof(ToolTokenSummary))]
[JsonSerializable(typeof(ToolTokenListing))]
[JsonSerializable(typeof(ToolTokenCreated))]
[JsonSerializable(typeof(BackendListing))]
[JsonSerializable(typeof(BackendProbeListing))]
[JsonSerializable(typeof(MusicResultsInfo))]
[JsonSerializable(typeof(BackendAddCommand))]
[JsonSerializable(typeof(BackendIdCommand))]
[JsonSerializable(typeof(BackendEnableCommand))]
[JsonSerializable(typeof(BackendFallbackCommand))]
[JsonSerializable(typeof(BackendKeyCommand))]
[JsonSerializable(typeof(BackendModelFlagsCommand))]
[JsonSerializable(typeof(PeerHostListing))]
[JsonSerializable(typeof(CloudRoutingInfo))]
[JsonSerializable(typeof(CloudRoutingPolicyCommand))]
[JsonSerializable(typeof(CloudRoutingCapCommand))]
[JsonSerializable(typeof(PeerHostSummary))]
[JsonSerializable(typeof(PeerPairCommand))]
[JsonSerializable(typeof(PeerHostIdCommand))]
[JsonSerializable(typeof(PeerHostEnableCommand))]
[JsonSerializable(typeof(AppControlCommand))]
[JsonSerializable(typeof(ModelListing))]
[JsonSerializable(typeof(DownloadCommand))]
[JsonSerializable(typeof(ReorderDownloadCommand))]
[JsonSerializable(typeof(RemoveModelCommand))]
[JsonSerializable(typeof(SettingsSaved))]
[JsonSerializable(typeof(PerformanceReloadInfo))]
[JsonSerializable(typeof(ActivateModelCommand))]
[JsonSerializable(typeof(VerifyModelCommand))]
[JsonSerializable(typeof(ImportModelCommand))]
[JsonSerializable(typeof(RelinkModelCommand))]
[JsonSerializable(typeof(MoveStoreCommand))]
[JsonSerializable(typeof(StoreFolderInfo))]
[JsonSerializable(typeof(CleanupScan))]
[JsonSerializable(typeof(CleanupCommand))]
[JsonSerializable(typeof(CleanupResult))]
[JsonSerializable(typeof(GroupSplitModelsResult))]
[JsonSerializable(typeof(StoreProgressEvent))]
[JsonSerializable(typeof(EngineListing))]
[JsonSerializable(typeof(DownloadEngineCommand))]
[JsonSerializable(typeof(EngineDownloadEvent))]
[JsonSerializable(typeof(DownloadProgressEvent))]
[JsonSerializable(typeof(EngineStateEvent))]
[JsonSerializable(typeof(HostSettings))]
[JsonSerializable(typeof(TryItRequest))]
[JsonSerializable(typeof(TryItChunkEvent))]
[JsonSerializable(typeof(TryItDone))]
[JsonSerializable(typeof(ControlStatus))]
[JsonSerializable(typeof(EngineCommand))]
[JsonSerializable(typeof(UnloadModelCommand))]
[JsonSerializable(typeof(SetMemoryBudgetPercentCommand))]
[JsonSerializable(typeof(MemoryBudgetUpdatedResult))]
[JsonSerializable(typeof(ActivityReport))]
[JsonSerializable(typeof(EventsFeedReport))]
[JsonSerializable(typeof(OvernightQueueFile))]
[JsonSerializable(typeof(OvernightQueueReport))]
[JsonSerializable(typeof(OvernightSchedule))]
[JsonSerializable(typeof(OvernightMorningReport))]
[JsonSerializable(typeof(OvernightJobPayload))]
[JsonSerializable(typeof(OvernightEnqueueCommand))]
[JsonSerializable(typeof(OvernightItemCommand))]
[JsonSerializable(typeof(OvernightReorderCommand))]
[JsonSerializable(typeof(OvernightPauseCommand))]
[JsonSerializable(typeof(DashboardGetRequest))]
[JsonSerializable(typeof(DashboardExportRequest))]
[JsonSerializable(typeof(DashboardExportResult))]
[JsonSerializable(typeof(DashboardClearResult))]
[JsonSerializable(typeof(DashboardSnapshot))]
[JsonSerializable(typeof(DashboardExportDocument))]
[JsonSerializable(typeof(DashboardPricesStatus))]
[JsonSerializable(typeof(GenerationJobRequest))]
[JsonSerializable(typeof(GenerationEstimate))]
[JsonSerializable(typeof(GenerationJob))]
[JsonSerializable(typeof(GenerationJobList))]
[JsonSerializable(typeof(InboxList))]
[JsonSerializable(typeof(GenerationAvailability))]
[JsonSerializable(typeof(GenerationDetail))]
[JsonSerializable(typeof(GenerationModelList))]
[JsonSerializable(typeof(VideoFitReport))]
[JsonSerializable(typeof(MusicJobRequest))]
[JsonSerializable(typeof(StemsJobRequest))]
[JsonSerializable(typeof(MusicJob))]
[JsonSerializable(typeof(MusicJobList))]
[JsonSerializable(typeof(MusicEstimate))]
[JsonSerializable(typeof(MusicCapability))]
[JsonSerializable(typeof(List<MusicModelInfo>))]
[JsonSerializable(typeof(VideoJoinRequest))]
[JsonSerializable(typeof(UpscaleRequest))]
[JsonSerializable(typeof(VideoUpscaleRequest))]
[JsonSerializable(typeof(UpscaleEstimate))]
[JsonSerializable(typeof(MediaEncoderList))]
[JsonSerializable(typeof(UploadInfo))]
[JsonSerializable(typeof(FaceAnalyseRequest))]
[JsonSerializable(typeof(FaceAnalyseResponse))]
[JsonSerializable(typeof(FaceEmbedRequest))]
[JsonSerializable(typeof(FaceEmbedResponse))]
[JsonSerializable(typeof(EmbedRequest))]
[JsonSerializable(typeof(EmbedResponse))]
[JsonSerializable(typeof(List<VisionModelInfo>))]
[JsonSerializable(typeof(CaptionRequest))]
[JsonSerializable(typeof(CaptionResponse))]
[JsonSerializable(typeof(OcrRequest))]
[JsonSerializable(typeof(OcrResponse))]
[JsonSerializable(typeof(VisionCapabilities))]
[JsonSerializable(typeof(TrayPopupEvent))]
[JsonSerializable(typeof(TrayLabelsCommand))]
[JsonSerializable(typeof(HostStoppingEvent))]
[JsonSerializable(typeof(ComfyUiConfig))]
[JsonSerializable(typeof(ComfyUiSaveCommand))]
[JsonSerializable(typeof(ComfyUiTestCommand))]
[JsonSerializable(typeof(ComfyUiTestResult))]
[JsonSerializable(typeof(ComfyUiImportCommand))]
[JsonSerializable(typeof(ComfyUiRemoveCommand))]
[JsonSerializable(typeof(A1111Config))]
[JsonSerializable(typeof(A1111SaveCommand))]
[JsonSerializable(typeof(A1111TestCommand))]
[JsonSerializable(typeof(A1111TestResult))]
[JsonSerializable(typeof(DiscoveryScanCommand))]
[JsonSerializable(typeof(DiscoveryFolderCommand))]
[JsonSerializable(typeof(DiscoveryProgressEvent))]
[JsonSerializable(typeof(WatchedFoldersResult))]
[JsonSerializable(typeof(GenerationLoraRequest))]
public sealed partial class AiHostJsonContext : JsonSerializerContext
{
}

/// <summary>Serialisation helpers over <see cref="AiHostJsonContext"/>.</summary>
public static class AiHostJson
{
    public static string Serialize<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.Serialize(value, info);

    public static byte[] SerializeToUtf8<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.SerializeToUtf8Bytes(value, info);

    public static T? Deserialize<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.Deserialize(json, info);

    public static T? Deserialize<T>(ReadOnlySpan<byte> utf8, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.Deserialize(utf8, info);

    /// <summary>Builds an SSE progress comment line, for example ": portal {"event":"queued","position":2}".</summary>
    public static string ProgressComment(PortalProgressEvent e) =>
        ProgressEvents.CommentPrefix + JsonSerializer.Serialize(e, AiHostJsonContext.Default.PortalProgressEvent);

    /// <summary>Parses a progress comment line; returns null for any other comment.</summary>
    public static PortalProgressEvent? TryParseProgressComment(string line)
    {
        if (!line.StartsWith(ProgressEvents.CommentPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(line.AsSpan(ProgressEvents.CommentPrefix.Length),
                AiHostJsonContext.Default.PortalProgressEvent);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
