using 'main.bicep'

param fabricToken = readEnvironmentVariable('FABRIC_TOKEN')
param capacityId = readEnvironmentVariable('FABRIC_CAPACITY_ID')
param sqlConnectionId = readEnvironmentVariable('FABRIC_SQL_CONNECTION_ID')
param workspaceName = 'contoso-medallion'
