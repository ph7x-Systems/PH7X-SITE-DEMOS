// The Orders API that an SPFx web part calls: a Flex Consumption function app that accepts only
// Microsoft Entra ID access tokens for its own registration, answers browsers from one SharePoint
// origin, publishes nothing with a password, and reads its storage with a managed identity.
// Compiled with `az bicep build`. Review every value before you deploy it anywhere.

@description('Base name for the resources: lowercase letters and digits.')
@minLength(3)
@maxLength(11)
param name string = 'contosoord'

@description('Region for every resource. Flex Consumption is not offered in every region.')
param location string = resourceGroup().location

@description('Directory (tenant) ID of the organization the API serves.')
param tenantId string = tenant().tenantId

@description('Application (client) ID of the API\'s own Microsoft Entra registration. Not a secret.')
@minLength(36)
@maxLength(36)
param apiClientId string

@description('The delegated scope the API exposes and every call must carry.')
param requiredScope string = 'Orders.Read'

@description('The SharePoint origin the web part runs on, such as https://contoso.sharepoint.com. No path, no trailing slash.')
param sharePointOrigin string

@description('Turn on App Service authentication in front of the code. The code validates every token either way.')
param enableAppServiceAuthentication bool = false

@description('Refuse the runtime\'s /admin endpoints, even with the master key. Documented as not settable on Linux Consumption.')
param isolateAdminEndpoints bool = true

@description('Instance memory for the Flex Consumption plan.')
@allowed([
  512
  2048
  4096
])
param instanceMemoryMB int = 2048

@description('Upper bound on scale-out for this app.')
@minValue(1)
@maxValue(1000)
param maximumInstanceCount int = 40

var suffix = uniqueString(resourceGroup().id, name)
var storageAccountName = take('${name}${suffix}', 24)
var packageContainerName = 'app-package'

// Built-in role definition IDs, from "Azure built-in roles" on Microsoft Learn.
var roles = {
  storageBlobDataOwner: 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b'
  storageTableDataContributor: '0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3'
  monitoringMetricsPublisher: '3913510d-42f4-4e42-8a64-420c390055eb'
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${name}'
  location: location
}

// #region host-storage
// Host storage. It also keeps the function keys, encrypted, so it refuses shared keys and public access.
resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageAccountName
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    allowSharedKeyAccess: false
    allowBlobPublicAccess: false
    defaultToOAuthAuthentication: true
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}
// #endregion

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

resource packageContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: packageContainerName
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-${name}'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${name}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
    DisableLocalAuth: true
  }
}

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'plan-${name}'
  location: location
  kind: 'functionapp'
  sku: {
    tier: 'FlexConsumption'
    name: 'FC1'
  }
  properties: {
    reserved: true
  }
}

resource app 'Microsoft.Web/sites@2024-04-01' = {
  name: 'func-${name}-${take(suffix, 6)}'
  location: location
  kind: 'functionapp,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    serverFarmId: plan.id
    // #region site-hardening
    httpsOnly: true
    // A site property in the Functions documentation that the Bicep type definitions (0.50.24) do not
    // list yet, hence the suppressed BCP037. True refuses /admin even with the master key.
    #disable-next-line BCP037
    functionsRuntimeAdminIsolationEnabled: isolateAdminEndpoints
    siteConfig: {
      minTlsVersion: '1.2'
      scmMinTlsVersion: '1.2'
      // Platform CORS: the one SharePoint origin, no wildcard, no credentials. The web part sends a
      // bearer token, not cookies. Code in the app must not add CORS headers of its own.
      cors: {
        allowedOrigins: [
          sharePointOrigin
        ]
        supportCredentials: false
      }
    // #endregion
      // #region app-settings
      appSettings: [
        // Host storage, identity-based: no connection string, no account key.
        {
          name: 'AzureWebJobsStorage__accountName'
          value: storage.name
        }
        {
          name: 'AzureWebJobsStorage__credential'
          value: 'managedidentity'
        }
        {
          name: 'AzureWebJobsStorage__clientId'
          value: identity.properties.clientId
        }
        // The API's registration. Identifiers, not secrets: the code validates with public keys.
        {
          name: 'EntraApi__TenantId'
          value: tenantId
        }
        {
          name: 'EntraApi__ClientId'
          value: apiClientId
        }
        {
          name: 'EntraApi__RequiredScope'
          value: requiredScope
        }
        // Telemetry through Microsoft Entra authentication: the resource refuses its local key.
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: insights.properties.ConnectionString
        }
        {
          name: 'APPLICATIONINSIGHTS_AUTHENTICATION_STRING'
          value: 'ClientId=${identity.properties.clientId};Authorization=AAD'
        }
      ]
      // #endregion
    }
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: '${storage.properties.primaryEndpoints.blob}${packageContainerName}'
          authentication: {
            type: 'UserAssignedIdentity'
            userAssignedIdentityResourceId: identity.id
          }
        }
      }
      scaleAndConcurrency: {
        maximumInstanceCount: maximumInstanceCount
        instanceMemoryMB: instanceMemoryMB
      }
      runtime: {
        name: 'dotnet-isolated'
        version: '10'
      }
    }
  }
  dependsOn: [
    packageContainer
  ]
}

// #region basic-auth-off
// No publishing with a user name and password, over FTP or to the deployment endpoint. Deployments
// authenticate with Microsoft Entra ID instead.
resource ftpBasicAuth 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: app
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource scmBasicAuth 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: app
  name: 'scm'
  properties: {
    allow: false
  }
}
// #endregion

// #region app-service-authentication
// Optional: App Service authentication rejects a request without a valid token for this API before
// the code runs. It authenticates and does not authorize: the scope check stays in the code.
resource authentication 'Microsoft.Web/sites/config@2024-04-01' = if (enableAppServiceAuthentication) {
  parent: app
  name: 'authsettingsV2'
  properties: {
    platform: {
      enabled: true
    }
    globalValidation: {
      requireAuthentication: true
      unauthenticatedClientAction: 'Return401'
    }
    identityProviders: {
      azureActiveDirectory: {
        enabled: true
        registration: {
          openIdIssuer: '${environment().authentication.loginEndpoint}${tenantId}/v2.0'
          clientId: apiClientId
        }
        validation: {
          allowedAudiences: [
            apiClientId
            'api://${apiClientId}'
          ]
        }
      }
    }
    login: {
      tokenStore: {
        enabled: false
      }
    }
  }
}
// #endregion

// Host storage and the deployment package container.
resource blobOwner 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, identity.id, roles.storageBlobDataOwner)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.storageBlobDataOwner)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// The host's diagnostic events.
resource tableContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, identity.id, roles.storageTableDataContributor)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.storageTableDataContributor)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource metricsPublisher 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(insights.id, identity.id, roles.monitoringMetricsPublisher)
  scope: insights
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.monitoringMetricsPublisher)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

output functionAppName string = app.name
output apiBaseUrl string = 'https://${app.properties.defaultHostName}'
