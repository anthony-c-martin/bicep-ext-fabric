namespace Bicep.Extension.Fabric.Handlers;

public sealed class ItemConnectionsHandler : FabricResourceHandlerBase<ItemConnections, ItemConnectionsIdentifiers>
{
    protected override Task<ResourceResponse> Preview(ResourceRequest request, CancellationToken cancellationToken)
        => Task.FromResult(GetResponse(request));

    protected override Task<ResourceResponse> CreateOrUpdate(ResourceRequest request, CancellationToken cancellationToken)
        => throw new ResourceErrorException("ResourceNotProvisionable", "Reference ItemConnections as an 'existing' resource to discover item connections.");

    protected override Task<ResourceResponse> Delete(ReferenceRequest request, CancellationToken cancellationToken)
        => throw new ResourceErrorException("ResourceNotProvisionable", "ItemConnections is read-only.");

    protected override Task<ResourceResponse> Get(ReferenceRequest request, CancellationToken cancellationToken)
        => HandleRequest(request, async client =>
        {
            var workspaceId = ParseGuid(request.Identifiers.WorkspaceId, "workspaceId");
            var itemId = ParseGuid(request.Identifiers.ItemId, "itemId");
            var connections = new List<ItemConnectionInfo>();
            await foreach (var connection in client.Core.Items.ListItemConnectionsAsync(workspaceId, itemId, cancellationToken: cancellationToken))
            {
                connections.Add(new()
                {
                    Id = connection.Id?.ToString(),
                    DisplayName = connection.DisplayName,
                    GatewayId = connection.GatewayId?.ToString(),
                    ConnectivityType = connection.ConnectivityType.ToString(),
                    Type = connection.ConnectionDetails?.Type,
                });
            }

            return GetResponse(request, properties: new ItemConnections
            {
                WorkspaceId = workspaceId.ToString(),
                ItemId = itemId.ToString(),
                Connections = connections.ToArray(),
            });
        });

    protected override ItemConnectionsIdentifiers GetIdentifiers(ItemConnections properties)
        => new() { WorkspaceId = properties.WorkspaceId, ItemId = properties.ItemId };
}
