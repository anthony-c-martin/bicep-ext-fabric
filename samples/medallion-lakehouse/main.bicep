targetScope = 'local'

@secure()
@description('Microsoft Entra access token for https://api.fabric.microsoft.com.')
param fabricToken string

@description('Display name of the Fabric workspace.')
param workspaceName string

@description('Fabric capacity GUID where the workspace will run.')
param capacityId string

@description('GUID of an existing Fabric Azure SQL Database connection with read access to the source table.')
param sqlConnectionId string

@description('Azure SQL database containing the AdventureWorksLT sample data.')
param databaseName string = 'AdventureWorksLT'

param sourceSchema string = 'SalesLT'
param sourceTable string = 'ProductCategory'

@description('UTC start of the daily ingestion schedule.')
param scheduleStart string = utcNow('yyyy-MM-ddTHH:mm:ssZ')

@description('Enable daily ingestion. Each run overwrites the destination bronze table.')
param enableIngestion bool = false

extension fabric with {
  accessToken: fabricToken
}

resource workspace 'Workspace' = {
  displayName: workspaceName
  capacityId: capacityId
  description: 'Medallion data engineering workspace managed with Bicep'
}

resource bronze 'Lakehouse' = {
  workspaceId: workspace.id!
  displayName: '${workspaceName}-bronze'
  description: 'Bronze medallion layer'
  configuration: {
    enableSchemas: true
  }
}

resource silver 'Lakehouse' = {
  workspaceId: workspace.id!
  displayName: '${workspaceName}-silver'
  description: 'Silver medallion layer'
  configuration: {
    enableSchemas: true
  }
}

resource gold 'Lakehouse' = {
  workspaceId: workspace.id!
  displayName: '${workspaceName}-gold'
  description: 'Gold medallion layer'
  configuration: {
    enableSchemas: true
  }
}

resource copyToBronze 'CopyJob' = {
  workspaceId: workspace.id!
  displayName: '${workspaceName}-copy-to-bronze'
  configuration: {
    source: {
      azureSql: {
        connectionId: sqlConnectionId
        database: databaseName
      }
    }
    destination: {
      lakehouseId: bronze.id!
    }
    tables: [
      {
        sourceSchema: sourceSchema
        sourceTable: sourceTable
        destinationSchema: 'dbo'
        writeBehavior: 'Overwrite'
      }
    ]
  }
}

resource ingestionPipeline 'DataPipeline' = {
  workspaceId: workspace.id!
  displayName: '${workspaceName}-ingestion'
  description: 'Ingests source data into the bronze lakehouse'
  activities: [
    {
      name: 'IngestBronze'
      type: 'InvokeCopyJob'
      copyJobId: copyToBronze.id!
    }
  ]
}

resource dailyIngestion 'ItemJobScheduler' = {
  workspaceId: workspace.id!
  itemId: ingestionPipeline.id!
  jobType: 'Execute'
  manageSingleSchedule: true
  enabled: enableIngestion
  configuration: {
    type: 'Daily'
    startDateTime: scheduleStart
    endDateTime: dateTimeAdd(scheduleStart, 'P1Y', 'yyyy-MM-ddTHH:mm:ssZ')
    times: [
      '02:00'
    ]
  }
}

resource warehouse 'Warehouse' = {
  workspaceId: workspace.id!
  displayName: '${workspaceName}-serving'
  description: 'Serving layer for curated gold data'
  configuration: {
    collationType: 'Latin1_General_100_BIN2_UTF8'
  }
  dependsOn: [
    gold
  ]
}

output workspaceId string? = workspace.id
output ingestionPipelineId string? = ingestionPipeline.id
output bronzeLakehouseId string? = bronze.id
output silverLakehouseId string? = silver.id
output goldLakehouseId string? = gold.id
