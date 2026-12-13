# Everything the live release gate needs, as one environment that is created with
# `terraform apply` and removed with `terraform destroy`.
# Design: docs/design/0001-live-gate-infrastructure-and-end-to-end-tests.md

data "azurerm_client_config" "current" {}

locals {
  repository_name = split("/", var.repository)[1]

  # The name is also the endpoint's subdomain, so it must be globally unique. Deriving it
  # from the subscription and group keeps it stable, visible in the plan, and out of the repository.
  account_name = "aoai-gate-${substr(sha256("${data.azurerm_client_config.current.subscription_id}/${var.resource_group_name}"), 0, 12)}"

  inference_role = "Cognitive Services OpenAI User" # call the models, nothing else

  # Identifiers and an address. None of them can sign in on its own.
  workflow_settings = {
    AZURE_CLIENT_ID       = azurerm_user_assigned_identity.pipeline.client_id
    AZURE_TENANT_ID       = data.azurerm_client_config.current.tenant_id
    AZURE_SUBSCRIPTION_ID = data.azurerm_client_config.current.subscription_id
    AZURE_OPENAI_ENDPOINT = "https://${azurerm_cognitive_account.gate.custom_subdomain_name}.openai.azure.com/openai/v1/"
  }
}

resource "azurerm_resource_group" "gate" {
  name     = var.resource_group_name
  location = var.location
  tags     = { repository = var.repository }
}

resource "azurerm_cognitive_account" "gate" {
  name                  = local.account_name
  resource_group_name   = azurerm_resource_group.gate.name
  location              = azurerm_resource_group.gate.location
  kind                  = "OpenAI"
  sku_name              = "S0"
  custom_subdomain_name = local.account_name # token sign-in needs a custom subdomain
  local_auth_enabled    = false              # no key can be used, so none can leak
  tags                  = { repository = var.repository }
}

resource "azurerm_cognitive_deployment" "answer" {
  name                   = "gate-answer"
  cognitive_account_id   = azurerm_cognitive_account.gate.id
  version_upgrade_option = "NoAutoUpgrade" # a model change must be a reviewed change

  model {
    format  = "OpenAI"
    name    = var.answer_model.name
    version = var.answer_model.version
  }

  sku {
    name     = var.deployment_sku
    capacity = var.capacity
  }
}

resource "azurerm_cognitive_deployment" "judge" {
  name                   = "gate-judge"
  cognitive_account_id   = azurerm_cognitive_account.gate.id
  version_upgrade_option = "NoAutoUpgrade" # a silent judge change would move the threshold

  model {
    format  = "OpenAI"
    name    = var.judge_model.name
    version = var.judge_model.version
  }

  sku {
    name     = var.deployment_sku
    capacity = var.capacity
  }

  depends_on = [azurerm_cognitive_deployment.answer] # deployments on one resource are created one at a time
}

resource "azurerm_user_assigned_identity" "pipeline" {
  name                = "id-ai-release-gate-ci"
  resource_group_name = azurerm_resource_group.gate.name
  location            = azurerm_resource_group.gate.location
  tags                = { repository = var.repository }
}

resource "azurerm_federated_identity_credential" "pull_request" {
  name                      = "github-pull-request"
  user_assigned_identity_id = azurerm_user_assigned_identity.pipeline.id
  issuer                    = "https://token.actions.githubusercontent.com"
  subject                   = "repo:${var.repository}:pull_request"
  audience                  = ["api://AzureADTokenExchange"]
}

resource "azurerm_federated_identity_credential" "main" {
  name                      = "github-main"
  user_assigned_identity_id = azurerm_user_assigned_identity.pipeline.id
  issuer                    = "https://token.actions.githubusercontent.com"
  subject                   = "repo:${var.repository}:ref:refs/heads/main"
  audience                  = ["api://AzureADTokenExchange"]

  depends_on = [azurerm_federated_identity_credential.pull_request] # written one at a time per identity
}

resource "azurerm_role_assignment" "pipeline" {
  scope                = azurerm_cognitive_account.gate.id
  role_definition_name = local.inference_role
  principal_id         = azurerm_user_assigned_identity.pipeline.principal_id
  principal_type       = "ServicePrincipal"
}

resource "azurerm_role_assignment" "maintainer" {
  count = var.maintainer_object_id == "" ? 0 : 1

  scope                = azurerm_cognitive_account.gate.id
  role_definition_name = local.inference_role
  principal_id         = var.maintainer_object_id
  principal_type       = "User"
}

# The workflow reads these. While the environment is destroyed they are absent, the
# sign-in step fails, and the required release-gate check stays red: no environment, no release.
resource "github_actions_variable" "gate" {
  for_each = toset(["AZURE_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID", "AZURE_OPENAI_ENDPOINT"])

  repository    = local.repository_name
  variable_name = each.key
  value         = local.workflow_settings[each.key]
}
