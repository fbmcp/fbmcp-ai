# `fbmcp-query`

`mcp/fbmcp-query` (`Fbmcp.Query`) is a read-only ASP.NET Core Streamable HTTP MCP server listening on port `5090`. It stores no data locally and proxies every query to `fbmcp-c`'s operator API (`/api/v1`) as the signed-in user.

## Endpoints and Domain Scoping

| Route | Auth | Behavior |
|---|---|---|
| `GET /health` | Anonymous | Returns `{ "status": "ok" }`. |
| `/mcp` (from `Mcp:PublicUrl`) | Required (`fbmcp-mcp`) | Serves all workflows across all domains. |
| `/mcp/{domain:fbmcpdomain}` | Required (`fbmcp-mcp`) | Serves only workflows belonging to `{domain}`. Unknown domains return `404`. |
| `/.well-known/oauth-protected-resource/...` | Anonymous | RFC 9728 OAuth Protected Resource Metadata pointing to `Keycloak:Authority` with scope `openid` (per-domain metadata for `/mcp/{domain}`). |

`DomainScope.Known` defines the five valid domains: `monitoring`, `schools`, `hotels`, `financial`, `real-estate`. On a domain-scoped route:
- `ConfigureSessionOptions` appends domain-scoping instructions to the MCP `ServerInstructions`.
- On every domain except `monitoring`, the session has none of the tools in `MonitoringTools.MonitoringOnly` (alerts, traces, topology, root cause, change events and monitoring status). `get_log_patterns` and `export_report_markdown` stay.
- `OperatorClient` caches the domain's workflow IDs per HTTP request (`HttpContext.Items`) and rejects access to workflows outside that domain.

## Authentication and Token Exchange

- Incoming bearer tokens are validated by `fbmcp-a` for audience `Keycloak:ClientId` (default `fbmcp-mcp`).
- `OperatorClient` uses `.AddFbmcpAuthTokenHandler("fbmcp-c")` to exchange the caller's token via `fbmcp-a` (RFC 8693) for audience `fbmcp-c` on every downstream request.

## Configuration Options

- `FbmcpC:BaseUrl` (default `https://localhost:5081`) and `FbmcpC:Timeout` (default `30s`)
- `Keycloak:Authority` (default `http://localhost:8080/realms/fbmcp`) and `Keycloak:ClientId` (default `fbmcp-mcp`)
- `Mcp:PublicUrl` (default `http://localhost:5090/mcp`)
- `Mcp:PortalUrl` (optional `daph` URL used by `PortalLinks` to attach clickable portal links to answers)
- `Auth:ServiceUrl`, `Auth:Audience`
- `Service:Certificates` (required), `Service:Port` (`5090`), `Service:LocalPort` (`5091`)

## MCP Tools (All Read-Only, Idempotent)

### Summary and Discovery (`SummaryTools`)
- `list_workflows` — Lists available workflows and their metadata.
- `count_matches` — Counts workflow matches per terminal or day in a UTC time range.
- `top_categories` — Ranks top values of a category attribute.
- `category_trend` — Returns category values per day over a range.
- `measure_stats` — Computes measure statistics grouped by an attribute value.
- `measures_as_of` — Returns measures as they stood at a specific timestamp.
- `compare_subjects` — Compares subjects across workflows.

### Multi-Dimensional Analytics (`QueryAnalyticsTools`)
- `query_analytics` — Executes arbitrary sums, quantiles, time buckets, filters, and 0D–2D groupings against `fbmcp-c`.

### Rows and Time Series (`RowTools`)
- `match_timeline` — Returns match counts over time.
- `search_rows` — Searches matched log lines / rows.
- `get_row` — Retrieves a single matched row.
- `numeric_attributes` — Lists numeric attributes available for a workflow.
- `attribute_series` — Returns a numeric attribute series over time.

### Business Rules (`RuleTools`)
- `list_rules` — Lists configured business rules.
- `rule_results` — Returns one rule's evaluated results.
- `rule_totals` — Counts rule cases, outcomes, and durations.
- `rule_durations` — Returns rule durations over time.
- `rule_outcomes` — Returns rule outcomes over time.

### Overview and Reports (`OverviewTools`, `ReportTools`)
- `workflow_overview` — Identifies workflows that look unusual against attention thresholds.
- `build_report` — Builds a date-range report payload.

### Monitoring Observability (`MonitoringTools`)
- `get_monitoring_status` — Returns monitoring health status.
- `list_alerts` — Lists monitoring alerts.
- `get_alert` — Returns details for a single alert.
- `list_traces` — Lists distributed traces.
- `get_trace` — Returns a trace waterfall.
- `get_topology` — Returns service topology.
- `analyze_root_cause` — Runs root cause analysis (RCA).
- `list_change_events` — Lists recorded change events.
- `get_log_patterns` — Returns clustered log patterns.
- `export_report_markdown` — Exports a report as Markdown.

### System (`SystemTools`)
- `list_runs` — Lists workflow ingestion runs. Needs `operations.read`.
- `get_run` — Retrieves details for one run. Needs `operations.read`.
- `list_agents` — Lists registered ingestion agents. Needs `operations.read`.
- `whoami` — Returns the authenticated user's identity and roles.
