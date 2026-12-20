using Microsoft.Fabric.Api;
using Microsoft.Fabric.Api.Core.Models;

namespace Bicep.Extension.Fabric.Handlers;

/// <summary>
/// Base class for handlers that manage a Fabric item through its workload-specific SDK client
/// (for example <c>client.Lakehouse.Items</c>) rather than the generic <c>client.Core.Items</c> client.
/// It implements the shared create/update/get/delete skeleton, folder moves, definition updates and
/// tag synchronisation, leaving each handler to supply only the workload-specific calls.
/// </summary>
public abstract class FabricTypedItemHandlerBase<TProperties, TItem> : FabricResourceHandlerBase<TProperties, FabricItemIdentifiers>, IFabricItemHandlerMetadata
    where TProperties : FabricItem
    where TItem : Item
{
    protected abstract ItemType FabricItemType { get; }

    string IFabricItemHandlerMetadata.ItemTypeName => FabricItemType.ToString();

    protected abstract Task<TItem> CreateItemAsync(FabricClient client, Guid workspaceId, TProperties properties, CancellationToken cancellationToken);

    protected abstract Task<TItem> UpdateItemAsync(FabricClient client, Guid workspaceId, Guid itemId, TProperties properties, CancellationToken cancellationToken);

    protected abstract Task<TItem> GetItemAsync(FabricClient client, Guid workspaceId, Guid itemId, CancellationToken cancellationToken);

    protected abstract Task DeleteItemAsync(FabricClient client, Guid workspaceId, Guid itemId, CancellationToken cancellationToken);

    protected abstract TProperties ToProperties(TItem item, Guid workspaceId);

    /// <summary>
    /// Applies an updated item definition. Only called when the user supplied a definition for an
    /// item that already exists; item types without a definition API leave this unimplemented.
    /// </summary>
    protected virtual Task UpdateDefinitionAsync(FabricClient client, Guid workspaceId, Guid itemId, FabricItemDefinition definition, CancellationToken cancellationToken)
        => throw new ResourceErrorException(
            "DefinitionNotSupported",
            $"The Fabric API does not support item definitions for {FabricItemType} items.",
            "definition");

    protected virtual FabricItemDefinition? ResolveDefinition(TProperties properties) => properties.Definition;

    private void Prepare(ResourceRequest request)
    {
        ValidateAuthentication(request.Config);
        var properties = request.Properties;
        ParseGuid(properties.WorkspaceId, "workspaceId");
        ParseOptionalGuid(properties.ExistingId, "existingId");
        ParseOptionalGuid(properties.FolderId, "folderId");
        foreach (var tag in properties.Tags ?? [])
        {
            ParseGuid(tag, "tags");
        }

        if (properties.MoveToRoot == true && properties.FolderId is not null)
        {
            throw new ResourceErrorException("InvalidConfiguration", "Specify either folderId or moveToRoot.");
        }

        properties.Definition = ResolveDefinition(properties);
        if (properties.Definition is not { } definition)
        {
            return;
        }

        if (properties is Lakehouse { Configuration: not null } or Eventhouse { Configuration: not null }
            or KQLDatabase { Configuration: not null } or SQLDatabase { Configuration: not null }
            or DigitalTwinBuilderFlow { Configuration: not null })
        {
            throw new ResourceErrorException("InvalidConfiguration", "Specify either configuration or definition, not both.", "definition");
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (definition.Parts.Length == 0)
        {
            throw new ResourceErrorException("InvalidDefinition", "Provide at least one definition part.", "definition.parts");
        }

        foreach (var part in definition.Parts)
        {
            if (string.IsNullOrWhiteSpace(part.Path) || !paths.Add(part.Path) || (part.Content is null) == (part.Payload is null))
            {
                throw new ResourceErrorException("InvalidDefinition", "Each part needs a unique path and exactly one of content or payload.", "definition.parts");
            }

            if (part.Content is { } text)
            {
                part.Payload = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));
                part.Content = null;
            }
            else if (System.Buffers.Text.Base64.IsValid(part.Payload) == false)
            {
                throw new ResourceErrorException("InvalidDefinition", "The definition payload must be base64.", "definition.parts");
            }
        }
    }

    protected override Task<ResourceResponse> Preview(ResourceRequest request, CancellationToken cancellationToken)
    {
        Prepare(request);
        return Task.FromResult(GetResponse(request));
    }

    protected override Task<ResourceResponse> CreateOrUpdate(ResourceRequest request, CancellationToken cancellationToken)
        => HandleRequest(request, async client =>
        {
            Prepare(request);
            var workspaceId = ParseGuid(request.Properties.WorkspaceId, "workspaceId");
            TItem result;

            var target = ParseOptionalGuid(request.Properties.ExistingId ?? request.Properties.Id, "existingId")
                ?? await FindUnique(client.Core.Items.ListItemsAsync(workspaceId, type: FabricItemType.ToString(), recursive: true, cancellationToken: cancellationToken),
                    item => item.Type == FabricItemType && string.Equals(item.DisplayName, request.Properties.DisplayName, StringComparison.OrdinalIgnoreCase),
                    item => item.Id, $"{FabricItemType} '{request.Properties.DisplayName}'");
            if (target is { } existingItemId)
            {
                result = await GetItemAsync(client, workspaceId, existingItemId, cancellationToken);
                if (result.Type != FabricItemType)
                {
                    throw new ResourceErrorException("ItemTypeMismatch", $"Expected {FabricItemType}, found {result.Type}.", "existingId");
                }

                var current = ToProperties(result, workspaceId);
                if (request.Properties is Lakehouse { Configuration: { } desired } && current is Lakehouse { Configuration: { } actual }
                    && desired.EnableSchemas != actual.EnableSchemas)
                {
                    throw new ResourceErrorException("IncompatibleChange", "Changing enableSchemas requires a new lakehouse.", "configuration.enableSchemas");
                }

                if (request.Properties is Warehouse { Configuration: { } warehouse } && current is Warehouse { CollationType: { } collation }
                    && warehouse.CollationType != collation)
                {
                    throw new ResourceErrorException("IncompatibleChange", "Changing collation requires a new warehouse.", "configuration.collationType");
                }

                if (request.Properties is KQLDatabase { Configuration: { } database } && current is KQLDatabase { Configuration: { } existingDatabase }
                    && (ParseGuid(database.EventhouseId, "configuration.eventhouseId") != ParseGuid(existingDatabase.EventhouseId, "configuration.eventhouseId")
                        || (database.DatabaseType ?? KQLDatabaseType.ReadWrite) != (existingDatabase.DatabaseType ?? KQLDatabaseType.ReadWrite)))
                {
                    throw new ResourceErrorException("IncompatibleChange", "Changing the parent eventhouse or database type requires a new KQL database.", "configuration");
                }

                if (request.Properties is SQLDatabase && result.DisplayName != request.Properties.DisplayName)
                {
                    throw new ResourceErrorException("IncompatibleChange", "A SQL database cannot be renamed through this extension.", "displayName");
                }

                if (request.Properties is VariableLibrary or WarehouseSnapshot || result.DisplayName != request.Properties.DisplayName ||
                    request.Properties.Description is not null && result.Description != request.Properties.Description)
                {
                    result = await UpdateItemAsync(client, workspaceId, existingItemId, request.Properties, cancellationToken);
                }

                var folder = ParseOptionalGuid(request.Properties.FolderId, "folderId");
                var move = (folder is not null || request.Properties.MoveToRoot == true) && result.FolderId != folder;
                if (move)
                {
                    await client.Core.Items.MoveItemAsync(
                        workspaceId,
                        existingItemId,
                        new MoveItemRequest { TargetFolderId = folder },
                        cancellationToken);
                }

                if (request.Properties.Definition is { } definition)
                {
                    await UpdateDefinitionAsync(client, workspaceId, existingItemId, definition, cancellationToken);
                }

                if (move || request.Properties.Definition is not null)
                {
                    result = await GetItemAsync(client, workspaceId, existingItemId, cancellationToken);
                }
            }
            else
            {
                result = await CreateItemAsync(client, workspaceId, request.Properties, cancellationToken);
            }

            var properties = ToProperties(result, workspaceId);
            properties.Tags = ToTagIds(result);

            if (request.Properties.Tags is { } desiredTags)
            {
                properties.Tags = await SyncTagsAsync(
                    client,
                    workspaceId,
                    RequireGuid(properties.Id, $"{FabricItemType} ID"),
                    desiredTags,
                    properties.Tags ?? [],
                    cancellationToken);
            }

            return BuildResponse(request.Type, request.ApiVersion, properties);
        });

    protected override Task<ResourceResponse> Get(ReferenceRequest request, CancellationToken cancellationToken)
        => HandleRequest(request, async client =>
        {
            var workspaceId = ParseGuid(request.Identifiers.WorkspaceId, "workspaceId");
            var itemId = RequireGuid(request.Identifiers.Id, $"{FabricItemType} ID");
            var result = await GetItemAsync(client, workspaceId, itemId, cancellationToken);
            if (result.Type != FabricItemType)
            {
                throw new ResourceErrorException("ItemTypeMismatch", $"Expected {FabricItemType}, found {result.Type}.", "id");
            }

            var properties = ToProperties(result, workspaceId);
            properties.Tags = ToTagIds(result);
            if (request.Config.IncludeDefinitions == true && properties is not (Warehouse or WarehouseSnapshot or MLExperiment or MLModel))
            {
                var definition = (await client.Core.Items.GetItemDefinitionAsync(workspaceId, itemId, cancellationToken: cancellationToken)).Value.Definition;
                properties.Definition = new FabricItemDefinition
                {
                    Format = definition.Format,
                    Parts = definition.Parts.Select(part => new FabricItemDefinitionPart { Path = part.Path, Payload = part.Payload }).ToArray(),
                };
            }

            return BuildResponse(request.Type, request.ApiVersion, properties);
        });

    protected override Task<ResourceResponse> Delete(ReferenceRequest request, CancellationToken cancellationToken)
        => HandleRequest(request, async client =>
        {
            await DeleteItemAsync(
                client,
                ParseGuid(request.Identifiers.WorkspaceId, "workspaceId"),
                RequireGuid(request.Identifiers.Id, $"{FabricItemType} ID"),
                cancellationToken);

            return GetResponse(request, properties: null);
        });

    protected override FabricItemIdentifiers GetIdentifiers(TProperties properties)
        => new()
        {
            WorkspaceId = properties.WorkspaceId,
            Id = properties.Id,
        };

    protected ResourceResponse BuildResponse(string type, string? apiVersion, TProperties properties)
        => new()
        {
            Type = type,
            ApiVersion = apiVersion,
            Properties = properties,
            Identifiers = GetIdentifiers(properties),
        };
}
