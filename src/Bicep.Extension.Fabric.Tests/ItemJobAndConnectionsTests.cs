using System.Net;
using System.Net.Http.Json;
using Bicep.Extension.Fabric.Handlers;

namespace Bicep.Extension.Fabric.Tests;

[TestClass]
public sealed class ItemJobAndConnectionsTests
{
    private readonly Guid workspaceId = Guid.NewGuid();
    private readonly Guid itemId = Guid.NewGuid();
    private readonly Guid jobInstanceId = Guid.NewGuid();

    [TestMethod]
    public async Task Preview_and_disabled_deployments_never_submit_jobs()
    {
        using var policy = new OfflinePolicy(_ => throw new InvalidOperationException("Unexpected Fabric request"));
        var handler = new ItemJobHandler { ClientFactory = new(policy) };
        var preview = await HandlerHarness.PreviewAsync(handler, "ItemJob", new { workspaceId, itemId, execute = true, jobType = "Execute" });
        Assert.IsTrue(preview.ResourceProperties().GetProperty("execute").GetBoolean());
        var result = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJob", new { workspaceId, itemId, jobType = "Execute" });
        Assert.IsNull(result.ErrorData);
        Assert.AreEqual(0, policy.Calls);
    }

    [TestMethod]
    public async Task Conflicting_inputs_and_invalid_wait_bounds_are_rejected_before_submission()
    {
        using var policy = new OfflinePolicy(_ => throw new InvalidOperationException("Unexpected Fabric request"));
        var handler = new ItemJobHandler { ClientFactory = new(policy) };
        foreach (var properties in new object[]
        {
            new { workspaceId, itemId, execute = true, jobType = "Execute", jobInstanceId },
            new { workspaceId, itemId, execute = true, jobType = "Execute", timeoutSeconds = 3601 },
            new { workspaceId, itemId, execute = true },
        })
        {
            var result = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJob", properties);
            Assert.IsNotNull(result.ErrorData);
        }
        Assert.AreEqual(0, policy.Calls);
    }

    [TestMethod]
    public async Task Explicit_submission_returns_location_id_and_reusing_output_only_reads_status()
    {
        var path = $"/v1/workspaces/{workspaceId}/items/{itemId}/jobs/instances/{jobInstanceId}";
        using var policy = new OfflinePolicy(request => request.Method == HttpMethod.Post
            ? new HttpResponseMessage(HttpStatusCode.Accepted) { Headers = { Location = new Uri($"https://api.fabric.microsoft.com{path}?example=true") } }
            : request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == path
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = jobInstanceId, status = "Completed" }) }
                : throw new InvalidOperationException("Unexpected Fabric request"));
        var handler = new ItemJobHandler { ClientFactory = new(policy) };
        var submit = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJob", new { workspaceId, itemId, execute = true, jobType = "Execute" });
        var properties = submit.ResourceProperties();
        Assert.AreEqual(jobInstanceId, properties.GetProperty("jobInstanceId").GetGuid());
        var monitor = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJob", properties);
        Assert.AreEqual("Completed", monitor.ResourceProperties().GetProperty("status").GetString());
        Assert.AreEqual(2, policy.Calls);
    }

    [TestMethod]
    public async Task Accepted_job_without_location_does_not_resubmit()
    {
        using var policy = new OfflinePolicy(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        var handler = new ItemJobHandler { ClientFactory = new(policy) };
        var result = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJob", new { workspaceId, itemId, execute = true, jobType = "Execute" });
        Assert.IsNotNull(result.ErrorData);
        StringAssert.Contains(result.ErrorData.Error.Message, "Check the run in Fabric");
        Assert.AreEqual(1, policy.Calls);
    }

    [TestMethod]
    [DataRow("Failed", "Failed")]
    [DataRow("InProgress", "Timed out")]
    public async Task Waiting_stops_on_failure_or_timeout_and_identifies_the_run(string status, string message)
    {
        using var policy = new OfflinePolicy(request => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = jobInstanceId, status }) }
            : throw new InvalidOperationException("Unexpected Fabric request"));
        var handler = new ItemJobHandler { ClientFactory = new(policy) };
        var result = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJob", new { workspaceId, itemId, jobInstanceId, waitForCompletion = true, timeoutSeconds = 1 });
        Assert.IsNotNull(result.ErrorData);
        StringAssert.Contains(result.ErrorData.Error.Message, message);
        StringAssert.Contains(result.ErrorData.Error.Message, jobInstanceId.ToString());
        Assert.AreEqual(1, policy.Calls);
    }

    [TestMethod]
    public async Task Existing_item_connections_returns_metadata_without_connection_paths()
    {
        var id = Guid.NewGuid();
        var connection = new { id, connectivityType = "ShareableCloud", connectionDetails = new { type = "SQL", path = "private-path" } };
        using var policy = new OfflinePolicy(request => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { value = new[] { connection } }) }
            : throw new InvalidOperationException("Unexpected Fabric request"));
        var handler = new ItemConnectionsHandler { ClientFactory = new(policy) };
        var response = await HandlerHarness.Get(handler, new { workspaceId, itemId });
        var info = response.ResourceProperties().GetProperty("connections")[0];
        Assert.AreEqual(id, info.GetProperty("id").GetGuid());
        Assert.AreEqual("SQL", info.GetProperty("type").GetString());
        Assert.IsFalse(info.GetRawText().Contains("private-path"));
    }
}
