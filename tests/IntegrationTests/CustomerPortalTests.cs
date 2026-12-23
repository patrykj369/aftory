// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Aftory.Portal;

namespace Aftory.IntegrationTests;

/// <summary>PSCP-103: the portal by itself (docs/84 §6). It stands on a public address, so everybody can send it anything.</summary>
public class CustomerPortalTests
{
    private static readonly string Slot = new('a', 32);

    private static HttpRequestMessage Request(HttpMethod method, string path, string? body = null, string? token = TestPortal.Token, DateTimeOffset? expires = null)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = body is null ? null : new StringContent(body) };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.Add("X-Aftory-Expires", (expires ?? DateTimeOffset.UtcNow.AddDays(30)).ToString("O", CultureInfo.InvariantCulture));
        return request;
    }

    private static async Task<HttpStatusCode> Send(TestPortal portal, HttpRequestMessage request)
    {
        using var client = portal.Visitor();
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static Task<HttpStatusCode> Put(TestPortal portal, string slot, string body, DateTimeOffset? expires = null) =>
        Send(portal, Request(HttpMethod.Put, $"/publish/{slot}", body, expires: expires));

    private static Task<HttpStatusCode> Get(TestPortal portal, string slot) => Send(portal, new(HttpMethod.Get, new Uri($"/snapshots/{slot}", UriKind.Relative)));

    [Fact]
    public async Task Only_the_token_puts_and_removes_and_visitors_only_read_a_slot_they_know()
    {
        await using var portal = new TestPortal();
        foreach (var token in new[] { null, "", TestPortal.Token[..^1], TestPortal.Token + "x" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(portal, Request(HttpMethod.Put, $"/publish/{Slot}", "x", token)));
            Assert.Equal(HttpStatusCode.Unauthorized, await Send(portal, Request(HttpMethod.Delete, $"/publish/{Slot}", token: token)));
        }

        Assert.Empty(Directory.EnumerateFiles(portal.StorePath));
        Assert.Equal(HttpStatusCode.OK, await Put(portal, Slot, "one"));
        using var visitor = portal.Visitor();
        Assert.Equal("one", await visitor.GetStringAsync(new Uri($"/snapshots/{Slot}", UriKind.Relative)));
        foreach (var other in new[] { new string('b', 32), new string('A', 32), "..%2F..%2Fetc%2Fpasswd", Slot + "a", $"{Slot}.json" })
        {
            Assert.Equal(HttpStatusCode.NotFound, await Get(portal, other));
            Assert.Equal(other == new string('b', 32) ? HttpStatusCode.OK : HttpStatusCode.NotFound, await Put(portal, other, "x"));
        }

        // Nothing lists what is there, and the page loads in nobody's frame and in no search index.
        foreach (var path in new[] { "/snapshots", "/snapshots/", "/publish", "/data", "/api/v1/customers" })
        {
            Assert.Equal(HttpStatusCode.NotFound, await Send(portal, new(HttpMethod.Get, new Uri(path, UriKind.Relative))));
        }

        using var page = await visitor.GetAsync(new Uri("/", UriKind.Relative));
        Assert.Equal("text/html", page.Content.Headers.ContentType!.MediaType);
        foreach (var (name, value) in new[]
                 {
                     ("Cache-Control", "no-store"), ("X-Content-Type-Options", "nosniff"), ("X-Frame-Options", "DENY"), ("Referrer-Policy", "no-referrer"),
                     ("X-Robots-Tag", "noindex, nofollow"), ("Content-Security-Policy", "frame-ancestors 'none'"),
                 })
        {
            Assert.Equal(value, page.Headers.GetValues(name).Single());
        }
    }

    [Fact]
    public async Task A_removed_slot_never_opens_again_also_after_a_restart_or_a_late_snapshot()
    {
        await using var portal = new TestPortal();
        Assert.Equal(HttpStatusCode.OK, await Put(portal, Slot, "one"));
        Assert.Equal(HttpStatusCode.OK, await Put(portal, Slot, "two"));
        await portal.RestartAsync();
        Assert.Equal(HttpStatusCode.OK, await Get(portal, Slot));

        Assert.Equal(HttpStatusCode.OK, await Send(portal, Request(HttpMethod.Delete, $"/publish/{Slot}")));
        Assert.Equal(HttpStatusCode.OK, await Send(portal, Request(HttpMethod.Delete, $"/publish/{Slot}")));
        await portal.RestartAsync();
        Assert.Equal(HttpStatusCode.Gone, await Get(portal, Slot));
        Assert.Equal(HttpStatusCode.Gone, await Put(portal, Slot, "three"));
        Assert.DoesNotContain(Directory.EnumerateFiles(portal.StorePath), f => !f.EndsWith(".json", StringComparison.Ordinal));

        // The withdrawal can arrive before the snapshot it is about.
        var unseen = new string('c', 32);
        Assert.Equal(HttpStatusCode.OK, await Send(portal, Request(HttpMethod.Delete, $"/publish/{unseen}")));
        Assert.Equal(HttpStatusCode.Gone, await Put(portal, unseen, "late"));
    }

    [Fact]
    public async Task Expired_snapshots_go_without_a_word_from_aftory_and_are_forgotten_later()
    {
        await using var portal = new TestPortal();
        Assert.Equal(HttpStatusCode.OK, await Put(portal, Slot, "one", DateTimeOffset.UtcNow.AddDays(7)));
        foreach (var bad in new[] { DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddYears(5) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await Put(portal, new string('d', 32), "x", bad));
        }

        portal.Time.Ahead = TimeSpan.FromDays(8);
        // The start cleans up, and so does every hour after it.
        await portal.RestartAsync();
        await WaitAsync(() => !File.Exists(Path.Combine(portal.StorePath, $"{Slot}.jwe")));
        Assert.Equal(HttpStatusCode.Gone, await Get(portal, Slot));
        portal.Time.Ahead = TimeSpan.FromDays(8) + SnapshotStore.Remembered;
        await portal.RestartAsync();
        await WaitAsync(() => !Directory.EnumerateFiles(portal.StorePath).Any());
        Assert.Equal(HttpStatusCode.NotFound, await Get(portal, Slot));
    }

    [Fact]
    public async Task It_counts_openings_and_limits_size_and_one_address()
    {
        await using var portal = new TestPortal(("MaxSnapshotBytes", "100"), ("RequestsPerAddressPerMinute", "3"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await Put(portal, Slot, new string('x', 101)));
        Assert.Equal(HttpStatusCode.OK, await Put(portal, Slot, new string('x', 100)));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests],
            [await Get(portal, Slot), await Get(portal, Slot), await Get(portal, new string('e', 32)), await Get(portal, Slot)]);

        using var client = portal.Visitor();
        using var again = await client.SendAsync(Request(HttpMethod.Put, $"/publish/{Slot}", "x"));
        var use = JsonNode.Parse(await again.Content.ReadAsStringAsync())!;
        Assert.Equal(2, use["opens"]!.GetValue<int>());
        Assert.NotNull(use["lastOpenedAt"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("synthetic synthetic synthetic synthetic")]
    public void It_does_not_start_without_a_real_token(string token) =>
        Assert.Throws<InvalidOperationException>(() => new TestPortal(("Token", token)));

    /// <summary>The program that faces the internet has none of Aftory's code, so nothing of it can be reached there.</summary>
    [Fact]
    public void It_shares_no_code_with_aftory() =>
        Assert.DoesNotContain(typeof(PortalApp).Assembly.GetReferencedAssemblies(), a => a.Name!.StartsWith("Aftory", StringComparison.Ordinal)
            || a.Name.StartsWith("Npgsql", StringComparison.Ordinal) || a.Name.Contains("EntityFramework", StringComparison.Ordinal));

    private static async Task WaitAsync(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
        {
            await Task.Delay(50);
        }

        Assert.True(done());
    }
}
