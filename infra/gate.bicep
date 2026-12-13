// The resources inside the group: the model resource, its two deployments,
// the pipeline identity, and who may call the models.
param location string
param repository string
param answerModel { name: string, version: string }
param judgeModel { name: string, version: string }
param deploymentSku string
param capacity int
param maintainerObjectId string

// The name is also the endpoint's subdomain, so it must be globally unique. Deriving it
// from the group keeps it stable across deployments and out of the repository.
var accountName = 'aoai-gate-${uniqueString(resourceGroup().id)}'

// Built-in role "Cognitive Services OpenAI User": call inference, nothing else.
var inferenceRole = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd'
)

resource account 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: accountName
  location: location
  kind: 'OpenAI'
  sku: { name: 'S0' }
  tags: { repository: repository }
  properties: {
    customSubDomainName: accountName // token sign-in needs a custom subdomain
    disableLocalAuth: true // no key can be used, so none can leak
    publicNetworkAccess: 'Enabled' // GitHub-hosted runners have no fixed address
  }
}

resource answer 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: account
  name: 'gate-answer'
  sku: { name: deploymentSku, capacity: capacity }
  properties: {
    model: { format: 'OpenAI', name: answerModel.name, version: answerModel.version }
    versionUpgradeOption: 'NoAutoUpgrade' // a model change must be a reviewed change
  }
}

resource judge 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: account
  name: 'gate-judge'
  sku: { name: deploymentSku, capacity: capacity }
  properties: {
    model: { format: 'OpenAI', name: judgeModel.name, version: judgeModel.version }
    versionUpgradeOption: 'NoAutoUpgrade' // a silent judge change would move the threshold
  }
  dependsOn: [answer] // deployments on one resource are created one at a time
}

resource pipeline 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-ai-release-gate-ci'
  location: location
  tags: { repository: repository }
}

resource pullRequests 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: pipeline
  name: 'github-pull-request'
  properties: {
    issuer: 'https://token.actions.githubusercontent.com'
    subject: 'repo:${repository}:pull_request'
    audiences: ['api://AzureADTokenExchange']
  }
}

resource defaultBranch 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: pipeline
  name: 'github-main'
  properties: {
    issuer: 'https://token.actions.githubusercontent.com'
    subject: 'repo:${repository}:ref:refs/heads/main'
    audiences: ['api://AzureADTokenExchange']
  }
  dependsOn: [pullRequests] // federated credentials on one identity are written one at a time
}

resource pipelineMayInfer 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: account
  name: guid(account.id, pipeline.id, inferenceRole)
  properties: {
    principalId: pipeline.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: inferenceRole
  }
}

resource maintainerMayInfer 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(maintainerObjectId)) {
  scope: account
  name: guid(account.id, maintainerObjectId, inferenceRole)
  properties: {
    principalId: maintainerObjectId
    principalType: 'User'
    roleDefinitionId: inferenceRole
  }
}

output endpoint string = 'https://${accountName}.openai.azure.com/openai/v1/'
output clientId string = pipeline.properties.clientId
