using System;
using System.Collections.Generic;

namespace Portal.Gpu;

/// <summary>Graphics card maker, as far as the runners care.</summary>
public enum GpuVendor
{
    Other,
    Nvidia,
    Amd,
    Intel,
}

/// <summary>One graphics adapter as the PC reports it.</summary>
public sealed record GpuAdapter(
    GpuVendor Vendor,
    string Name,
    long DedicatedVramBytes,
    bool IsIntegrated,
    bool IsSoftware);

/// <summary>Where the adapter list comes from. Tests supply a fake list; the apps wrap their hardware probe.</summary>
public interface IGpuAdapterSource
{
    IReadOnlyList<GpuAdapter> GetAdapters();
}

/// <summary>Maps PCI vendor ids and adapter names to a vendor and flags software adapters.</summary>
public static class GpuAdapterClassifier
{
    public const int VendorIdNvidia = 0x10DE;
    public const int VendorIdAmd = 0x1002;
    public const int VendorIdAmdApu = 0x1022;
    public const int VendorIdIntel = 0x8086;
    public const int VendorIdMicrosoft = 0x1414;

    private const long OneGib = 1024L * 1024 * 1024;

    /// <summary>Cards with less dedicated memory than this (and not NVIDIA) are treated as integrated when the name gives no hint.</summary>
    public const long IntegratedBelowBytes = OneGib;

    private static readonly string[] SoftwareNames =
    [
        "Microsoft Basic Render",
        "Basic Render Driver",
        "Microsoft Basic Display",
        "WARP",
        "SwiftShader",
        "llvmpipe",
        "Software Adapter",
    ];

    public static GpuVendor Classify(int vendorId, string? name)
    {
        switch (vendorId)
        {
            case VendorIdNvidia:
                return GpuVendor.Nvidia;
            case VendorIdAmd:
            case VendorIdAmdApu:
                return GpuVendor.Amd;
            case VendorIdIntel:
                return GpuVendor.Intel;
        }

        if (Has(name, "NVIDIA") || Has(name, "GeForce"))
        {
            return GpuVendor.Nvidia;
        }

        if (Has(name, "AMD") || Has(name, "Radeon"))
        {
            return GpuVendor.Amd;
        }

        if (Has(name, "Intel") || Has(name, "UHD Graphics") || Has(name, "Iris Xe"))
        {
            return GpuVendor.Intel;
        }

        return GpuVendor.Other;
    }

    public static bool IsSoftware(int vendorId, string? name)
    {
        if (vendorId == VendorIdMicrosoft)
        {
            return true;
        }

        foreach (var marker in SoftwareNames)
        {
            if (Has(name, marker))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Best guess when the probe does not say. Intel graphics are integrated unless the name says Arc; the AMD names without a model
    /// number ("Radeon(TM) Graphics") are integrated; any other non-NVIDIA adapter with under 1 GiB of dedicated memory is integrated.
    /// </summary>
    public static bool GuessIntegrated(GpuVendor vendor, string? name, long dedicatedVramBytes)
    {
        switch (vendor)
        {
            case GpuVendor.Nvidia:
                return false;
            case GpuVendor.Intel:
                return !Has(name, "Arc");
            case GpuVendor.Amd:
                if (Has(name, "Radeon(TM) Graphics") || Has(name, "Radeon Graphics"))
                {
                    return true;
                }

                break;
        }

        return dedicatedVramBytes < IntegratedBelowBytes;
    }

    /// <summary>Builds an adapter from raw probe values. <paramref name="isIntegrated"/> overrides the guess when the probe knows.</summary>
    public static GpuAdapter Create(int vendorId, string name, long dedicatedVramBytes, bool? isIntegrated = null)
    {
        var vendor = Classify(vendorId, name);
        var software = IsSoftware(vendorId, name);
        var integrated = !software && (isIntegrated ?? GuessIntegrated(vendor, name, dedicatedVramBytes));
        return new GpuAdapter(vendor, name, Math.Max(0, dedicatedVramBytes), integrated, software);
    }

    private static bool Has(string? text, string part) =>
        text != null && text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
