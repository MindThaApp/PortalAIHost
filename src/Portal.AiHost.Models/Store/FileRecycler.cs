namespace Portal.AiHost.Core.Store;

/// <summary>
/// Sends host-owned files to the Recycle Bin. Never deletes permanently: when a file cannot be recycled it refuses with a
/// <see cref="RecycleBinRefusedException"/> and leaves the file in place. Faked in tests.
/// </summary>
public interface IFileRecycler
{
    /// <summary>Throws <see cref="RecycleBinRefusedException"/> when <paramref name="fullPath"/> could not go to the Bin.</summary>
    void AssertCanRecycle(string fullPath, long sizeBytes);

    /// <summary>
    /// Throws <see cref="RecycleBinRefusedException"/> when the files, taken together, could not all go to the Bin (for
    /// example each fits but together they would overfill it). Checked before any of them moves.
    /// </summary>
    void AssertCanRecycleAll(IReadOnlyList<(string FullPath, long SizeBytes)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var (path, size) in files)
        {
            AssertCanRecycle(path, size);
        }
    }

    /// <summary>
    /// Moves the file to the Recycle Bin, after the same checks as <see cref="AssertCanRecycle"/>. Returns only when the Bin
    /// item is confirmed. Throws <see cref="RecycleBinRefusedException"/> when the file was kept, and
    /// <see cref="RecycleNotConfirmedException"/> when it left its folder without a confirmed Bin item.
    /// </summary>
    void Recycle(string fullPath, long sizeBytes);
}

/// <summary>The Recycle Bin could not take the file, so it was kept where it is. Nothing was removed.</summary>
public sealed class RecycleBinRefusedException(RecycleBinRefusal refusal, string message) : StoreSafetyException(message)
{
    public RecycleBinRefusal Refusal { get; } = refusal;
}

/// <summary>The file left its folder, but the shell did not confirm a Recycle Bin item for it. Never reported as recycled.</summary>
public sealed class RecycleNotConfirmedException(string message) : IOException(message);

/// <summary>
/// Recycles through the shell. Every file is judged by <see cref="IRecycleBinGuard"/> first (the real volume, its bin's
/// settings and free room), and the shell's delete is vetoed unless Windows will really recycle it, then confirmed.
/// </summary>
public sealed class ShellRecycler(IRecycleBinGuard guard, IRecycleBinShell shell) : IFileRecycler
{
    public static ShellRecycler Default { get; } = OperatingSystem.IsWindows()
        ? new(new RecycleBinGuard(new WindowsVolumeInspector(), new RegistryRecycleBinSettings()), new WindowsRecycleBinShell())
        : new(NoRecycleBin.Instance, NoRecycleBin.Instance);

    public void AssertCanRecycle(string fullPath, long sizeBytes) => AssertCanRecycleAll([(fullPath, sizeBytes)]);

    public void AssertCanRecycleAll(IReadOnlyList<(string FullPath, long SizeBytes)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var name = files.Count == 1 ? Path.GetFileName(files[0].FullPath) : null;
        var perVolume = new Dictionary<string, (RecycleBinProbe Probe, long Total, long Largest)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, size) in files)
        {
            var probe = guard.Probe(path);
            if (probe.Refusal != RecycleBinRefusal.None)
            {
                throw Refused(probe.Refusal, name ?? Path.GetFileName(path), probe, size);
            }

            var key = probe.VolumeRoot ?? "";
            perVolume[key] = perVolume.TryGetValue(key, out var v)
                ? (v.Probe, v.Total + size, Math.Max(v.Largest, size))
                : (probe, size, size);
        }

        foreach (var (probe, total, largest) in perVolume.Values)
        {
            var refusal = probe.RefusalFor(total, largest);
            if (refusal != RecycleBinRefusal.None)
            {
                throw Refused(refusal, name, probe, total);
            }
        }
    }

    public void Recycle(string fullPath, long sizeBytes)
    {
        AssertCanRecycle(fullPath, sizeBytes);
        var name = Path.GetFileName(fullPath);
        var result = shell.Send(fullPath);
        switch (result.Outcome)
        {
            case ShellRecycleOutcome.Recycled when !File.Exists(fullPath):
                return;
            case ShellRecycleOutcome.Recycled:
            case ShellRecycleOutcome.NotMoved:
                throw Refused(CauseOf(result.ErrorCode), name, null, sizeBytes);
            default:
                throw new RecycleNotConfirmedException(RecycleBinText.NotConfirmed(name));
        }
    }

    /// <summary>The real cause of a file the shell kept: in use, access denied, or the shell would not recycle it.</summary>
    private static RecycleBinRefusal CauseOf(int errorCode) => unchecked((uint)errorCode) switch
    {
        0x80070020 or 0x80070021 => RecycleBinRefusal.InUse, // sharing or lock violation
        0x80070005 => RecycleBinRefusal.AccessDenied,
        _ => RecycleBinRefusal.ShellRefused,
    };

    private static RecycleBinRefusedException Refused(RecycleBinRefusal refusal, string? name, RecycleBinProbe? probe, long neededBytes) =>
        new(refusal, RecycleBinText.Refused(refusal, name, probe?.VolumeRoot, probe?.RoomBytes, neededBytes));

    /// <summary>Where there is no Windows shell: every file is refused and kept.</summary>
    private sealed class NoRecycleBin : IRecycleBinGuard, IRecycleBinShell
    {
        public static NoRecycleBin Instance { get; } = new();

        public RecycleBinProbe Probe(string fullPath) => new(RecycleBinRefusal.NoRecycleBin);

        public ShellRecycleResult Send(string fullPath) => new(ShellRecycleOutcome.NotMoved);
    }
}

/// <summary>The honest lines for a file the Recycle Bin did not take. Each names the cause and says the file was kept.</summary>
public static class RecycleBinText
{
    /// <summary>
    /// The line for a refusal. <paramref name="name"/> is the one file refused, or null for the files of one removal taken
    /// together.
    /// </summary>
    public static string Refused(RecycleBinRefusal refusal, string? name, string? volume = null, long? roomBytes = null, long? neededBytes = null)
    {
        switch (refusal)
        {
            // Not a Recycle Bin limit: one line naming the real cause.
            case RecycleBinRefusal.InUse:
                return name is null
                    ? "A model file is in use by another program and was left in place. Close the program that has it open, then try again."
                    : $"'{name}' is in use by another program and was left in place. Close the program that has it open, then try again.";
            case RecycleBinRefusal.AccessDenied:
                return name is null
                    ? "Windows denied access to a model file, so it was left in place."
                    : $"Windows denied access to '{name}', so it was left in place.";
        }

        var where = string.IsNullOrWhiteSpace(volume) ? "its drive" : volume.TrimEnd('\\');
        var cause = refusal switch
        {
            RecycleBinRefusal.NoRecycleBin => "its drive has no Recycle Bin (a network, removable or card drive), and removing it there would delete it for good",
            RecycleBinRefusal.SubstDrive => "its drive letter is a subst of a folder and has no Recycle Bin of its own",
            RecycleBinRefusal.MountedVolume => "it is on a drive mounted into a folder, which has no Recycle Bin",
            RecycleBinRefusal.LinkedElsewhere => "a folder on its path is a link to another drive",
            RecycleBinRefusal.DeletesAtOnce => $"the Recycle Bin on {where} is set to delete files at once. Turn that off in the Recycle Bin properties, or delete the files from their folder yourself",
            RecycleBinRefusal.TooLargeForBin => $"it is larger than the Recycle Bin on {where}. Make the Recycle Bin larger in its properties",
            RecycleBinRefusal.NotEnoughRoom when roomBytes is { } room && neededBytes is { } need =>
                $"the Recycle Bin on {where} has room for {FormatSize(room)} and this needs {FormatSize(need)}. Empty the Recycle Bin or make it larger, then try again",
            RecycleBinRefusal.NotEnoughRoom => $"the Recycle Bin on {where} does not have room for it. Empty the Recycle Bin or make it larger, then try again",
            RecycleBinRefusal.Unreadable => "the Recycle Bin of its drive could not be checked",
            RecycleBinRefusal.ShellRefused => "Windows would not put it in the Recycle Bin",
            _ => "the Recycle Bin did not take it",
        };
        return name is null
            ? $"Could not move the model's files to the Recycle Bin, so all of them were kept: {cause}."
            : $"Could not move '{name}' to the Recycle Bin, so it was kept: {cause}.";
    }

    public static string NotConfirmed(string name) =>
        $"'{name}' left its folder, but Windows did not confirm it is in the Recycle Bin. Look for it in the Recycle Bin; the model stays listed until you remove it again.";

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " " + units[unit];
    }
}
