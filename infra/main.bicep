// Everything the live release gate needs in Azure, in one resource group.
// Preview with `az deployment sub what-if`; see infra/provision.sh.
// Design: docs/design/0001-live-gate-infrastructure-and-end-to-end-tests.md
targetScope = 'subscription'

@description('Name of the resource group that holds everything. Deleting it removes everything.')
param resourceGroupName string = 'rg-ai-release-gate'

@description('Azure region for the group and every resource in it.')
param location string

@description('GitHub repository whose workflow may sign in as the pipeline identity, as owner/name.')
param repository string

@description('Model behind the gate-answer deployment: the model inside the application under test.')
param answerModel { name: string, version: string }

@description('Model behind the gate-judge deployment: scores groundedness.')
param judgeModel { name: string, version: string }

@description('Deployment type of both deployments.')
param deploymentSku string = 'GlobalStandard'

@description('Capacity of each deployment, in thousands of tokens per minute. This is the spending ceiling.')
param capacity int = 10

@description('Object id of the maintainer who runs the gate locally. Empty to grant no one.')
param maintainerObjectId string = ''

resource group 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: resourceGroupName
  location: location
  tags: { repository: repository }
}

module gate 'gate.bicep' = {
  scope: group
  name: 'gate'
  params: {
    location: location
    repository: repository
    answerModel: answerModel
    judgeModel: judgeModel
    deploymentSku: deploymentSku
    capacity: capacity
    maintainerObjectId: maintainerObjectId
  }
}

output endpoint string = gate.outputs.endpoint
output clientId string = gate.outputs.clientId
output tenantId string = tenant().tenantId
output subscriptionId string = subscription().subscriptionId
