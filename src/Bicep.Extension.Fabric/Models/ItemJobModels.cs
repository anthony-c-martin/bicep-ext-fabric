using Azure.Bicep.Types.Concrete;
using Bicep.Local.Extension.Types.Attributes;

namespace Bicep.Extension.Fabric.Models;

public class ItemJobIdentifiers
{
    [TypeProperty("The workspace ID", ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.Required)]
    public string WorkspaceId { get; set; } = string.Empty;

    [TypeProperty("The item ID", ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.Required)]
    public string ItemId { get; set; } = string.Empty;

    [TypeProperty("The Fabric job instance ID. Supply this to monitor a previous run without submitting another.", ObjectTypePropertyFlags.Identifier)]
    public string? JobInstanceId { get; set; }
}

[ResourceType("ItemJob")]
public class ItemJob : ItemJobIdentifiers
{
    [TypeProperty("The Fabric job type, such as Execute. Required for execution.")]
    public string? JobType { get; set; }

    [TypeProperty("Submit a new job on every deployment. Defaults to false. The extension does not persist previous runs.")]
    public bool? Execute { get; set; }

    [TypeProperty("Wait for completion and fail on failure, cancellation, deduplication or timeout. Defaults to false.")]
    public bool? WaitForCompletion { get; set; }

    [TypeProperty("Maximum wait in seconds (1–3600, default 300). Timing out does not cancel the Fabric job.")]
    public int? TimeoutSeconds { get; set; }

    [TypeProperty("The last observed Fabric job status", ObjectTypePropertyFlags.ReadOnly)]
    public string? Status { get; set; }

    [TypeProperty("The run's start time in UTC", ObjectTypePropertyFlags.ReadOnly)]
    public string? StartTimeUtc { get; set; }

    [TypeProperty("The run's end time in UTC", ObjectTypePropertyFlags.ReadOnly)]
    public string? EndTimeUtc { get; set; }

    [TypeProperty("The Fabric root activity ID", ObjectTypePropertyFlags.ReadOnly)]
    public string? RootActivityId { get; set; }

    [TypeProperty("The Fabric job failure code", ObjectTypePropertyFlags.ReadOnly)]
    public string? FailureCode { get; set; }
}
