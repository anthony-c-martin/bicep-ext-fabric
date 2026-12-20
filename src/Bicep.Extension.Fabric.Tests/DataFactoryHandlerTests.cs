using System.Text.Json;
using Bicep.Extension.Fabric.Handlers;

namespace Bicep.Extension.Fabric.Tests;

[TestClass]
public sealed class DataFactoryHandlerTests
{
    private static JsonElement ReadPart(JsonElement properties, string path)
    {
        var part = properties.GetProperty("definition").GetProperty("parts")[0];
        Assert.AreEqual(path, part.GetProperty("path").GetString());
        return JsonSerializer.Deserialize<JsonElement>(part.GetProperty("payload").GetBytesFromBase64());
    }

    [TestMethod]
    public async Task Pipeline_translates_activities_and_dependency_conditions()
    {
        var workspaceId = Guid.NewGuid();
        var copyJobId = Guid.NewGuid();
        var notebookId = Guid.NewGuid();
        var response = await HandlerHarness.PreviewAsync(new DataPipelineHandler(), "DataPipeline", new
        {
            workspaceId,
            displayName = "Ingest",
            activities = new object[]
            {
                new { name = "Load", type = "InvokeCopyJob", copyJobId },
                new { name = "Clean", type = "TridentNotebook", notebookId, dependencies = new[] { new { activity = "Load" } } },
                new { name = "Pause", type = "Wait", waitTimeInSeconds = 10, dependencies = new[] { new { activity = "Clean", condition = "Failed" } } },
            },
        });

        var activities = ReadPart(response.ResourceProperties(), "pipeline-content.json").GetProperty("properties").GetProperty("activities");
        Assert.AreEqual("InvokeCopyJob", activities[0].GetProperty("type").GetString());
        Assert.AreEqual(workspaceId, activities[0].GetProperty("typeProperties").GetProperty("workspaceId").GetGuid());
        Assert.AreEqual(copyJobId, activities[0].GetProperty("typeProperties").GetProperty("copyJobId").GetGuid());
        Assert.AreEqual(notebookId, activities[1].GetProperty("typeProperties").GetProperty("notebookId").GetGuid());
        Assert.AreEqual("Succeeded", activities[1].GetProperty("dependsOn")[0].GetProperty("dependencyConditions")[0].GetString());
        Assert.AreEqual("Failed", activities[2].GetProperty("dependsOn")[0].GetProperty("dependencyConditions")[0].GetString());
        Assert.AreEqual(10, activities[2].GetProperty("typeProperties").GetProperty("waitTimeInSeconds").GetInt32());
    }

    [TestMethod]
    public async Task Copy_job_translates_connections_and_table_mappings()
    {
        var connectionId = Guid.NewGuid();
        var lakehouseId = Guid.NewGuid();
        var response = await HandlerHarness.PreviewAsync(new CopyJobHandler(), "CopyJob", new
        {
            workspaceId = Guid.NewGuid(),
            displayName = "Load",
            configuration = new
            {
                source = new { azureSql = new { connectionId, database = "Sales" } },
                destination = new { lakehouseId },
                tables = new[] { new { sourceSchema = "SalesLT", sourceTable = "ProductCategory", writeBehavior = "Overwrite" } },
            },
        });

        var content = ReadPart(response.ResourceProperties(), "copyjob-content.json");
        var properties = content.GetProperty("properties");
        Assert.AreEqual("Batch", properties.GetProperty("jobMode").GetString());
        var source = properties.GetProperty("source").GetProperty("connectionSettings");
        Assert.AreEqual(connectionId, source.GetProperty("externalReferences").GetProperty("connection").GetGuid());
        Assert.AreEqual("Sales", source.GetProperty("typeProperties").GetProperty("database").GetString());
        var destination = properties.GetProperty("destination").GetProperty("connectionSettings").GetProperty("typeProperties");
        Assert.AreEqual(lakehouseId, destination.GetProperty("artifactId").GetGuid());
        var activity = content.GetProperty("activities")[0].GetProperty("properties");
        Assert.AreEqual("SalesLT", activity.GetProperty("source").GetProperty("datasetSettings").GetProperty("schema").GetString());
        Assert.AreEqual("Overwrite", activity.GetProperty("destination").GetProperty("writeBehavior").GetString());
        Assert.AreEqual("ProductCategory", activity.GetProperty("destination").GetProperty("datasetSettings").GetProperty("table").GetString());
    }

    [TestMethod]
    public async Task Pipeline_rejects_unknown_dependencies_and_conflicting_definition()
    {
        var response = await HandlerHarness.PreviewAsync(new DataPipelineHandler(), "DataPipeline", new
        {
            workspaceId = Guid.NewGuid(),
            displayName = "Wait",
            activities = new[] { new { name = "Pause", type = "Wait", waitTimeInSeconds = 1, dependencies = new[] { new { activity = "Missing" } } } },
        });
        Assert.AreEqual("InvalidPipeline", response.ErrorData?.Error.Code);

        var conflict = await HandlerHarness.PreviewAsync(new DataPipelineHandler(), "DataPipeline", new
        {
            workspaceId = Guid.NewGuid(),
            displayName = "Wait",
            activities = Array.Empty<object>(),
            definition = new { parts = new[] { new { path = "pipeline-content.json", content = "{}" } } },
        });
        Assert.AreEqual("InvalidPipeline", conflict.ErrorData?.Error.Code);
    }

    [TestMethod]
    public async Task Copy_job_rejects_ambiguous_source_before_sending_a_request()
    {
        using var policy = new OfflinePolicy(_ => throw new InvalidOperationException("Unexpected Fabric request"));
        var handler = new CopyJobHandler { ClientFactory = new(policy) };
        var response = await HandlerHarness.CreateOrUpdateAsync(handler, "CopyJob", new
        {
            workspaceId = Guid.NewGuid(),
            displayName = "Load",
            configuration = new
            {
                source = new
                {
                    lakehouse = new { lakehouseId = Guid.NewGuid() },
                    azureSql = new { connectionId = Guid.NewGuid(), database = "Sales" },
                },
                destination = new { lakehouseId = Guid.NewGuid() },
                tables = new[] { new { sourceTable = "ProductCategory", writeBehavior = "Overwrite" } },
            },
        }, OfflinePolicy.TestToken);

        Assert.AreEqual("InvalidCopyJob", response.ErrorData?.Error.Code);
        Assert.AreEqual(0, policy.Calls);
    }

    [TestMethod]
    public async Task Copy_job_accepts_raw_CDC_definition_without_typed_configuration()
    {
        var response = await HandlerHarness.PreviewAsync(new CopyJobHandler(), "CopyJob", new
        {
            workspaceId = Guid.NewGuid(),
            displayName = "Incremental",
            definition = new { parts = new[] { new { path = "copyjob-content.json", content = """{"properties":{"jobMode":"CDC"},"activities":[]}""" } } },
        });
        var content = ReadPart(response.ResourceProperties(), "copyjob-content.json");
        Assert.AreEqual("CDC", content.GetProperty("properties").GetProperty("jobMode").GetString());
    }
}
