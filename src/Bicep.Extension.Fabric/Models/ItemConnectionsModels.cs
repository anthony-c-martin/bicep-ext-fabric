using Azure.Bicep.Types.Concrete;
using Bicep.Local.Extension.Types.Attributes;

namespace Bicep.Extension.Fabric.Models;

public class ItemConnectionsIdentifiers
{
    [TypeProperty("The workspace ID", ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.Required)]
    public string WorkspaceId { get; set; } = string.Empty;

    [TypeProperty("The item ID", ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.Required)]
    public string ItemId { get; set; } = string.Empty;
}

[ResourceType("ItemConnections")]
public class ItemConnections : ItemConnectionsIdentifiers
{
    [TypeProperty("The connections used by the item", ObjectTypePropertyFlags.ReadOnly)]
    public ItemConnectionInfo[]? Connections { get; set; }
}

public class ItemConnectionInfo
{
    [TypeProperty("The connection ID, if available", ObjectTypePropertyFlags.ReadOnly)]
    public string? Id { get; set; }

    [TypeProperty("The connection display name", ObjectTypePropertyFlags.ReadOnly)]
    public string? DisplayName { get; set; }

    [TypeProperty("The gateway ID, if applicable", ObjectTypePropertyFlags.ReadOnly)]
    public string? GatewayId { get; set; }

    [TypeProperty("The connectivity type", ObjectTypePropertyFlags.ReadOnly)]
    public string? ConnectivityType { get; set; }

    [TypeProperty("The data source type", ObjectTypePropertyFlags.ReadOnly)]
    public string? Type { get; set; }
}
