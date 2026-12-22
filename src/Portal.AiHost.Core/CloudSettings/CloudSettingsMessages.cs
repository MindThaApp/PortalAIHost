using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Cloud;

namespace Portal.AiHost.Core.CloudSettings;

/// <summary>Control message types the Settings window uses for the "Cloud rendering" card.</summary>
public static class CloudSettingsMessageTypes
{
    public const string Get = "cloud.settings.get";
    public const string Save = "cloud.settings.save";
    public const string SaveKey = "cloud.settings.key.save";
    public const string ClearKey = "cloud.settings.key.clear";
    public const string Test = "cloud.settings.test";
}

/// <summary>What the card shows: the state model's view, the saved values and whether a key exists. Never the key.</summary>
public sealed class CloudSettingsAnswer
{
    public CloudBackendView View { get; init; } = CloudBackendStateModel.From(new CloudBackendFacts(false, false, false, false, false, 0, 0, 0, null));
    public bool Enabled { get; init; }
    public bool HasKey { get; init; }
    public string EndpointId { get; init; } = "";
    public double MaxJobUsd { get; init; }
    public double MaxDayUsd { get; init; }

    /// <summary>The monthly cap shared by every cloud feature (the Hub's cap): one value, two editors.</summary>
    public double MonthlyCapUsd { get; init; }

    public int IdleCancelSeconds { get; init; }

    /// <summary>Set by the connection test only: whether the provider answered.</summary>
    public bool? TestOk { get; init; }

    /// <summary>Set by the connection test only: the provider's honest answer in a sentence.</summary>
    public string? Message { get; init; }

    /// <summary>The provider job ids still held after a failed cancel: the card lists them and an acknowledgement names them.</summary>
    public List<string> UnresolvedCancelIds { get; init; } = [];
}

/// <summary>Values to save. A null value stays as it is.</summary>
public sealed class CloudSettingsSaveCommand
{
    public bool? Enabled { get; init; }
    public string? EndpointId { get; init; }
    public double? MaxJobUsd { get; init; }
    public double? MaxDayUsd { get; init; }

    /// <summary>The shared monthly cap; saved through the routing service, refused with its per-cause line while the spend record is unreadable.</summary>
    public double? MonthlyCapUsd { get; init; }


    /// <summary>The owner checked the provider after a failed cancel: new cloud jobs may run again.</summary>
    public List<string>? AcknowledgeCancelIds { get; init; }

    /// <summary>Read the spend record again after the owner fixed what blocked it.</summary>
    public bool? RecheckLedger { get; init; }

    /// <summary>Write the spend record again after a failed save.</summary>
    public bool? RetryLedgerSave { get; init; }
    public int? IdleCancelSeconds { get; init; }
}

/// <summary>The key travels from the box to the host once and is protected there.</summary>
public sealed class CloudKeyCommand
{
    public string Key { get; init; } = "";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(CloudSettingsAnswer))]
[JsonSerializable(typeof(CloudSettingsSaveCommand))]
[JsonSerializable(typeof(CloudKeyCommand))]
public sealed partial class CloudSettingsJsonContext : JsonSerializerContext
{
}

/// <summary>The host side of the card: reads and saves through <see cref="CloudRenderService"/> and answers the new state.</summary>
public static class CloudSettingsApi
{
    public static CloudSettingsAnswer Answer(CloudRenderService service, bool? testOk = null, string? message = null)
    {
        var s = service.Settings;
        return new CloudSettingsAnswer
        {
            View = service.State(),
            Enabled = s.Enabled,
            HasKey = s.KeyProtected is { Length: > 0 },
            EndpointId = s.EndpointId,
            MaxJobUsd = s.MaxJobUsd,
            MaxDayUsd = s.MaxDayUsd,
            MonthlyCapUsd = service.MonthlyCapUsd,
            IdleCancelSeconds = s.IdleCancelSeconds,
            TestOk = testOk,
            Message = message,
            UnresolvedCancelIds = service.UnresolvedCancelIds().ToList(),
        };
    }

    /// <summary>The Store build keeps every cloud setting off: a change is refused with the state's own sentence.</summary>
    private static void RequirePersonal(CloudRenderService service)
    {
        if (!service.PersonalBuild)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, service.State().StatusLine);
        }
    }

    public static CloudSettingsAnswer Save(CloudRenderService service, CloudSettingsSaveCommand cmd, Action<decimal>? setMonthlyCap = null)
    {
        RequirePersonal(service);
        string? endpoint = null;
        if (cmd.EndpointId is not null)
        {
            endpoint = cmd.EndpointId.Trim();
            if (endpoint.Length > 0 && !RunPodServerlessProvider.IsValidEndpointId(endpoint))
            {
                throw new ApiException(ErrorCodes.InvalidRequest,
                    "The endpoint id may only hold letters, digits, dashes and underscores.", "endpoint_id");
            }
        }

        CheckAmount(cmd.MaxJobUsd, "max_job_usd", "The per-job cap");
        CheckAmount(cmd.MaxDayUsd, "max_day_usd", "The per-day cap");
        if (cmd.IdleCancelSeconds is < 30 or > 3600)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The idle cancel time must be between 30 and 3600 seconds.", "idle_cancel_seconds");
        }

        // Everything is checked before anything is written, so a refused request changes nothing.
        decimal? newMonthlyCap = null;
        if (cmd.MonthlyCapUsd is { } month)
        {
            if (setMonthlyCap is null)
            {
                throw new ApiException(ErrorCodes.FeatureDisabled, "The shared monthly cap cannot be changed here.");
            }

            if (!double.IsFinite(month) || month <= 0 || month > 1_000_000)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "The monthly cap must be above zero and at most 1,000,000.", "monthly_cap_usd");
            }

            newMonthlyCap = (decimal)month;
        }

        if (cmd.AcknowledgeCancelIds is { Count: 0 })
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "There is nothing to confirm. Reload the card to see the jobs to check.", "acknowledge_cancel_ids");
        }

        if (cmd.RetryLedgerSave == true && !service.RetryLedgerSave())
        {
            throw new ApiException(ErrorCodes.CloudRoutingBlocked, service.State().StatusLine); // before anything else is applied
        }

        // The re-read runs before any setting is applied: a refusal (a cloud job is running) leaves every setting and the cap as they were.
        if (cmd.RecheckLedger == true && !service.RecheckLedger())
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "A cloud job is running, so the spend record is not read again now. Check again when it has finished.");
        }

        if (newMonthlyCap is not null && !service.Facts().LedgerUsable) // checked on what the re-read found
        {
            throw new ApiException(ErrorCodes.CloudRoutingBlocked, service.State().StatusLine);
        }

        // The service's own settings first, the shared cap last. If the cap is refused, the settings go back to what they were.
        var before = service.Settings;
        service.UpdateSettings(s =>
        {
            if (cmd.Enabled is { } on) s.Enabled = on;
            if (endpoint is not null) s.EndpointId = endpoint;
            if (cmd.MaxJobUsd is { } job) s.MaxJobUsd = job;
            if (cmd.MaxDayUsd is { } day) s.MaxDayUsd = day;
            if (cmd.IdleCancelSeconds is { } idle) s.IdleCancelSeconds = idle;
        });
        if (newMonthlyCap is { } cap)
        {
            try
            {
                setMonthlyCap!(cap); // the routing service still refuses with its own line if the record became unreadable meanwhile
            }
            catch (Exception refused)
            {
                if (RestoreSettings(service, cmd, endpoint, before) || refused is not ApiException api)
                {
                    throw;
                }

                // The cap was refused and the settings changed above could not be put back: say so, never silently.
                throw new ApiException(api.Code,
                    api.Message + " The other cloud settings in this change were saved and could not be put back: check them and save again.",
                    api.Param);
            }
        }

        if (cmd.AcknowledgeCancelIds is { Count: > 0 } checkedIds)
        {
            service.AcknowledgeCancelFailures(checkedIds); // only what was shown: a job flagged since stays held
        }

        return Answer(service);
    }

    /// <summary>Puts back the values this command changed (only those), after a later step refused. False when that write failed.</summary>
    private static bool RestoreSettings(CloudRenderService service, CloudSettingsSaveCommand cmd, string? endpoint, CloudRenderSettings before)
    {
        try
        {
            service.UpdateSettings(s =>
            {
                if (cmd.Enabled is not null) s.Enabled = before.Enabled;
                if (endpoint is not null) s.EndpointId = before.EndpointId;
                if (cmd.MaxJobUsd is not null) s.MaxJobUsd = before.MaxJobUsd;
                if (cmd.MaxDayUsd is not null) s.MaxDayUsd = before.MaxDayUsd;
                if (cmd.IdleCancelSeconds is not null) s.IdleCancelSeconds = before.IdleCancelSeconds;
            });
            return true;
        }
        catch (ApiException)
        {
            return false; // the settings file refused the write back: the caller's error says so
        }
    }

    private static void CheckAmount(double? value, string param, string what)
    {
        if (value is { } v && (double.IsNaN(v) || double.IsInfinity(v) || v <= 0))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, what + " must be more than zero.", param);
        }
    }

    public static CloudSettingsAnswer SaveKey(CloudRenderService service, CloudKeyCommand cmd)
    {
        RequirePersonal(service);
        if (string.IsNullOrWhiteSpace(cmd.Key))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Type the key first.", "key");
        }

        service.SaveKey(cmd.Key);
        return Answer(service);
    }

    public static CloudSettingsAnswer ClearKey(CloudRenderService service)
    {
        RequirePersonal(service);
        service.ClearKey();
        return Answer(service);
    }

    public static async Task<CloudSettingsAnswer> TestAsync(CloudRenderService service, CancellationToken ct)
    {
        var (ok, message) = await service.TestAsync(ct).ConfigureAwait(false);
        return Answer(service, ok, message);
    }
}
