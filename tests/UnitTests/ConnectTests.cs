// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Connect;
using Aftory.Infrastructure.Products;

namespace Aftory.UnitTests;

/// <summary>PSCP-165, T-CON-01: what aftory-connect reads and changes, without building anything (docs/107).</summary>
public sealed class ConnectTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aftory-connect-unit-");

    public void Dispose() => _dir.Delete(recursive: true);

    private string Write(string name, string content) => Write(name, Encoding.UTF8.GetBytes(content));

    private string Write(string name, byte[] content)
    {
        var path = Path.Combine(_dir.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static string Code(string url = "https://aftory.example", string? without = null)
    {
        var json = new JsonObject
        {
            ["url"] = url,
            ["product"] = "shop",
            ["installation"] = "own-test-shop",
            ["node"] = "my-computer",
            ["build"] = "aft_src_build",
            ["runtime"] = "aft_src_runtime",
            ["lang"] = "pl",
        };
        if (without is not null)
        {
            json.Remove(without);
        }

        return SetupCode.Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(json.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    // ---------------------------------------------------------------- setup code

    [Theory]
    [InlineData("https://aftory.example")]
    [InlineData("http://localhost:8090")]
    [InlineData("http://127.0.0.1:5000")]
    [InlineData("http://[::1]:5000")]
    public void A_setup_code_is_read_also_with_line_breaks_from_the_clipboard(string url)
    {
        var text = Code(url);
        Assert.True(SetupCode.TryRead($" {text[..30]}\r\n{text[30..]}\n", out var code));
        Assert.Equal((new Uri(url), "shop", "own-test-shop", "my-computer", "aft_src_build", "aft_src_runtime", true),
            (code!.Address, code.Product, code.Installation, code.Node, code.BuildToken, code.RuntimeToken, code.Polish));
        Assert.DoesNotContain("aft_src", code.ToString(), StringComparison.Ordinal);
    }

    public static TheoryData<string?> BadCodes => new()
    {
        null, "", "aft_src_build", SetupCode.Prefix, SetupCode.Prefix + "%%%", SetupCode.Prefix + "e30", SetupCode.Prefix + "W10", SetupCode.Prefix + "bm8",
        Code(without: "runtime"), Code(without: "url"), Code("not an address"), Code("/relative"),
        // Tokens never travel unencrypted, nor to an address dressed up as another one.
        Code("http://aftory.example"), Code("http://localhost.example.com"), Code("ftp://localhost"), Code("https://aftory.example@evil.example"),
    };

    [Theory]
    [MemberData(nameof(BadCodes))]
    public void A_bad_code_is_refused(string? text)
    {
        Assert.False(SetupCode.TryRead(text, out var code));
        Assert.Null(code);
    }

    // ---------------------------------------------------------------- files

    [Fact]
    public void An_edited_file_keeps_its_byte_order_mark_and_line_ends()
    {
        var path = Write("Program.cs", [.. Encoding.UTF8.Preamble, .. "first\r\n  second ż\r\n"u8]);
        var file = new TextFile(path);
        var change = file.Insert(file.NextLine(0), ["new"]);
        Assert.Equal([.. Encoding.UTF8.Preamble, .. "first\r\nnew\r\n  second ż\r\n"u8], change.Content!);
        Assert.Equal("  ", file.Indent(file.Text.IndexOf("second", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_file_without_a_last_line_end_and_one_in_another_encoding()
    {
        var file = new TextFile(Write("a.js", "last"));
        Assert.Equal("last\nnew\n"u8.ToArray(), file.Insert(file.NextLine(0), ["new"]).Content!);
        Assert.Throws<ConnectException>(() => new TextFile(Write("b.js", [0x22, 0xB3, 0x22])));
    }

    [Fact]
    public void Changes_are_taken_back_to_the_byte()
    {
        var edited = Write("kept.txt", "before\r\n");
        var added = Path.Combine(_dir.FullName, "aftory", "added.txt");
        var changes = new ChangeSet(_dir.FullName, [new(edited, "after"u8.ToArray(), []), new(added, "new"u8.ToArray(), [])]);
        changes.Apply();
        Assert.Equal(("after", "new"), (File.ReadAllText(edited), File.ReadAllText(added)));
        changes.TakeBack();
        Assert.Equal("before\r\n", File.ReadAllText(edited));
        Assert.False(Directory.Exists(Path.Combine(_dir.FullName, "aftory")));
    }

    // ---------------------------------------------------------------- .NET

    [Theory]
    [InlineData("var builder = WebApplication.CreateBuilder(args);\nvar app = builder.Build();\n", "var builder = WebApplication.CreateBuilder(args);\n", "builder", "")]
    [InlineData("class P {\n    static void Main() {\n        HostApplicationBuilder b = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings\n        {\n            Args = [\"a)\"],\n        });\n        b.Build().Run();\n    }\n}\n",
        "        });\n", "b", "        ")]
    [InlineData("// var old = WebApplication.CreateBuilder(args);\nvar web = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();\nweb.Build().Run();\n",
        "WebApplication.CreateSlimBuilder();\n", "web", "")]
    public void The_line_goes_right_after_the_builder(string source, string after, string builder, string indent)
    {
        Write("Program.cs", source);
        var text = Encoding.UTF8.GetString(DotNetProject.FindCall(_dir.FullName)!.Content!);
        Assert.Contains($"{after}{indent}// Aftory:", text, StringComparison.Ordinal);
        Assert.Contains($"\n{indent}Aftory.Collector.CollectorServiceCollectionExtensions.AddAftoryCollector({builder}.Services, {builder}.Configuration", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var app = WebApplication.CreateBuilder(args).Build();\n")]
    [InlineData("Host.CreateDefaultBuilder(args).Build().Run();\n")]
    [InlineData("var builder = new Thing();\n")]
    public void Without_a_builder_in_a_variable_there_is_no_line_to_add(string source)
    {
        Write("Program.cs", source);
        Assert.Null(DotNetProject.FindCall(_dir.FullName));
    }

    [Fact]
    public async Task The_sbom_made_from_the_build_is_valid_and_names_packages_not_the_application()
    {
        const string deps = """
            {"runtimeTarget":{"name":".NETCoreApp,Version=v10.0"},
             "targets":{".NETCoreApp,Version=v10.0":{
               "Shop/2.0.0":{"dependencies":{"Humanizer.Core":"2.14.1","Shop.Core":"2.0.0"}},
               "Humanizer.Core/2.14.1":{},
               "Shop.Core/2.0.0":{"dependencies":{"Humanizer.Core":"2.14.1"}}}},
             "libraries":{"Shop/2.0.0":{"type":"project"},"Humanizer.Core/2.14.1":{"type":"package"},"Shop.Core/2.0.0":{"type":"project"},
               "Microsoft.Extra/1.0.0":{"type":"reference"}}}
            """;
        var sbom = await new CycloneDxValidator().AnalyzeAsync(Encoding.UTF8.GetBytes(DotNetProject.Sbom(deps, "Shop", "2.0.0")), CancellationToken.None);
        Assert.True(sbom.Valid, string.Join("; ", sbom.Issues));
        Assert.Equal(("Shop", "1.6"), (sbom.SubjectName, sbom.SpecVersion));
        Assert.Equal([("Humanizer.Core", "pkg:nuget/Humanizer.Core@2.14.1"), ("Shop.Core", null)], sbom.Components.Select(c => (c.Name, c.Purl)).OrderBy(c => c.Name));
    }

    // ---------------------------------------------------------------- Node.js

    private async Task<string> PlannedAsync(string packageJson, string file)
    {
        Write("package-lock.json", """{"lockfileVersion":3,"packages":{}}""");
        var project = NodeProject.Read(Write("package.json", packageJson));
        Assert.NotNull(project);
        var plan = await project.PlanAsync(CancellationToken.None);
        return Encoding.UTF8.GetString(plan.Single(c => Path.GetFullPath(c.Path) == Path.GetFullPath(file, _dir.FullName)).Content!);
    }

    [Fact]
    public async Task A_commonjs_file_keeps_its_first_lines_first()
    {
        Write("server.js", "#!/usr/bin/env node\n/* licence\n   text */\n'use strict';\nconst http = require('http');\n");
        var text = await PlannedAsync("""{"name":"shop","version":"1.0.0","scripts":{"start":"node server.js"}}""", "server.js");
        Assert.StartsWith("#!/usr/bin/env node\n/* licence\n   text */\n'use strict';\nconst { start: startAftory } = require('aftory-collector');\n", text, StringComparison.Ordinal);
        Assert.EndsWith("const http = require('http');\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_built_file_leads_to_the_typescript_it_comes_from()
    {
        Write("src/main.ts", "console.log(1);\n");
        var text = await PlannedAsync("""{"name":"shop","version":"1.0.0","type":"module","scripts":{"build":"tsc","start":"node dist/main.js"}}""", "src/main.ts");
        Assert.StartsWith("import { start as startAftory } from 'aftory-collector';", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"name":"library","main":"index.js"}""")]
    [InlineData("""{"name":"site","scripts":{"start":"vite"}}""")]
    [InlineData("[]")]
    [InlineData("{ broken")]
    public void A_package_that_starts_nothing_is_not_an_application(string packageJson)
    {
        Write("index.js", "");
        Assert.Null(NodeProject.Read(Write("package.json", packageJson)));
    }

    [Fact]
    public void The_packed_collector_is_the_same_every_time() => Assert.Equal(NodeProject.Pack(), NodeProject.Pack());

    // ---------------------------------------------------------------- Dockerfile (PSCP-170)

    [Theory]
    [InlineData("Shop.csproj", "FROM sdk AS build\nWORKDIR /src\nCOPY Shop.csproj .\nRUN dotnet restore\nCOPY . .\n", 3, "COPY aftory/ ./aftory/")]
    [InlineData("Shop.csproj", "FROM sdk\r\nCOPY [\"src/Shop/Shop.csproj\", \"src/Shop/\"]\r\nRUN dotnet restore \"src/Shop/Shop.csproj\"\r\n", 2, "COPY src/Shop/aftory/ src/Shop/aftory/")]
    [InlineData("Shop.csproj", "FROM sdk\nCOPY src/Shop/Shop.csproj src/Shop/Shop.csproj\nRUN dotnet restore src/Shop\n", 2, "COPY src/Shop/aftory/ src/Shop/aftory/")]
    [InlineData("package.json", "FROM node\nCOPY --chown=node package*.json ./\nRUN npm ci\nCOPY . .\n", 2, "COPY aftory/ ./aftory/")]
    public void An_image_that_restores_too_early_is_told_its_missing_line(string project, string dockerfile, int after, string line)
    {
        var file = Write("deploy/Dockerfile", dockerfile);
        var missing = Assert.Single(Dockerfiles.Missing(_dir.FullName, Path.Combine(_dir.FullName, project)));
        Assert.Equal((Path.GetFullPath(file), after, line), (Path.GetFullPath(missing.File), missing.After, missing.Line));
    }

    [Theory]
    [InlineData("FROM sdk\nCOPY . .\nRUN dotnet publish\n")]
    [InlineData("FROM sdk\nCOPY Shop.csproj .\nCOPY aftory/ ./aftory/\nRUN dotnet restore\nCOPY . .\n")]
    [InlineData("FROM sdk\nCOPY Other.csproj .\nRUN dotnet restore\n")]
    [InlineData("FROM aspnet\nCOPY --from=build /out .\n")]
    public void An_image_that_has_the_packages_in_time_is_left_in_peace(string dockerfile)
    {
        Write("Dockerfile", dockerfile);
        Assert.Empty(Dockerfiles.Missing(_dir.FullName, Path.Combine(_dir.FullName, "Shop.csproj")));
    }

    [Fact]
    public async Task A_directory_of_another_account_is_passed_over()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            // Needs an account that Linux can refuse: root may read everything.
            return;
        }

        Write("package.json", """{ "name": "shop", "main": "index.js", "scripts": { "start": "node index.js" } }""");
        Write("Dockerfile", "FROM node\nCOPY package*.json ./\nRUN npm ci\n");
        Write("index.js", "");
        Write("data/PG_VERSION", "17");
        var data = Path.Combine(_dir.FullName, "data");
        File.SetUnixFileMode(data, UnixFileMode.None);
        try
        {
            Assert.Single(await Projects.FindAsync(_dir.FullName, [], CancellationToken.None));
            Assert.Single(Dockerfiles.Missing(_dir.FullName, Path.Combine(_dir.FullName, "package.json")));
        }
        finally
        {
            File.SetUnixFileMode(data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // ---------------------------------------------------------------- release and languages

    [Fact]
    public void The_identifier_of_a_release_follows_its_content()
    {
        static JsonObject File(string name, char digest) => new() { ["name"] = name, ["algorithm"] = "sha256", ["digest"] = new string(digest, 64) };
        static string Id(string version, params JsonObject[] files) => Release.Of(version, new Built("", new JsonArray([.. files]), "sha256", null, null)).Id;

        Assert.Equal(Id("1.0.0", File("a.dll", 'a'), File("b.dll", 'b')), Id("1.0.0", File("b.dll", 'b'), File("a.dll", 'a')));
        Assert.NotEqual(Id("1.0.0", File("a.dll", 'a')), Id("1.0.0", File("a.dll", 'c')));
        Assert.Matches("^1\\.0\\.0-beta-x-[0-9a-f]{8}$", Id("1.0.0-beta+x", File("a.dll", 'a')));
        Assert.Matches("^0\\.0\\.0-[0-9a-f]{8}$", Id("+", File("a.dll", 'a')));
    }

    [Theory]
    [InlineData("pom.xml", "Java")]
    [InlineData("go.mod", "Go")]
    [InlineData("readme.md", null)]
    public void Another_language_is_named(string file, string? language)
    {
        Write(file, "");
        Assert.Equal(language, Projects.OtherLanguage(_dir.FullName));
    }
}
