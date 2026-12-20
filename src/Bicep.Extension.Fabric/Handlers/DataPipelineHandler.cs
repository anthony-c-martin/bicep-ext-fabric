using Microsoft.Fabric.Api.Core.Models;

namespace Bicep.Extension.Fabric.Handlers;

public sealed class DataPipelineHandler : FabricItemHandlerBase<DataPipeline>
{
    protected override ItemType FabricItemType => ItemType.DataPipeline;

    protected override FabricItemDefinition? ResolveDefinition(DataPipeline properties)
    {
        if (properties.Activities is not { } activities)
        {
            return base.ResolveDefinition(properties);
        }

        if (properties.Definition is not null)
        {
            throw new ResourceErrorException("InvalidPipeline", "Specify either activities or definition, not both.", "activities");
        }

        return BuildDefinition(properties.WorkspaceId, activities);
    }

    private static FabricItemDefinition BuildDefinition(string workspaceId, PipelineActivity[] activities)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<object>();
        foreach (var activity in activities)
        {
            if (string.IsNullOrWhiteSpace(activity.Name) || names.Contains(activity.Name))
            {
                throw new ResourceErrorException("InvalidPipeline", "Each activity needs a unique, nonempty name.", "activities");
            }

            var dependencies = activity.Dependencies ?? [];
            if (dependencies.Any(dependency => !names.Contains(dependency.Activity)))
            {
                throw new ResourceErrorException("InvalidPipeline", $"Dependencies of '{activity.Name}' must reference earlier activities.", "activities");
            }

            names.Add(activity.Name);
            result.Add(new
            {
                activity.Name,
                type = activity.Type.ToString(),
                dependsOn = dependencies.Select(dependency => new
                {
                    dependency.Activity,
                    dependencyConditions = new[] { (dependency.Condition ?? PipelineCondition.Succeeded).ToString() },
                }),
                typeProperties = GetTypeProperties(activity, workspaceId),
            });
        }

        return DataFactoryDefinition.Create("pipeline-content.json", new { properties = new { activities = result } });
    }

    private static object GetTypeProperties(PipelineActivity activity, string defaultWorkspaceId)
    {
        var hasFailure = activity.Message is not null || activity.ErrorCode is not null;
        var hasItem = activity.WorkspaceId is not null || activity.NotebookId is not null || activity.CopyJobId is not null;
        return activity.Type switch
        {
            PipelineActivityType.Wait when !hasItem && !hasFailure && activity.WaitTimeInSeconds is > 0
                => new { activity.WaitTimeInSeconds },
            PipelineActivityType.Fail when !hasItem && activity.WaitTimeInSeconds is null &&
                !string.IsNullOrWhiteSpace(activity.Message) && !string.IsNullOrWhiteSpace(activity.ErrorCode)
                => new { activity.Message, activity.ErrorCode },
            PipelineActivityType.InvokeCopyJob when !hasFailure && activity.WaitTimeInSeconds is null &&
                activity.NotebookId is null && activity.CopyJobId is { } copyJobId
                => new
                {
                    workspaceId = ParseGuid(activity.WorkspaceId ?? defaultWorkspaceId, "activities.workspaceId"),
                    copyJobId = ParseGuid(copyJobId, "activities.copyJobId"),
                },
            PipelineActivityType.TridentNotebook when !hasFailure && activity.WaitTimeInSeconds is null &&
                activity.CopyJobId is null && activity.NotebookId is { } notebookId
                => new
                {
                    workspaceId = ParseGuid(activity.WorkspaceId ?? defaultWorkspaceId, "activities.workspaceId"),
                    notebookId = ParseGuid(notebookId, "activities.notebookId"),
                },
            _ => throw new ResourceErrorException("InvalidPipeline", $"Missing or conflicting properties for {activity.Type} activity '{activity.Name}'.", "activities"),
        };
    }
}