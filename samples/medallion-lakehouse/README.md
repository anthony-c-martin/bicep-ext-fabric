# Scheduled bronze ingestion

Use a Fabric capacity and a Fabric Azure SQL Database connection that can read
`SalesLT.ProductCategory` from an AdventureWorksLT database. The deploying
identity needs permission to assign the workspace to the capacity and use the
connection. Set `FABRIC_TOKEN`, `FABRIC_CAPACITY_ID` and
`FABRIC_SQL_CONNECTION_ID` before deploying `main.bicepparam`. The IDs are
Fabric GUIDs, not Azure resource IDs. Override `databaseName`, `sourceSchema`
and `sourceTable` to use a different source.

Deployment manages a single daily 02:00 UTC schedule for one year. It is disabled
unless you set `enableIngestion` to `true`. Use a dedicated pipeline: redeploying
updates its only Execute schedule and fails if there are multiple schedules.
It does not run the pipeline immediately. Each run invokes a batch copy job
that **overwrites** the corresponding `dbo` table in the bronze lakehouse.
Run the pipeline manually in Fabric to verify ingestion before the next
scheduled run. The silver and gold lakehouses and serving warehouse are
provisioned for later transformations; this sample does not populate them.

The extension generates the [copy job](https://learn.microsoft.com/rest/api/fabric/articles/item-management/definitions/copyjob-definition)
and [pipeline](https://learn.microsoft.com/rest/api/fabric/articles/item-management/definitions/datapipeline-definition)
definitions. For other connectors, incremental jobs or additional activity
types, replace `configuration` or `activities` with a raw `definition`.
