using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Portal.AiHost.Core.Store;

/// <summary>What the shell did with one file asked to go to the Recycle Bin.</summary>
public enum ShellRecycleOutcome
{
    /// <summary>The shell reported the new Recycle Bin item and it exists: the file is in the Recycle Bin.</summary>
    Recycled,

    /// <summary>The file is still where it was (the shell refused, failed, or would have destroyed it and was stopped).</summary>
    NotMoved,

    /// <summary>The file is gone but no Recycle Bin item was confirmed: treat it as possibly destroyed, never as recycled.</summary>
    GoneNotConfirmed,
}

/// <summary>Sends one file to the Recycle Bin through the shell. Faked in tests so no test touches the real bin.</summary>
public interface IRecycleBinShell
{
    ShellRecycleResult Send(string fullPath);
}

/// <summary>What the shell did, with the error it reported for the file (0 when none), so the cause can be named.</summary>
public readonly record struct ShellRecycleResult(ShellRecycleOutcome Outcome, int ErrorCode = 0);

/// <summary>
/// Reads which file a path names (volume serial number and file index, not its path text), without following a link at
/// the end of the path. Null when it cannot be read. Faked in tests.
/// </summary>
public interface IFileIdentityReader
{
    string? Read(string fullPath);
}

/// <summary>Pure rules of the delete sink, kept apart so they can be tested without the shell.</summary>
public static class RecycleDecision
{
    /// <summary>TSF_DELETE_RECYCLE_IF_POSSIBLE: present in PreDeleteItem flags only when the shell will recycle the item.</summary>
    public const uint TsfDeleteRecycleIfPossible = 0x80;

    /// <summary>
    /// True when the shell may go on deleting this item: it must be the file that was asked for, and the shell must be going
    /// to recycle it. The shell clears the recycle flag when it would destroy the item instead (no Recycle Bin, bin turned
    /// off, item too large).
    /// </summary>
    public static bool MayProceed(uint tsfFlags, bool isTheRequestedFile) =>
        isTheRequestedFile && (tsfFlags & TsfDeleteRecycleIfPossible) != 0;

    /// <summary>
    /// True when the shell may go on deleting this item: the same path, the same file identity (volume serial and file
    /// index) as read before the shell was asked, so a folder swapped for a junction in between is stopped, and the shell
    /// will recycle it.
    /// </summary>
    public static bool MayProceed(uint tsfFlags, bool samePath, string? expected, string? seen) =>
        expected is not null && string.Equals(expected, seen, StringComparison.Ordinal) && MayProceed(tsfFlags, samePath);

    /// <summary>
    /// The outcome of one shell delete. Recycled only when the file left its folder, the sink never had to stop the shell,
    /// the operation succeeded, the shell reported the item's delete as done, and the new Recycle Bin item exists.
    /// </summary>
    public static ShellRecycleOutcome Outcome(bool fileStillThere, bool vetoed, bool succeeded, bool postSeen, int postHr, bool binItemExists)
    {
        if (fileStillThere)
        {
            return ShellRecycleOutcome.NotMoved;
        }

        return !vetoed && succeeded && postSeen && postHr >= 0 && binItemExists
            ? ShellRecycleOutcome.Recycled
            : ShellRecycleOutcome.GoneNotConfirmed;
    }
}

/// <summary>
/// Moves one file to the Recycle Bin with the shell's IFileOperation on a thread of its own. A progress sink cancels the
/// delete unless Windows says it will really recycle the file, and the result counts as recycled only when the shell reports
/// the new Recycle Bin item and that item exists. There is no fallback that deletes.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsRecycleBinShell : IRecycleBinShell
{
    private const uint FofSilent = 0x4;
    private const uint FofNoConfirmation = 0x10;
    private const uint FofAllowUndo = 0x40;
    private const uint FofNoErrorUi = 0x400;
    private const uint FofWantNukeWarning = 0x4000;
    private const uint FofxRecycleOnDelete = 0x00080000;
    private const uint FofxEarlyFailure = 0x00100000;

    /// <summary>
    /// Recycle, keep the shell's own undo, no dialogs, stop at the first failure. FOF_WANTNUKEWARNING is a last guard: were
    /// the sink ever bypassed, the shell must ask before destroying instead of doing it silently.
    /// </summary>
    private const uint OperationFlags = FofxRecycleOnDelete | FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi
                                        | FofxEarlyFailure | FofWantNukeWarning;

    private const int HResultCancelled = unchecked((int)0x800704C7);
    private const uint SigdnFileSysPath = 0x80058000;
    private const uint ClsctxAll = 0x17;
    private const uint CoinitApartmentThreaded = 0x2;
    private static readonly Guid ClsidFileOperation = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    private static readonly Guid IidFileOperation = new("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8");
    private static readonly Guid IidShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    private readonly Func<uint, bool>? _testVeto;
    private readonly IFileIdentityReader _identities;

    public WindowsRecycleBinShell()
        : this(WindowsFileIdentityReader.Instance, null)
    {
    }

    /// <summary>Test seam: a sink that also stops the shell whenever <paramref name="veto"/> says so.</summary>
    internal WindowsRecycleBinShell(Func<uint, bool> veto)
        : this(WindowsFileIdentityReader.Instance, veto)
    {
    }

    /// <summary>
    /// Test seam: file identities from <paramref name="identities"/>; <paramref name="veto"/> is asked only after every real
    /// check passed, and also stops the shell when it says so.
    /// </summary>
    internal WindowsRecycleBinShell(IFileIdentityReader identities, Func<uint, bool>? veto)
    {
        _identities = identities;
        _testVeto = veto;
    }

    /// <summary>The PreDeleteItem flags the last call saw, or null when the shell never asked (test seam).</summary>
    internal uint? LastPreDeleteFlags { get; private set; }

    public ShellRecycleResult Send(string fullPath)
    {
        var outcome = new ShellRecycleResult(ShellRecycleOutcome.NotMoved);
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                outcome = SendOnThisThread(fullPath);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        })
        {
            IsBackground = true,
            Name = "Recycle Bin move",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            return new(File.Exists(fullPath) ? ShellRecycleOutcome.NotMoved : ShellRecycleOutcome.GoneNotConfirmed, error.HResult);
        }

        return outcome;
    }

    private ShellRecycleResult SendOnThisThread(string fullPath)
    {
        var init = CoInitializeEx(0, CoinitApartmentThreaded);
        try
        {
            return Perform(fullPath);
        }
        finally
        {
            if (init >= 0)
            {
                CoUninitialize();
            }
        }
    }

    private ShellRecycleResult Perform(string fullPath)
    {
        // The file the store checked, by identity: the sink lets the shell delete only this very file.
        var expected = _identities.Read(fullPath);
        if (expected is null)
        {
            return new(ShellRecycleOutcome.NotMoved);
        }

        var hr = SHCreateItemFromParsingName(fullPath, 0, IidShellItem, out var shellItem);
        if (hr < 0 || shellItem is null)
        {
            return new(ShellRecycleOutcome.NotMoved, hr);
        }

        var sink = new Sink(fullPath, expected, _identities, _testVeto);
        IFileOperation? op = null;
        uint cookie = 0;
        var advised = false;
        var aborted = false;
        try
        {
            hr = CoCreateInstance(ClsidFileOperation, 0, ClsctxAll, IidFileOperation, out op);
            if (hr >= 0 && op is not null)
            {
                hr = op.SetOperationFlags(OperationFlags);
                if (hr >= 0)
                {
                    hr = op.Advise(sink, out cookie);
                    advised = hr >= 0;
                }

                if (hr >= 0)
                {
                    hr = op.DeleteItem(shellItem, 0);
                }

                if (hr >= 0)
                {
                    hr = op.PerformOperations();
                }

                if (op.GetAnyOperationsAborted(out var a) >= 0)
                {
                    aborted = a != 0;
                }
            }
            else
            {
                hr = hr < 0 ? hr : HResultCancelled;
            }
        }
        finally
        {
            if (op is not null)
            {
                if (advised)
                {
                    op.Unadvise(cookie);
                }

                ((object)op as ComObject)?.FinalRelease();
            }

            ((object)shellItem as ComObject)?.FinalRelease();
        }

        LastPreDeleteFlags = sink.PreDeleteFlags;
        var binItem = sink.RecycledPath;
        var errorCode = sink.PostSeen && sink.PostHr < 0 ? sink.PostHr : hr < 0 && hr != HResultCancelled ? hr : 0;
        return new ShellRecycleResult(RecycleDecision.Outcome(
            fileStillThere: File.Exists(fullPath),
            vetoed: sink.Stopped,
            succeeded: hr >= 0 && !aborted,
            postSeen: sink.PostSeen,
            postHr: sink.PostHr,
            binItemExists: binItem is not null && (File.Exists(binItem) || Directory.Exists(binItem))), errorCode);
    }

    private static string? PathOf(IShellItem? item)
    {
        if (item is null)
        {
            return null;
        }

        if (item.GetDisplayName(SigdnFileSysPath, out var p) < 0 || p == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(p);
        }
        finally
        {
            Marshal.FreeCoTaskMem(p);
        }
    }

    private static bool SamePath(string? shellPath, string fullPath)
    {
        if (shellPath is null)
        {
            return false;
        }

        if (shellPath.StartsWith(@"\\?\", StringComparison.Ordinal) && !shellPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            shellPath = shellPath[4..];
        }

        try
        {
            return string.Equals(Path.GetFullPath(shellPath), Path.GetFullPath(fullPath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    [GeneratedComClass]
    private sealed partial class Sink(string fullPath, string expected, IFileIdentityReader identities, Func<uint, bool>? testVeto)
        : IFileOperationProgressSink
    {
        private const int SOk = 0;

        public bool Stopped { get; private set; }

        public bool PostSeen { get; private set; }

        public int PostHr { get; private set; }

        public string? RecycledPath { get; private set; }

        public uint? PreDeleteFlags { get; private set; }

        public int PreDeleteItem(uint flags, IShellItem item)
        {
            try
            {
                PreDeleteFlags = flags;
                var path = PathOf(item);
                if (RecycleDecision.MayProceed(flags, SamePath(path, fullPath), expected, path is null ? null : identities.Read(path))
                    && testVeto?.Invoke(flags) != true)
                {
                    return SOk;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
            finally
            {
                Release(item);
            }

            Stopped = true;
            return HResultCancelled;
        }

        /// <summary>Drops this callback's own reference; the shell keeps its own.</summary>
        private static void Release(IShellItem? item) => ((object?)item as ComObject)?.FinalRelease();

        public int PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem? newItem)
        {
            try
            {
                if (SamePath(PathOf(item), fullPath))
                {
                    PostSeen = true;
                    PostHr = hr;
                    RecycledPath = PathOf(newItem);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
            finally
            {
                Release(item);
                Release(newItem);
            }

            return SOk;
        }

        public int StartOperations() => SOk;
        public int FinishOperations(int hr) => SOk;
        public int PreRenameItem(uint flags, nint item, nint newName) => HResultCancelled;
        public int PostRenameItem(uint flags, nint item, nint newName, int hr, nint newItem) => SOk;
        public int PreMoveItem(uint flags, nint item, nint destination, nint newName) => HResultCancelled;
        public int PostMoveItem(uint flags, nint item, nint destination, nint newName, int hr, nint newItem) => SOk;
        public int PreCopyItem(uint flags, nint item, nint destination, nint newName) => HResultCancelled;
        public int PostCopyItem(uint flags, nint item, nint destination, nint newName, int hr, nint newItem) => SOk;
        public int PreNewItem(uint flags, nint folder, nint newName) => HResultCancelled;
        public int PostNewItem(uint flags, nint folder, nint newName, nint template, uint attributes, int hr, nint newItem) => SOk;
        public int UpdateProgress(uint workTotal, uint workSoFar) => SOk;
        public int ResetTimer() => SOk;
        public int PauseTimer() => SOk;
        public int ResumeTimer() => SOk;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, out IShellItem? item);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out IFileOperation? instance);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [GeneratedComInterface]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    internal partial interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint bindContext, nint handler, nint riid, out nint result);
        [PreserveSig] int GetParent(out nint parent);
        [PreserveSig] int GetDisplayName(uint sigdnName, out nint name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(nint other, uint hint, out int order);
    }

    [GeneratedComInterface]
    [Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")]
    internal partial interface IFileOperation
    {
        [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOperationFlags(uint flags);
        [PreserveSig] int SetProgressMessage(nint message);
        [PreserveSig] int SetProgressDialog(nint dialog);
        [PreserveSig] int SetProperties(nint properties);
        [PreserveSig] int SetOwnerWindow(nint hwnd);
        [PreserveSig] int ApplyPropertiesToItem(nint item);
        [PreserveSig] int ApplyPropertiesToItems(nint items);
        [PreserveSig] int RenameItem(nint item, nint newName, nint sink);
        [PreserveSig] int RenameItems(nint items, nint newName);
        [PreserveSig] int MoveItem(nint item, nint destination, nint newName, nint sink);
        [PreserveSig] int MoveItems(nint items, nint destination);
        [PreserveSig] int CopyItem(nint item, nint destination, nint newName, nint sink);
        [PreserveSig] int CopyItems(nint items, nint destination);
        [PreserveSig] int DeleteItem(IShellItem item, nint sink);
        [PreserveSig] int DeleteItems(nint items);
        [PreserveSig] int NewItem(nint folder, uint attributes, nint name, nint template, nint sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted(out int aborted);
    }

    [GeneratedComInterface]
    [Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2")]
    internal partial interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint flags, nint item, nint newName);
        [PreserveSig] int PostRenameItem(uint flags, nint item, nint newName, int hr, nint newItem);
        [PreserveSig] int PreMoveItem(uint flags, nint item, nint destination, nint newName);
        [PreserveSig] int PostMoveItem(uint flags, nint item, nint destination, nint newName, int hr, nint newItem);
        [PreserveSig] int PreCopyItem(uint flags, nint item, nint destination, nint newName);
        [PreserveSig] int PostCopyItem(uint flags, nint item, nint destination, nint newName, int hr, nint newItem);
        // Unique wrappers, so each callback can release its own reference without touching a wrapper shared elsewhere.
        [PreserveSig] int PreDeleteItem(uint flags, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IShellItem>))] IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IShellItem>))] IShellItem item, int hr,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IShellItem>))] IShellItem? newItem);
        [PreserveSig] int PreNewItem(uint flags, nint folder, nint newName);
        [PreserveSig] int PostNewItem(uint flags, nint folder, nint newName, nint template, uint attributes, int hr, nint newItem);
        [PreserveSig] int UpdateProgress(uint workTotal, uint workSoFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}

/// <summary>
/// Reads a file's identity (volume serial and file index) through a handle that does not follow a link at the end of the
/// path, with the identity format the store already records. Null when the file cannot be opened.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsFileIdentityReader : IFileIdentityReader
{
    public static WindowsFileIdentityReader Instance { get; } = new();

    private const uint FileShareAll = 1 | 2 | 4;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;

    public string? Read(string fullPath)
    {
        try
        {
            using var handle = CreateFileW(fullPath, 0, FileShareAll, 0, OpenExisting, FileFlagBackupSemantics | FileFlagOpenReparsePoint, 0);
            return handle.IsInvalid ? null : FileIdentity.Read(handle).Id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);
}
