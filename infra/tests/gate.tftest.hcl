# The design's properties, checked against the configuration with mocked providers:
# no Azure account, no GitHub token, nothing created. Run with `terraform test`.
# Design: docs/design/0001-live-gate-infrastructure-and-end-to-end-tests.md

mock_provider "azurerm" {
  mock_data "azurerm_client_config" {
    defaults = {
      subscription_id = "00000000-0000-0000-0000-000000000001"
      tenant_id       = "00000000-0000-0000-0000-000000000002"
    }
  }

  mock_resource "azurerm_resource_group" {
    defaults = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/rg-ai-release-gate"
    }
  }

  mock_resource "azurerm_cognitive_account" {
    defaults = {
      id = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/rg-ai-release-gate/providers/Microsoft.CognitiveServices/accounts/aoai-gate-test"
    }
  }

  mock_resource "azurerm_user_assigned_identity" {
    defaults = {
      id           = "/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/rg-ai-release-gate/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-ai-release-gate-ci"
      client_id    = "00000000-0000-0000-0000-000000000003"
      principal_id = "00000000-0000-0000-0000-000000000004"
    }
  }
}

mock_provider "github" {}

variables {
  repository   = "example-owner/example-repo"
  location     = "eastus2"
  answer_model = { name = "answer-model", version = "2026-01-01" }
  judge_model  = { name = "judge-model", version = "2026-02-02" }
}

run "the_model_resource_accepts_no_key" { # A2, I1
  assert {
    condition     = azurerm_cognitive_account.gate.local_auth_enabled == false
    error_message = "Key access must be disabled: a key that cannot be used cannot leak."
  }
  assert {
    condition     = azurerm_cognitive_account.gate.kind == "OpenAI"
    error_message = "The resource must be an Azure OpenAI resource."
  }
  assert {
    condition     = azurerm_cognitive_account.gate.custom_subdomain_name == azurerm_cognitive_account.gate.name
    error_message = "Token sign-in needs a custom subdomain."
  }
}

run "both_deployments_are_pinned_and_capped" { # A3, A4, A5, I4
  assert {
    condition     = azurerm_cognitive_deployment.answer.name == "gate-answer" && azurerm_cognitive_deployment.judge.name == "gate-judge"
    error_message = "The deployment names must match gate/provider.json."
  }
  assert {
    condition     = azurerm_cognitive_deployment.answer.version_upgrade_option == "NoAutoUpgrade" && azurerm_cognitive_deployment.judge.version_upgrade_option == "NoAutoUpgrade"
    error_message = "A model change must be a reviewed change, never an automatic upgrade."
  }
  assert {
    condition     = azurerm_cognitive_deployment.answer.model[0].version == "2026-01-01" && azurerm_cognitive_deployment.judge.model[0].version == "2026-02-02"
    error_message = "Each deployment must run the model version that was asked for."
  }
  assert {
    condition     = azurerm_cognitive_deployment.answer.sku[0].capacity == 10 && azurerm_cognitive_deployment.judge.sku[0].capacity == 10
    error_message = "Each deployment must carry the capacity ceiling."
  }
}

run "only_this_repository_can_sign_in_as_the_pipeline" { # A6, A7, A8, I6
  assert {
    condition     = azurerm_federated_identity_credential.pull_request.subject == "repo:example-owner/example-repo:pull_request"
    error_message = "Pull requests of this repository, and no other, may sign in."
  }
  assert {
    condition     = azurerm_federated_identity_credential.main.subject == "repo:example-owner/example-repo:ref:refs/heads/main"
    error_message = "The main branch of this repository, and no other branch, may sign in."
  }
  assert {
    condition = alltrue([
      for credential in [azurerm_federated_identity_credential.pull_request, azurerm_federated_identity_credential.main] :
      credential.issuer == "https://token.actions.githubusercontent.com" && one(credential.audience) == "api://AzureADTokenExchange"
      && credential.user_assigned_identity_id == azurerm_user_assigned_identity.pipeline.id
    ])
    error_message = "Both trust GitHub's token issuer, for Azure's token exchange, on the pipeline identity."
  }
}

run "the_pipeline_can_call_the_models_and_nothing_else" { # A9, I5
  assert {
    condition     = azurerm_role_assignment.pipeline.role_definition_name == "Cognitive Services OpenAI User"
    error_message = "The pipeline gets the inference role only."
  }
  assert {
    condition     = azurerm_role_assignment.pipeline.scope == azurerm_cognitive_account.gate.id
    error_message = "The role must be scoped to the model resource, not the group or the subscription."
  }
  assert {
    condition     = azurerm_role_assignment.pipeline.principal_id == azurerm_user_assigned_identity.pipeline.principal_id
    error_message = "The role must go to the pipeline identity."
  }
}

run "no_maintainer_is_granted_unless_named" { # A10
  assert {
    condition     = length(azurerm_role_assignment.maintainer) == 0
    error_message = "With no maintainer named, no person is granted access."
  }
}

run "a_named_maintainer_gets_the_same_narrow_role" { # A10
  variables {
    maintainer_object_id = "00000000-0000-0000-0000-000000000005"
  }
  assert {
    condition     = length(azurerm_role_assignment.maintainer) == 1 && azurerm_role_assignment.maintainer[0].role_definition_name == "Cognitive Services OpenAI User"
    error_message = "The maintainer gets the inference role and nothing wider."
  }
  assert {
    condition     = azurerm_role_assignment.maintainer[0].scope == azurerm_cognitive_account.gate.id
    error_message = "The maintainer's role must be scoped to the model resource."
  }
}

run "the_repository_gets_four_variables_and_no_secret" { # G2, I8
  assert {
    condition     = toset(keys(github_actions_variable.gate)) == toset(["AZURE_CLIENT_ID", "AZURE_OPENAI_ENDPOINT", "AZURE_SUBSCRIPTION_ID", "AZURE_TENANT_ID"])
    error_message = "The workflow reads exactly these four variables."
  }
  assert {
    condition     = github_actions_variable.gate["AZURE_OPENAI_ENDPOINT"].value == "https://${azurerm_cognitive_account.gate.custom_subdomain_name}.openai.azure.com/openai/v1/"
    error_message = "The endpoint must be the resource's v1 address."
  }
  assert {
    condition     = github_actions_variable.gate["AZURE_CLIENT_ID"].value == "00000000-0000-0000-0000-000000000003"
    error_message = "The client id must be the pipeline identity's."
  }
  assert {
    condition     = alltrue([for variable in github_actions_variable.gate : variable.repository == "example-repo"])
    error_message = "The variables belong to the named repository."
  }
}

run "nothing_that_could_sign_in_is_output" {
  assert {
    condition     = toset(keys(output.workflow_settings)) == toset(["AZURE_CLIENT_ID", "AZURE_OPENAI_ENDPOINT", "AZURE_SUBSCRIPTION_ID", "AZURE_TENANT_ID"])
    error_message = "The outputs are the four identifiers and nothing else."
  }
}

run "a_repository_that_is_not_owner_slash_name_is_refused" {
  command = plan
  variables {
    repository = "not-a-repository"
  }
  expect_failures = [var.repository]
}

run "a_capacity_above_the_ceiling_is_refused" {
  command = plan
  variables {
    capacity = 500
  }
  expect_failures = [var.capacity]
}
