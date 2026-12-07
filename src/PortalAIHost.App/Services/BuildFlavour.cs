namespace PortalAIHost.App.Services;

/// <summary>
/// Which kind of build this is. The Store package is built with <c>-p:StoreBuild=true</c>, which defines STORE_BUILD.
/// Features that must not appear in the Store package (the MCP card) check <see cref="IsStoreBuild"/>.
/// </summary>
public static class BuildFlavour
{
#if STORE_BUILD
    public const bool IsStoreBuild = true;
#else
    public const bool IsStoreBuild = false;
#endif
}
