using System.Runtime.InteropServices;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Platform.Windows.Usage;

/// <summary>
/// Reads the "GPU Process Memory" dedicated usage of every process through PDH (P/Invoke, trim and AOT safe), summed over
/// adapters per process id. One wildcard query is kept open and reopened now and then so new processes appear.
/// Returns null when the counters are missing. Read-only; only ids and byte counts leave this class.
/// </summary>
public sealed partial class PdhGpuMemorySource : IGpuMemorySource, IDisposable
{
    private const string CounterPath = @"\GPU Process Memory(*)\Dedicated Usage";
    private const uint PdhFmtLarge = 0x400;
    private const uint PdhMoreData = 0x800007D2;
    private static readonly TimeSpan Reopen = TimeSpan.FromSeconds(60);

    private nint _query, _counter;
    private DateTime _openedAt;
    private bool _unavailable;
    private byte[] _buffer = new byte[32 * 1024];

    [StructLayout(LayoutKind.Sequential)]
    private struct FmtLarge { public uint Status; public long Value; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ItemLarge { public nint Name; public FmtLarge Value; }

    [LibraryImport("pdh.dll")] private static partial uint PdhOpenQueryW(nint source, nint user, out nint query);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);
    [LibraryImport("pdh.dll")] private static partial uint PdhCollectQueryData(nint query);
    [LibraryImport("pdh.dll")] private static partial uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, ref uint count, nint buffer);
    [LibraryImport("pdh.dll")] private static partial uint PdhCloseQuery(nint query);

    public IReadOnlyDictionary<int, long>? Sample()
    {
        if (_unavailable)
        {
            return null;
        }

        try
        {
            if (_query != 0 && DateTime.UtcNow - _openedAt > Reopen)
            {
                Close();
            }

            if (_query == 0 && !Open())
            {
                _unavailable = true;
                return null;
            }

            return PdhCollectQueryData(_query) == 0 ? Read() : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            _unavailable = true;
            return null;
        }
    }

    private bool Open()
    {
        if (PdhOpenQueryW(0, 0, out _query) != 0)
        {
            _query = 0;
            return false;
        }

        if (PdhAddEnglishCounterW(_query, CounterPath, 0, out _counter) != 0)
        {
            Close();
            return false;
        }

        _openedAt = DateTime.UtcNow;
        return true;
    }

    private unsafe Dictionary<int, long>? Read()
    {
        uint size = (uint)_buffer.Length, count = 0;
        fixed (byte* p = _buffer)
        {
            var rc = PdhGetFormattedCounterArrayW(_counter, PdhFmtLarge, ref size, ref count, (nint)p);
            if (rc == PdhMoreData)
            {
                _buffer = new byte[size];
                return null; // the next sample reads with the larger buffer
            }

            if (rc != 0)
            {
                return null;
            }

            var result = new Dictionary<int, long>();
            var items = (ItemLarge*)p;
            for (var i = 0; i < count; i++)
            {
                var name = Marshal.PtrToStringUni(items[i].Name);
                if (name is null || items[i].Value.Status != 0 || !name.StartsWith("pid_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var end = name.IndexOf('_', 4);
                if (end > 4 && int.TryParse(name.AsSpan(4, end - 4), out var pid))
                {
                    result[pid] = result.GetValueOrDefault(pid) + Math.Max(0, items[i].Value.Value);
                }
            }

            return result;
        }
    }

    private void Close()
    {
        if (_query != 0)
        {
            _ = PdhCloseQuery(_query);
        }

        _query = _counter = 0;
    }

    public void Dispose() => Close();
}
