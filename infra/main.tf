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

  # GitHub's own statement of the subject it issues for this repository's jobs.
  oidc_subject   = jsondecode(data.github_rest_api.oidc_subject.body)
  subject_prefix = try(local.oidc_subject.sub_claim_prefix, "")

  # The prefix must name this repository: its owner and its name, each alone or followed
  # by @ and a numeric id. A dot is the only character a name may hold that a pattern reads specially.
  subject_prefix_pattern = "^repo:${replace(lower(split("/", var.repository)[0]), ".", "\\.")}(@[0-9]+)?/${replace(lower(local.repository_name), ".", "\\.")}(@[0-9]+)?$"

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
    name     = var.answer_model.deployment_type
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
    name     = var.judge_model.deployment_type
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

# The only way to sign in as the pipeline: a job in this repository's release-gate environment.
# A job that names an environment gets this subject and no other, so a pull request cannot
# obtain the sign-in from a job that skips the environment.
# https://docs.github.com/en/actions/reference/security/oidc
resource "azurerm_federated_identity_credential" "gate_environment" {
  name                      = "github-release-gate-environment"
  user_assigned_identity_id = azurerm_user_assigned_identity.pipeline.id
  issuer                    = "https://token.actions.githubusercontent.com"
  subject                   = "${local.subject_prefix}:environment:${github_repository_environment.gate.environment}"
  audience                  = ["api://AzureADTokenExchange"]

  lifecycle {
    # GitHub offers required reviewers only on public repositories for Free, Pro and Team plans.
    # On a private repository the environment would exist with no approval in front of it.
    # https://docs.github.com/en/actions/reference/workflows-and-actions/deployments-and-environments
    precondition {
      condition     = data.github_repository.gate.visibility == "public"
      error_message = "The repository is not public, so its release-gate environment cannot require an approval. Make it public before creating the Azure trust."
    }

    # The subject above is GitHub's default form: the prefix, then the environment.
    precondition {
      condition     = try(local.oidc_subject.use_default, false)
      error_message = "GitHub does not report a default subject for this repository: its subject template is customized. The trust is written for the default form only."
    }

    # GitHub answers for the repository the name resolves to, which after a rename or a
    # transfer can be another one. Only this repository's jobs may be trusted.
    precondition {
      condition     = can(regex(local.subject_prefix_pattern, lower(local.subject_prefix)))
      error_message = "The subject prefix GitHub reports does not name this repository, or the answer holds no prefix. No trust is created for it."
    }
  }
}

data "github_repository" "gate" {
  full_name = var.repository
}

# The subject prefix is read from GitHub, not built from the repository's name. For a
# repository created after 2026-07-15 it carries the owner's and the repository's numeric
# ids (repo:owner@id/name@id), and a trust written for the name alone matches no token.
# https://docs.github.com/en/actions/reference/security/oidc
# https://docs.github.com/en/rest/actions/oidc
data "github_rest_api" "oidc_subject" {
  endpoint = "repos/${var.repository}/actions/oidc/customization/sub"
}

data "github_user" "approver" {
  username = var.approver == "" ? split("/", var.repository)[0] : var.approver
}

# A job in this environment waits until the approver allows it. A pull request runs its own
# copy of the workflow and the gate, so this is what stands between its code and the models.
resource "github_repository_environment" "gate" {
  repository          = local.repository_name
  environment         = "release-gate"
  can_admins_bypass   = false
  prevent_self_review = false # one maintainer: the approver is also the usual author

  reviewers {
    users = [tonumber(data.github_user.approver.id)]
  }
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
