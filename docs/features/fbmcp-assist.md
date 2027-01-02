# `fbmcp-assist`

`assist/fbmcp-assist` (`Fbmcp.Assist`) is an ASP.NET Core (.NET 10) service listening on port `5100` that powers `daph`'s AI chat, dashboard tile proposals, report drafting, and `fbmcp-c`'s automatic report summaries.

## HTTP Endpoints

| Method & Path | Permission | Purpose |
|---|---|---|
| `GET /health` | Anonymous | Returns `{ "status": "ok" }`. |
| `GET /v1/info` | `assistant.use` | Returns AI mode status (`enabled`), model, `cloud`, `maxToolRounds`, `host`, resolved `profile`, `dailyTokens`, and whether `houses` is available. |
| `GET /v1/verticals` | `assistant.use` | Returns embedded domain prompt modules and starter questions (plus `houses` when `Query:HousesMcpUrl` is configured and the model may see guests). |
| `GET /v1/usage?days=30` | `usage.read` | Returns per-day, per-user, per-work (`assistant` or `guests`), per-model question and token usage rows (up to 90 UTC days). |
| `POST /v1/chat` | `assistant.use` + `chat` rate limit | Streams an AI turn over Server-Sent Events (`text/event-stream`). |
| `GET /v1/settings` | `ai.manage` | Describes current model settings (never returns the raw API key; exposes `apiKeySet` and a 4-character `apiKeyHint` when length >= 8). |
| `PUT /v1/settings` | `ai.manage` | Validates, saves to the key service, and activates new model settings. `503` when the key service is away. |
| `DELETE /v1/settings` | `ai.manage` | Cancels active answers, disposes the model client, and removes address, model and key from the key service. It stays off after a restart, also when `Llm:*` names a model. |
| `POST /v1/settings/test` | `ai.manage` | Sends a one-word probe (`"Reply with the single word OK."`, 60 s timeout) to candidate unsaved settings. |
| `POST /v1/settings/check` | `ai.manage` | Runs a two-step synthetic tool-calling check (`count_matches`) against candidate unsaved settings and suggests a model profile (`small`, `medium`, `large`, or `""`). |
| `POST /v1/settings/models` | `ai.manage` | Queries `GET {BaseUrl}/models` on an OpenAI-compatible server and returns tool-capable model IDs. |
| `POST /internal/v1/report-summary` | Certificate of `fbmcp-c` | Generates a verified <= 120-word summary for `fbmcp-c` automatic reports. Returns `409` when AI mode is off, `422` when output fails length or number verification, when the month's budget is used up, or when the use cannot be counted. |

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
  - `houses` reads the user's own houses with their guests and tenants. It is refused with `400` when the model has no `Llm:BaseUrl` of its own, is marked as a cloud model (`Llm:Cloud`), or is not marked at all. An admin who sets the address of a provider has to mark it, because an address does not say who runs it.

## Server-Sent Events Protocol

`AssistTurn` writes synchronized SSE frames:
- `step`: `{ "text": "..." }` — emitted by `StepFunction` before each MCP tool invocation.
- `text`: `{ "delta": "..." }` — streamed assistant text chunks.
- `tile`: `{ "id": "t...", "width": 4|6|..., "spec": { ... } }` — emitted by `ProposeTileFunction` only after `TileChecker` validates the spec against `fbmcp-c` (`POST /api/v1/tiles/check`).
- `outline`: `{ "title": "...", "sections": [...] }` — emitted by `ProposeOutlineFunction`.
- `section`: `{ "text": "...", "tiles": [...], "sources": [...] }` — emitted by `WriteSectionFunction`.
- `error`: `{ "message": "..." }` — user-safe error summary (never exposes prompts, tokens, or raw tool results).
- `done`: `{ "tiles": N, "usage": { "inputTokens": ..., "outputTokens": ... }, "notice": ... }`; `notice` is `null` below 80% of the daily cap.

## Model Client, Profiles, and Retries

`ModelClient.Create` builds an `IChatClient` with a dedicated `SocketsHttpHandler` (`PooledConnectionLifetime = 5 min`) so disposing a client closes its connections. It uses `OpenAIClient` with optional `Llm:BaseUrl`, `UserAgentApplicationId = "fbmcp-assist"`, and `OpenCodeSessionPolicy` when targeting OpenCode endpoints. `Llm:Model` is required. Without `Llm:BaseUrl` the model is OpenAI's and always counts as a cloud model; a change with `cloud: false` and no address is refused with `400`.

`ModelProfiles` controls prompt size, history window, tool set, and parallel calls:

| Profile | Prompt | History Answers | Allowed Data Tools | Parallel Tool Calls |
|---|---|---|---|---|
| `small` | Compact | 2 | 12 aggregate tools (`SmallTools`, excludes raw row/detail tools) | No |
| `medium` | Full | 6 | All | Yes |
| `large` | Full | 20 | All | Yes |

`Llm:Options` is a JSON object, such as `{"temperature":0}`. `ExtraFields` adds its fields to each question. An admin changes them with `options` in `PUT /v1/settings`: leaving it out keeps the saved ones, and an empty text sends none. Fields that the assistant sets itself (`model`, `messages`, `stream`, tools, `response_format`, and the limits of an answer) are refused: `400` from the API, and no start with such a setting.

When `Llm:Profile` is empty, cloud models default to `large` and others to `medium`.

`CountingChatClient` enforces a single `Llm:MaxToolRounds` (1 to 20, default `6`) budget across the initial run and at most one automatic nudge retry if the model stops with no visible answer, only plan announcements (`IsPlanOnly`), or without calling `propose_outline` / `write_section`.

## Report Summary Verification (`NumberCheck`)

`ReportSummaryEndpoint` runs the LLM with `ToolMode = None` and passes the output through `NumberCheck.Unknown(text, title + "\n" + facts)`. `NumberCheck` normalizes digits, decimal/thousands separators, and English number words (`zero` through `twenty`, excluding `"one"`). If any number or digit-bearing identifier is absent from the report facts, `fbmcp-assist` retries once with the list of unknown tokens and returns HTTP `422` if unknown numbers remain.

## Configuration and Persistence

- **Settings persistence (`Keys:Url`, `Keys:Account`)**: Admin updates via `PUT /v1/settings` override the startup configuration `Llm:*` and stay across restarts. They are one value in the key service. Settings that cannot be read switch AI mode off. Settings saved for another API than the OpenAI one (`provider` is not `openai`) are deleted with their key, and AI mode is off until an admin sets up a model. An API key set as `Llm:ApiKey` in the environment stays where it was set.
- **Model address**: `PUT /v1/settings` takes any server outside of the installation. A name without a dot, or a name and password in the address, answers `400`. Where the address leads is checked again when the connection is made (`OutsideServers`), and no redirect is followed. Only the startup `Llm:BaseUrl` may be a service of the installation.
- **Rate limit (`RateLimit:ChatPerMinute`, default `20`)**: Fixed-window per-user limit on `POST /v1/chat`, returning HTTP `429` with `Retry-After: 60`.
- **Budget**: no model is asked before `UsageLedger` has set tokens aside in `fbmcp-c` (`/internal/v1/assistant-usage/reservations`): `Llm:TokensPerAnswer` (default `150000`) for a chat answer, less for a report summary and for an admin's model test or check. `fbmcp-c` refuses when the user's UTC day (`Llm:DailyTokensPerUser`, default `300000`; `0` = no limit per user) or the installation's UTC month (set by admins in `daph`) is used up, and the chat answers `429`. Report summaries, tests and checks count towards the month only.
- **Paused**: when `fbmcp-c` does not answer, the use cannot be counted and the chat answers `503` without asking a model.
- **Metering**: `MeteredModel` counts every call to a model, the retry's included. A call whose use the server does not report, or that was stopped, counts as the most it can have used (half the bytes sent, plus the output limit). A call the server refused counts nothing. An answer that used its share gets no more tool calls: its next call writes the answer.
- **Settling**: at the end the real use replaces the reservation, tried three times. If it never arrives, what was set aside stays counted. The answer that crosses the day's limit is finished, and `done.notice` says so from 80% on.
- **Prompt order**: The instructions that are the same for everyone come first; the day, the page and the user's own text follow. A server that caches the start of a prompt can reuse it. Tokens it reads from its cache count towards the daily cap.
