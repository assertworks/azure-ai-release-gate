# The environment's settings. None of it is secret.
# Models were chosen on 2026-12-14 from what the subscription's quota allows in this
# region; see decision D3 in docs/design/0001-live-gate-infrastructure-and-end-to-end-tests.md.

repository = "assertworks/azure-ai-release-gate"
location   = "eastus2"

answer_model = { name = "gpt-4.1-mini", version = "2025-04-14", deployment_type = "GlobalStandard" }
judge_model  = { name = "gpt-5.4-mini", version = "2026-03-17", deployment_type = "DataZoneStandard" }
