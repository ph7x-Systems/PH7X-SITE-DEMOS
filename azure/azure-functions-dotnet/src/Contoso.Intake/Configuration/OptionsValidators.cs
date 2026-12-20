using Microsoft.Extensions.Options;

namespace Contoso.Intake.Configuration;

public sealed class IntakeOptionsValidator : IValidateOptions<IntakeOptions>
{
    public const int Smallest = 1024;
    public const int Largest = 1024 * 1024;

    public ValidateOptionsResult Validate(string? name, IntakeOptions options) =>
        options.MaxBodyBytes is < Smallest or > Largest
            ? ValidateOptionsResult.Fail($"Intake:MaxBodyBytes must be between {Smallest} and {Largest}.")
            : ValidateOptionsResult.Success;
}

#region options-validation
public sealed class ProcessingOptionsValidator : IValidateOptions<ProcessingOptions>
{
    public static readonly TimeSpan LongestTimeout = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan LeaseMargin = TimeSpan.FromMinutes(1);

    public ValidateOptionsResult Validate(string? name, ProcessingOptions options)
    {
        var failures = new List<string>();
        if (options.ProcessingTimeout <= TimeSpan.Zero || options.ProcessingTimeout > LongestTimeout)
        {
            failures.Add($"Processing:ProcessingTimeout must be above zero and at most {LongestTimeout}.");
        }

        // A claim that expires while its holder is still working lets a second delivery
        // start the same work. The lease therefore outlives the timeout, with a margin for
        // recording the result.
        if (options.ClaimLease < options.ProcessingTimeout + LeaseMargin)
        {
            failures.Add("Processing:ClaimLease must be at least one minute longer than Processing:ProcessingTimeout.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
#endregion

public sealed class StorageOptionsValidator : IValidateOptions<StorageOptions>
{
    public const string Emulator = "UseDevelopmentStorage=true";

    // Messages name the setting and never repeat its value.
    public ValidateOptionsResult Validate(string? name, StorageOptions options)
    {
        var failures = new List<string>();
        var hasConnectionString = !string.IsNullOrWhiteSpace(options.ConnectionString);
        var hasUris = !string.IsNullOrWhiteSpace(options.QueueServiceUri)
            || !string.IsNullOrWhiteSpace(options.TableServiceUri);

        if (hasConnectionString && hasUris)
        {
            failures.Add("IntakeStorage has both a connection string and service URIs. Set one form only.");
        }
        else if (hasConnectionString)
        {
            if (!IsEmulator(options.ConnectionString!))
            {
                failures.Add($"IntakeStorage accepts a connection string only for the local emulator ({Emulator}). "
                    + "In Azure, set IntakeStorage__queueServiceUri and IntakeStorage__tableServiceUri.");
            }
        }
        else if (!hasUris)
        {
            failures.Add("IntakeStorage is not configured. Set IntakeStorage__queueServiceUri and "
                + $"IntakeStorage__tableServiceUri, or {Emulator} for the local emulator.");
        }
        else
        {
            RequireHttps(options.QueueServiceUri, "IntakeStorage__queueServiceUri", failures);
            RequireHttps(options.TableServiceUri, "IntakeStorage__tableServiceUri", failures);
        }

        if (!string.IsNullOrWhiteSpace(options.Credential) && !options.UsesManagedIdentity)
        {
            failures.Add($"IntakeStorage__credential accepts only '{StorageOptions.ManagedIdentity}'.");
        }

        if (!string.IsNullOrWhiteSpace(options.ClientId))
        {
            if (!options.UsesManagedIdentity)
            {
                failures.Add($"IntakeStorage__clientId requires IntakeStorage__credential={StorageOptions.ManagedIdentity}.");
            }

            if (!Guid.TryParse(options.ClientId, out _))
            {
                failures.Add("IntakeStorage__clientId is not a client ID in GUID form.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsEmulator(string connectionString) =>
        string.Equals(connectionString.Trim().TrimEnd(';'), Emulator, StringComparison.OrdinalIgnoreCase);

    private static void RequireHttps(string? value, string setting, List<string> failures)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add($"{setting} must be an absolute https URI.");
        }
    }
}
