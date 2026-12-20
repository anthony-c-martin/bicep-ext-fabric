using Microsoft.Fabric.Api;
using Microsoft.Fabric.Api.Core.Models;

namespace Bicep.Extension.Fabric.Handlers;

public sealed class ItemJobHandler : FabricResourceHandlerBase<ItemJob, ItemJobIdentifiers>
{
    protected override Task<ResourceResponse> Preview(ResourceRequest request, CancellationToken cancellationToken)
    {
        Validate(request.Properties);
        return Task.FromResult(GetResponse(request));
    }

    private static void Validate(ItemJob job)
    {
        ParseGuid(job.WorkspaceId, "workspaceId");
        ParseGuid(job.ItemId, "itemId");
        ParseOptionalGuid(job.JobInstanceId, "jobInstanceId");
        if (job.TimeoutSeconds is < 1 or > 3600)
        {
            throw new ResourceErrorException("InvalidTimeout", "timeoutSeconds must be between 1 and 3600.", "timeoutSeconds");
        }
        if (job.Execute == true && job.JobInstanceId is not null)
        {
            throw new ResourceErrorException("ConflictingProperties", "Do not set execute to true when monitoring a jobInstanceId.", "execute");
        }
        if (job.Execute == true && string.IsNullOrWhiteSpace(job.JobType))
        {
            throw new ResourceErrorException("MissingProperty", "jobType is required when execute is true.", "jobType");
        }
        if (job.WaitForCompletion == true && job.Execute != true && job.JobInstanceId is null)
        {
            throw new ResourceErrorException("MissingIdentifier", "Waiting requires jobInstanceId or execute: true.", "jobInstanceId");
        }
    }

    protected override Task<ResourceResponse> CreateOrUpdate(ResourceRequest request, CancellationToken cancellationToken)
        => HandleRequest(request, async client =>
        {
            var job = request.Properties;
            Validate(job);
            var workspaceId = ParseGuid(job.WorkspaceId, "workspaceId");
            var itemId = ParseGuid(job.ItemId, "itemId");
            var instanceId = ParseOptionalGuid(job.JobInstanceId, "jobInstanceId");
            if (job.Execute == true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var response = await client.Core.JobScheduler.RunOnDemandItemJobAsync(
                    workspaceId, itemId, job.JobType, new RunOnDemandItemJobRequest(), cancellationToken);
                response.Headers.TryGetValue("Location", out var location);
                instanceId = ParseLocation(location);
                job.JobInstanceId = instanceId.ToString();
                job.Execute = false;
                if (job.WaitForCompletion != true)
                {
                    return GetResponse(request);
                }
            }

            if (instanceId is Guid id)
            {
                await Monitor(client, workspaceId, itemId, id, job, cancellationToken);
            }

            return GetResponse(request);
        });

    protected override Task<ResourceResponse> Get(ReferenceRequest request, CancellationToken cancellationToken)
        => HandleRequest(request, async client =>
        {
            var ids = request.Identifiers;
            var job = new ItemJob { WorkspaceId = ids.WorkspaceId, ItemId = ids.ItemId, JobInstanceId = ids.JobInstanceId };
            await Monitor(client, ParseGuid(ids.WorkspaceId, "workspaceId"), ParseGuid(ids.ItemId, "itemId"),
                RequireGuid(ids.JobInstanceId, "job instance ID"), job, cancellationToken);
            return GetResponse(request, properties: job);
        });

    protected override Task<ResourceResponse> Delete(ReferenceRequest request, CancellationToken cancellationToken)
        => throw new ResourceErrorException("ResourceNotProvisionable", "ItemJob does not cancel or delete Fabric job instances.");

    protected override ItemJobIdentifiers GetIdentifiers(ItemJob properties)
        => new() { WorkspaceId = properties.WorkspaceId, ItemId = properties.ItemId, JobInstanceId = properties.JobInstanceId };

    private static Guid ParseLocation(string? location)
    {
        if (Uri.TryCreate(new Uri("https://api.fabric.microsoft.com/"), location, out var uri)
            && Guid.TryParse(uri.AbsolutePath.TrimEnd('/').Split('/')[^1], out var id))
        {
            return id;
        }

        throw new ResourceErrorException("MissingJobInstanceId", "Fabric accepted the job without a usable Location header. Check the run in Fabric before resubmitting.");
    }

    private static async Task Monitor(FabricClient client, Guid workspaceId, Guid itemId, Guid id, ItemJob job, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(job.TimeoutSeconds ?? 300));
        try
        {
            while (true)
            {
                var result = (await client.Core.JobScheduler.GetItemJobInstanceAsync(workspaceId, itemId, id, timeout.Token)).Value;
                job.JobType = result.JobType ?? job.JobType;
                job.Status = result.Status?.ToString();
                job.StartTimeUtc = result.StartTimeUtc;
                job.EndTimeUtc = result.EndTimeUtc;
                job.RootActivityId = result.RootActivityId?.ToString();
                job.FailureCode = result.FailureReason?.ErrorCode;
                if (job.WaitForCompletion != true || result.Status == ItemJobStatus.Completed)
                {
                    return;
                }
                if (result.Status == ItemJobStatus.Failed || result.Status == ItemJobStatus.Cancelled || result.Status == ItemJobStatus.Deduped)
                {
                    throw new ResourceErrorException("JobNotCompleted", $"Fabric job {id} ended with status {job.Status}.");
                }

                await Task.Delay(TimeSpan.FromSeconds(5), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new ResourceErrorException("JobTimeout", $"Timed out monitoring Fabric job {id}. The job was not cancelled. Resume monitoring using jobInstanceId.");
        }
    }
}
