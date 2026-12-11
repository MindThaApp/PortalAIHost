using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Portal.AiHost.Platform.Windows.Hardware;

/// <summary>One Vulkan memory heap reported by <c>VkPhysicalDeviceMemoryProperties</c> + <c>VK_EXT_memory_budget</c>.</summary>
public sealed record VulkanHeapInfo(int Index, long SizeBytes, bool IsDeviceLocal, long BudgetBytes, long UsageBytes)
{
    public long FreeBudgetBytes => BudgetBytes > 0 ? Math.Max(0, BudgetBytes - UsageBytes) : SizeBytes;
}

/// <summary>Per-heap Vulkan memory summary for one physical device.</summary>
public sealed record VulkanPhysicalDeviceMemory(
    string Name,
    uint VendorId,
    uint DeviceId,
    long? Luid,
    bool IsIntegrated,
    bool HasMemoryBudgetExtension,
    IReadOnlyList<VulkanHeapInfo> Heaps)
{
    public long DeviceLocalTotalBytes => Heaps.Where(h => h.IsDeviceLocal).Sum(h => h.SizeBytes);

    public long DeviceLocalFreeBytes => Heaps.Where(h => h.IsDeviceLocal).Sum(h => h.FreeBudgetBytes);

    public long SharedTotalBytes => Heaps.Where(h => !h.IsDeviceLocal).Sum(h => h.SizeBytes);

    public long SharedFreeBytes => Heaps.Where(h => !h.IsDeviceLocal).Sum(h => h.FreeBudgetBytes);
}

/// <summary>
/// Direct, read-only Vulkan per-heap memory probe via <c>vulkan-1.dll</c> (<c>VkPhysicalDeviceMemoryProperties2</c> +
/// <c>VK_EXT_memory_budget</c>). Distinguishes <c>VK_MEMORY_HEAP_DEVICE_LOCAL_BIT</c> heaps from host/shared heaps so
/// unified-memory APUs do not double-count or combine them into a single misleading figure.
/// </summary>
internal static unsafe class VulkanMemoryReader
{
    private const uint VkStructureTypeApplicationInfo = 0;
    private const uint VkStructureTypeInstanceCreateInfo = 1;
    private const uint VkStructureTypePhysicalDeviceProperties2 = 1000059001;
    private const uint VkStructureTypePhysicalDeviceMemoryProperties2 = 1000059006;
    private const uint VkStructureTypePhysicalDeviceIdProperties = 1000071004;
    private const uint VkStructureTypePhysicalDeviceMemoryBudgetPropertiesExt = 1000237000;

    private const uint VkMemoryHeapDeviceLocalBit = 0x00000001;
    private const uint VkPhysicalDeviceTypeIntegratedGpu = 1;
    private const uint VkPhysicalDeviceTypeCpu = 4;
    private const int VkMaxMemoryHeaps = 16;
    private const uint VkApiVersion10 = 1u << 22;
    private const uint VkApiVersion11 = (1u << 22) | (1u << 12);

    [StructLayout(LayoutKind.Sequential)]
    private struct VkApplicationInfo
    {
        public uint SType;
        public nint PNext;
        public byte* PApplicationName;
        public uint ApplicationVersion;
        public byte* PEngineName;
        public uint EngineVersion;
        public uint ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkInstanceCreateInfo
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public VkApplicationInfo* PApplicationInfo;
        public uint EnabledLayerCount;
        public byte** PpEnabledLayerNames;
        public uint EnabledExtensionCount;
        public byte** PpEnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkExtensionProperties
    {
        public fixed byte ExtensionName[256];
        public uint SpecVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkMemoryType
    {
        public uint PropertyFlags;
        public uint HeapIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkMemoryHeap
    {
        public ulong Size;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkPhysicalDeviceMemoryProperties
    {
        public uint MemoryTypeCount;
        public VkMemoryTypeArray32 MemoryTypes;
        public uint MemoryHeapCount;
        public VkMemoryHeapArray16 MemoryHeaps;
    }

    [InlineArray(32)]
    private struct VkMemoryTypeArray32
    {
        private VkMemoryType _element0;
    }

    [InlineArray(16)]
    private struct VkMemoryHeapArray16
    {
        private VkMemoryHeap _element0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkPhysicalDeviceMemoryProperties2
    {
        public uint SType;
        public nint PNext;
        public VkPhysicalDeviceMemoryProperties MemoryProperties;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkPhysicalDeviceMemoryBudgetPropertiesExt
    {
        public uint SType;
        public nint PNext;
        public fixed ulong HeapBudget[16];
        public fixed ulong HeapUsage[16];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkPhysicalDeviceIdProperties
    {
        public uint SType;
        public nint PNext;
        public fixed byte DeviceUuid[16];
        public fixed byte DriverUuid[16];
        public long DeviceLuid;
        public uint DeviceNodeMask;
        public uint DeviceLuidValid;
    }

    public static IReadOnlyList<VulkanPhysicalDeviceMemory> Probe()
    {
        if (!NativeLibrary.TryLoad("vulkan-1.dll", out var lib))
        {
            return [];
        }

        try
        {
            if (!NativeLibrary.TryGetExport(lib, "vkGetInstanceProcAddr", out var pGetInstProc) || pGetInstProc == 0)
            {
                return [];
            }

            var getInstProc = (delegate* unmanaged[Stdcall]<nint, byte*, nint>)pGetInstProc;
            var createInstance = (delegate* unmanaged[Stdcall]<VkInstanceCreateInfo*, nint, nint*, int>)GetProc(getInstProc, 0, "vkCreateInstance"u8);
            var enumInstExts = (delegate* unmanaged[Stdcall]<byte*, uint*, VkExtensionProperties*, int>)GetProc(getInstProc, 0, "vkEnumerateInstanceExtensionProperties"u8);
            var enumInstVer = (delegate* unmanaged[Stdcall]<uint*, int>)GetProc(getInstProc, 0, "vkEnumerateInstanceVersion"u8);
            if (createInstance == null)
            {
                return [];
            }

            uint apiVersion = VkApiVersion10;
            if (enumInstVer != null)
            {
                uint loaderVer = 0;
                if (enumInstVer(&loaderVer) == 0 && loaderVer >= VkApiVersion11)
                {
                    apiVersion = VkApiVersion11;
                }
            }

            var hasProps2Ext = enumInstExts != null && HasInstanceExtension(enumInstExts, "VK_KHR_get_physical_device_properties2"u8);
            var appName = "PortalAIHost\0"u8;
            var khrExt = "VK_KHR_get_physical_device_properties2\0"u8;

            nint instance = 0;
            fixed (byte* pAppName = appName)
            fixed (byte* pKhrExt = khrExt)
            {
                var appInfo = new VkApplicationInfo
                {
                    SType = VkStructureTypeApplicationInfo,
                    PApplicationName = pAppName,
                    ApplicationVersion = 1,
                    PEngineName = pAppName,
                    EngineVersion = 1,
                    ApiVersion = apiVersion,
                };

                byte* extPtr = pKhrExt;
                var createInfo = new VkInstanceCreateInfo
                {
                    SType = VkStructureTypeInstanceCreateInfo,
                    PApplicationInfo = &appInfo,
                    EnabledExtensionCount = hasProps2Ext ? 1u : 0u,
                    PpEnabledExtensionNames = hasProps2Ext ? &extPtr : null,
                };

                var rc = createInstance(&createInfo, 0, &instance);
                if (rc != 0 && hasProps2Ext)
                {
                    // Retry with no optional extensions and Vulkan 1.0 if loader rejected extension/version.
                    appInfo.ApiVersion = VkApiVersion10;
                    createInfo.EnabledExtensionCount = 0;
                    createInfo.PpEnabledExtensionNames = null;
                    rc = createInstance(&createInfo, 0, &instance);
                }

                if (rc != 0 || instance == 0)
                {
                    return [];
                }
            }

            var destroyInstance = (delegate* unmanaged[Stdcall]<nint, nint, void>)GetProc(getInstProc, instance, "vkDestroyInstance"u8);
            try
            {
                return QueryDevices(getInstProc, instance);
            }
            finally
            {
                if (destroyInstance != null)
                {
                    destroyInstance(instance, 0);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return [];
        }
        finally
        {
            NativeLibrary.Free(lib);
        }
    }

    private static IReadOnlyList<VulkanPhysicalDeviceMemory> QueryDevices(
        delegate* unmanaged[Stdcall]<nint, byte*, nint> getInstProc,
        nint instance)
    {
        var enumDevices = (delegate* unmanaged[Stdcall]<nint, uint*, nint*, int>)GetProc(getInstProc, instance, "vkEnumeratePhysicalDevices"u8);
        var getProps = (delegate* unmanaged[Stdcall]<nint, byte*, void>)GetProc(getInstProc, instance, "vkGetPhysicalDeviceProperties"u8);
        var getMemProps = (delegate* unmanaged[Stdcall]<nint, VkPhysicalDeviceMemoryProperties*, void>)GetProc(getInstProc, instance, "vkGetPhysicalDeviceMemoryProperties"u8);
        var enumDevExts = (delegate* unmanaged[Stdcall]<nint, byte*, uint*, VkExtensionProperties*, int>)GetProc(getInstProc, instance, "vkEnumerateDeviceExtensionProperties"u8);

        var getProps2 = (delegate* unmanaged[Stdcall]<nint, byte*, void>)GetProc(getInstProc, instance, "vkGetPhysicalDeviceProperties2"u8);
        if (getProps2 == null)
        {
            getProps2 = (delegate* unmanaged[Stdcall]<nint, byte*, void>)GetProc(getInstProc, instance, "vkGetPhysicalDeviceProperties2KHR"u8);
        }

        var getMemProps2 = (delegate* unmanaged[Stdcall]<nint, VkPhysicalDeviceMemoryProperties2*, void>)GetProc(getInstProc, instance, "vkGetPhysicalDeviceMemoryProperties2"u8);
        if (getMemProps2 == null)
        {
            getMemProps2 = (delegate* unmanaged[Stdcall]<nint, VkPhysicalDeviceMemoryProperties2*, void>)GetProc(getInstProc, instance, "vkGetPhysicalDeviceMemoryProperties2KHR"u8);
        }

        if (enumDevices == null || getProps == null || getMemProps == null)
        {
            return [];
        }

        uint count = 0;
        if (enumDevices(instance, &count, null) != 0 || count == 0)
        {
            return [];
        }

        var deviceCount = (int)Math.Min(count, 16u);
        var devices = stackalloc nint[deviceCount];
        uint fetched = (uint)deviceCount;
        var enumRc = enumDevices(instance, &fetched, devices);
        if (enumRc < 0 || fetched == 0)
        {
            return [];
        }

        var result = new List<VulkanPhysicalDeviceMemory>((int)fetched);
        var propsBuf = stackalloc byte[1024];
        var props2Buf = stackalloc byte[1040];

        for (var i = 0; i < (int)fetched; i++)
        {
            var dev = devices[i];
            if (dev == 0)
            {
                continue;
            }

            new Span<byte>(propsBuf, 1024).Clear();
            getProps(dev, propsBuf);

            var devApi = *(uint*)propsBuf;
            var vendorId = *(uint*)(propsBuf + 8);
            var deviceId = *(uint*)(propsBuf + 12);
            var deviceType = *(uint*)(propsBuf + 16);
            if (deviceType == VkPhysicalDeviceTypeCpu)
            {
                continue;
            }

            var name = ReadFixedUtf8(propsBuf + 20, 256);
            long? luid = null;

            if (getProps2 != null && devApi >= VkApiVersion11)
            {
                new Span<byte>(props2Buf, 1040).Clear();
                var idProps = new VkPhysicalDeviceIdProperties { SType = VkStructureTypePhysicalDeviceIdProperties };
                *(uint*)props2Buf = VkStructureTypePhysicalDeviceProperties2;
                *(nint*)(props2Buf + 8) = (nint)(&idProps);
                getProps2(dev, props2Buf);
                if (idProps.DeviceLuidValid != 0)
                {
                    luid = idProps.DeviceLuid;
                }
            }

            var hasBudgetExt = enumDevExts != null && HasDeviceExtension(enumDevExts, dev, "VK_EXT_memory_budget"u8);
            VkPhysicalDeviceMemoryProperties memProps;
            VkPhysicalDeviceMemoryBudgetPropertiesExt budgetProps = default;
            var usedBudgetExt = false;

            if (hasBudgetExt && getMemProps2 != null)
            {
                budgetProps.SType = VkStructureTypePhysicalDeviceMemoryBudgetPropertiesExt;
                var memProps2 = new VkPhysicalDeviceMemoryProperties2
                {
                    SType = VkStructureTypePhysicalDeviceMemoryProperties2,
                    PNext = (nint)(&budgetProps),
                };
                getMemProps2(dev, &memProps2);
                memProps = memProps2.MemoryProperties;
                usedBudgetExt = true;
            }
            else
            {
                getMemProps(dev, &memProps);
            }

            var heapCount = (int)Math.Min(memProps.MemoryHeapCount, (uint)VkMaxMemoryHeaps);
            var heaps = new List<VulkanHeapInfo>(heapCount);
            for (var h = 0; h < heapCount; h++)
            {
                var heap = memProps.MemoryHeaps[h];
                var size = ClampToInt64(heap.Size);
                var isDeviceLocal = (heap.Flags & VkMemoryHeapDeviceLocalBit) != 0;
                var budget = usedBudgetExt ? ClampToInt64(budgetProps.HeapBudget[h]) : 0L;
                var usage = usedBudgetExt ? ClampToInt64(budgetProps.HeapUsage[h]) : 0L;
                heaps.Add(new VulkanHeapInfo(h, size, isDeviceLocal, budget, usage));
            }

            result.Add(new VulkanPhysicalDeviceMemory(
                name,
                vendorId,
                deviceId,
                luid,
                deviceType == VkPhysicalDeviceTypeIntegratedGpu,
                usedBudgetExt,
                heaps));
        }

        return result;
    }

    private static bool HasInstanceExtension(
        delegate* unmanaged[Stdcall]<byte*, uint*, VkExtensionProperties*, int> enumInstExts,
        ReadOnlySpan<byte> target)
    {
        uint count = 0;
        if (enumInstExts(null, &count, null) != 0 || count == 0)
        {
            return false;
        }

        var exts = new VkExtensionProperties[count];
        fixed (VkExtensionProperties* pExts = exts)
        {
            if (enumInstExts(null, &count, pExts) < 0)
            {
                return false;
            }

            for (var i = 0; i < (int)count; i++)
            {
                if (MatchesNullTerminated(pExts[i].ExtensionName, 256, target))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasDeviceExtension(
        delegate* unmanaged[Stdcall]<nint, byte*, uint*, VkExtensionProperties*, int> enumDevExts,
        nint device,
        ReadOnlySpan<byte> target)
    {
        uint count = 0;
        if (enumDevExts(device, null, &count, null) != 0 || count == 0)
        {
            return false;
        }

        var exts = new VkExtensionProperties[count];
        fixed (VkExtensionProperties* pExts = exts)
        {
            if (enumDevExts(device, null, &count, pExts) < 0)
            {
                return false;
            }

            for (var i = 0; i < (int)count; i++)
            {
                if (MatchesNullTerminated(pExts[i].ExtensionName, 256, target))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static nint GetProc(
        delegate* unmanaged[Stdcall]<nint, byte*, nint> getInstProc,
        nint instance,
        ReadOnlySpan<byte> asciiName)
    {
        Span<byte> buf = stackalloc byte[asciiName.Length + 1];
        asciiName.CopyTo(buf);
        buf[asciiName.Length] = 0;
        fixed (byte* p = buf)
        {
            return getInstProc(instance, p);
        }
    }

    private static bool MatchesNullTerminated(byte* ptr, int maxLen, ReadOnlySpan<byte> target)
    {
        var len = 0;
        while (len < maxLen && ptr[len] != 0)
        {
            len++;
        }

        return new ReadOnlySpan<byte>(ptr, len).SequenceEqual(target);
    }

    private static string ReadFixedUtf8(byte* ptr, int maxLen)
    {
        var len = 0;
        while (len < maxLen && ptr[len] != 0)
        {
            len++;
        }

        return Encoding.UTF8.GetString(ptr, len).Trim();
    }

    private static long ClampToInt64(ulong v) => v >= long.MaxValue ? long.MaxValue : (long)v;
}
