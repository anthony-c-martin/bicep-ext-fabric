using System.Net;
using System.Net.Http.Json;
using Bicep.Extension.Fabric.Handlers;

namespace Bicep.Extension.Fabric.Tests;

[TestClass]
public sealed class AncillaryHandlerTests
{
    private static HttpResponseMessage Ok(object body)
        => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    [TestMethod]
    public async Task Connection_preview_omits_all_credential_payloads_including_inactive_types()
    {
        var response = await HandlerHarness.PreviewAsync(new ConnectionHandler(), "Connection", new
        {
            displayName = "example",
            connectivityType = "ShareableCloud",
            connectionDetails = new { type = "SQL", creationMethod = "SQL" },
            credentialDetails = new
            {
                credentialType = "Basic",
                basic = new { username = "hidden", password = "hidden" },
                windows = new { username = "hidden", password = "hidden" },
                key = new { keyReference = new { connectionId = Guid.NewGuid(), secretName = "hidden" } },
                keyPair = new { identifier = "hidden", privateKey = "hidden", passphrase = "hidden" },
                servicePrincipal = new { tenantId = Guid.NewGuid(), clientId = Guid.NewGuid(), clientSecret = "hidden" },
                sharedAccessSignature = new { token = "hidden" },
            },
        });

        var properties = response.ResourceProperties();
        Assert.AreEqual("basic", properties.GetProperty("credentialDetails").GetProperty("credentialType").GetString());
        Assert.IsFalse(properties.GetRawText().Contains("hidden"));
    }

    [TestMethod]
    public async Task Unsupported_tenant_delete_behaviour_is_rejected_before_update()
    {
        using var policy = new OfflinePolicy(_ => throw new InvalidOperationException());
        var handler = new TenantSettingHandler { ClientFactory = new(policy) };
        var input = new { settingName = "Example", enabled = true, deleteBehaviour = "Disable" };
        var preview = await HandlerHarness.PreviewAsync(handler, "TenantSetting", input);
        var update = await HandlerHarness.CreateOrUpdateAsync(handler, "TenantSetting", input);
        Assert.AreEqual("NotSupported", preview.ErrorData?.Error.Code);
        Assert.AreEqual("NotSupported", update.ErrorData?.Error.Code);
        Assert.AreEqual(0, policy.Calls);
    }

    [TestMethod]
    public async Task Service_principal_recipient_requires_both_object_and_tenant_ids()
    {
        var handler = new ExternalDataShareHandler();
        var tenantId = Guid.NewGuid();
        var principalId = Guid.NewGuid();
        object Share(object recipient) => new { workspaceId = Guid.NewGuid(), itemId = Guid.NewGuid(), paths = new[] { "Files/Example" }, recipient };
        var invalid = await HandlerHarness.PreviewAsync(handler, "ExternalDataShare", Share(new { type = "ServicePrincipal", tenantId }));
        Assert.AreEqual("MissingProperty", invalid.ErrorData?.Error.Code);
        var valid = await HandlerHarness.PreviewAsync(handler, "ExternalDataShare", Share(new { type = "ServicePrincipal", tenantId, principalId }));
        Assert.AreEqual(principalId, valid.ResourceProperties().GetProperty("recipient").GetProperty("principalId").GetGuid());
    }

    [TestMethod]
    [DataRow("2026-01-01T00:00:00Z", "00:00", "UTC")]
    [DataRow("2027-01-01", "00:00", "UTC")]
    [DataRow("2027-01-01T00:00:00Z", "24:00", "UTC")]
    [DataRow("2027-01-01T00:00:00Z", "00:00", "")]
    public async Task Schedule_rejects_invalid_dates_times_and_zones(string endDateTime, string time, string localTimeZoneId)
    {
        var result = await HandlerHarness.PreviewAsync(new ItemJobSchedulerHandler(), "ItemJobScheduler", new
        {
            workspaceId = Guid.NewGuid(), itemId = Guid.NewGuid(), jobType = "Execute", enabled = true,
            configuration = new { type = "Daily", startDateTime = "2026-01-01T00:00:00Z", endDateTime, times = new[] { time }, localTimeZoneId },
        });
        Assert.AreEqual("InvalidProperty", result.ErrorData?.Error.Code);
    }

    [TestMethod]
    public async Task Schedule_existing_id_patches_exact_schedule_and_preserves_local_time_zone()
    {
        var existingId = Guid.NewGuid();
        var configuration = new
        {
            type = "Daily", startDateTime = "2026-01-01T00:00:00Z", endDateTime = "2027-01-01T00:00:00Z",
            localTimeZoneId = "Pacific Standard Time", times = new[] { "07:00" },
        };
        using var policy = new OfflinePolicy(request =>
        {
            Assert.AreEqual(HttpMethod.Patch, request.Method);
            StringAssert.EndsWith(request.RequestUri!.AbsolutePath, $"/{existingId}");
            var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            StringAssert.Contains(body, configuration.localTimeZoneId);
            return Ok(new { id = existingId, enabled = true, configuration });
        });
        var handler = new ItemJobSchedulerHandler { ClientFactory = new(policy) };
        var result = await HandlerHarness.CreateOrUpdateAsync(handler, "ItemJobScheduler", new
        {
            workspaceId = Guid.NewGuid(), itemId = Guid.NewGuid(), jobType = "Execute", enabled = true, existingId, configuration,
        });
        Assert.IsNull(result.ErrorData, result.ErrorData?.Error.Message);
        Assert.AreEqual(configuration.localTimeZoneId, result.ResourceProperties().GetProperty("configuration").GetProperty("localTimeZoneId").GetString());
        Assert.AreEqual(1, policy.Calls);
    }

    [TestMethod]
    public async Task Stage_count_mismatch_never_patches_pipeline()
    {
        var id = Guid.NewGuid();
        using var policy = new OfflinePolicy(request =>
        {
            Assert.AreEqual(HttpMethod.Get, request.Method);
            return request.RequestUri!.AbsolutePath.EndsWith($"/{id}/stages")
                ? Ok(new { value = Array.Empty<object>() })
                : Ok(new { value = new[] { new { id, displayName = "Release" } } });
        });
        var handler = new DeploymentPipelineHandler { ClientFactory = new(policy) };
        var result = await HandlerHarness.CreateOrUpdateAsync(handler, "DeploymentPipeline", new
        {
            displayName = "Release",
            stages = new[] { "Dev", "Prod" }.Select(displayName => new { displayName, description = displayName, isPublic = true }),
        });
        Assert.AreEqual("NotSupported", result.ErrorData?.Error.Code);
        Assert.AreEqual(2, policy.Calls);
    }

    private static object Cloud(Guid id, string credentialType = "Anonymous") => new
    {
        id, displayName = "Example", connectivityType = "ShareableCloud",
        connectionDetails = new { type = "SQL", path = "server;db" },
        credentialDetails = new { credentialType },
        allowUsageInUserControlledCode = false,
    };

    [TestMethod]
    public async Task Existing_oauth_connection_can_be_read()
    {
        var id = Guid.NewGuid();
        using var policy = new OfflinePolicy(_ => Ok(Cloud(id, "OAuth2")));
        var handler = new ConnectionHandler { ClientFactory = new(policy) };
        var result = await HandlerHarness.Get(handler, new { id });
        Assert.AreEqual("oAuth2", result.ResourceProperties().GetProperty("credentialDetails").GetProperty("credentialType").GetString());
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public async Task Connection_checks_all_pages_and_rejects_ambiguity_or_immutable_changes(bool ambiguous, bool change)
    {
        var id = Guid.NewGuid();
        var requests = new List<HttpMethod>();
        using var policy = new OfflinePolicy(request =>
        {
            requests.Add(request.Method);
            if (request.RequestUri!.AbsolutePath.EndsWith($"/{id}"))
            {
                return Ok(Cloud(id));
            }
            if (request.RequestUri.Query.Contains("continuationToken"))
            {
                return Ok(new { value = new[] { Cloud(id) } });
            }
            var first = ambiguous ? Cloud(Guid.NewGuid()) : new { id = Guid.NewGuid(), displayName = "Example", connectivityType = "VirtualNetworkGateway", gatewayId = Guid.NewGuid() };
            return Ok(new { value = new[] { first }, continuationToken = "next", continuationUri = "https://api.fabric.microsoft.com/v1/connections?continuationToken=next" });
        });
        var handler = new ConnectionHandler { ClientFactory = new(policy) };
        var result = await HandlerHarness.CreateOrUpdateAsync(handler, "Connection", new
        {
            displayName = "example", connectivityType = "ShareableCloud", allowUsageInUserControlledCode = change,
            connectionDetails = new { type = "SQL" }, credentialDetails = new { credentialType = "Anonymous" },
        });
        if (ambiguous || change)
        {
            Assert.AreEqual(ambiguous ? "AmbiguousResource" : "NotSupported", result.ErrorData?.Error.Code, result.ErrorData?.Error.Message);
            Assert.IsTrue(requests.All(method => method == HttpMethod.Get));
        }
        else
        {
            Assert.IsNull(result.ErrorData, result.ErrorData?.Error.Message);
            Assert.AreEqual(id, result.ResourceProperties().GetProperty("id").GetGuid());
            CollectionAssert.AreEqual(new[] { HttpMethod.Get, HttpMethod.Get, HttpMethod.Get, HttpMethod.Patch }, requests);
        }
    }
}
