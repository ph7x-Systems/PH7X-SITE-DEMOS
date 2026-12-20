using Contoso.Orders.Orders;
using Microsoft.Extensions.Time.Testing;

namespace Contoso.Orders.Tests;

public sealed class OrdersFunctionTests
{
    private readonly Harness harness = new();
    private readonly OrdersFunction function;

    public OrdersFunctionTests()
    {
        var store = new DemoOrderStore(new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero)));
        function = new OrdersFunction(harness.Validator, store, Microsoft.Extensions.Options.Options.Create(Entra.Options()));
    }

    private async Task<Executed> GetAsync(params string[] authorization) =>
        await Http.ExecuteAsync(await function.ListAsync(Http.Get(authorization), CancellationToken.None));

    [Fact]
    public async Task A_request_without_a_token_gets_401_with_a_bare_challenge()
    {
        var response = await GetAsync();

        Assert.Equal(401, response.Status);
        Assert.Equal("Bearer", response.Headers.WWWAuthenticate.ToString());
        Assert.Equal("application/problem+json", response.ContentType);
        Assert.Null(response.Body["error"]);
        Assert.Equal(401, (int?)response.Body["status"]);
    }

    [Fact]
    public async Task An_invalid_token_gets_401_invalid_token_without_the_reason()
    {
        var response = await GetAsync("Bearer " + Entra.Token(harness.Key, audience: "api://another"));

        Assert.Equal(401, response.Status);
        Assert.Equal("Bearer error=\"invalid_token\"", response.Headers.WWWAuthenticate.ToString());
        Assert.Equal("invalid_token", (string?)response.Body["error"]);
        Assert.DoesNotContain("audience", response.Body.ToJsonString());
    }

    [Fact]
    public async Task A_token_without_the_scope_gets_403_insufficient_scope_naming_the_scope()
    {
        var response = await GetAsync("Bearer " + harness.Token(claims => claims["scp"] = "User.Read"));

        Assert.Equal(403, response.Status);
        Assert.Equal("Bearer error=\"insufficient_scope\", scope=\"Orders.Read\"", response.Headers.WWWAuthenticate.ToString());
        Assert.Equal("insufficient_scope", (string?)response.Body["error"]);
        Assert.Equal("Orders.Read", (string?)response.Body["scope"]);
        Assert.Contains("Orders.Read", (string?)response.Body["detail"]);
    }

    [Fact]
    public async Task A_valid_token_gets_the_callers_orders_and_no_cache_keeps_them()
    {
        var response = await GetAsync("Bearer " + harness.Token());

        Assert.Equal(200, response.Status);
        Assert.Equal("application/json; charset=utf-8", response.ContentType);
        Assert.Equal("no-store", response.Headers.CacheControl.ToString());
        var orders = response.Body["value"]!.AsArray();
        Assert.Equal(3, orders.Count);
        Assert.All(orders, order => Assert.StartsWith("SO-", (string?)order!["id"]));
        Assert.Equal("2026-12-12", (string?)orders[0]!["placed"]);
    }

    [Fact]
    public async Task Two_users_get_different_orders()
    {
        var mine = await GetAsync("Bearer " + harness.Token());
        var theirs = await GetAsync("Bearer " + harness.Token(claims => claims["oid"] = Entra.OtherUserObjectId));

        Assert.NotEqual(mine.Body["value"]!.ToJsonString(), theirs.Body["value"]!.ToJsonString());
    }

    [Fact]
    public async Task Unreadable_metadata_is_a_503_without_a_challenge()
    {
        harness.Metadata.Failure = new InvalidOperationException("IDX20803: Unable to obtain configuration.");

        var response = await GetAsync("Bearer " + harness.Token());

        Assert.Equal(503, response.Status);
        Assert.Equal("application/problem+json", response.ContentType);
        Assert.False(response.Headers.ContainsKey("WWW-Authenticate"));
        Assert.DoesNotContain("IDX20803", response.Body.ToJsonString());
    }

    [Fact]
    public async Task Every_refusal_is_problem_details_that_no_cache_keeps()
    {
        foreach (var response in new[]
        {
            await GetAsync(),
            await GetAsync("Bearer x.y.z"),
            await GetAsync("Bearer " + harness.Token(claims => claims["scp"] = "User.Read")),
        })
        {
            Assert.Equal("application/problem+json", response.ContentType);
            Assert.Equal("no-store", response.Headers.CacheControl.ToString());
            Assert.Equal("about:blank", (string?)response.Body["type"]);
        }
    }
}
