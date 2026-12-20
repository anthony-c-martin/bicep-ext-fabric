using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bicep.Extension.Fabric.Handlers;
using Bicep.Local.Extension.Builder.Models;
using Bicep.Local.Extension.Host.Handlers;
using Bicep.Local.Extension.Types;
using Bicep.Local.Extension.Types.Models;

namespace Bicep.Extension.Fabric.Tests;

[TestClass]
public sealed class FabricLifecycleTests
{
    private readonly Guid workspaceId = Guid.NewGuid();
    private readonly Guid id = Guid.NewGuid();

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = JsonContent.Create(value) };

    [TestMethod]
    public async Task Single_schedule_reuses_a_unique_match_and_refuses_ambiguity()
    {
        var configuration = new
        {
            type = "Daily", startDateTime = "2026-01-01T00:00:00Z", endDateTime = "2027-01-01T00:00:00Z",
            localTimeZoneId = "UTC", times = new[] { "02:00" },
        };
        var schedule = new { id, enabled = false, configuration };
        var schedules = new List<object> { schedule };
        var updates = 0;
        using var policy = new OfflinePolicy(request =>
        {
            if (request.Method == HttpMethod.Get)
            {
                return Json(new { value = schedules });
            }
            Assert.AreEqual(HttpMethod.Patch, request.Method);
            StringAssert.EndsWith(request.RequestUri!.AbsolutePath, $"/{id}");
            updates++;
            return Json(schedule);
        });
        var handler = new ItemJobSchedulerHandler { ClientFactory = new(policy) };
        var input = new { workspaceId, itemId = Guid.NewGuid(), jobType = "Execute", enabled = false, configuration, manageSingleSchedule = true };
        var response = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJobScheduler", input);
        Assert.AreEqual(id, response.ResourceProperties().GetProperty("id").GetGuid());
        schedules.Add(schedule with { id = Guid.NewGuid() });
        var ambiguous = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJobScheduler", input);
        Assert.AreEqual("AmbiguousResource", ambiguous.ErrorData?.Error.Code);
        Assert.AreEqual(1, updates);
    }

    [TestMethod]
    public async Task Explicit_item_id_never_adopts_a_different_item_type()
    {
        using var policy = new OfflinePolicy(request =>
        {
            Assert.AreEqual(HttpMethod.Get, request.Method);
            StringAssert.EndsWith(request.RequestUri!.AbsolutePath, $"/items/{id}");
            return Json(new { id, workspaceId, displayName = "Ingest", type = "Notebook" });
        });
        var handler = new DataPipelineHandler { ClientFactory = new(policy) };
        var response = await HandlerHarness.CreateOrUpdateAsync(handler, "DataPipeline", new { workspaceId, existingId = id, displayName = "Ingest" });
        Assert.AreEqual("ItemTypeMismatch", response.ErrorData?.Error.Code);
        var delete = await HandlerHarness.Delete(handler, new { workspaceId, id });
        Assert.AreEqual("ItemTypeMismatch", delete.ErrorData?.Error.Code);
        Assert.AreEqual(2, policy.Calls);
    }

    [TestMethod]
    public async Task Forbidden_response_does_not_expose_the_service_body()
    {
        using var policy = new OfflinePolicy(_ => Json(new { errorCode = "Forbidden", message = "sensitive context" }, HttpStatusCode.Forbidden));
        var handler = new WorkspaceHandler { ClientFactory = new(policy) };
        var response = await HandlerHarness.Get(handler, new { id });
        Assert.IsNotNull(response.ErrorData);
        Assert.AreEqual("AuthorizationFailed", response.ErrorData.Error.Code, response.ErrorData.Error.Message);
        Assert.DoesNotContain("sensitive context", response.ErrorData.Error.Message);
    }

    [TestMethod]
    public void Generated_types_match_the_resource_handlers()
    {
        var assembly = typeof(WorkspaceHandler).Assembly;
        var files = new TypeDefinitionBuilder(new ExtensionInfo("fabric", "0.0.1-test", isSingleton: true),
            new TypeProvider([assembly], new ConfigurationTypeContainer(typeof(Configuration)))).GenerateTypeDefinition();
        var types = JsonSerializer.Deserialize<JsonElement>(files.IndexFileContent).GetProperty("resources");
        var handlers = assembly.GetTypes().Where(t => !t.IsAbstract && typeof(IResourceHandler).IsAssignableFrom(t))
            .Select(t => ((IResourceHandler)Activator.CreateInstance(t)!).Type).ToArray();
        CollectionAssert.AreEquivalent(handlers, types.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [TestMethod]
    public async Task Domain_rejects_both_mutations_without_api_calls()
    {
        using var policy = new OfflinePolicy(_ => throw new InvalidOperationException());
        var handler = new DomainHandler { ClientFactory = new(policy) };
        Assert.AreEqual("ReadOnlyResource", (await HandlerHarness.CreateOrUpdateAsync(handler, "Domain", new { id })).ErrorData.Error.Code);
        Assert.AreEqual("ReadOnlyResource", (await HandlerHarness.Delete(handler, new { id })).ErrorData.Error.Code);
        Assert.AreEqual(0, policy.Calls);
    }

    [TestMethod]
    public async Task Workspace_redeployment_reuses_the_same_id()
    {
        var workspace = new { id = workspaceId, displayName = "Analytics", type = "Workspace" };
        var creates = 0;
        using var policy = new OfflinePolicy(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                creates++;
                return Json(workspace, HttpStatusCode.Created);
            }

            Assert.AreEqual(HttpMethod.Get, request.Method);
            return request.RequestUri!.AbsolutePath.EndsWith("/workspaces", StringComparison.Ordinal)
                ? Json(new { value = creates == 0 ? Array.Empty<object>() : new object[] { workspace } })
                : Json(workspace);
        });
        var handler = new WorkspaceHandler { ClientFactory = new(policy) };
        for (var i = 0; i < 2; i++)
        {
            var response = await HandlerHarness.CreateOrUpdateAsync(handler, "Workspace", new { workspace.displayName });
            Assert.AreEqual(workspaceId, response.ResourceProperties().GetProperty("id").GetGuid());
        }
        Assert.AreEqual(1, creates);
    }

    [TestMethod]
    public async Task Item_ambiguity_across_pages_never_writes()
    {
        var pages = 0;
        using var policy = new OfflinePolicy(request =>
        {
            Assert.AreEqual(HttpMethod.Get, request.Method);
            var value = new[] { new { id = Guid.NewGuid(), workspaceId, type = "DataPipeline", displayName = "Ingest" } };
            return ++pages == 1
                ? Json(new { value, continuationToken = "next", continuationUri = $"https://api.fabric.microsoft.com/v1/workspaces/{workspaceId}/items?continuationToken=next" })
                : Json(new { value });
        });
        var handler = new DataPipelineHandler { ClientFactory = new(policy) };
        var response = await HandlerHarness.CreateOrUpdateAsync(handler, "DataPipeline", new { workspaceId, displayName = "ingest" });
        Assert.AreEqual("AmbiguousResource", response.ErrorData?.Error.Code, response.ErrorData?.Error.Message);
        Assert.AreEqual(2, pages);
    }

    [TestMethod]
    public async Task Pipeline_redeploy_moves_and_reads_back_the_definition()
    {
        var folderId = Guid.NewGuid();
        var created = false;
        var moved = false;
        var updated = false;
        var deleted = false;
        var part = new { path = "pipeline-content.json", payload = "e30=", payloadType = "InlineBase64" };
        using var policy = new OfflinePolicy(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var item = new { id, workspaceId, displayName = "Ingest", type = "DataPipeline", folderId = moved ? (Guid?)folderId : null };
            if (request.Method == HttpMethod.Delete)
            {
                deleted = true;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            if (request.Method == HttpMethod.Get)
            {
                return path.EndsWith("/items", StringComparison.Ordinal)
                    ? Json(new { value = created ? new object[] { item } : [] })
                    : Json(item);
            }
            Assert.AreEqual(HttpMethod.Post, request.Method);
            switch (path.Split('/').Last())
            {
                case "items":
                    Assert.IsFalse(created);
                    created = true;
                    return Json(item, HttpStatusCode.Created);
                case "move":
                    moved = true;
                    return Json(item);
                case "updateDefinition":
                    updated = true;
                    return new HttpResponseMessage(HttpStatusCode.OK);
                case "getDefinition":
                    return Json(new { definition = new { parts = new[] { part } } });
                default:
                    throw new InvalidOperationException(path);
            }
        });
        var handler = new DataPipelineHandler { ClientFactory = new(policy) };
        var definition = new { parts = new[] { new { part.path, content = "{}" } } };
        var preview = await HandlerHarness.PreviewAsync(handler, "DataPipeline", new { workspaceId, displayName = "Ingest", definition });
        Assert.AreEqual(part.payload, preview.ResourceProperties().GetProperty("definition").GetProperty("parts")[0].GetProperty("payload").GetString());
        (await HandlerHarness.CreateOrUpdateAsync(handler, "DataPipeline", new { workspaceId, displayName = "Ingest", definition })).ResourceProperties();
        var response = await HandlerHarness.CreateOrUpdateAsync(handler, "DataPipeline", new { workspaceId, displayName = "Ingest", folderId, definition });
        Assert.AreEqual(folderId, response.ResourceProperties().GetProperty("folderId").GetGuid());
        Assert.IsTrue(updated);
        var read = await HandlerHarness.Get(handler, new { workspaceId, id }, includeDefinitions: true);
        Assert.AreEqual(part.payload, read.ResourceProperties().GetProperty("definition").GetProperty("parts")[0].GetProperty("payload").GetString());
        Assert.IsNull((await HandlerHarness.Delete(handler, new { workspaceId, id })).ErrorData);
        Assert.IsTrue(deleted);
    }

    [TestMethod]
    public async Task Invalid_configuration_and_definition_combinations_fail_in_preview()
    {
        var definition = new { parts = new[] { new { path = "example", payload = "e30=", content = "{}" } } };
        var invalid = await HandlerHarness.PreviewAsync(new NotebookHandler(), "Notebook", new { workspaceId, displayName = "example", definition });
        Assert.AreEqual("InvalidDefinition", invalid.ErrorData.Error.Code);
        var both = await HandlerHarness.PreviewAsync(new LakehouseHandler(), "Lakehouse",
            new { workspaceId, displayName = "lake", configuration = new { enableSchemas = true }, definition });
        Assert.AreEqual("InvalidConfiguration", both.ErrorData.Error.Code);
    }
}
