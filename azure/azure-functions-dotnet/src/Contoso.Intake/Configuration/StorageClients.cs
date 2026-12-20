using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Azure.Storage.Queues;

namespace Contoso.Intake.Configuration;

/// <summary>Builds the storage clients the worker uses from the <c>IntakeStorage</c> connection.</summary>
public static class StorageClients
{
    /// <summary>
    /// The queue trigger decodes messages as base64 (host.json <c>messageEncoding</c>), so the
    /// client that sends them encodes the same way.
    /// </summary>
    public static QueueClientOptions QueueOptions() => new() { MessageEncoding = QueueMessageEncoding.Base64 };

    public static QueueServiceClient CreateQueueService(StorageOptions options) =>
        string.IsNullOrWhiteSpace(options.ConnectionString)
            ? new QueueServiceClient(new Uri(options.QueueServiceUri!), CreateCredential(options), QueueOptions())
            : new QueueServiceClient(options.ConnectionString, QueueOptions());

    public static TableServiceClient CreateTableService(StorageOptions options) =>
        string.IsNullOrWhiteSpace(options.ConnectionString)
            ? new TableServiceClient(new Uri(options.TableServiceUri!), CreateCredential(options))
            : new TableServiceClient(options.ConnectionString);

    #region storage-connection
    public static TokenCredential CreateCredential(StorageOptions options)
    {
        if (options.UsesManagedIdentity)
        {
            // In Azure: the app's managed identity. A client ID selects a user-assigned identity.
            return new ManagedIdentityCredential(string.IsNullOrWhiteSpace(options.ClientId)
                ? ManagedIdentityId.SystemAssigned
                : ManagedIdentityId.FromUserAssignedClientId(options.ClientId));
        }

        // Local development against a real account: the developer's own sign-in.
        return new DefaultAzureCredential();
    }
    #endregion
}
