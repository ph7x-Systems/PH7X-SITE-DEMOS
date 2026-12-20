using System.Text;
using Contoso.Intake.Messaging;
using Contoso.Intake.Requests;
using Microsoft.Extensions.Time.Testing;

namespace Contoso.Intake.Tests;

public sealed class WorkMessageTests
{
    [Fact]
    public void A_message_survives_encoding_and_decoding()
    {
        Assert.True(WorkMessageCodec.TryDecode(Fixtures.Encoded(), out var message, out _));

        Assert.Equal(Fixtures.Message(), message);
    }

    [Fact]
    public void Another_version_is_rejected()
    {
        var text = WorkMessageCodec.Encode(Fixtures.Message() with { Version = 2 });

        Assert.False(WorkMessageCodec.TryDecode(text, out _, out var error));
        Assert.Contains("version 2", error);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    public void Text_that_is_not_a_work_message_is_rejected(string text) =>
        Assert.False(WorkMessageCodec.TryDecode(text, out _, out _));

    [Fact]
    public void An_unknown_member_is_rejected()
    {
        var text = Fixtures.Encoded().TrimEnd('}') + ",\"priority\":\"high\"}";

        Assert.False(WorkMessageCodec.TryDecode(text, out _, out _));
    }

    [Fact]
    public void A_request_changed_after_hashing_is_rejected()
    {
        var tampered = Fixtures.Message() with { Request = Fixtures.Request with { AccountId = "ACC-999999" } };

        Assert.False(WorkMessageCodec.TryDecode(WorkMessageCodec.Encode(tampered), out _, out var error));
        Assert.Contains("does not match", error);
    }

    [Fact]
    public void The_hash_ignores_whitespace_and_property_order()
    {
        var validator = new SubmissionValidator(new FakeTimeProvider(Fixtures.Now));
        var reordered = """{ "to": "2026-11-30", "from": "2026-11-01",  "format": "csv", "accountId": "ACC-000123" }""";

        var first = validator.Validate(Encoding.UTF8.GetBytes(Fixtures.ValidBody)).Request!;
        var second = validator.Validate(Encoding.UTF8.GetBytes(reordered)).Request!;

        Assert.Equal(PayloadHash.Compute(first), PayloadHash.Compute(second));
    }

    [Fact]
    public void The_hash_changes_when_any_field_changes()
    {
        var hashes = new[]
        {
            Fixtures.Request,
            Fixtures.Request with { AccountId = "ACC-000124" },
            Fixtures.Request with { Format = "json" },
            Fixtures.Request with { From = new DateOnly(2026, 11, 2) },
            Fixtures.Request with { To = new DateOnly(2026, 11, 29) },
        }.Select(PayloadHash.Compute);

        Assert.Equal(5, hashes.Distinct().Count());
    }
}
