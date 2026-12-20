using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bicep.Extension.Fabric.Handlers;

internal static class DataFactoryDefinition
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static FabricItemDefinition Create(string path, object content) => new()
    {
        Parts =
        [
            new FabricItemDefinitionPart
            {
                Path = path,
                Content = JsonSerializer.Serialize(content, Options),
            },
        ],
    };
}
