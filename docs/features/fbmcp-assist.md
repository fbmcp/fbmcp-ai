# `fbmcp-assist`

`assist/fbmcp-assist` (`Fbmcp.Assist`) is an ASP.NET Core (.NET 10) service listening on port `5100` that powers `daph`'s AI chat, dashboard tile proposals, report drafting, and `fbmcp-c`'s automatic report summaries.

## HTTP Endpoints

| Method & Path | Auth Policy | Purpose |
|---|---|---|
| `GET /health` | Anonymous | Returns `{ "status": "ok" }`. |
| `GET /v1/info` | Authenticated | Returns AI mode status (`enabled`), provider, resolved model, `cloud`, `maxToolRounds`, `host`, resolved `profile`, `dailyTokens`, and whether `houses` is available. |
| `GET /v1/verticals` | Authenticated | Returns embedded domain prompt modules and starter questions (plus `houses` when `Query:HousesMcpUrl` is configured). |
| `GET /v1/usage?days=30` | `Admin` | Returns per-day, per-user, per-model question and token usage rows (up to 90 UTC days). |
| `POST /v1/chat` | Authenticated + `chat` rate limit | Streams an AI turn over Server-Sent Events (`text/event-stream`). |
| `GET /v1/settings` | `Admin` | Describes current model settings (never returns the raw API key; exposes `apiKeySet` and a 4-character `apiKeyHint` when length >= 8). |
| `PUT /v1/settings` | `Admin` | Validates, persists to `Llm:SettingsFile`, and activates new model settings. |
| `DELETE /v1/settings` | `Admin` | Cancels active answers, disposes the model client, scrubs and disables `Llm:SettingsFile`, and sets `IgnoreEnvironmentKey = true`. |
| `POST /v1/settings/test` | `Admin` | Sends a one-word probe (`"Reply with the single word OK."`, 60 s timeout) to candidate unsaved settings. |
| `POST /v1/settings/check` | `Admin` | Runs a two-step synthetic tool-calling check (`count_matches`) against candidate unsaved settings and suggests a model profile (`small`, `medium`, `large`, or `""`). |
| `POST /v1/settings/models` | `Admin` | Queries `GET {BaseUrl}/models` on an OpenAI-compatible server and returns tool-capable model IDs. |
| `POST /internal/v1/report-summary` | `X-Fbmcp-Internal-Secret` | Generates a verified <= 120-word summary for `fbmcp-c` automatic reports. Returns `404` when `Internal:Secret` is empty, `401` on secret mismatch, `409` when AI mode is off, `422` when output fails length or number verification. |

## Chat Modes and Validation

`POST /v1/chat` validates requests before opening the SSE stream:
- `messages`: 1 to 40 turns (`user` or `assistant`), each 1 to 8,000 non-whitespace characters, ending with a `user` turn.
- `conversationId`: optional, 1 to 64 ASCII letters, digits, `-`, or `_`.
- `mode`: `chat` (default), `outline`, `section`, or `rewrite`.
  - `chat`: opens MCP data tools plus `propose_tile` (omitted when `scope.preset == "houses"`).
  - `outline`: opens MCP data tools plus `propose_outline` (title + 1 to 7 sections).
  - `section`: requires `section.heading` (<= 120 chars); opens MCP data tools plus `propose_tile` and `write_section`.
  - `rewrite`: opens no tools.
- `scope`: optional `preset` (must be a known vertical or `houses` when enabled), `workspace`, `workflows` (<= 20), `range`, `from`, `to`, `filters` (<= 400 chars), `entity`.

## Server-Sent Events Protocol

`AssistTurn` writes synchronized SSE frames:
- `step`: `{ "text": "..." }` — emitted by `StepFunction` before each MCP tool invocation.
- `text`: `{ "delta": "..." }` — streamed assistant text chunks.
- `tile`: `{ "id": "t...", "width": 4|6|..., "spec": { ... } }` — emitted by `ProposeTileFunction` only after `TileChecker` validates the spec against `fbmcp-c` (`POST /api/v1/tiles/check`).
- `outline`: `{ "title": "...", "sections": [...] }` — emitted by `ProposeOutlineFunction`.
- `section`: `{ "text": "...", "tiles": [...], "sources": [...] }` — emitted by `WriteSectionFunction`.
- `error`: `{ "message": "..." }` — user-safe error summary (never exposes prompts, tokens, or raw tool results).
- `done`: `{ "tiles": N, "usage": { "inputTokens": ..., "outputTokens": ... } }`.

## LLM Providers, Profiles, and Retries

`ModelClient.Create` builds an `IChatClient` with a dedicated `SocketsHttpHandler` (`PooledConnectionLifetime = 5 min`) so disposing a client closes its connections:
- `openai`: uses `OpenAIClient` with optional `Llm:BaseUrl`, `UserAgentApplicationId = "fbmcp-assist"`, and `OpenCodeSessionPolicy` when targeting OpenCode endpoints.
- `anthropic`: uses `AnthropicClient` with `Llm:ApiKey` or `ANTHROPIC_API_KEY` (unless `IgnoreEnvironmentKey` is set), defaulting to `claude-opus-5-5` when `Llm:Model` is empty.

`ModelProfiles` controls prompt size, history window, tool set, and parallel calls:

| Profile | Prompt | History Answers | Allowed Data Tools | Parallel Tool Calls |
|---|---|---|---|---|
| `small` | Compact | 2 | 12 aggregate tools (`SmallTools`, excludes raw row/detail tools) | No |
| `medium` | Full | 6 | All | Yes |
| `large` | Full | 20 | All | Yes |

When `Llm:Profile` is empty, cloud models default to `large` and local models default to `medium`.

`CountingChatClient` enforces a single `Llm:MaxToolRounds` (1 to 20, default `6`) budget across the initial run and at most one automatic nudge retry if the model stops with no visible answer, only plan announcements (`IsPlanOnly`), or without calling `propose_outline` / `write_section`.

## Report Summary Verification (`NumberCheck`)

`ReportSummaryEndpoint` runs the LLM with `ToolMode = None` and passes the output through `NumberCheck.Unknown(text, title + "\n" + facts)`. `NumberCheck` normalizes digits, decimal/thousands separators, and English number words (`zero` through `twenty`, excluding `"one"`). If any number or digit-bearing identifier is absent from the report facts, `fbmcp-assist` retries once with the list of unknown tokens and returns HTTP `422` if unknown numbers remain.

## Configuration and Persistence

- **Settings persistence (`Llm:SettingsFile`, default `data/model-settings.json`)**: Admin updates via `PUT /v1/settings` override startup `Llm:*` configuration and persist across restarts. On write, the existing file is overwritten with zero bytes and flushed before atomic replacement with Unix mode `0600`.
- **Host allowlist (`Llm:AllowedHosts`)**: Comma-separated hosts permitted in `PUT /v1/settings` in addition to the startup `Llm:BaseUrl` host, `api.openai.com`, and `api.anthropic.com`.
- **Rate limit (`RateLimit:ChatPerMinute`, default `20`)**: Fixed-window per-user limit on `POST /v1/chat`, returning HTTP `429` with `Retry-After: 60`.
- **Daily token cap (`Llm:DailyTokensPerUser`, default `0` = unlimited)**: Enforced against `UsageLedger` (`Llm:UsageFile`, default `data/usage.json`, 90-day retention).
