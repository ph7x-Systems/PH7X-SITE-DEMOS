using Contoso.Orders.Hosting;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Hosting;

#region program
var builder = FunctionsApplication.CreateBuilder(args);

// ASP.NET Core integration: functions take HttpRequest and return IActionResult.
builder.ConfigureFunctionsWebApplication();

// The API's Entra registration, validated when the host starts, and the token validator.
builder.Services.AddOrdersApi(builder.Configuration);

builder.Build().Run();
#endregion
