<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-assist

fbmcp-assist is the backend of daph's AI mode. A user asks a question in plain words, for example "which terminals had more errors than last week?". fbmcp-assist lets a model read the answer through [fbmcp-query](../../mcp/fbmcp-query)'s tools and propose dashboard tiles. daph shows the answer and the tiles, and saves the tiles the user keeps in fbmcp-c.

```
daph ──SSE──▶ fbmcp-assist ──MCP──▶ fbmcp-query ──▶ fbmcp-c   (data, read-only, as the user)
                   ├──MCP──▶ fbmcp-houses-mcp ──▶ fbmcp-crud   (the user's own houses, read-only, as the user)
                   │  └──────────────────────────────▶ fbmcp-c   (POST /api/v1/tiles/check, notes per vertical)
                   └──▶ model: OpenAI-compatible server or the Claude API
```

ASP.NET Core on .NET 10 with [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) for the model and the tool loop, the official C# MCP SDK for fbmcp-query, and the official Anthropic SDK for Claude.

## What it does and does not do

- It keeps no conversations. daph sends the whole conversation with each question. It stores only the model settings an admin changes in daph, and token counts per day and user.
- It fits the model and the data: a model profile for small, medium or large models, and each vertical's description plus the installation's own notes ([docs/verticals-and-profiles.md](docs/verticals-and-profiles.md)).
- It answers questions about the user's own houses from [fbmcp-houses-mcp](../../domains/real-estate/mcp/fbmcp-houses-mcp), in words only and apart from the dashboards ([docs/verticals-and-profiles.md](docs/verticals-and-profiles.md#the-users-own-houses)).
- It drafts reports for daph: an outline, then one section at a time.
- It changes nothing. The data tools are read-only, and the tile check stores nothing.
- The model never draws numbers. A tile is a spec (what to ask fbmcp-c); daph reads the data with the user's own token. So a tile always shows real, current data.
- fbmcp-c owns the tile rules ([dashboards](../../../fbmcp-c/docs/features/dashboards.md)). A spec that fbmcp-c refuses goes back to the model with the wrong fields, and the model fixes it.
- It calls fbmcp-query and fbmcp-c as the signed-in user, with tokens from fbmcp-a. daph's token is never sent on.

## Models

| `Llm:Provider` | Runs | Settings |
|---|---|---|
| `openai` | Any server with the OpenAI chat API: [llama.cpp](https://github.com/ggml-org/llama.cpp)'s `llama-server`, [Ollama](https://ollama.com), [vLLM](https://docs.vllm.ai), LM Studio, or OpenAI | `BaseUrl` (for example `http://localhost:8081/v1`), `Model`, `ApiKey` if the server needs one |
| `anthropic` | The Claude API | `Model` (default `claude-opus-5-5`), `ApiKey` or `ANTHROPIC_API_KEY` |

- The model must support tool calls. For `llama-server`, start it with `--jinja`. Small models (under 7B) often fail at multi-step tool use.
- The model needs a context of 16k tokens or more: the tool list alone is longer than 4k. Ollama and LM Studio start with 4k unless told otherwise (see fbmcp-docker's README).
- `Llm:MaxOutputTokens` (default 12000) caps one answer, which also stops a small model that starts repeating itself.
- `Llm:Cloud` says whether questions leave the installation. daph shows it. When it is empty, it is true for `anthropic` and for `openai` without `BaseUrl`.
- **AI mode is off until a model is set up**: for `openai`, `Model` and either `BaseUrl` or `ApiKey`; for `anthropic`, `ApiKey` or `ANTHROPIC_API_KEY`. While it is off, `GET /v1/info` says `"enabled": false`, daph shows no chat, and `/v1/chat` answers 409.
- **Admins can switch AI mode off** in daph (`DELETE /v1/settings`). It stops running answers, closes the connections to the model's server, wipes the saved address, model and API key (the file's old bytes are overwritten), and stays off after a restart. From then on the `Llm` settings and `ANTHROPIC_API_KEY` are ignored: an admin switches AI mode on again by saving a model and key.
- `Llm:AllowedHosts` (comma-separated) lists the model hosts an admin may choose in daph. `api.openai.com`, `api.anthropic.com` and the host of `Llm:BaseUrl` are always allowed; any other address is refused, so the assistant and its key cannot be pointed at an internal service.
- `RateLimit:ChatPerMinute` (default 20) limits the questions one user sends a minute; more get 429 with `Retry-After`.
- Admins can change the provider, address, model, API key and cloud flag in daph (Settings > AI model). The change is saved to `Llm:SettingsFile` (default `data/model-settings.json`, readable by this service only) and wins over the `Llm` settings, also after a restart. Delete the file to go back to the `Llm` settings. The file holds the API key: never commit it (it is in `.gitignore`).
- **OpenCode.** For `opencode.ai` addresses, each model call carries `x-opencode-session` (daph's conversation id) and a user agent that starts with `fbmcp-assist`, as OpenCode asks. OpenCode Go (`https://opencode.ai/inference/go/openai/v1`) refuses chat calls without the session header. OpenCode says Go is designed for coding agents and watches traffic for abuse. `kimi-k3` answered well in a test; `glm-5.3-flash` wrote its reasoning into the answer.
- `Llm:MaxToolRounds` (default 6) limits the model calls of one answer.
- `Llm:Profile` (`small`, `medium`, `large`, or empty for automatic) sets how much the model gets at once. Admins pick it, and can check a model, in daph ([docs/verticals-and-profiles.md](docs/verticals-and-profiles.md)).
- `Llm:DailyTokensPerUser` (default 0, no limit) caps each user's model tokens per UTC day.
- `Query:Tools` limits the fbmcp-query tools the model may use. Empty: all. For small models, leave out the row tools (`search_rows`, `get_row`): they return log lines, which cost many tokens.

## Build, test, run

```sh
dotnet build fbmcp-assist.slnx
dotnet test fbmcp-assist.slnx
dotnet run --project src/Fbmcp.Assist     # http://localhost:5100
```

- `dotnet run` needs fbmcp-a, Keycloak, fbmcp-c, fbmcp-query and a model server, for example from [fbmcp-docker](../../../fbmcp-docker).
- Put the shared secret in `src/Fbmcp.Assist/appsettings.Local.json` (not committed): `{"Auth":{"ServiceSecret":"..."}}`.
- The tests use a scripted model, so they need no model server. A contract test checks `propose_tile` against fbmcp-c's `TileSpec` in `fbmcp-c/docs/api/operator.openapi.json` (a sibling repository, or `$FBMCP_SRC`).

## Settings

| Setting | Meaning | Default |
|---|---|---|
| `FbmcpC:BaseUrl` | fbmcp-c's address | `http://localhost:5080` |
| `Query:McpUrl` | fbmcp-query's MCP endpoint | `http://localhost:5090/mcp` |
| `Query:HousesMcpUrl` | [fbmcp-houses-mcp](../../domains/real-estate/mcp/fbmcp-houses-mcp)'s MCP endpoint, for questions about the user's own houses. Empty: no such questions | |
| `Query:Audience` | fbmcp-query's client id | `fbmcp-mcp` |
| `Auth:ServiceUrl`, `Auth:ServiceSecret` | fbmcp-a's address and the shared secret | required |
| `Auth:Audience` | The audience of daph's tokens for this service | `fbmcp-assist` |
| `Llm:*` | See [Models](#models) | `openai`, no model: AI mode off |
| `Llm:SettingsFile` | Where the model settings changed in daph are kept | `data/model-settings.json` |
| `Llm:UsageFile` | Where the token counts per day and user are kept | `data/usage.json` |
| `Cors:Origins` | daph's origins | `http://localhost:4200` |

## Keycloak

| Client | Change |
|---|---|
| `fbmcp-portal` (daph) | An audience mapper adds `fbmcp-assist`, so daph's token is accepted here |
| `fbmcp-assist` | Confidential, `standard.token.exchange.enabled`. Audience mappers add `fbmcp-mcp` and `fbmcp-c`, the audiences it may exchange for |

They are in `fbmcp-docker/keycloak/fbmcp-realm.json`. For a real installation, replace the secret.

## Documentation

- [docs/api.md](docs/api.md): the calls daph makes and the events it gets.
- [docs/verticals-and-profiles.md](docs/verticals-and-profiles.md): verticals and notes, model profiles, report drafting, usage.
