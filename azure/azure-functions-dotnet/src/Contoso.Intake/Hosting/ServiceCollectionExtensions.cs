using Azure.Data.Tables;
using Azure.Storage.Queues;
using Contoso.Intake.Configuration;
using Contoso.Intake.Idempotency;
using Contoso.Intake.Requests;
using Contoso.Intake.Messaging;
using Contoso.Intake.Processing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Contoso.Intake.Hosting;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddIntake(this IServiceCollection services, IConfiguration configuration)
    {
        #region options-registration
        // Every option is validated when the host starts. A wrong value stops the app at
        // startup, with a message naming the setting, instead of failing the first request.
        services.AddOptions<IntakeOptions>()
            .Bind(configuration.GetSection(IntakeOptions.Section))
            .ValidateOnStart();
        services.AddOptions<ProcessingOptions>()
            .Bind(configuration.GetSection(ProcessingOptions.Section))
            .ValidateOnStart();
        services.AddOptions<StorageOptions>()
            .Configure(options => StorageOptions.Read(configuration.GetSection(StorageOptions.ConnectionName), options))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<IntakeOptions>, IntakeOptionsValidator>();
        services.AddSingleton<IValidateOptions<ProcessingOptions>, ProcessingOptionsValidator>();
        services.AddSingleton<IValidateOptions<StorageOptions>, StorageOptionsValidator>();
        #endregion

        services.TryAddSingleton(TimeProvider.System);

        // Azure SDK clients are thread-safe and meant to be reused: one of each for the process.
        services.AddSingleton(provider => StorageClients.CreateQueueService(Storage(provider)));
        services.AddSingleton(provider => StorageClients.CreateTableService(Storage(provider)));
        services.AddSingleton(provider =>
            provider.GetRequiredService<TableServiceClient>().GetTableClient(TableNames.Requests));
        services.AddSingleton<IRequestQueue>(provider =>
        {
            var queues = provider.GetRequiredService<QueueServiceClient>();
            return new StorageRequestQueue(
                queues.GetQueueClient(QueueNames.Requests),
                queues.GetQueueClient(QueueNames.Poison),
                provider.GetRequiredService<IOptions<IntakeOptions>>());
        });

        services.AddSingleton<IIdempotencyStore, TableIdempotencyStore>();
        services.AddSingleton<SubmissionValidator>();
        services.AddSingleton<IWorkHandler, ExportJobHandler>();
        services.AddSingleton<RequestProcessor>();
        return services;
    }

    private static StorageOptions Storage(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<StorageOptions>>().Value;
}
