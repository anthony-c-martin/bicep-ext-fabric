using System.Globalization;
using Azure;
using Bicep.Local.Extension.Host.Handlers;
using Microsoft.Fabric.Api;
using Microsoft.Fabric.Api.Core.Models;

namespace Bicep.Extension.Fabric.Handlers;

public abstract class FabricResourceHandlerBase<TProperties, TIdentifiers> : TypedResourceHandler<TProperties, TIdentifiers, Configuration>
    where TProperties : class
    where TIdentifiers : class
{
    internal FabricClientFactory ClientFactory { get; init; } = FabricClientFactory.Shared;

    protected static void ValidateAuthentication(Configuration config)
    {
        if (config.AccessToken is not null && (string.IsNullOrWhiteSpace(config.AccessToken) || config.UseDefaultAzureCredential == true)
            || config.AccessToken is null && config.UseDefaultAzureCredential == false)
        {
            throw new ResourceErrorException("InvalidConfiguration", "Supply a nonempty accessToken or use DefaultAzureCredential, not both.");
        }
    }

    protected static async Task<Guid?> FindUnique<T>(IAsyncEnumerable<T> candidates, Func<T, bool> matches, Func<T, Guid?> id, string description)
    {
        Guid? found = null;
        await foreach (var candidate in candidates)
        {
            if (!matches(candidate))
            {
                continue;
            }

            var current = id(candidate) ?? throw new ResourceErrorException("InvalidResponse", $"Missing ID for {description}.");
            if (found is not null && found != current)
            {
                throw new ResourceErrorException("AmbiguousResource", $"Multiple matches for {description}. Specify a unique target before deploying.");
            }

            found = current;
        }

        return found;
    }

    protected async Task<ResourceResponse> HandleRequest(
        ResourceBase resource,
        Func<FabricClient, Task<ResourceResponse>> operation)
    {
        try
        {
            ValidateAuthentication(resource.Config);
            FabricClient client;
            try
            {
                client = ClientFactory.Create(resource.Config);
            }
            catch (ArgumentException) when (resource.Config.AccessToken is not null)
            {
                throw new ResourceErrorException("AuthenticationFailed", "Provide a valid Fabric access token.", "accessToken");
            }
            return await operation(client);
        }
        catch (Azure.Identity.AuthenticationFailedException)
        {
            throw new ResourceErrorException("AuthenticationFailed", "Check the Azure login or workload identity used to access Fabric.");
        }
        catch (RequestFailedException exception)
        {
            var code = exception.Status switch
            {
                401 => "AuthenticationFailed",
                403 => "AuthorizationFailed",
                404 => "ResourceNotFound",
                408 or 504 => "OperationTimedOut",
                0 or 429 or >= 500 => "ServiceUnavailable",
                _ => exception.ErrorCode ?? "FabricApiError",
            };
            var requestId = exception.GetRawResponse()?.Headers.TryGetValue("x-ms-request-id", out var value) == true ? value : null;
            throw new ResourceErrorException(code, $"Fabric request failed (HTTP {exception.Status}, {exception.ErrorCode ?? code})."
                + (requestId is null ? "" : $" Request ID: {requestId}."));
        }
        catch (TimeoutException)
        {
            throw new ResourceErrorException("OperationTimedOut", "Fabric did not complete the operation in time. Verify its status before retrying.");
        }
        catch (Exception exception) when (exception is HttpRequestException ||
            exception is AggregateException aggregate && aggregate.Flatten().InnerExceptions.All(e => e is RequestFailedException or HttpRequestException or TimeoutException))
        {
            throw new ResourceErrorException("ServiceUnavailable", "Cannot reach Fabric. Check connectivity and retry.");
        }
    }

    // ResourceErrorException is nested inside the generic ResourceHandler base, so these helpers
    // cannot live in a standalone static class. They deliberately avoid the ParseId/RequireId/
    // ParseDouble names that several handlers still declare privately, to avoid hiding them.
    protected static Guid ParseGuid(string value, string target)
        => Guid.TryParse(value, out var result)
            ? result
            : throw new ResourceErrorException("InvalidIdentifier", $"'{value}' is not a valid GUID.", target);

    protected static Guid? ParseOptionalGuid(string? value, string target)
        => value is null ? null : ParseGuid(value, target);

    protected static Guid RequireGuid(string? id, string description)
        => id is null
            ? throw new ResourceErrorException("MissingIdentifier", $"The {description} is required for this operation.")
            : ParseGuid(id, "id");

    protected static double ParseInvariantDouble(string value, string target)
        => double.TryParse(value, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new ResourceErrorException("InvalidNumber", $"'{value}' is not a valid number.", target);

    protected static DateTimeOffset ParseTimestamp(string value, string target)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var result)
            ? result
            : throw new ResourceErrorException("InvalidDateTime", $"'{value}' is not a valid ISO 8601 date and time.", target);

    protected static string[]? ToTagIds(Item item)
        => item.Tags is { Count: > 0 } tags
            ? tags.Select(tag => tag.Id.ToString()).ToArray()
            : null;

    /// <summary>
    /// Reconciles the tags applied to an item with the declared set, and returns the resulting set.
    /// </summary>
    protected static async Task<string[]> SyncTagsAsync(
        FabricClient client,
        Guid workspaceId,
        Guid itemId,
        string[] desiredTags,
        string[] currentTags,
        CancellationToken cancellationToken)
    {
        var desired = desiredTags.Select(tag => ParseGuid(tag, "tags")).Distinct().ToList();
        var current = currentTags.Select(tag => ParseGuid(tag, "tags")).Distinct().ToList();

        var removed = current.Except(desired).ToList();
        if (removed.Count > 0)
        {
            await client.Core.Tags.UnapplyTagsAsync(workspaceId, itemId, new UnapplyTagsRequest(removed), cancellationToken);
        }

        var added = desired.Except(current).ToList();
        if (added.Count > 0)
        {
            await client.Core.Tags.ApplyTagsAsync(workspaceId, itemId, new ApplyTagsRequest(added), cancellationToken);
        }

        return desired.Select(tag => tag.ToString()).ToArray();
    }
}
