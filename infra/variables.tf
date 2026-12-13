variable "repository" {
  description = "GitHub repository whose workflow may sign in as the pipeline identity, as owner/name."
  type        = string

  validation {
    condition     = can(regex("^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", var.repository))
    error_message = "repository must be owner/name."
  }
}

variable "location" {
  description = "Azure region for the group and every resource in it."
  type        = string
}

variable "answer_model" {
  description = "Model behind the gate-answer deployment: the model inside the application under test."
  type        = object({ name = string, version = string })
}

variable "judge_model" {
  description = "Model behind the gate-judge deployment: scores groundedness."
  type        = object({ name = string, version = string })
}

variable "resource_group_name" {
  description = "Resource group that holds everything. Destroying the environment removes it."
  type        = string
  default     = "rg-ai-release-gate"
}

variable "deployment_sku" {
  description = "Deployment type of both deployments."
  type        = string
  default     = "GlobalStandard"
}

variable "capacity" {
  description = "Capacity of each deployment, in thousands of tokens per minute. This is the spending ceiling."
  type        = number
  default     = 10

  validation {
    condition     = var.capacity >= 1 && var.capacity <= 50
    error_message = "capacity must be between 1 and 50 (thousands of tokens per minute)."
  }
}

variable "approver" {
  description = "GitHub user whose approval every gate run needs before it can reach Azure. Empty means the repository owner."
  type        = string
  default     = ""
}

variable "maintainer_object_id" {
  description = "Entra object id of the person who runs the gate locally. Empty grants no one."
  type        = string
  default     = ""
}
