// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Text;

namespace Aftory.Connect;

internal sealed record ToolResult(int ExitCode, string Output, string Error)
{
    /// <summary>The end of what the tool said, where build tools put the reason.</summary>
    public string Tail(int lines = 25)
    {
        var all = (Output + "\n" + Error).Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        return string.Join('\n', all.TakeLast(lines).Select(l => "    " + l));
    }
}

/// <summary>Runs the developer's own dotnet, node and npm. Arguments go as a list, never through a shell line.</summary>
internal static class Tool
{
    public static async Task<ToolResult> RunAsync(string name, IEnumerable<string> arguments, string directory, CancellationToken ct)
    {
        using var process = new Process { StartInfo = Info(name, arguments, directory) };
        var output = new StringBuilder();
        var error = new StringBuilder();
        process.OutputDataReceived += (_, e) => Append(output, e.Data);
        process.ErrorDataReceived += (_, e) => Append(error, e.Data);
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }

        return new(process.ExitCode, output.ToString(), error.ToString());
    }

    public static ProcessStartInfo Info(string name, IEnumerable<string> arguments, string directory)
    {
        var info = new ProcessStartInfo(Find(name) ?? throw new ConnectException($"'{name}' was not found on this computer (PATH)."))
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in arguments)
        {
            info.ArgumentList.Add(a);
        }

        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        // A setup code given in the environment is ours; the developer's tools and application have no use for it.
        info.Environment.Remove(SetupCode.Variable);
        return info;
    }

    /// <summary>npm is npm.cmd on Windows, and a process is not started by a name without its extension there.</summary>
    public static string? Find(string name)
    {
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd"] : [""];
        // The absolute path of the first match on PATH; the current directory is never searched.
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(Path.IsPathFullyQualified)
            .SelectMany(d => extensions.Select(e => Path.Combine(d, name + e)))
            .FirstOrDefault(File.Exists);
    }

    public static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // It ended by itself in the meantime.
        }
    }

    private static void Append(StringBuilder to, string? line)
    {
        if (line is not null)
        {
            lock (to)
            {
                to.Append(line).Append('\n');
            }
        }
    }
}
