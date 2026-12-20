namespace Portal.AiHost.Core;

/// <summary>Compile-time build flavor: Store/default vs Personal (non-Store, -p:PersonalBuild=true).</summary>
public static class BuildFlavor
{
#if PERSONAL_BUILD
    public static bool IsPersonalBuild => true;
    public static string Channel => "personal";

    /// <summary>Short commit the personal build was made from, stamped by build-portable.ps1.</summary>
    public static string Commit => BuildStamp.Commit;

    /// <summary>Date (yyyy-MM-dd) the personal build was made.</summary>
    public static string BuildDate => BuildStamp.Date;
#else
    public static bool IsPersonalBuild => false;
    public static string Channel => "store";
    public static string Commit => "";
    public static string BuildDate => "";
#endif

    /// <summary>Name shown in the tray tooltip: the Store name, or the same with "(personal)".</summary>
    public static string TrayTooltip(string baseName) => IsPersonalBuild ? baseName + " (personal)" : baseName;
}
