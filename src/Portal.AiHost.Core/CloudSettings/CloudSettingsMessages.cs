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

    /// <summary>The per-month cap in US dollars; 0 means no monthly cap.</summary>
    public double MaxMonthUsd { get; init; }
    public int IdleCancelSeconds { get; init; }

    /// <summary>Set by the connection test only: whether the provider answered.</summary>
    public bool? TestOk { get; init; }

    /// <summary>Set by the connection test only: the provider's honest answer in a sentence.</summary>
    public string? Message { get; init; }
}

/// <summary>Values to save. A null value stays as it is.</summary>
public sealed class CloudSettingsSaveCommand
{
    public bool? Enabled { get; init; }
    public string? EndpointId { get; init; }
    public double? MaxJobUsd { get; init; }
    public double? MaxDayUsd { get; init; }

    /// <summary>0 switches the monthly cap off.</summary>
    public double? MaxMonthUsd { get; init; }

    /// <summary>The owner checked the provider after a failed cancel: new cloud jobs may run again.</summary>
    public bool? AcknowledgeCancelFailures { get; init; }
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
            MaxMonthUsd = s.MaxMonthUsd,
            IdleCancelSeconds = s.IdleCancelSeconds,
            TestOk = testOk,
            Message = message,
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

    public static CloudSettingsAnswer Save(CloudRenderService service, CloudSettingsSaveCommand cmd)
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
        if (cmd.MaxMonthUsd is { } month && (double.IsNaN(month) || double.IsInfinity(month) || month < 0))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The per-month cap must be zero (off) or more.", "max_month_usd");
        }

        if (cmd.IdleCancelSeconds is < 30 or > 3600)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The idle cancel time must be between 30 and 3600 seconds.", "idle_cancel_seconds");
        }

        service.UpdateSettings(s =>
        {
            if (cmd.Enabled is { } on) s.Enabled = on;
            if (endpoint is not null) s.EndpointId = endpoint;
            if (cmd.MaxJobUsd is { } job) s.MaxJobUsd = job;
            if (cmd.MaxDayUsd is { } day) s.MaxDayUsd = day;
            if (cmd.MaxMonthUsd is { } monthCap) s.MaxMonthUsd = monthCap;
            if (cmd.IdleCancelSeconds is { } idle) s.IdleCancelSeconds = idle;
        });
        if (cmd.AcknowledgeCancelFailures == true)
        {
            service.AcknowledgeCancelFailures();
        }

        return Answer(service);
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
