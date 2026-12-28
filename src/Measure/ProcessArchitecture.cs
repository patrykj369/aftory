// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Aftory.Measure;

/// <summary>
/// On Windows a process can only be read by a tool of its own bitness. An IIS application pool may be 32-bit on a 64-bit
/// server, so the operator is told which file to take instead of getting the debugging library's error.
/// </summary>
internal static class ProcessArchitecture
{
    private const uint QueryLimitedInformation = 0x1000;

    /// <summary>What to do when the bitness differs; null when it matches, is unknown, or does not matter.</summary>
    public static string? Mismatch(int processId)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitOperatingSystem || Is32Bit(processId) is not { } target)
        {
            return null;
        }

        return Advice(processId, target, Environment.Is64BitProcess);
    }

    internal static string? Advice(int processId, bool targetIs32Bit, bool toolIs64Bit) => (targetIs32Bit, toolIs64Bit) switch
    {
        (true, true) => $"Process {processId} is 32-bit; measure it with the 32-bit file, aftory-measure-x86.exe.",
        (false, false) => $"Process {processId} is 64-bit; measure it with the 64-bit file, aftory-measure.exe.",
        _ => null,
    };

    [SupportedOSPlatform("windows")]
    private static bool? Is32Bit(int processId)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, processId);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            return IsWow64Process(handle, out var wow64) ? wow64 : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWow64Process(nint process, [MarshalAs(UnmanagedType.Bool)] out bool wow64);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
