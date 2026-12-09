// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Auth;

/// <summary>The authenticated source of an integration request: set only by <see cref="SourceAccess"/>.</summary>
internal sealed class SourceContext
{
    public Source? Source { get; private set; }
    public SourceCredential? Credential { get; private set; }

    public void Set(Source source, SourceCredential credential)
    {
        Source = source;
        Credential = credential;
    }
}

/// <summary>
/// Integration endpoints authenticate a source by its bearer token (docs/06 §1, T-SEC-02). This is deliberately not an
/// ASP.NET authentication scheme: a source token never makes a request look like a signed-in user, so it cannot reach
/// any UI endpoint, and a browser session cannot reach integration endpoints. The tenant comes from the credential.
/// </summary>
internal static class SourceAccess
{
    public static TBuilder RequireSource<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new SourceAccessMetadata());
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var header = http.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..].Trim() : null;
            var result = await http.RequestServices.GetRequiredService<SourceAuthenticator>().AuthenticateAsync(token, http.RequestAborted);
            if (result.Failure is not null || result.Source is null || result.Credential is null)
            {
                http.Response.Headers.WWWAuthenticate = "Bearer";
                return TypedResults.Problem(statusCode: 401, title: "Unauthorized",
                    detail: "Send a valid source credential as a bearer token.");
            }

            http.RequestServices.GetRequiredService<TenantScope>().Enter(result.Source.TenantId);
            http.RequestServices.GetRequiredService<SourceContext>().Set(result.Source, result.Credential);
            http.RequestServices.GetRequiredService<AuditContext>().Set("integration", result.Source.Id.ToString(), http.TraceIdentifier);
            return await next(ctx);
        });
        return builder;
    }
}

/// <summary>Marks an endpoint reached with a source credential, so the route review (docs/47, PSCP-050) can list it.</summary>
public sealed record SourceAccessMetadata;
