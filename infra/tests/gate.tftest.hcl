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

mock_provider "github" {
  mock_data "github_user" {
    defaults = {
      id = "4242"
    }
  }
  mock_data "github_repository" {
    defaults = {
      visibility = "public"
    }
  }
  # What GitHub answers for a repository created after 2026-07-15: the subject it issues
  # carries the owner's and the repository's numeric ids.
  mock_data "github_rest_api" {
    defaults = {
      body = "{\"use_default\":true,\"use_immutable_subject\":true,\"sub_claim_prefix\":\"repo:example-owner@1001/example-repo@2002\"}"
    }
  }
}

variables {
  repository   = "example-owner/example-repo"
  location     = "eastus2"
  answer_model = { name = "answer-model", version = "2026-01-01", deployment_type = "GlobalStandard" }
  judge_model  = { name = "judge-model", version = "2026-02-02", deployment_type = "DataZoneStandard" }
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

run "each_deployment_takes_its_own_deployment_type" { # A3, A4
  assert {
    condition     = azurerm_cognitive_deployment.answer.sku[0].name == "GlobalStandard"
    error_message = "The answer deployment must use the deployment type its model was given."
  }
  assert {
    condition     = azurerm_cognitive_deployment.judge.sku[0].name == "DataZoneStandard"
    error_message = "The judge deployment must use its own deployment type: quota is granted per model and type."
  }
}

run "only_the_approved_environment_of_this_repository_can_sign_in" { # A6, A7, I6
  assert {
    condition     = azurerm_federated_identity_credential.gate_environment.subject == "repo:example-owner@1001/example-repo@2002:environment:release-gate"
    error_message = "Only a job in this repository's release-gate environment may sign in, under the subject GitHub issues for it: no pull-request subject, no branch subject."
  }
  assert {
    condition     = azurerm_federated_identity_credential.gate_environment.issuer == "https://token.actions.githubusercontent.com" && one(azurerm_federated_identity_credential.gate_environment.audience) == "api://AzureADTokenExchange"
    error_message = "The credential trusts GitHub's token issuer, for Azure's token exchange."
  }
  assert {
    condition     = azurerm_federated_identity_credential.gate_environment.user_assigned_identity_id == azurerm_user_assigned_identity.pipeline.id
    error_message = "The credential belongs to the pipeline identity."
  }
}

run "the_trusted_subject_is_the_one_github_reports" { # A7, I6
  # The prefix is read from GitHub, never built from the repository's name: GitHub decides
  # its form, and a subject Azure does not hold is a sign-in that fails.
  override_data {
    target = data.github_rest_api.oidc_subject
    values = {
      body = "{\"use_default\":true,\"use_immutable_subject\":true,\"sub_claim_prefix\":\"repo:example-owner@3003/example-repo@4004\"}"
    }
  }
  assert {
    condition     = azurerm_federated_identity_credential.gate_environment.subject == "repo:example-owner@3003/example-repo@4004:environment:release-gate"
    error_message = "The trusted subject must start with the prefix GitHub reports for the repository."
  }
}

run "a_customized_subject_gets_no_azure_trust" { # A7
  # With a customized template the subject is no longer prefix, then environment,
  # so the trust written here would match nothing or the wrong thing.
  command = plan

  # The prefix is right, so only the customized template can refuse this plan.
  override_data {
    target = data.github_rest_api.oidc_subject
    values = {
      body = "{\"use_default\":false,\"include_claim_keys\":[\"repo\",\"context\"],\"sub_claim_prefix\":\"repo:example-owner@1001/example-repo@2002\"}"
    }
  }

  expect_failures = [azurerm_federated_identity_credential.gate_environment]
}

run "another_repositorys_subject_gets_no_azure_trust" { # A7
  # GitHub answers for the repository it resolves the name to. After a rename or a transfer
  # that could be a different one, and its jobs must not be the ones Azure trusts.
  command = plan

  override_data {
    target = data.github_rest_api.oidc_subject
    values = {
      body = "{\"use_default\":true,\"use_immutable_subject\":true,\"sub_claim_prefix\":\"repo:example-owner@1001/other-repo@5005\"}"
    }
  }

  expect_failures = [azurerm_federated_identity_credential.gate_environment]
}

run "an_answer_with_no_prefix_gets_no_azure_trust" { # A7
  command = plan

  override_data {
    target = data.github_rest_api.oidc_subject
    values = {
      body = "{\"use_default\":true,\"use_immutable_subject\":true}"
    }
  }

  expect_failures = [azurerm_federated_identity_credential.gate_environment]
}

run "no_run_reaches_azure_without_an_approval" { # A8
  assert {
    condition     = github_repository_environment.gate.environment == "release-gate" && github_repository_environment.gate.repository == "example-repo"
    error_message = "The environment the credential trusts must exist on the repository."
  }
  assert {
    condition     = one(github_repository_environment.gate.reviewers).users == toset([4242])
    error_message = "The environment must require the approver's review."
  }
  assert {
    condition     = github_repository_environment.gate.can_admins_bypass == false
    error_message = "An administrator must not be able to skip the approval."
  }
  assert {
    condition     = data.github_user.approver.username == "example-owner"
    error_message = "With no approver named, the repository owner approves."
  }
  assert {
    condition     = strcontains(file("${path.module}/../.github/workflows/gate.yml"), "environment: ${github_repository_environment.gate.environment}")
    error_message = "The workflow's gate job must run in the environment the credential trusts."
  }
}

run "a_private_repository_gets_no_azure_trust" { # A7, A8
  # GitHub offers required reviewers only on public repositories for Free, Pro and Team plans,
  # so on a private repository the approval in front of the sign-in would not exist.
  command = plan

  override_data {
    target = data.github_repository.gate
    values = {
      visibility = "private"
    }
  }

  expect_failures = [azurerm_federated_identity_credential.gate_environment]
}

run "a_named_approver_replaces_the_owner" { # A8
  variables {
    approver = "someone-else"
  }
  assert {
    condition     = data.github_user.approver.username == "someone-else"
    error_message = "A named approver is the one whose review is required."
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

run "a_deployment_type_billed_for_reserved_capacity_is_refused" { # A5
  command = plan
  variables {
    judge_model = { name = "judge-model", version = "2026-02-02", deployment_type = "ProvisionedManaged" }
  }
  expect_failures = [var.judge_model]
}

run "an_answer_deployment_type_billed_for_reserved_capacity_is_refused" { # A5
  command = plan
  variables {
    answer_model = { name = "answer-model", version = "2026-01-01", deployment_type = "GlobalProvisionedManaged" }
  }
  expect_failures = [var.answer_model]
}
