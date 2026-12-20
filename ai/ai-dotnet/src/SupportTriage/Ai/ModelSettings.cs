using Microsoft.Extensions.Configuration;

namespace SupportTriage.Ai;

public enum ModelProvider { Offline, OpenAI, AzureOpenAI }

#region config-guard
/// <summary>Which model to call and how. Read once at start; a bad value stops the app before any request.</summary>
public sealed record ModelSettings(ModelProvider Provider, string Model, Uri? Endpoint, string? ApiKey)
{
    /// <param name="configuration">Everything the host loaded: files, user-secrets, environment.</param>
    /// <param name="committedFile">appsettings.json alone, the file that travels with the code.</param>
    public static ModelSettings Load(IConfiguration configuration, IConfiguration committedFile)
    {
        if (!string.IsNullOrEmpty(committedFile["Model:ApiKey"]))
        {
            throw new InvalidOperationException(
                "Model:ApiKey is set in appsettings.json, which is committed with the code. " +
                "Remove it and use dotnet user-secrets or the Model__ApiKey environment variable.");
        }

        var section = configuration.GetSection("Model");
        if (!Enum.TryParse<ModelProvider>(section["Provider"] ?? nameof(ModelProvider.Offline), true, out var provider))
        {
            throw new InvalidOperationException("Model:Provider must be Offline, OpenAI or AzureOpenAI.");
        }

        var settings = new ModelSettings(provider, section["Model"] ?? "", ParseEndpoint(section["Endpoint"]), section["ApiKey"]);
        settings.Validate();
        return settings;
    }

    private void Validate()
    {
        switch (Provider)
        {
            case ModelProvider.AzureOpenAI when ApiKey is not null:
                throw new InvalidOperationException(
                    "Azure OpenAI is called with Microsoft Entra ID only. Remove Model:ApiKey.");
            case ModelProvider.AzureOpenAI when Endpoint?.Scheme != Uri.UriSchemeHttps:
                throw new InvalidOperationException(
                    "Model:Endpoint must be your resource's https endpoint, https://<your-resource>.openai.azure.com/.");
            case ModelProvider.OpenAI when string.IsNullOrWhiteSpace(ApiKey):
                throw new InvalidOperationException(
                    "Set Model:ApiKey with dotnet user-secrets or the Model__ApiKey environment variable.");
            case ModelProvider.AzureOpenAI or ModelProvider.OpenAI when string.IsNullOrWhiteSpace(Model):
                throw new InvalidOperationException("Model:Model must name the model, or the Azure deployment.");
        }
    }

    private static Uri? ParseEndpoint(string? value) =>
        value is null ? null
        : !value.Contains('<') && Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri
        : throw new InvalidOperationException($"Model:Endpoint is not a URL: '{value}'. Replace the placeholder.");

    /// <summary>A record prints every property. This one prints whether a key is set, never the key.</summary>
    public override string ToString() =>
        $"{Provider}, model '{Model}', endpoint {Endpoint?.ToString() ?? "default"}, key {(ApiKey is null ? "not set" : "set")}";
}
#endregion
