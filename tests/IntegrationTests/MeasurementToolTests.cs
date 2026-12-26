// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Aftory.Domain.Identity;

namespace Aftory.IntegrationTests;

/// <summary>PSCP-164: the measuring tool that comes with the build is listed with its hash and downloads as it is.</summary>
public sealed class MeasurementToolTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime, IDisposable
{
    private sealed record Tool(string Platform, string FileName, long Size, string Sha256);
    private sealed record ToolList(Tool[] Items);

    private const string Path = "/api/v1/measurement-tools";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        if (Directory.Exists(factory.ToolPath))
        {
            Directory.Delete(factory.ToolPath, recursive: true);
        }
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<HttpClient> ViewerAsync(PostgresApiFactory app)
    {
        var admin = await app.UserAsync("admin");
        var viewer = await app.UserAsync("viewer");
        await app.AddMemberAsync(await app.TenantAsync(admin), viewer, Role.Viewer);
        return await app.SessionAsync(viewer);
    }

    [Fact]
    public async Task A_signed_in_person_downloads_the_file_the_list_names()
    {
        Directory.CreateDirectory(factory.ToolPath);
        var content = RandomNumberGenerator.GetBytes(3000);
        await File.WriteAllBytesAsync(System.IO.Path.Combine(factory.ToolPath, "aftory-measure-x86.exe"), content);
        await File.WriteAllTextAsync(System.IO.Path.Combine(factory.ToolPath, "other.txt"), "not a tool");
        var client = await ViewerAsync(factory);

        // Only the files that are there, and only the tool.
        var tool = Assert.Single((await client.GetFromJsonAsync<ToolList>(U(Path)))!.Items);
        Assert.Equal(new Tool("win-x86", "aftory-measure-x86.exe", content.Length, Convert.ToHexStringLower(SHA256.HashData(content))), tool);

        var file = await client.GetAsync(U($"{Path}/win-x86"));
        Assert.Equal((HttpStatusCode.OK, "application/octet-stream"), (file.StatusCode, file.Content.Headers.ContentType?.MediaType));
        Assert.Equal("aftory-measure-x86.exe", file.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(content, await file.Content.ReadAsByteArrayAsync());

        foreach (var platform in new[] { "win-x64", "linux-x64", "other.txt", "..%2Fother.txt", "%2Fetc%2Fpasswd" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(U($"{Path}/{platform}"))).StatusCode);
        }
    }

    [Fact]
    public async Task Without_a_session_there_is_no_list_and_no_file()
    {
        var anonymous = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(U(Path))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(U($"{Path}/win-x64"))).StatusCode);
    }
}
