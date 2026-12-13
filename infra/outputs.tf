output "workflow_settings" {
  description = "The four values the workflow reads. Identifiers and an address, not credentials."
  value       = local.workflow_settings
}

output "resource_group" {
  description = "The group that holds the environment."
  value       = azurerm_resource_group.gate.name
}
