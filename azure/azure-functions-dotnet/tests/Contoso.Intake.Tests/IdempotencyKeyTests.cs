using Contoso.Intake.Requests;
using Microsoft.Extensions.Primitives;

namespace Contoso.Intake.Tests;

public sealed class IdempotencyKeyTests
{
    [Fact]
    public void A_quoted_key_is_accepted_and_unquoted()
    {
        var key = IdempotencyKey.Parse(new StringValues(Fixtures.QuotedKey));

        Assert.True(key.IsValid);
        Assert.Equal(Fixtures.Key, key.Value);
    }

    [Fact]
    public void Spaces_around_the_field_value_are_ignored() =>
        Assert.True(IdempotencyKey.Parse(new StringValues("  " + Fixtures.QuotedKey + " ")).IsValid);

    [Fact]
    public void The_tenant_style_key_from_the_draft_is_accepted() =>
        Assert.Equal("tenant-4821:1007", IdempotencyKey.Parse(new StringValues("\"tenant-4821:1007\"")).Value);

    [Fact]
    public void An_absent_header_is_missing_rather_than_invalid()
    {
        var key = IdempotencyKey.Parse(StringValues.Empty);

        Assert.True(key.IsMissing);
        Assert.False(key.IsValid);
    }

    [Fact]
    public void An_unquoted_key_is_rejected_with_the_expected_form()
    {
        var key = IdempotencyKey.Parse(new StringValues(Fixtures.Key));

        Assert.False(key.IsValid);
        Assert.Contains("quoted string", key.Problem);
    }

    [Theory]
    [InlineData("\"too-short-key\"")]
    [InlineData("\"has/a-slash-in-the-key\"")]
    [InlineData("\"has#a-hash-in-the-key\"")]
    [InlineData("\"has\\\"a-quote-in-the-key\"")]
    public void Keys_outside_the_accepted_length_or_characters_are_rejected(string header) =>
        Assert.False(IdempotencyKey.Parse(new StringValues(header)).IsValid);

    [Fact]
    public void Parameters_are_rejected() =>
        Assert.Contains("Parameters", IdempotencyKey.Parse(new StringValues(Fixtures.QuotedKey + ";ttl=60")).Problem);

    [Fact]
    public void Two_header_lines_are_rejected() =>
        Assert.Contains("exactly one", IdempotencyKey.Parse(new StringValues([Fixtures.QuotedKey, Fixtures.QuotedKey])).Problem);

    [Fact]
    public void An_unterminated_string_is_rejected() =>
        Assert.False(IdempotencyKey.Parse(new StringValues("\"" + Fixtures.Key)).IsValid);
}
