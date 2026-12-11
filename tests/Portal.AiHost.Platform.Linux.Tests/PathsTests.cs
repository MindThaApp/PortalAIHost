namespace Portal.AiHost.Platform.Linux.Tests;

public sealed class PathsTests
{
    private static Func<string, string?> Env(params (string, string)[] pairs)
    {
        var d = pairs.ToDictionary(p => p.Item1, p => p.Item2);
        return k => d.GetValueOrDefault(k);
    }

    [LinuxFact]
    public void Defaults_follow_home()
    {
        var p = LinuxPaths.Resolve(Env(("HOME", "/home/u")));
        Assert.Equal("/home/u/.local/share/portal-ai-host", p.DataRoot);
        Assert.Equal("/home/u/.config/portal-ai-host", p.ConfigRoot);
        Assert.Equal("/home/u/.local/state/portal-ai-host", p.StateRoot);
    }

    [LinuxFact]
    public void Absolute_xdg_variables_win_and_relative_ones_are_ignored()
    {
        var p = LinuxPaths.Resolve(Env(("HOME", "/home/u"), ("XDG_DATA_HOME", "/data"), ("XDG_CONFIG_HOME", "relative/cfg")));
        Assert.Equal("/data/portal-ai-host", p.DataRoot);
        Assert.Equal("/home/u/.config/portal-ai-host", p.ConfigRoot);
    }

    [LinuxFact]
    public void Explicit_root_splits_into_three_folders()
    {
        var p = LinuxPaths.Resolve(Env((LinuxPaths.RootVariable, "/srv/pah")));
        Assert.Equal("/srv/pah/data", p.DataRoot);
        Assert.Equal("/srv/pah/state/secrets", p.SecretsFolder);
        Assert.Equal("/srv/pah/state/host.lock", p.LockFile);
    }

    [LinuxFact]
    public void Relative_root_and_missing_home_are_refused()
    {
        Assert.Throws<ArgumentException>(() => LinuxPaths.Resolve(Env((LinuxPaths.RootVariable, "rel"))));
        Assert.Throws<InvalidOperationException>(() => LinuxPaths.Resolve(Env()));
    }
}
