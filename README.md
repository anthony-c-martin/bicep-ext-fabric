# Microsoft Fabric Bicep Extension

This experimental local-deploy extension manages Microsoft Fabric resources with Bicep. It uses the official [`Microsoft.Fabric.Api`](https://www.nuget.org/packages/Microsoft.Fabric.Api) .NET SDK.

## Supported resources

The extension supports `Workspace` and the Fabric item types represented by the provider-aligned models in [`Models`](./src/Bicep.Extension.Fabric/Models), including `Lakehouse`, `Warehouse`, `Notebook`, `DataPipeline`, `SemanticModel`, and `Report`.

Fabric item resources share these properties:

- `workspaceId` and `displayName` are required.
- `description` and `folderId` are optional.
- `tags` accepts the IDs of tags to apply to the item. Tags applied outside of Bicep are left untouched when this is not set.
- Each `definition.parts` entry needs a unique `path` and either base64 `payload` or UTF-8 `content` (for example, `content: loadTextContent('pipeline-content.json')`). Do not put credentials in definitions. Set `includeDefinitions: true` on the extension to retrieve definitions when reading supported items; this needs additional permissions and can expose sensitive content.
- `id` and `type` are read-only outputs.

Some item types carry extra creation configuration or read-only properties — for example `Lakehouse`,
`Warehouse`, `WarehouseSnapshot`, `Eventhouse`, `KQLDatabase`, `SQLDatabase` and `DigitalTwinBuilderFlow`
each expose a `configuration` object.

`Dashboard`, `Datamart` and `MirroredWarehouse` are only exposed for listing and reading by the Fabric
API, so they can be referenced with an `existing` resource but cannot be created, updated or deleted.

Beyond items, the extension covers workspace configuration (role assignments, networking policies,
Spark settings, OneLake data access, managed private endpoints and Git connections), along with
tenant-level resources such as `Connection`, `Gateway`, `Domain`, `Tag`, `DeploymentPipeline` and
`TenantSetting`.

## Authentication and repeat deployments

Without `accessToken`, the extension uses Azure Identity's `DefaultAzureCredential` (for example, an Azure CLI login or managed identity). The identity needs permissions for the relevant Fabric APIs, including list operations for name lookups. Not every API supports every identity type.

```bicep
targetScope = 'local'

extension fabric with {
  useDefaultAzureCredential: true
}
```

Alternatively, pass `accessToken` from a secure parameter for `https://api.fabric.microsoft.com` as the samples do. Do not combine it with `useDefaultAzureCredential: true`.

**A matching name can bring an existing resource under management.** Workspaces match by visible display name. Items match by workspace, type and display name across folders. Matching is case-insensitive and multiple matches fail before writing. Set `existingId` on a workspace or item to select it explicitly, including when renaming. Omit `folderId` to preserve the current location or set `moveToRoot: true` to move out of a folder. A supplied definition replaces the existing one; do not combine it with a creation payload.

Folders match within their parent, virtual network gateways by name, and connections by name and connectivity scope. Workspace, connection, gateway and deployment pipeline role assignments match by principal within the target resource. Review these matches before deploying.

- Reference `Domain` with `existing`; the extension cannot create or delete domains. Domain role collections manage the entire specified role. Tenant settings support only `NoChange` on deletion.
- Connection credential values are write-only. OAuth2 connections can be read but not provisioned. Omit `connectionDetails.creationMethod` and `parameters` on updates because Fabric cannot return or update them.
- Deployment pipeline stage counts cannot change in place. External shares are create-only without a retained ID; a service principal recipient needs `principalId` and `tenantId`.

## Data Factory

The [medallion sample](./samples/medallion-lakehouse/main.bicep) maps an Azure SQL table to a bronze lakehouse using a batch `CopyJob`, then invokes it from a `DataPipeline`. Typed copy jobs also support lakehouse sources and append or overwrite writes. Typed pipeline activities are `InvokeCopyJob`, `TridentNotebook`, `Wait` and `Fail`. Dependencies must reference earlier activities. Use raw `definition` instead of `activities` or copy `configuration` for other connectors, CDC and advanced activities. `DataBuildToolJob` also accepts raw definitions.

- `ItemJobScheduler`: `configuration.localTimeZoneId` accepts a Windows time zone ID (default `UTC`); start and end timestamps remain UTC. Set `existingId` to update one schedule or `manageSingleSchedule: true` to manage the only schedule for the item and job type. Otherwise each deployment without a retained ID creates another schedule.
- `ItemJob`: supply `workspaceId` and `itemId`. **Every deployment with `execute: true` submits a new run** and requires `jobType`. Instead, supply `jobInstanceId` to check an existing run. `waitForCompletion: true` polls until completion or timeout (`timeoutSeconds` defaults to 300, range 1–3600). Timing out does not cancel the job.
- `ItemConnections`: declare as `existing` with `workspaceId` and `itemId` to read connection metadata without connection paths or credentials.

## Build and test

```sh
dotnet build .
dotnet test
bash scripts/publish.sh bicep-ext-fabric
```

The MSTest project runs with the Microsoft Testing Platform runner. Handler tests invoke
the public `IResourceHandler` entry points through a JSON-based test harness, keeping
serialization and camelCase behavior covered without contacting Fabric. Tests are grouped
into focused classes by handler area; run one class with:

```sh
dotnet test --filter "FullyQualifiedName~FabricRichItemHandlerTests"
```

See the [Bicep extension unit testing guide](https://github.com/Azure/bicep/blob/main/docs/experimental/local-deploy-dotnet-unittesting-guide.md)
for the recommended handler testing approach.

The samples use Bicep 0.50.24 and the published Fabric extension 0.2.0. To test the local build instead, change the extension mapping in `samples/bicepconfig.json` as shown below:

```json
{
  "experimentalFeaturesEnabled": {
    "localDeploy": true
  },
  "extensions": {
    "fabric": "../bicep-ext-fabric"
  },
  "implicitExtensions": []
}
```

## Samples

- [`basic`](./samples/basic) creates a workspace and lakehouse.
- [`medallion-lakehouse`](./samples/medallion-lakehouse) requires `FABRIC_CAPACITY_ID` and `FABRIC_SQL_CONNECTION_ID` for a capacity and a Fabric Azure SQL connection with access to `AdventureWorksLT.SalesLT.ProductCategory` (or override the source parameters). Set `enableIngestion` to `true` to schedule daily ingestion at 02:00 UTC. Each run overwrites the bronze table; silver and gold are provisioned but not populated.
- [`data-science`](./samples/data-science) creates a feature lakehouse, shared environment, experiment, and registered model.
- [`real-time-analytics`](./samples/real-time-analytics) creates an eventhouse, KQL database, eventstream, KQL queryset, and dashboard.
- [`governance`](./samples/governance) assigns a workspace to a domain, grants domain and workspace roles, applies a tag to an item, and creates a deployment pipeline.
- [`workspace-security`](./samples/workspace-security) locks down workspace networking (Git, gateway, cloud connection, and public network policies), enables Spark workspace settings, grants OneLake data access, enables warehouse SQL auditing, and creates a Managed Private Endpoint.
- [`workspace-git`](./samples/workspace-git) provisions a workspace identity and connects the workspace to an Azure DevOps repository.

Acquire a Fabric token and deploy any sample parameter file:

```sh
export FABRIC_TOKEN=$(az account get-access-token --resource https://api.fabric.microsoft.com --query accessToken -o tsv)
bicep local-deploy ./samples/basic/main.bicepparam
```

This command creates or updates real Microsoft Fabric resources. Review the sample before deploying it.

Set `BICEP_TRACING_ENABLED=true` to enable verbose local-deploy tracing.

## Releasing

Releases are cut manually so that versioning stays under explicit control — pushing to `main` does
not publish anything. To release, run the **Release** workflow from the Actions tab (or with
`gh workflow run release.yml -f version=0.2.0`) and supply the exact version to publish.

The workflow validates the version, builds and tests, publishes
`br:ghcr.io/anthony-c-martin/bicep-ext-fabric:<version>` and then pushes a `v`-prefixed git tag
(`v0.2.0`) and GitHub Release. Note that the OCI artifact is tagged with the bare version, while the
git tag carries the `v` prefix. The workflow refuses to run if the tag already exists, so published
versions are never replaced; releases must be cut from `main`.

The version supplied to the workflow is stamped into the binary via `-p:Version=`, and is what the
extension reports to Bicep. Local builds use the placeholder `0.0.1-dev` version from
[`Bicep.Extension.Fabric.csproj`](./src/Bicep.Extension.Fabric/Bicep.Extension.Fabric.csproj).

To configure this repository's GitHub branch protection and collaborators, login with the `gh` CLI and run:

```powershell
./scripts/setup.ps1
```

The script obtains a token from `GITHUB_TOKEN` or `gh auth token`, authenticates to GHCR
when Docker is available, and deploys [`scripts/repo/main.bicepparam`](./scripts/repo/main.bicepparam).