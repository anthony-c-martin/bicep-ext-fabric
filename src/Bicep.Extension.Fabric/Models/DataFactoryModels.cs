using Azure.Bicep.Types.Concrete;
using Bicep.Local.Extension.Types.Attributes;

namespace Bicep.Extension.Fabric.Models;

[ResourceType("DataBuildToolJob")]
public class DataBuildToolJob : FabricItem;

public partial class DataPipeline
{
    [TypeProperty("Pipeline activities. Use definition instead for other activity types or advanced settings.")]
    public PipelineActivity[]? Activities { get; set; }
}

public enum PipelineActivityType
{
    Wait,
    InvokeCopyJob,
    TridentNotebook,
    Fail,
}

public class PipelineActivity
{
    [TypeProperty("Unique activity name", ObjectTypePropertyFlags.Required)]
    public required string Name { get; set; }

    [TypeProperty("The activity to run", ObjectTypePropertyFlags.Required)]
    public required PipelineActivityType Type { get; set; }

    [TypeProperty("Conditions on activities declared earlier in this list")]
    public PipelineDependency[]? Dependencies { get; set; }

    [TypeProperty("Workspace containing the copy job or notebook. Defaults to the pipeline workspace.")]
    public string? WorkspaceId { get; set; }

    [TypeProperty("Copy job ID for InvokeCopyJob")]
    public string? CopyJobId { get; set; }

    [TypeProperty("Notebook ID for TridentNotebook")]
    public string? NotebookId { get; set; }

    [TypeProperty("Positive duration for Wait")]
    public int? WaitTimeInSeconds { get; set; }

    [TypeProperty("Error message for Fail")]
    public string? Message { get; set; }

    [TypeProperty("Error code for Fail")]
    public string? ErrorCode { get; set; }
}

public enum PipelineCondition
{
    Succeeded,
    Failed,
    Skipped,
    Completed,
}

public class PipelineDependency
{
    [TypeProperty("Name of the predecessor activity", ObjectTypePropertyFlags.Required)]
    public required string Activity { get; set; }

    [TypeProperty("When to run after the predecessor. Defaults to Succeeded.")]
    public PipelineCondition? Condition { get; set; }
}

public partial class CopyJob
{
    [TypeProperty("Batch table copy settings. Use definition instead for CDC or other connectors.")]
    public CopyJobConfiguration? Configuration { get; set; }
}

public class CopyJobConfiguration
{
    [TypeProperty("Source database or lakehouse", ObjectTypePropertyFlags.Required)]
    public required CopyJobEndpoint Source { get; set; }

    [TypeProperty("Destination lakehouse", ObjectTypePropertyFlags.Required)]
    public required CopyJobLakehouse Destination { get; set; }

    [TypeProperty("Tables to copy", ObjectTypePropertyFlags.Required)]
    public required CopyJobTable[] Tables { get; set; }
}

public class CopyJobEndpoint
{
    [TypeProperty("Source lakehouse. Specify either lakehouse or azureSql.")]
    public CopyJobLakehouse? Lakehouse { get; set; }

    [TypeProperty("Source Azure SQL database. Specify either lakehouse or azureSql.")]
    public CopyJobAzureSql? AzureSql { get; set; }
}

public class CopyJobLakehouse
{
    [TypeProperty("Lakehouse ID", ObjectTypePropertyFlags.Required)]
    public required string LakehouseId { get; set; }

    [TypeProperty("Workspace containing the lakehouse. Defaults to the copy job workspace.")]
    public string? WorkspaceId { get; set; }
}

public class CopyJobAzureSql
{
    [TypeProperty("Existing Fabric connection ID", ObjectTypePropertyFlags.Required)]
    public required string ConnectionId { get; set; }

    [TypeProperty("Source database name", ObjectTypePropertyFlags.Required)]
    public required string Database { get; set; }
}

public enum CopyJobWriteBehavior
{
    Append,
    Overwrite,
}

public class CopyJobTable
{
    [TypeProperty("Source table name", ObjectTypePropertyFlags.Required)]
    public required string SourceTable { get; set; }

    [TypeProperty("Source schema")]
    public string? SourceSchema { get; set; }

    [TypeProperty("Destination table name. Defaults to sourceTable.")]
    public string? DestinationTable { get; set; }

    [TypeProperty("Destination schema")]
    public string? DestinationSchema { get; set; }

    [TypeProperty("How to write the destination table", ObjectTypePropertyFlags.Required)]
    public required CopyJobWriteBehavior WriteBehavior { get; set; }
}
