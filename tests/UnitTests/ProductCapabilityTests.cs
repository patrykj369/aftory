// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;

namespace Aftory.UnitTests;

/// <summary>
/// T-SEC-08 across the whole product (PSCP-050): no project under src can start a process, run a shell or script,
/// load code it was sent, or open a listener of its own. The API listens only through ASP.NET Core; the SDK, the
/// emitter and the measurement tool only send or write a file (their own tests check the assemblies they reference).
/// </summary>
public class ProductCapabilityTests
{
    private static readonly Regex Forbidden = new(
        @"Process\.Start\b|new\s+ProcessStartInfo|\bProcessStartInfo\s*\{|HttpListener|TcpListener|UdpClient|\.Listen\s*\(|Assembly\.Load(From|File)?\s*\(|AssemblyLoadContext|CSharpScript|System\.Management|PowerShell\.Create|Marshal\.GetDelegateForFunctionPointer",
        RegexOptions.Compiled);

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aftory.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void No_project_in_src_can_execute_a_command_or_open_its_own_listener()
    {
        var src = Path.Combine(Root(), "src");
        var files = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 150, $"Only {files.Count} source files found.");

        var hits = files.SelectMany(f => File.ReadLines(f).Select((line, i) => (f, line, i)))
            .Where(x => !x.line.TrimStart().StartsWith("//", StringComparison.Ordinal) && Forbidden.IsMatch(x.line))
            .Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();

        Assert.Empty(hits);
    }

    [Fact]
    public void The_pattern_finds_what_it_is_meant_to_find()
    {
        Assert.Matches(Forbidden, "System.Diagnostics.Process.Start(\"sh\")");
        Assert.Matches(Forbidden, "var l = new TcpListener(IPAddress.Any, 80);");
        Assert.Matches(Forbidden, "Assembly.Load(bytes)");
        Assert.DoesNotMatch(Forbidden, "var started = ProcessStart.Read(process);");
    }
}
