// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Aftory.IntegrationTests;

public class ReadinessWithoutDatabaseTests
{
    private sealed class UnreachableDbFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            // Port 1 on loopback: nothing listens there, the connection is refused immediately.
            builder.UseSetting("ConnectionStrings:Aftory", "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2");
        }
    }

    [Fact]
    public async Task Readiness_fails_but_liveness_stays_up_when_database_is_down()
    {
        await using var factory = new UnreachableDbFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/live", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(new Uri("/health/ready", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public void Startup_fails_fast_without_connection_string()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Testing"));
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("ConnectionStrings:Aftory", ex.ToString(), StringComparison.Ordinal);
    }
}
