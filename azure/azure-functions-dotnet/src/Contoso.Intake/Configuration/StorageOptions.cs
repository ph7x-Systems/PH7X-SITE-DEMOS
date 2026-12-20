using Microsoft.Extensions.Configuration;

namespace Contoso.Intake.Configuration;

/// <summary>
/// The <c>IntakeStorage</c> connection, read in the same shape the Functions host reads it for
/// the queue trigger: either one value (a connection string) or <c>IntakeStorage__*</c>
/// properties for an identity-based connection.
/// </summary>
public sealed class StorageOptions
{
    public const string ConnectionName = "IntakeStorage";
    public const string ManagedIdentity = "managedidentity";

    public string? ConnectionString { get; set; }
    public string? QueueServiceUri { get; set; }
    public string? TableServiceUri { get; set; }
    public string? Credential { get; set; }
    public string? ClientId { get; set; }

    public bool UsesManagedIdentity =>
        string.Equals(Credential?.Trim(), ManagedIdentity, StringComparison.OrdinalIgnoreCase);

    public static void Read(IConfigurationSection section, StorageOptions options)
    {
        options.ConnectionString = section.Value;
        options.QueueServiceUri = section["queueServiceUri"];
        options.TableServiceUri = section["tableServiceUri"];
        options.Credential = section["credential"];
        options.ClientId = section["clientId"];
    }
}
