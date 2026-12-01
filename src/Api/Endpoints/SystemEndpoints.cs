// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Reflection;

namespace Aftory.Api.Endpoints;

internal static class SystemEndpoints
{
    public sealed record SystemInfo(string Product, string Version, string ApiVersion);

    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        var version = typeof(SystemEndpoints).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

        // Public, tenant-free metadata only. Tenant data requires authentication (PSCP-005).
        app.MapGet("/api/v1/system/info", () => TypedResults.Ok(new SystemInfo("Aftory", version, "v1")))
            .WithName("GetSystemInfo")
            .WithTags("System");

        return app;
    }
}
