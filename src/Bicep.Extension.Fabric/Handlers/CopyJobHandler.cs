using Microsoft.Fabric.Api.Core.Models;

namespace Bicep.Extension.Fabric.Handlers;

public sealed class CopyJobHandler : FabricItemHandlerBase<CopyJob>
{
    protected override ItemType FabricItemType => ItemType.CopyJob;

    protected override FabricItemDefinition? ResolveDefinition(CopyJob properties)
    {
        if (properties.Configuration is not { } configuration)
        {
            return base.ResolveDefinition(properties);
        }

        if (properties.Definition is not null)
        {
            throw new ResourceErrorException("InvalidCopyJob", "Specify either configuration or definition, not both.", "configuration");
        }

        return BuildDefinition(properties.WorkspaceId, configuration);
    }

    private static FabricItemDefinition BuildDefinition(string workspaceId, CopyJobConfiguration configuration)
    {
        object source = configuration.Source switch
        {
            { Lakehouse: { } lakehouse, AzureSql: null } => LakehouseConnection(lakehouse, workspaceId),
            { Lakehouse: null, AzureSql: { } sql } when !string.IsNullOrWhiteSpace(sql.Database) => new
            {
                type = "AzureSqlTable",
                connectionSettings = new
                {
                    type = "AzureSqlDatabase",
                    typeProperties = new { sql.Database },
                    externalReferences = new { connection = ParseGuid(sql.ConnectionId, "configuration.source.azureSql.connectionId") },
                },
            },
            _ => throw new ResourceErrorException("InvalidCopyJob", "Specify one source lakehouse or Azure SQL connection and database.", "configuration.source"),
        };

        if (configuration.Tables is not { Length: > 0 } || configuration.Tables.Any(table =>
            string.IsNullOrWhiteSpace(table.SourceTable) ||
            (table.DestinationTable is not null && string.IsNullOrWhiteSpace(table.DestinationTable))))
        {
            throw new ResourceErrorException("InvalidCopyJob", "Specify at least one table and use nonempty table names.", "configuration.tables");
        }

        return DataFactoryDefinition.Create("copyjob-content.json", new
        {
            properties = new
            {
                jobMode = "Batch",
                source,
                destination = LakehouseConnection(configuration.Destination, workspaceId),
            },
            activities = configuration.Tables.Select(table => new
            {
                properties = new
                {
                    source = new { datasetSettings = new { schema = table.SourceSchema, table = table.SourceTable } },
                    destination = new
                    {
                        writeBehavior = table.WriteBehavior.ToString(),
                        datasetSettings = new { schema = table.DestinationSchema, table = table.DestinationTable ?? table.SourceTable },
                    },
                    translator = new { type = "TabularTranslator" },
                    typeConversionSettings = new { typeConversion = new { allowDataTruncation = false, treatBooleanAsNumber = false } },
                },
            }),
        });
    }

    private static object LakehouseConnection(CopyJobLakehouse lakehouse, string defaultWorkspaceId) => new
    {
        type = "LakehouseTable",
        connectionSettings = new
        {
            type = "Lakehouse",
            typeProperties = new
            {
                workspaceId = ParseGuid(lakehouse.WorkspaceId ?? defaultWorkspaceId, "configuration.workspaceId"),
                artifactId = ParseGuid(lakehouse.LakehouseId, "configuration.lakehouseId"),
                rootFolder = "Tables",
            },
        },
    };
}