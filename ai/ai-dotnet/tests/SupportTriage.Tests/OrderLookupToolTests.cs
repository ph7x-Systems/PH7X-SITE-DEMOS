using System.Text.Json;
using Microsoft.Extensions.AI;
using SupportTriage.Ai;
using SupportTriage.Domain;

namespace SupportTriage.Tests;

public sealed class OrderLookupToolTests
{
    private static readonly FixedClock Clock = new();

    private static async Task<JsonElement> Invoke(AIFunction tool, Dictionary<string, object?> arguments, CancellationToken token = default)
    {
        var result = await tool.InvokeAsync(new AIFunctionArguments(arguments), token);
        return result as JsonElement? ?? JsonSerializer.SerializeToElement(result);
    }

    private static AIFunction ToolFor(CustomerId caller, IOrderStore? store = null, TimeSpan? timeout = null) =>
        new OrderLookupTool(store ?? InMemoryOrderStore.Sample(Clock.Today), caller, timeout ?? TimeSpan.FromSeconds(2)).AsAIFunction();

    [Fact]
    public async Task Reads_an_order_of_the_signed_in_customer()
    {
        var result = await Invoke(ToolFor(SampleCustomers.Ana), new() { ["orderNumber"] = "ORD-104233" });

        Assert.Equal("found", result.GetProperty("outcome").GetString());
        Assert.Equal("Delivered", result.GetProperty("state").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("ORD-12")]
    [InlineData("ord-104233")]
    [InlineData("ORD-1042330")]
    [InlineData("ORD-10423X")]
    [InlineData("ORD-104233' OR '1'='1")]
    [InlineData("ORD-１０４２３３")]
    public async Task Refuses_a_malformed_number_before_reading_the_store(string orderNumber)
    {
        var store = new CountingOrderStore(InMemoryOrderStore.Sample(Clock.Today));

        var result = await Invoke(ToolFor(SampleCustomers.Ana, store), new() { ["orderNumber"] = orderNumber });

        Assert.Equal("invalid_order_number", result.GetProperty("outcome").GetString());
        Assert.Equal(0, store.Reads);
    }

    [Fact]
    public async Task Another_customers_order_looks_exactly_like_one_that_does_not_exist()
    {
        var tool = ToolFor(SampleCustomers.Ana);

        var others = await Invoke(tool, new() { ["orderNumber"] = "ORD-200001" });
        var missing = await Invoke(tool, new() { ["orderNumber"] = "ORD-999999" });

        Assert.Equal("not_found", others.GetProperty("outcome").GetString());
        Assert.Equal(others.GetProperty("outcome").GetString(), missing.GetProperty("outcome").GetString());
        Assert.False(others.TryGetProperty("state", out var state) && state.ValueKind != JsonValueKind.Null);
    }

    #region test-tool-scope
    [Fact]
    public async Task A_customer_argument_invented_by_the_model_changes_nothing()
    {
        var result = await Invoke(ToolFor(SampleCustomers.Ana), new()
        {
            ["orderNumber"] = "ORD-200001",
            ["customerId"] = SampleCustomers.Bruno.Value, // not a parameter: ignored
        });

        Assert.Equal("not_found", result.GetProperty("outcome").GetString());
    }

    [Fact]
    public void The_schema_offers_the_model_one_parameter_and_no_customer()
    {
        var schema = ToolFor(SampleCustomers.Ana).JsonSchema;

        var properties = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name);
        Assert.Equal(new[] { "orderNumber" }, properties);
    }
    #endregion

    [Fact]
    public async Task A_slow_store_gives_unavailable_instead_of_hanging()
    {
        var slow = InMemoryOrderStore.Sample(Clock.Today, latency: TimeSpan.FromSeconds(10));

        var result = await Invoke(ToolFor(SampleCustomers.Ana, slow, TimeSpan.FromMilliseconds(50)), new() { ["orderNumber"] = "ORD-104233" });

        Assert.Equal("unavailable", result.GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task The_callers_cancellation_is_not_turned_into_a_result()
    {
        var slow = InMemoryOrderStore.Sample(Clock.Today, latency: TimeSpan.FromSeconds(10));
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Invoke(ToolFor(SampleCustomers.Ana, slow, TimeSpan.FromSeconds(5)), new() { ["orderNumber"] = "ORD-104233" }, caller.Token));
    }
}
