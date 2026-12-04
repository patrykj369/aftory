// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;

namespace Aftory.Observation;

/// <summary>When a process started, the same value on every read (processStartedAt, docs/06 §4).</summary>
public static class ProcessStart
{
    public static DateTimeOffset Of(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (OperatingSystem.IsLinux() && LinuxStartTime(processId) is { } exact)
            {
                return exact;
            }

            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (ArgumentException)
        {
            throw new MeasurementException($"No process with id {processId} is running.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            throw new MeasurementException($"Process {processId}: its start time cannot be read ({ex.Message}). Run as a user allowed to inspect it.", ex);
        }
    }

    /// <summary>
    /// On Linux Process.StartTime adds the start ticks to a boot time it recomputes from the clock on every call, so two
    /// reads of the same process differ by milliseconds. The kernel's own boot time (btime) and start ticks are fixed,
    /// which keeps processStartedAt identical across measurements of one process and makes the restart check exact. The
    /// price is the boot time's resolution: up to one second early, exactly what ps shows.
    /// </summary>
    private static DateTimeOffset? LinuxStartTime(int processId)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{processId}/stat");
            // Fields after the command name, which may contain spaces and is closed by the last ')': state is field 3, starttime 22.
            var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
            var ticks = long.Parse(fields[19], System.Globalization.CultureInfo.InvariantCulture);
            var btime = File.ReadLines("/proc/stat").First(l => l.StartsWith("btime ", StringComparison.Ordinal))[6..];
            // USER_HZ is 100 on every architecture .NET runs on.
            return DateTimeOffset.FromUnixTimeSeconds(long.Parse(btime, System.Globalization.CultureInfo.InvariantCulture)).AddTicks(ticks * (TimeSpan.TicksPerSecond / 100));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException or InvalidOperationException
            or OverflowException)
        {
            return null;
        }
    }
}
