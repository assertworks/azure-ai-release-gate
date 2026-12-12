# 1. Target .NET 11

Date: 2026-12-12
Status: Accepted

## Context

The repository shows AI quality engineering in the Microsoft ecosystem. The role it is written for names Microsoft platforms and several evaluation frameworks, most of which are Python or Node tools. It names no programming language.

## Decision

All projects target `net11.0`. `global.json` pins the SDK to the 11.0 feature band. Evaluation uses `Microsoft.Extensions.AI.Evaluation`, the .NET evaluation library from Microsoft.

## Consequences

- The code runs on the current .NET release; .NET 10 is the long-term-support release and is not targeted.
- A team that standardizes on a Python or Node evaluation framework will not find it here. A later increment adds one interoperability check against a named non-.NET framework.
