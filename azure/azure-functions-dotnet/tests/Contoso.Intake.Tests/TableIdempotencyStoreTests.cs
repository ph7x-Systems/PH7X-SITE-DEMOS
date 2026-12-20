using Azure;
using Contoso.Intake.Idempotency;

namespace Contoso.Intake.Tests;

public sealed class TableIdempotencyStoreTests
{
    private const string Hash = "aaaa";
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(6);
    private readonly Harness harness = new();

    private Task<ClaimResult> ClaimAsync(DateTimeOffset? at = null) =>
        harness.Store.TryClaimAsync(Fixtures.Key, Hash, at ?? Fixtures.Now, Lease, CancellationToken.None);

    private Task<AcceptResult> AcceptAsync(string hash = Hash) =>
        harness.Store.RecordAcceptedAsync(Fixtures.Key, hash, Fixtures.Now, CancellationToken.None);

    [Fact]
    public async Task The_first_request_is_recorded_as_accepted()
    {
        var result = await AcceptAsync();

        Assert.Equal(AcceptOutcome.Recorded, result.Outcome);
        Assert.Equal(RequestState.Accepted, harness.Row()!.State);
    }

    [Fact]
    public async Task The_same_key_and_payload_is_a_duplicate()
    {
        await AcceptAsync();

        Assert.Equal(AcceptOutcome.Duplicate, (await AcceptAsync()).Outcome);
    }

    [Fact]
    public async Task The_same_key_with_another_payload_is_reported()
    {
        await AcceptAsync();

        Assert.Equal(AcceptOutcome.DifferentPayload, (await AcceptAsync("bbbb")).Outcome);
    }

    [Fact]
    public async Task A_missing_table_is_created_when_the_settings_allow_it()
    {
        harness.Table.IsPresent = false;
        harness.IntakeOptions.CreateMissingResources = true;

        Assert.Equal(AcceptOutcome.Recorded, (await AcceptAsync()).Outcome);
        Assert.Equal(1, harness.Table.CreateCalls);
    }

    [Fact]
    public async Task A_missing_table_is_an_error_when_the_settings_do_not_allow_it()
    {
        harness.Table.IsPresent = false;

        var error = await Assert.ThrowsAsync<RequestFailedException>(() => AcceptAsync());

        Assert.Equal("TableNotFound", error.ErrorCode);
        Assert.Equal(0, harness.Table.CreateCalls);
    }

    [Fact]
    public async Task Claiming_an_accepted_request_takes_a_lease_and_counts_the_attempt()
    {
        await AcceptAsync();

        var claim = await ClaimAsync();

        Assert.Equal(ClaimOutcome.Claimed, claim.Outcome);
        var row = harness.Row()!;
        Assert.Equal(RequestState.Processing, row.State);
        Assert.Equal(Fixtures.Now + Lease, row.LeaseUntil);
        Assert.Equal(1, row.Attempts);
    }

    [Fact]
    public async Task A_live_lease_means_another_delivery_holds_the_request()
    {
        await AcceptAsync();
        await ClaimAsync();

        Assert.Equal(ClaimOutcome.InProgress, (await ClaimAsync(Fixtures.Now.AddMinutes(5))).Outcome);
    }

    [Fact]
    public async Task An_expired_lease_can_be_claimed_again()
    {
        await AcceptAsync();
        await ClaimAsync();

        var second = await ClaimAsync(Fixtures.Now + Lease + TimeSpan.FromSeconds(1));

        Assert.Equal(ClaimOutcome.Claimed, second.Outcome);
        Assert.Equal(2, harness.Row()!.Attempts);
    }

    [Fact]
    public async Task When_two_deliveries_race_only_one_claims()
    {
        await AcceptAsync();
        harness.Table.BeforeNextUpdate = () => harness.Table.Touch(Fixtures.Key);

        Assert.Equal(ClaimOutcome.InProgress, (await ClaimAsync()).Outcome);
    }

    [Fact]
    public async Task Completion_is_refused_once_the_claim_was_lost()
    {
        await AcceptAsync();
        var first = (await ClaimAsync()).Claim!;
        await ClaimAsync(Fixtures.Now + Lease + TimeSpan.FromSeconds(1));

        Assert.False(await harness.Store.CompleteAsync(first, "late", Fixtures.Now, CancellationToken.None));
        Assert.Equal(RequestState.Processing, harness.Row()!.State);
    }

    [Fact]
    public async Task Release_returns_the_request_to_accepted_with_the_reason()
    {
        await AcceptAsync();
        var claim = (await ClaimAsync()).Claim!;

        await harness.Store.ReleaseAsync(claim, "TimeoutException", CancellationToken.None);

        var row = harness.Row()!;
        Assert.Equal(RequestState.Accepted, row.State);
        Assert.Null(row.LeaseUntil);
        Assert.Equal("TimeoutException", row.LastError);
    }

    [Fact]
    public async Task A_message_with_no_intake_record_is_recorded_and_claimed()
    {
        var claim = await ClaimAsync();

        Assert.Equal(ClaimOutcome.Claimed, claim.Outcome);
        Assert.Equal(RequestState.Processing, harness.Row()!.State);
    }

    [Theory]
    [InlineData(RequestState.Completed, ClaimOutcome.AlreadyCompleted)]
    [InlineData(RequestState.Failed, ClaimOutcome.AlreadyFailed)]
    public async Task A_finished_request_is_not_claimed_again(RequestState state, ClaimOutcome expected)
    {
        harness.Table.Seed(new RequestRecord(Fixtures.Key, Hash, state, Fixtures.Now));

        Assert.Equal(expected, (await ClaimAsync()).Outcome);
    }

    [Fact]
    public async Task A_claim_with_another_payload_is_a_mismatch()
    {
        await AcceptAsync("bbbb");

        Assert.Equal(ClaimOutcome.PayloadMismatch, (await ClaimAsync()).Outcome);
    }
}
