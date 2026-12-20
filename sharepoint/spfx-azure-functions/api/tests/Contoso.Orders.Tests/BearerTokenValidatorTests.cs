using System.Text;
using Contoso.Orders.Auth;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens;

namespace Contoso.Orders.Tests;

public sealed class BearerTokenValidatorTests
{
    private readonly Harness harness = new();

    private Task<AccessDecision> ValidateAsync(StringValues header) =>
        harness.Validator.ValidateAsync(header, CancellationToken.None);

    private Task<AccessDecision> ValidateAsync(string token) => ValidateAsync(new StringValues("Bearer " + token));

    [Fact]
    public async Task A_delegated_token_with_the_scope_is_allowed_as_its_object_id()
    {
        var decision = await ValidateAsync(harness.Token());

        var allowed = Assert.IsType<AccessDecision.Allowed>(decision);
        Assert.Equal(Entra.UserObjectId, allowed.Caller.ObjectId);
        Assert.Equal(Entra.TenantId, allowed.Caller.TenantId);
        Assert.Equal("Test User", allowed.Caller.DisplayName);
        Assert.Equal(0, harness.Metadata.Refreshes);
    }

    [Fact]
    public async Task No_header_is_no_token() =>
        Assert.IsType<AccessDecision.NoToken>(await ValidateAsync(StringValues.Empty));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_header_is_no_token(string header) =>
        Assert.IsType<AccessDecision.NoToken>(await ValidateAsync(new StringValues(header)));

    [Theory]
    [InlineData("Basic dXNlcjpwYXNzd29yZA==")]
    [InlineData("Bearer ")]
    [InlineData("Bearer")]
    [InlineData("Bearer not-a-jwt")]
    [InlineData("Token abc.def.ghi")]
    public async Task A_header_that_is_not_a_bearer_jwt_is_invalid(string header) =>
        Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(new StringValues(header)));

    [Fact]
    public async Task The_scheme_is_case_insensitive() =>
        Assert.IsType<AccessDecision.Allowed>(await ValidateAsync(new StringValues("bearer " + harness.Token())));

    [Fact]
    public async Task Two_authorization_headers_are_refused()
    {
        var token = "Bearer " + harness.Token();

        Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(new StringValues([token, token])));
    }

    [Theory]
    [InlineData("api://6e1c3a52-0000-4000-8000-000000000002")]
    [InlineData("00000003-0000-0000-c000-000000000000")]
    [InlineData("https://contoso.sharepoint.com")]
    public async Task A_token_for_another_audience_is_invalid(string audience)
    {
        var token = Entra.Token(harness.Key, audience: audience);

        var invalid = Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
        Assert.Contains("audience", invalid.Reason);
    }

    [Theory]
    [InlineData("https://sts.windows.net/72f988bf-0000-4000-8000-000000000001/")]
    [InlineData("https://login.microsoftonline.com/5d7e3f10-0000-4000-8000-000000000009/v2.0")]
    public async Task A_v1_or_another_tenant_issuer_is_invalid(string issuer)
    {
        var token = Entra.Token(harness.Key, issuer: issuer);

        var invalid = Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
        Assert.Contains("issuer", invalid.Reason);
    }

    [Fact]
    public async Task A_tenant_id_given_in_capitals_still_matches_the_issuer()
    {
        var options = Entra.Options();
        options.TenantId = Entra.TenantId.ToUpperInvariant();
        var upper = new Harness(options);

        Assert.IsType<AccessDecision.Allowed>(await upper.Validator.ValidateAsync(new StringValues("Bearer " + upper.Token()), CancellationToken.None));
    }

    [Fact]
    public async Task A_tid_claim_from_another_tenant_is_invalid()
    {
        var token = harness.Token(claims => claims["tid"] = "5d7e3f10-0000-4000-8000-000000000009");

        var invalid = Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
        Assert.Contains("tenant", invalid.Reason);
    }

    [Fact]
    public async Task An_expired_token_is_invalid()
    {
        var token = Entra.Token(harness.Key, notBefore: DateTime.UtcNow.AddHours(-2), expires: DateTime.UtcNow.AddMinutes(-3));

        var invalid = Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
        Assert.Contains("expired", invalid.Reason);
    }

    [Fact]
    public async Task A_token_that_expired_within_the_clock_skew_is_still_accepted()
    {
        var token = Entra.Token(harness.Key, notBefore: DateTime.UtcNow.AddHours(-1), expires: DateTime.UtcNow.AddSeconds(-30));

        Assert.IsType<AccessDecision.Allowed>(await ValidateAsync(token));
    }

    [Fact]
    public async Task A_token_that_is_not_valid_yet_is_invalid()
    {
        var token = Entra.Token(harness.Key, notBefore: DateTime.UtcNow.AddMinutes(10), expires: DateTime.UtcNow.AddHours(1));

        var invalid = Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
        Assert.Contains("not valid yet", invalid.Reason);
    }

    [Fact]
    public async Task A_token_signed_by_an_unknown_key_reads_the_metadata_again_once_and_is_refused()
    {
        var token = Entra.Token(Entra.NewKey("key-unknown"));

        Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
        Assert.Equal(1, harness.Metadata.Refreshes);
    }

    [Fact]
    public async Task A_token_signed_by_a_key_published_after_rotation_is_accepted_after_one_refresh()
    {
        var rotated = Entra.NewKey("key-2");
        harness.Metadata.AfterRefresh = [harness.Key, rotated];

        Assert.IsType<AccessDecision.Allowed>(await ValidateAsync(Entra.Token(rotated)));
        Assert.Equal(1, harness.Metadata.Refreshes);
    }

    [Fact]
    public async Task A_token_with_a_known_kid_but_another_key_does_not_verify()
    {
        var impostor = Entra.NewKey("key-1");

        Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(Entra.Token(impostor)));
    }

    [Fact]
    public async Task A_changed_payload_breaks_the_signature()
    {
        var parts = harness.Token().Split('.');
        var payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1]))
            .Replace(Entra.UserObjectId, Entra.OtherUserObjectId, StringComparison.Ordinal);
        var tampered = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(tampered));
    }

    [Fact]
    public async Task An_unsigned_token_is_invalid() =>
        Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(Entra.Unsigned()));

    [Fact]
    public async Task A_token_signed_with_a_symmetric_algorithm_is_invalid()
    {
        var shared = new SymmetricSecurityKey(new byte[32]) { KeyId = "key-1" };
        var token = Entra.Token(shared, algorithm: SecurityAlgorithms.HmacSha256);

        Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
    }

    [Fact]
    public async Task A_token_without_an_object_id_is_invalid()
    {
        var token = harness.Token(claims => claims.Remove("oid"));

        var invalid = Assert.IsType<AccessDecision.InvalidToken>(await ValidateAsync(token));
        Assert.Contains("object ID", invalid.Reason);
    }

    [Fact]
    public async Task An_application_token_without_scp_is_forbidden()
    {
        var token = harness.Token(claims =>
        {
            claims.Remove("scp");
            claims["roles"] = new[] { "Orders.Read.All" };
            claims["idtyp"] = "app";
        });

        var forbidden = Assert.IsType<AccessDecision.InsufficientScope>(await ValidateAsync(token));
        Assert.Contains("delegated", forbidden.Reason);
    }

    [Theory]
    [InlineData("User.Read")]
    [InlineData("orders.read")]
    [InlineData("Orders.ReadWrite")]
    public async Task A_token_without_the_exact_scope_is_forbidden(string scopes)
    {
        var token = harness.Token(claims => claims["scp"] = scopes);

        Assert.IsType<AccessDecision.InsufficientScope>(await ValidateAsync(token));
    }

    [Fact]
    public async Task The_scope_may_be_one_of_several()
    {
        var token = harness.Token(claims => claims["scp"] = "User.Read Orders.Read Orders.Write");

        Assert.IsType<AccessDecision.Allowed>(await ValidateAsync(token));
    }

    [Fact]
    public async Task Metadata_that_cannot_be_read_makes_the_api_unavailable_and_logs_an_error()
    {
        harness.Metadata.Failure = new InvalidOperationException("IDX20803: Unable to obtain configuration.");

        Assert.IsType<AccessDecision.Unavailable>(await ValidateAsync(harness.Token()));
        var record = Assert.Single(harness.Log.Collector.GetSnapshot());
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, record.Level);
        Assert.IsType<InvalidOperationException>(record.Exception);
    }

    [Fact]
    public async Task A_request_without_a_token_never_reads_the_metadata()
    {
        harness.Metadata.Failure = new InvalidOperationException("unreachable");

        Assert.IsType<AccessDecision.NoToken>(await ValidateAsync(StringValues.Empty));
    }

    [Fact]
    public async Task Cancellation_while_reading_the_metadata_is_not_an_outage()
    {
        harness.Metadata.Failure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => ValidateAsync(harness.Token()));
        Assert.Empty(harness.Log.Collector.GetSnapshot());
    }

    [Fact]
    public async Task The_log_names_the_reason_and_never_the_token()
    {
        var token = Entra.Token(harness.Key, audience: "api://another");

        await ValidateAsync(token);

        var record = Assert.Single(harness.Log.Collector.GetSnapshot());
        Assert.Contains("audience", record.Message);
        Assert.DoesNotContain(token.Split('.')[1], record.Message);
    }
}
