using Microsoft.Fabric.Api;
using Microsoft.Fabric.Api.Core.Models;

namespace Bicep.Extension.Fabric.Handlers;

internal interface IFabricItemHandlerMetadata
{
    string ItemTypeName { get; }
}

public abstract class FabricItemHandlerBase<TProperties> : FabricTypedItemHandlerBase<TProperties, Item>
    where TProperties : FabricItem, new()
{
    protected override async Task<Item> CreateItemAsync(FabricClient client, Guid workspaceId, TProperties properties, CancellationToken cancellationToken)
    {
        var create = new CreateItemRequest(properties.DisplayName, FabricItemType)
        {
            Description = properties.Description,
            FolderId = ParseOptionalGuid(properties.FolderId, "folderId"),
            Definition = properties.Definition is { } definition ? ToSdkDefinition(definition) : null,
        };

        return (await client.Core.Items.CreateItemAsync(workspaceId, create, cancellationToken)).Value;
    }

    protected override async Task<Item> UpdateItemAsync(FabricClient client, Guid workspaceId, Guid itemId, TProperties properties, CancellationToken cancellationToken)
        => (await client.Core.Items.UpdateItemAsync(workspaceId, itemId, new UpdateItemRequest
        {
            DisplayName = properties.DisplayName,
            Description = properties.Description,
        }, cancellationToken)).Value;

    protected override async Task<Item> GetItemAsync(FabricClient client, Guid workspaceId, Guid itemId, CancellationToken cancellationToken)
        => (await client.Core.Items.GetItemAsync(workspaceId, itemId, cancellationToken: cancellationToken)).Value;

    protected override async Task DeleteItemAsync(FabricClient client, Guid workspaceId, Guid itemId, CancellationToken cancellationToken)
    {
        var item = await GetItemAsync(client, workspaceId, itemId, cancellationToken);
        if (item.Type != FabricItemType)
        {
            throw new ResourceErrorException("ItemTypeMismatch", $"Expected {FabricItemType}, found {item.Type}.", "id");
        }

        await client.Core.Items.DeleteItemAsync(workspaceId, itemId, cancellationToken: cancellationToken);
    }

    protected override Task UpdateDefinitionAsync(FabricClient client, Guid workspaceId, Guid itemId, FabricItemDefinition definition, CancellationToken cancellationToken)
        => client.Core.Items.UpdateItemDefinitionAsync(workspaceId, itemId,
            new UpdateItemDefinitionRequest(ToSdkDefinition(definition)), cancellationToken: cancellationToken);

    private static ItemDefinition ToSdkDefinition(FabricItemDefinition definition)
        => new(definition.Parts.Select(part => new ItemDefinitionPart(part.Path, part.Payload, PayloadType.InlineBase64)))
        {
            Format = definition.Format,
        };

    protected override TProperties ToProperties(Item item, Guid workspaceId)
        => new()
        {
            WorkspaceId = (item.WorkspaceId ?? workspaceId).ToString(),
            Id = item.Id?.ToString(),
            DisplayName = item.DisplayName,
            Description = item.Description,
            FolderId = item.FolderId?.ToString(),
            Type = item.Type.ToString(),
        };
}
