using Azure.Core.Pipeline;
using Azure.Identity;
using Microsoft.Fabric.Api;

namespace Bicep.Extension.Fabric.Handlers;

internal sealed class FabricClientFactory(params HttpPipelinePolicy[] policies)
{
    internal static FabricClientFactory Shared { get; } = new();

    private readonly Lazy<FabricClient> defaultClient = new(() =>
        new FabricClient(new DefaultAzureCredential(), customPolicies: policies));

    public FabricClient Create(Configuration configuration)
        => configuration.AccessToken is { } token
            ? new FabricClient(token, customPolicies: policies)
            : defaultClient.Value;
}
