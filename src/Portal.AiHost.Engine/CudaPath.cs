using System.Diagnostics;

namespace Portal.AiHost.Engine;

/// <summary>Puts the shared CUDA runtime folder in front of a child's PATH, so cudart, cuBLAS and cuBLASLt are found once.</summary>
internal static class CudaPath
{
    public static void Apply(ProcessStartInfo psi, string? prepend)
    {
        if (string.IsNullOrEmpty(prepend))
        {
            return;
        }

        var current = psi.Environment.TryGetValue("PATH", out var p) ? p : null;
        psi.Environment["PATH"] = string.IsNullOrEmpty(current) ? prepend : prepend + Path.PathSeparator + current;
    }
}
