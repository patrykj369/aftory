// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;

namespace Aftory.UnitTests;

/// <summary>
/// T-SEC-08 across the whole product (PSCP-050): no project under src can start a process, run a shell or script,
/// load code it was sent, or open a listener of its own. The API listens only through ASP.NET Core; the SDK, the
/// emitter and the measurement tool only send or write a file (their own tests check the assemblies they reference).
/// One program is an exception by its purpose (ADR-042): aftory-connect, which a developer runs on their own computer, builds
/// and starts the developer's own project. The tests below keep the exception to that program and to dotnet, node and npm.
/// </summary>
public class ProductCapabilityTests
{
    private static readonly Regex Forbidden = new(
        @"Process\.Start\b|new\s+Process\b|new\s+ProcessStartInfo|\bProcessStartInfo\s*\{|HttpListener|TcpListener|UdpClient|\.Listen\s*\(|Assembly\.Load(From|File)?\s*\(|AssemblyLoadContext|CSharpScript|System\.Management|PowerShell\.Create|Marshal\.GetDelegateForFunctionPointer",
        RegexOptions.Compiled);

    /// <summary>The only thing aftory-connect may do that nothing else may; it still opens no listener and loads no code.</summary>
    private static readonly Regex StartsProcess = new(@"new\s+Process(StartInfo)?\b", RegexOptions.Compiled);

    private static bool Connects(string src, string file) => file.StartsWith(Path.Combine(src, "Connect") + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aftory.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static List<string> SourceFiles(string src) => Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        .ToList();

    [Fact]
    public void No_project_in_src_can_execute_a_command_or_open_its_own_listener()
    {
        var src = Path.Combine(Root(), "src");
        var files = SourceFiles(src);
        Assert.True(files.Count > 150, $"Only {files.Count} source files found.");

        var hits = files.SelectMany(f => File.ReadLines(f).Select((line, i) => (f, line, i)))
            .Where(x => !x.line.TrimStart().StartsWith("//", StringComparison.Ordinal) && Forbidden.IsMatch(x.line))
            .Where(x => !(Connects(src, x.f) && StartsProcess.IsMatch(x.line)))
            .Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();

        Assert.Empty(hits);
    }

    /// <summary>ADR-042: what aftory-connect starts is named in its code, so neither Aftory nor a setup code can choose it.</summary>
    [Fact]
    public void Aftory_connect_starts_only_the_tools_of_the_developer()
    {
        var src = Path.Combine(Root(), "src");
        var code = SourceFiles(Path.Combine(src, "Connect")).Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f))).ToList();

        Assert.Equal("Tool.cs", Assert.Single(code, c => Regex.IsMatch(c.Text, @"new\s+ProcessStartInfo")).Name);
        var started = code.Where(c => c.Name != "Tool.cs").SelectMany(c => Regex.Matches(c.Text, @"Tool\.(?:Info|RunAsync)\(([^,]+),").Select(m => m.Groups[1].Value)).Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(["\"dotnet\"", "\"node\"", "\"npm\""], started);
    }

    [Fact]
    public void Nothing_that_runs_at_a_customer_or_on_the_server_contains_aftory_connect() =>
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Combine(Root(), "src"), "*.csproj", SearchOption.AllDirectories),
            f => File.ReadAllText(f).Contains("Aftory.Connect.csproj", StringComparison.Ordinal));

    [Fact]
    public void The_pattern_finds_what_it_is_meant_to_find()
    {
        Assert.Matches(Forbidden, "System.Diagnostics.Process.Start(\"sh\")");
        Assert.Matches(Forbidden, "using var p = new Process { StartInfo = info };");
        Assert.Matches(Forbidden, "var l = new TcpListener(IPAddress.Any, 80);");
        Assert.Matches(Forbidden, "Assembly.Load(bytes)");
        Assert.DoesNotMatch(Forbidden, "var started = ProcessStart.Read(process);");
    }
}
