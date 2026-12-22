using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>Whether the Host has answered yet, for the cards that need it.</summary>
public enum HostReach
{
    /// <summary>Nothing asked yet: the cards show a placeholder.</summary>
    Unknown,
    Reachable,
    Unreachable,
}

/// <summary>How a status pill looks: a tick for something that works, a pause for something that is off. Never colour alone.</summary>
public enum PillKind
{
    None,
    On,
    Off,
}

/// <summary>What the Settings home knows right now. A null value has not been read yet.</summary>
public sealed record SettingsFacts
{
    public HostReach Host { get; init; } = HostReach.Unknown;

    // This PC's AI
    public bool? HostRunning { get; init; }
    public string? LoadedModel { get; init; }
    public string? HomePcName { get; init; }

    // Speed and memory
    public string? PresetName { get; init; }
    public double? MemoryGb { get; init; }
    public bool EaseOffForGames { get; init; }

    // Models and storage
    public int? ModelCount { get; init; }
    public long ModelBytes { get; init; }
    public string? ModelFolder { get; init; }

    // Other devices
    public bool? RemoteEnabled { get; init; }
    public int DeviceCount { get; init; }

    // Look and feel
    public int ThemeIndex { get; init; }
    public int MaterialIndex { get; init; }

    // Privacy
    public bool CrashReports { get; init; } = true;
    public bool CrashReportsReadFailed { get; init; }

    // Tool access and Works with
    public bool? ToolsEnabled { get; init; }
    public int ToolCount { get; init; }
    public bool? WorksWithEnabled { get; init; }
    public IReadOnlyList<string> WorksWithNames { get; init; } = [];
}

/// <summary>What one home card shows: a full sentence, an optional status pill (a word and a kind), and whether it is still loading.</summary>
public sealed record CardText(string Sentence, string? Pill, PillKind Kind, bool IsPlaceholder);

/// <summary>
/// The one sentence of each Settings home card, built from the facts the window holds. Every sentence is one resource text
/// (never pieces glued together), so each language orders its own words.
/// </summary>
public static class SettingsCardText
{
    /// <summary>Shown while a value has not arrived yet.</summary>
    public const string Placeholder = "\u2026";

    private static readonly string[] ThemeKeys = ["Vm_Home_ThemeSystem", "Vm_Theme_Light", "Vm_Theme_Dark"];
    private static readonly string[] MaterialKeys = ["Vm_Home_MaterialMica", "Vm_Material_Acrylic", "Vm_Material_Solid"];

    /// <summary>True for the cards whose sentence needs the Host (Look and feel and Privacy are this window's own settings).</summary>
    public static bool NeedsHost(string page) => page is not (SettingsSections.Look or SettingsSections.Privacy);

    public static CardText For(string page, SettingsFacts f, IStrings s)
    {
        if (NeedsHost(page))
        {
            if (f.Host == HostReach.Unknown) return new CardText(Placeholder, null, PillKind.None, true);
            if (f.Host == HostReach.Unreachable) return new CardText(s.Get("Vm_Home_Unreachable"), null, PillKind.None, false);
        }

        return page switch
        {
            SettingsSections.Ai => Ai(f, s),
            SettingsSections.Speed => Speed(f, s),
            SettingsSections.Models => Models(f, s),
            SettingsSections.Devices => Devices(f, s),
            SettingsSections.Look => new CardText(s.Format("Vm_Home_Look", ThemeName(f, s), MaterialName(f, s)), null, PillKind.None, false),
            SettingsSections.Privacy => new CardText(s.Get(f.CrashReportsReadFailed ? "Vm_CrashReportsUnreadable" : f.CrashReports ? "Vm_Home_PrivacyOn" : "Vm_Home_PrivacyOff"), null, PillKind.None, false),
            SettingsSections.Tools => Tools(f, s),
            SettingsSections.WorksWith => WorksWith(f, s),
            _ => new CardText("", null, PillKind.None, false),
        };
    }

    private static CardText Ai(SettingsFacts f, IStrings s)
    {
        if (f.HomePcName is { Length: > 0 } pc)
            return new CardText(s.Format("Vm_Home_AiClient", pc), s.Get("Vm_Home_PillRunning"), PillKind.On, false);
        if (f.HostRunning is null) return new CardText(Placeholder, null, PillKind.None, true);
        if (f.HostRunning == false) return new CardText(s.Get("Vm_Home_AiStopped"), s.Get("Vm_Home_PillStopped"), PillKind.Off, false);
        var sentence = f.LoadedModel is { Length: > 0 } model ? s.Format("Vm_Home_AiRunning", model) : s.Get("Vm_Home_AiRunningNoModel");
        return new CardText(sentence, s.Get("Vm_Home_PillRunning"), PillKind.On, false);
    }

    private static CardText Speed(SettingsFacts f, IStrings s)
    {
        if (f.PresetName is not { Length: > 0 } preset) return new CardText(Placeholder, null, PillKind.None, true);
        string key;
        object[] args;
        if (f.MemoryGb is { } gb and > 0)
        {
            key = f.EaseOffForGames ? "Vm_Home_SpeedEase" : "Vm_Home_Speed";
            args = [preset, s.Format("Vm_Perf_Gb", Fmt.Gb(gb))];
        }
        else
        {
            key = f.EaseOffForGames ? "Vm_Home_SpeedAutoEase" : "Vm_Home_SpeedAuto";
            args = [preset];
        }

        return new CardText(s.Format(key, args), null, PillKind.None, false);
    }

    private static CardText Models(SettingsFacts f, IStrings s)
    {
        if (f.ModelCount is not { } count || f.ModelFolder is null) return new CardText(Placeholder, null, PillKind.None, true);
        var folder = Fmt.PrivatePath(f.ModelFolder);
        var sentence = count switch
        {
            0 => s.Format("Vm_Home_ModelsNone", folder),
            1 => s.Format("Vm_Home_Models1", Fmt.Bytes(f.ModelBytes), folder),
            _ => s.Format("Vm_Home_ModelsN", count, Fmt.Bytes(f.ModelBytes), folder),
        };
        return new CardText(sentence, null, PillKind.None, false);
    }

    private static CardText Devices(SettingsFacts f, IStrings s)
    {
        if (f.RemoteEnabled is not { } on) return new CardText(Placeholder, null, PillKind.None, true);
        if (!on) return new CardText(s.Get("Vm_Home_DevicesOff"), s.Get("Vm_Home_PillOff"), PillKind.Off, false);
        var sentence = f.DeviceCount switch
        {
            0 => s.Get("Vm_Home_DevicesOnNone"),
            1 => s.Get("Vm_Home_DevicesOn1"),
            _ => s.Format("Vm_Home_DevicesOnN", f.DeviceCount),
        };
        return new CardText(sentence, s.Get("Vm_Home_PillOn"), PillKind.On, false);
    }

    private static CardText Tools(SettingsFacts f, IStrings s)
    {
        if (f.ToolsEnabled is not { } on) return new CardText(Placeholder, null, PillKind.None, true);
        if (!on) return new CardText(s.Get("Vm_Home_ToolsOff"), s.Get("Vm_Home_PillOff"), PillKind.Off, false);
        var sentence = f.ToolCount switch
        {
            0 => s.Get("Vm_Home_ToolsOnNone"),
            1 => s.Get("Vm_Home_ToolsOn1"),
            _ => s.Format("Vm_Home_ToolsOnN", f.ToolCount),
        };
        return new CardText(sentence, s.Get("Vm_Home_PillOn"), PillKind.On, false);
    }

    private static CardText WorksWith(SettingsFacts f, IStrings s)
    {
        if (f.WorksWithEnabled is not { } on) return new CardText(Placeholder, null, PillKind.None, true);
        if (!on) return new CardText(s.Get("Vm_Home_WwOff"), s.Get("Vm_Home_PillOff"), PillKind.Off, false);
        var names = f.WorksWithNames;
        var sentence = names.Count switch
        {
            0 => s.Get("Vm_Home_WwNone"),
            1 => s.Format("Vm_Home_Ww1", names[0]),
            2 => s.Format("Vm_Home_Ww2", names[0], names[1]),
            _ => s.Format("Vm_Home_WwMany", names[0], names[1], names.Count - 2),
        };
        return new CardText(sentence, s.Get("Vm_Home_PillOn"), PillKind.On, false);
    }

    private static string ThemeName(SettingsFacts f, IStrings s) => s.Get(ThemeKeys[Math.Clamp(f.ThemeIndex, 0, ThemeKeys.Length - 1)]);

    private static string MaterialName(SettingsFacts f, IStrings s) => s.Get(MaterialKeys[Math.Clamp(f.MaterialIndex, 0, MaterialKeys.Length - 1)]);
}
