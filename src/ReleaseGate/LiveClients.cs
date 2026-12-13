using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace ReleaseGate;

/// <summary>Builds the live answer and judge clients from the provider settings.</summary>
public static class LiveClients
{
    public static (IChatClient Answer, IChatClient Judge) Create(ProviderSettings provider, Func<string, string?> environment)
    {
        var endpoint = provider.Endpoint ?? Required(environment, provider.EndpointVariable!);
        var options = new OpenAIClientOptions
        {
            Endpoint = new Uri(endpoint),
            NetworkTimeout = TimeSpan.FromSeconds(provider.TimeoutSeconds),
        };

        Func<string, IChatClient> client;
        if (provider.Auth == ProviderSettings.EntraAuth)
        {
            // Keyless sign-in to the OpenAI-compatible /openai/v1 endpoint:
            // https://learn.microsoft.com/azure/foundry/foundry-models/how-to/configure-entra-id
            // DefaultAzureCredential uses the pipeline's federated identity in CI and the developer's sign-in locally.
            var policy = new BearerTokenPolicy(new DefaultAzureCredential(), provider.TokenScope);
#pragma warning disable OPENAI001 // The authentication-policy constructor is marked experimental.
            client = model => new ChatClient(model, policy, options).AsIChatClient();
#pragma warning restore OPENAI001
        }
        else
        {
            var key = new ApiKeyCredential(Required(environment, provider.CredentialVariable!));
            client = model => new ChatClient(model, key, options).AsIChatClient();
        }

        return (client(provider.AnswerModel), client(provider.JudgeModel));
    }

    private static string Required(Func<string, string?> environment, string variable)
    {
        var value = environment(variable);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"The environment variable {variable} is not set.")
            : value;
    }
}
