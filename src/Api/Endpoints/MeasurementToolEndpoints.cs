// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Security.Cryptography;
using Aftory.Api.Http;

namespace Aftory.Api.Endpoints;

/// <summary>
/// The measuring tool an operator copies to a customer's server (PSCP-164, docs/39): the aftory-measure files that come
/// with this build. They hold no address, token or identifier, so they are the same for everybody; any signed-in person may
/// download them. Nothing here reaches a server: the person carries the file and runs it.
/// </summary>
internal static class MeasurementToolEndpoints
{
    public sealed record MeasurementToolDto(string Platform, string FileName, long Size, string Sha256);

    public sealed record MeasurementToolsDto(IReadOnlyList<MeasurementToolDto> Items);

    private static readonly (string Platform, string FileName)[] Tools =
        [("win-x64", "aftory-measure.exe"), ("win-x86", "aftory-measure-x86.exe"), ("linux-x64", "aftory-measure")];

    /// <summary>The files never change while the application runs, so each is hashed once.</summary>
    private static readonly ConcurrentDictionary<string, string> Hashes = new(StringComparer.Ordinal);

    public static IEndpointRouteBuilder MapMeasurementToolEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/measurement-tools", async (IConfiguration configuration, CancellationToken ct) =>
            {
                var items = new List<MeasurementToolDto>();
                foreach (var (platform, name) in Tools)
                {
                    var file = new FileInfo(Path.Combine(Folder(configuration), name));
                    if (file.Exists)
                    {
                        items.Add(new(platform, name, file.Length, await HashAsync(file.FullName, ct)));
                    }
                }

                return TypedResults.Ok(new MeasurementToolsDto(items));
            })
            .WithName("ListMeasurementTools").WithTags("Evidence sources").RequireAuthorization();

        app.MapGet("/api/v1/measurement-tools/{platform}", IResult (string platform, IConfiguration configuration) =>
            {
                // The name comes from the list above, never from the address.
                var name = Tools.FirstOrDefault(t => t.Platform == platform).FileName;
                var file = name is null ? null : Path.GetFullPath(Path.Combine(Folder(configuration), name));
                return file is null || !File.Exists(file) ? Problems.NotFound() : TypedResults.PhysicalFile(file, "application/octet-stream", name);
            })
            .WithName("DownloadMeasurementTool").WithTags("Evidence sources").RequireAuthorization();

        return app;
    }

    /// <summary>Filled by the container image; a build from source has no files and the list is empty.</summary>
    private static string Folder(IConfiguration configuration) =>
        configuration["MeasurementTools:Directory"] is { Length: > 0 } folder ? folder : Path.Combine(AppContext.BaseDirectory, "tools");

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        if (Hashes.TryGetValue(path, out var known))
        {
            return known;
        }

        await using var stream = File.OpenRead(path);
        return Hashes[path] = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
    }
}
