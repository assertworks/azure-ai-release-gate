terraform {
  required_version = ">= 1.7" # the first version with mocked providers in `terraform test`

  required_providers {
    azurerm = { source = "hashicorp/azurerm", version = "~> 5.16" }
    github  = { source = "integrations/github", version = "~> 6.13" }
  }
}

# The subscription comes from ARM_SUBSCRIPTION_ID and the sign-in from `az login`,
# so no id and no credential is written in this repository.
provider "azurerm" {
  features {
    cognitive_account {
      # A deleted AI resource is otherwise kept for recovery and blocks its own name.
      purge_soft_delete_on_destroy = true
    }
  }
}

# Signs in with GITHUB_TOKEN, or with the GitHub CLI's login when that is unset.
provider "github" {
  owner = split("/", var.repository)[0]
}
