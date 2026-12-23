<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# One domain at a time

fbmcp-query serves every domain at `/mcp`. It also serves each domain alone, at its own endpoint:

| Endpoint | What it serves |
|---|---|
| `/mcp` | Every workflow the user may read |
| `/mcp/monitoring` | Fleet and log workflows only |
| `/mcp/hotels` | Hotel workflows only |
| `/mcp/real-estate` | Real-estate workflows only |
| `/mcp/schools` | School workflows only |
| `/mcp/financial` | Financial workflows only |

Any other path under `/mcp/` is 404. Names are exact: `/mcp/Hotels` is 404 too.

The tools, the sign-in and the roles are the same on every endpoint. Each domain's plugin
(`fbmcp-ai/domains/<domain>/`) points at its own endpoint, so a hotels assistant never sees monitoring data.

## Which domain a workflow is in

fbmcp-c decides it, and returns it as `preset` on every workflow (fbmcp-c `docs/features/datasets.md`, "The
domain"). It is the workflow's `dataset.dashboard.preset`, or a guess from its fields with the same rules as daph.
Plain event workflows (no `dataset`) are monitoring.

## What a domain endpoint changes

Every call to fbmcp-c goes through `Api/OperatorClient.cs`, so the rules sit there, in one place
(`Api/DomainScope.cs` gives the domain of the call):

- **`list_workflows`** asks fbmcp-c for `?preset=<domain>`. It also drops any workflow whose `preset` is not the domain,
  so a fbmcp-c that ignores the filter shows no workflows rather than all of them.
- **A workflow argument** of another domain is "not found", before fbmcp-c is asked anything. This covers several ids
  separated by commas, and the ids inside request bodies (`query_analytics`, `compare_subjects`).
- **No workflow** means every workflow of the domain: the row tools get the domain's ids.
- **Links to daph** are the one exception: `OperatorClient.EveryWorkflowAsync` reads every workflow, because a workspace's
  address depends on all of them. Nothing else of that list is returned.
- **Answers that cover every workflow** keep only the domain's: `workflow_overview`, `list_rules`, `list_runs`, and
  `list_agents` (each agent lists only the domain's workflows; agents without any are left out).
- **A row or run of another domain** (`get_row`, `get_run`) is "not found".
- **The instructions** the client gets say which domain the endpoint serves.

This is a filter, not a permission. fbmcp-c still checks the user's roles on every call, on every endpoint.

## Sign-in

Each domain endpoint is its own OAuth resource (RFC 9728). An unsigned call to `/mcp/hotels` gets a 401 pointing at
`/.well-known/oauth-protected-resource/mcp/hotels`, which names `http://<host>/mcp/hotels` as the resource. The
token is the same as for `/mcp` (audience `fbmcp-mcp`).
