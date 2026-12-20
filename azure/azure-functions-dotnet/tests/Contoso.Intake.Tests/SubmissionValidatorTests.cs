using System.Text;
using Contoso.Intake.Requests;
using Microsoft.Extensions.Time.Testing;

namespace Contoso.Intake.Tests;

public sealed class SubmissionValidatorTests
{
    private static SubmissionResult Validate(string json) =>
        new SubmissionValidator(new FakeTimeProvider(Fixtures.Now)).Validate(Encoding.UTF8.GetBytes(json));

    private static string Body(string accountId = "ACC-000123", string format = "csv", string from = "2026-11-01", string to = "2026-11-30") =>
        $$"""{"accountId":"{{accountId}}","format":"{{format}}","from":"{{from}}","to":"{{to}}"}""";

    [Fact]
    public void A_complete_request_is_accepted()
    {
        var result = Validate(Fixtures.ValidBody);

        Assert.Equal(Fixtures.Request, result.Request);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"accountId\":\"ACC-000123\"} {}")]
    public void Text_that_is_not_one_json_value_is_malformed(string body) =>
        Assert.True(Validate(body).IsMalformed);

    [Fact]
    public void A_repeated_property_name_is_malformed() =>
        Assert.True(Validate("""{"accountId":"ACC-000123","accountId":"ACC-999999","format":"csv","from":"2026-11-01","to":"2026-11-30"}""").IsMalformed);

    [Fact]
    public void A_body_that_is_not_an_object_is_rejected_at_the_root() =>
        Assert.Equal("#", Assert.Single(Validate("[1,2]").Errors).Pointer);

    [Fact]
    public void Every_missing_field_is_reported_at_once() =>
        Assert.Equal(new[] { "#/accountId", "#/format", "#/from", "#/to" }, Validate("{}").Errors.Select(e => e.Pointer));

    [Theory]
    [InlineData("ACC-12345")]
    [InlineData("acc-000123")]
    [InlineData("ACC-0001234")]
    [InlineData("ACC-00012a")]
    public void The_account_id_must_match_the_pattern(string accountId) =>
        Assert.Equal("#/accountId", Assert.Single(Validate(Body(accountId: accountId)).Errors).Pointer);

    [Fact]
    public void The_format_must_be_one_of_the_listed_values()
    {
        var error = Assert.Single(Validate(Body(format: "xlsx")).Errors);

        Assert.Equal("#/format", error.Pointer);
        Assert.Contains("csv, json", error.Detail);
    }

    [Fact]
    public void A_number_where_a_string_is_expected_is_reported() =>
        Assert.Equal("Must be a string.", Assert.Single(
            Validate("""{"accountId":123456,"format":"csv","from":"2026-11-01","to":"2026-11-30"}""").Errors).Detail);

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("01/11/2026")]
    [InlineData("2026-11-1")]
    public void Dates_must_be_calendar_dates_in_iso_form(string from) =>
        Assert.Equal("#/from", Assert.Single(Validate(Body(from: from)).Errors).Pointer);

    [Fact]
    public void A_range_that_ends_before_it_starts_is_reported() =>
        Assert.Equal("Must not be earlier than from.", Assert.Single(Validate(Body(from: "2026-11-30", to: "2026-11-01")).Errors).Detail);

    [Fact]
    public void A_range_longer_than_366_days_is_reported() =>
        Assert.Contains("366", Assert.Single(Validate(Body(from: "2025-01-01", to: "2026-01-02")).Errors).Detail);

    [Fact]
    public void A_range_that_ends_in_the_future_is_reported() =>
        Assert.Contains("today", Assert.Single(Validate(Body(to: "2026-12-11")).Errors).Detail);

    [Fact]
    public void An_unknown_property_is_reported_with_an_escaped_pointer()
    {
        var result = Validate("""{"accountId":"ACC-000123","format":"csv","from":"2026-11-01","to":"2026-11-30","a/b~c":1}""");

        Assert.Equal("#/a~1b~0c", Assert.Single(result.Errors).Pointer);
    }
}
