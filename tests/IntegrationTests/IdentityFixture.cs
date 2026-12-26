// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net.Http.Json;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>Helpers that build tenants and members through the real identity service.</summary>
internal static class IdentityFixture
{
    public const string Issuer = "https://idp.test/realms/aftory";

    public static async Task<Guid> UserAsync(this PostgresApiFactory factory, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
        return (await identity.SignInAsync(Issuer, $"sub-{name}-{Guid.NewGuid():N}", $"{name}@example.test", name, CancellationToken.None)).Id;
    }

    /// <summary>Creates a tenant whose first administrator is <paramref name="admin"/>.</summary>
    public static async Task<Guid> TenantAsync(this PostgresApiFactory factory, Guid admin, string? slug = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
        var created = await identity.CreateTenantAsync(slug ?? $"t-{Guid.NewGuid():N}"[..20], "Test organisation", null, CancellationToken.None);
        Assert.True(created.Ok);
        var accepted = await identity.AcceptInvitationAsync(admin, created.Value!.Token, CancellationToken.None);
        Assert.True(accepted.Ok);
        return created.Value.TenantId;
    }

    public static async Task AddMemberAsync(this PostgresApiFactory factory, Guid tenantId, Guid userId, Role roles)
    {
        // Inviting happens inside the organisation, like the administrator's request does (row-level security, PSCP-059).
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenantId);
        var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
        var invited = await identity.InviteAsync(tenantId, Guid.Empty, null, roles, null, null, CancellationToken.None);
        var accepted = await identity.AcceptInvitationAsync(userId, invited.Value!.Token, CancellationToken.None);
        Assert.True(accepted.Ok);
    }

    /// <summary>A browser-like session: session cookie plus the CSRF header, like the SPA.</summary>
    public static async Task<HttpClient> SessionAsync(this PostgresApiFactory factory, Guid userId, Guid? tenant = null)
    {
        var client = factory.CreateBrowserClient();
        (await client.GetAsync(new Uri($"{PostgresApiFactory.TestSignInPath}?userId={userId}", UriKind.Relative))).EnsureSuccessStatusCode();
        var csrf = await client.GetFromJsonAsync<CsrfDto>(new Uri("/api/v1/auth/csrf", UriKind.Relative));
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf!.Token);
        if (tenant is { } t)
        {
            client.DefaultRequestHeaders.Add("X-Aftory-Tenant", t.ToString());
        }

        return client;
    }

    /// <summary>Runs <paramref name="work"/> in a DI scope bound to the tenant, like a request or a job.</summary>
    public static async Task<T> InTenantAsync<T>(this PostgresApiFactory factory, Guid tenantId, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenantId);
        return await work(scope.ServiceProvider);
    }

    /// <summary>An invitation the API takes, for a person nobody else has (PSCP-159).</summary>
    public static object Invitation(params string[] roles)
    {
        var id = Guid.NewGuid().ToString("N");
        return new { firstName = "Jan", lastName = "Kowalski", email = $"jan-{id}@halvorn.example", login = $"jan-{id}", roles };
    }

    internal sealed record CsrfDto(string Token);
}
