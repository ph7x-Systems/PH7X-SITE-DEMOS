using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Contoso.Orders.Auth;

#region entra-options-validation
/// <summary>
/// Refuses to start with a registration that cannot be right. A placeholder left in an app setting
/// fails here, at start-up, with the setting's name, instead of as a 401 on every call.
/// </summary>
public sealed partial class EntraApiOptionsValidator : IValidateOptions<EntraApiOptions>
{
    public static readonly TimeSpan LargestSkew = TimeSpan.FromMinutes(5);

    // Messages name the setting and never repeat its value.
    public ValidateOptionsResult Validate(string? name, EntraApiOptions options)
    {
        var failures = new List<string>();
        if (!Uri.TryCreate(options.Instance, UriKind.Absolute, out var instance) || instance.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add("EntraApi__Instance must be an absolute https URI.");
        }

        if (!IsDirectoryGuid(options.TenantId))
        {
            failures.Add("EntraApi__TenantId must be your directory (tenant) ID, a GUID. "
                + "A domain name, 'common' or 'organizations' is not accepted: this API serves one tenant.");
        }

        if (!IsDirectoryGuid(options.ClientId))
        {
            failures.Add("EntraApi__ClientId must be the application (client) ID of the API's registration, a GUID.");
        }

        if (!ScopeName().IsMatch(options.RequiredScope ?? ""))
        {
            failures.Add("EntraApi__RequiredScope must be one scope name, such as Orders.Read, without spaces.");
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > LargestSkew)
        {
            failures.Add($"EntraApi__ClockSkew must be between zero and {LargestSkew}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsDirectoryGuid(string? value) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,119}$")]
    private static partial Regex ScopeName();
}
#endregion
