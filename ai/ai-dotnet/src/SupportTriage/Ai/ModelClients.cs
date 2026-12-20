using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace SupportTriage.Ai;

/// <summary>The three model sources. Each returns an <see cref="IChatClient"/>; nothing above this file knows which.</summary>
public static class ModelClients
{
    /// <summary>The scope Microsoft documents for Azure OpenAI tokens issued by Microsoft Entra ID.</summary>
    public const string AzureOpenAIScope = "https://ai.azure.com/.default";

    public static IChatClient Create(ModelSettings settings) => settings.Provider switch
    {
        ModelProvider.Offline => new OfflineChatClient(),
        ModelProvider.OpenAI => OpenAI(settings.Model, settings.ApiKey!, settings.Endpoint),
        ModelProvider.AzureOpenAI => AzureOpenAI(settings.Endpoint!, settings.Model, new DefaultAzureCredential()),
        _ => throw new ArgumentOutOfRangeException(nameof(settings)),
    };

    #region azure-openai-client
    /// <param name="resource">https://&lt;your-resource&gt;.openai.azure.com/</param>
    /// <param name="deployment">The deployment name. On the v1 endpoint it is sent as the model.</param>
    /// <param name="credential">DefaultAzureCredential in the app; a test double in the tests.</param>
    public static IChatClient AzureOpenAI(
        Uri resource, string deployment, TokenCredential credential, PipelineTransport? transport = null)
    {
        var options = new OpenAIClientOptions
        {
            Endpoint = new Uri(resource, "openai/v1/"),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0), // RetryingChatClient is the only retry layer
            NetworkTimeout = TimeSpan.FromSeconds(30),
        };
        if (transport is not null)
        {
            options.Transport = transport;
        }

        // A token from Microsoft Entra ID on every request. No key is stored anywhere.
#pragma warning disable OPENAI001 // Microsoft's own sample suppresses this for the token-policy constructor.
        var chat = new ChatClient(deployment, new BearerTokenPolicy(credential, AzureOpenAIScope), options);
#pragma warning restore OPENAI001
        return chat.AsIChatClient();
    }
    #endregion

    #region openai-client
    /// <param name="apiKey">From user-secrets or an environment variable, never from a committed file.</param>
    public static IChatClient OpenAI(string model, string apiKey, Uri? endpoint = null, PipelineTransport? transport = null)
    {
        var options = new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = TimeSpan.FromSeconds(30),
        };
        if (endpoint is not null)
        {
            options.Endpoint = endpoint;
        }

        if (transport is not null)
        {
            options.Transport = transport;
        }

        return new ChatClient(model, new ApiKeyCredential(apiKey), options).AsIChatClient();
    }
    #endregion
}
