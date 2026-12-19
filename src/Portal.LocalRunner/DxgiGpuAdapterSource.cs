using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Portal.Gpu;

/// <summary>
/// Lists graphics adapters through DXGI using hand-written COM vtable calls (no reflection, no extra packages).
/// Returns an empty list on non-Windows systems and on any failure; it never throws.
/// </summary>
public sealed partial class DxgiGpuAdapterSource : IGpuAdapterSource
{
    public IReadOnlyList<GpuAdapter> GetAdapters()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            return EnumerateWindows();
        }
        catch (Exception)
        {
            return [];
        }
    }

    [SupportedOSPlatform("windows")]
    private static unsafe List<GpuAdapter> EnumerateWindows()
    {
        var result = new List<GpuAdapter>();
        void* factory = null;
        try
        {
            var iid = IidFactory1;
            if (CreateDXGIFactory1(&iid, &factory) < 0 || factory == null)
            {
                return result;
            }

            // IDXGIFactory1 vtable: 0-2 IUnknown, 3-6 IDXGIObject, 7 EnumAdapters, 8 MakeWindowAssociation,
            // 9 GetWindowAssociation, 10 CreateSwapChain, 11 CreateSoftwareAdapter, 12 EnumAdapters1.
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<void*, uint, void**, int>)VTable(factory)[12];
            for (uint i = 0; i < 64; i++)
            {
                void* adapter = null;
                if (enumAdapters1(factory, i, &adapter) < 0 || adapter == null)
                {
                    break; // DXGI_ERROR_NOT_FOUND ends the list.
                }

                try
                {
                    // IDXGIAdapter1 vtable: 0-2 IUnknown, 3-6 IDXGIObject, 7 EnumOutputs, 8 GetDesc,
                    // 9 CheckInterfaceSupport, 10 GetDesc1.
                    var getDesc1 = (delegate* unmanaged[Stdcall]<void*, DxgiAdapterDesc1*, int>)VTable(adapter)[10];
                    DxgiAdapterDesc1 desc = default;
                    if (getDesc1(adapter, &desc) >= 0)
                    {
                        var name = new string(desc.Description).TrimEnd('\0');
                        var vram = desc.DedicatedVideoMemory > long.MaxValue ? long.MaxValue : (long)desc.DedicatedVideoMemory;
                        var gpu = GpuAdapterClassifier.Create((int)desc.VendorId, name, vram);
                        if ((desc.Flags & DxgiAdapterFlagSoftware) != 0 && !gpu.IsSoftware)
                        {
                            gpu = gpu with { IsSoftware = true, IsIntegrated = false };
                        }

                        result.Add(gpu);
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        finally
        {
            Release(factory);
        }

        return result;
    }

    private const uint DxgiAdapterFlagSoftware = 2;

    // IID_IDXGIFactory1 {770aae78-f26f-4dba-a829-253c83d1b387}
    private static readonly Guid IidFactory1 = new(0x770aae78, 0xf26f, 0x4dba, 0xa8, 0x29, 0x25, 0x3c, 0x83, 0xd1, 0xb3, 0x87);

    private static unsafe void** VTable(void* comObject) => *(void***)comObject;

    private static unsafe void Release(void* comObject)
    {
        if (comObject != null)
        {
            ((delegate* unmanaged[Stdcall]<void*, uint>)VTable(comObject)[2])(comObject);
        }
    }

    [LibraryImport("dxgi.dll")]
    [SupportedOSPlatform("windows")]
    private static unsafe partial int CreateDXGIFactory1(Guid* riid, void** factory);

    /// <summary>DXGI_ADAPTER_DESC1 (x64 layout: the size fields are pointer sized).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DxgiAdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }
}
