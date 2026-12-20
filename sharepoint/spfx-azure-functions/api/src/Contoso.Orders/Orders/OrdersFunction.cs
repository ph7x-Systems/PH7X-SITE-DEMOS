using System.Text.Json;
using System.Text.Json.Nodes;
using Contoso.Orders.Auth;
using Contoso.Orders.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;

namespace Contoso.Orders.Orders;

public sealed class OrdersFunction(BearerTokenValidator validator, IOrderStore store, IOptions<EntraApiOptions> options)
{
    #region orders-function
    [Function("orders")]
    public async Task<IActionResult> ListAsync(
        // Anonymous: the platform asks for no function key. The access token is the credential,
        // and nothing below runs for a request whose token does not pass.
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "orders")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var decision = await validator.ValidateAsync(request.Headers.Authorization, cancellationToken);
        if (decision is AccessDecision.Unavailable)
        {
            return new ProblemResult(503, "Service Unavailable", "The API cannot verify access tokens at the moment.");
        }

        if (decision is not AccessDecision.Allowed allowed)
        {
            return Challenge.For(decision, options.Value.RequiredScope);
        }

        // Selected by the caller's object ID, so one user never reads another user's orders.
        var orders = await store.ListForOwnerAsync(allowed.Caller.ObjectId, cancellationToken);
        return new JsonBodyResult(200, new JsonObject
        {
            ["value"] = JsonSerializer.SerializeToNode(orders, JsonSerializerOptions.Web),
        });
    }
    #endregion
}
