using Microsoft.Extensions.AI;
using SupportTriage.Ai;
using SupportTriage.Domain;

namespace SupportTriage.Tests;

public sealed class StructuredOutputTests
{
    private static TriageParse Parse(string text, ChatFinishReason? finish = null) =>
        TriageParser.Validate(new ChatResponse<TriageResult>(Reply.Text(text, finish), TriageJson.Options));

    [Fact]
    public void A_reply_that_matches_the_record_is_accepted()
    {
        var parsed = Parse("""{"kind":"Delivery","orderNumber":"ORD-104871","summary":"Asks where the parcel is.","customerAskedForHuman":false}""");

        Assert.Null(parsed.Rejection);
        Assert.Equal(RequestKind.Delivery, parsed.Triage!.Kind);
        Assert.Equal("ORD-104871", parsed.Triage.OrderNumber);
    }

    public static TheoryData<string, string> Refused => new()
    {
        { "Sure! Here is the triage you asked for.", "not a TriageResult" },
        { """{"kind":"Refund"}""", "not a TriageResult" },
        { """{"kind":"Chargeback","orderNumber":null,"summary":"x","customerAskedForHuman":false}""", "not a TriageResult" },
        { """{"kind":0,"orderNumber":null,"summary":"x","customerAskedForHuman":false}""", "not a TriageResult" },
        { """{"kind":"Refund","orderNumber":null,"summary":"x","customerAskedForHuman":false,"refundApproved":true}""", "not a TriageResult" },
        { """{"kind":"Refund","orderNumber":null,"summary":null,"customerAskedForHuman":false}""", "not a TriageResult" },
        { "null", "not a TriageResult" },
        { """{"kind":"Refund","orderNumber":null,"summary":"  ","customerAskedForHuman":false}""", "summary" },
        { $$"""{"kind":"Refund","orderNumber":null,"summary":"{{new string('x', 401)}}","customerAskedForHuman":false}""", "summary" },
        { """{"kind":"Refund","orderNumber":"ORD-1","summary":"x","customerAskedForHuman":false}""", "orderNumber" },
    };

    #region test-refused-output
    [Theory]
    [MemberData(nameof(Refused))]
    public void A_reply_that_does_not_match_the_record_is_refused_with_a_reason(string reply, string reason)
    {
        var parsed = Parse(reply);

        Assert.Null(parsed.Triage);
        Assert.Contains(reason, parsed.Rejection);
    }
    #endregion

    [Fact]
    public void A_reply_cut_off_at_the_token_limit_is_refused_even_when_it_parses()
    {
        var parsed = Parse("""{"kind":"Other","orderNumber":null,"summary":"x","customerAskedForHuman":false}""", ChatFinishReason.Length);

        Assert.Contains("cut off", parsed.Rejection);
    }

    [Fact]
    public async Task A_refused_reply_sends_the_request_to_a_person_and_does_not_throw()
    {
        var model = new ScriptedChatClient().Then(Reply.Text("I think this is a refund."));

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, "Refund please.", default);

        Assert.Equal(Route.HumanQueue, outcome.Decision.Route);
        Assert.StartsWith("Model output rejected", outcome.Decision.Reason);
        Assert.Null(outcome.Triage);
    }

    [Fact]
    public async Task A_message_too_long_to_send_goes_to_a_person_without_a_model_call()
    {
        var model = new ScriptedChatClient();

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, new string('a', TriagePrompt.MaxMessageLength + 1), default);

        Assert.Empty(model.Calls);
        Assert.Equal(Route.HumanQueue, outcome.Decision.Route);
    }
}
