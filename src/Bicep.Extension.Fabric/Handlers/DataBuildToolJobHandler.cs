using Microsoft.Fabric.Api.Core.Models;

namespace Bicep.Extension.Fabric.Handlers;

public sealed class DataBuildToolJobHandler : FabricItemHandlerBase<DataBuildToolJob>
{
    protected override ItemType FabricItemType => ItemType.DataBuildToolJob;
}
