namespace Portal.AiHost.Platform.Linux;

/// <summary>
/// Where the Linux host keeps its files (XDG base directories). Nothing is created here; the caller creates the
/// folders it uses, with owner-only modes for the ones that hold secrets.
/// </summary>
public sealed record LinuxPaths(string DataRoot, string ConfigRoot, string StateRoot)
{
    public const string AppFolder = "portal-ai-host";

    /// <summary>Overrides the whole layout: one folder that holds data, config and state (service units, tests).</summary>
    public const string RootVariable = "PORTALAIHOST_DATA_ROOT";

    public string SecretsFolder => Path.Combine(StateRoot, "secrets");

    public string LogsFolder => Path.Combine(StateRoot, "logs");

    public string LockFile => Path.Combine(StateRoot, "host.lock");

    public static LinuxPaths Resolve(Func<string, string?> env)
    {
        ArgumentNullException.ThrowIfNull(env);
        var explicitRoot = env(RootVariable);
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            if (!Path.IsPathFullyQualified(explicitRoot))
            {
                throw new ArgumentException(RootVariable + " must be an absolute path.");
            }

            var root = Path.GetFullPath(explicitRoot);
            return new LinuxPaths(Path.Combine(root, "data"), Path.Combine(root, "config"), Path.Combine(root, "state"));
        }

        var home = env("HOME");
        if (string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home))
        {
            throw new InvalidOperationException("HOME is not set; set " + RootVariable + " or HOME.");
        }

        return new LinuxPaths(
            Path.Combine(Xdg(env, "XDG_DATA_HOME", Path.Combine(home, ".local", "share")), AppFolder),
            Path.Combine(Xdg(env, "XDG_CONFIG_HOME", Path.Combine(home, ".config")), AppFolder),
            Path.Combine(Xdg(env, "XDG_STATE_HOME", Path.Combine(home, ".local", "state")), AppFolder));
    }

    /// <summary>An XDG variable counts only when it is an absolute path (the specification says to ignore relative ones).</summary>
    private static string Xdg(Func<string, string?> env, string name, string fallback) =>
        env(name) is { Length: > 0 } v && Path.IsPathFullyQualified(v) ? v : fallback;
}
