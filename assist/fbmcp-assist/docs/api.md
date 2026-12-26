# API

Every call needs a daph access token (audience `fbmcp-assist`). `GET /health` needs none, and `/internal/v1` takes a shared secret instead.

## `GET /v1/info`

What daph shows about the model.

```json
{"enabled":true,"provider":"openai","model":"qwen3-8b","cloud":false,"maxToolRounds":6,"host":"localhost","profile":"small","dailyTokens":0,"houses":false}
```

`profile` is the model profile in use ([verticals-and-profiles.md](verticals-and-profiles.md)). `dailyTokens` is each user's daily token limit, 0 for none. `houses` is true when questions about the user's own houses can be asked (`Query:HousesMcpUrl`).

`enabled` is false while AI mode is off (no model set up, or an admin switched it off); then the other fields are empty and daph shows no chat. `cloud` is true when questions and the data that tools read leave this installation. `host` is where they go, for example `opencode.ai`.

## Model settings (admins only)

These calls need the `admin` role of `fbmcp-c` in daph's token (`Keycloak:RolesClient`, `Keycloak:AdminRole`). Others get 403.

### `GET /v1/settings`

```json
{"enabled":true,"provider":"openai","baseUrl":"https://opencode.ai/inference/openai/v1","model":"glm-5.3-flash","cloud":true,"apiKeySet":true,"apiKeyHint":"…dB6","saved":true,"profile":"","resolvedProfile":"large"}
```

`profile` is what the admin picked: `small`, `medium`, `large`, or `""` for automatic. `resolvedProfile` is the one in use: automatic is `large` for a cloud model and `medium` for a local one.

The API key is never sent back, only whether one is set and its last 4 characters. `saved` is false while the `Llm` settings are used.

### `PUT /v1/settings`

```json
{"provider":"openai","baseUrl":"https://opencode.ai/inference/openai/v1","model":"glm-5.3-flash","cloud":true,"apiKey":"...","profile":"medium"}
```

- Every field is optional; a missing one keeps its value.
- `apiKey`: missing keeps the saved key, `""` removes it.
- A new `provider` or `baseUrl` host needs `apiKey` again, so the saved key never goes to a new address.
- The answer is the new settings, as in `GET`. The next answer uses them. A wrong change gets 400 with the fields to fix.
- While AI mode is off, a good change switches it on. It needs a model and a key, or a local server's address: after a switch-off nothing of the old settings is left to fall back on.

### `DELETE /v1/settings`

Switches AI mode off for everyone. Running answers stop with an `error` event, the connections to the model's server close, and the saved address, model and API key are wiped from memory and disk. It stays off after a restart, and the `Llm` settings and `ANTHROPIC_API_KEY` are ignored until a `PUT` switches it on again. The answer is the settings, as in `GET`, with `enabled: false`.

### `POST /v1/settings/test`

The same body as `PUT`, not saved. It asks the model for one word. The answer is `{"ok":true,"message":"The model answered: \"OK\""}`, or `ok: false` with a reason that holds no key.

### `POST /v1/settings/check`

The same body as `PUT`, not saved. It gives the model a stand-in `count_matches` tool and one question, and checks four steps:

| Step | Passes when the model |
|---|---|
| `tools` | calls the tool |
| `arguments` | asks for the right workflow (`atm-errors`) and range (`last_7d`) |
| `result` | writes the number the tool returned (1,204) |
| `format` | starts its answer with the finding in bold |

```json
{"steps":[{"id":"tools","label":"Calls a tool","ok":true,"detail":"count_matches","seconds":1.8}],"suggestedProfile":"medium","summary":"..."}
```

`suggestedProfile` is `""` when the model called no tool (it cannot answer questions about the data), `small` when a step failed or it took over 30 seconds, and otherwise `large` for a cloud model and `medium` for a local one.

### `POST /v1/settings/models`

The same body as `PUT`, not saved. It reads `GET {baseUrl}/models` and returns `{"models":[...]}`: the models that can call tools, or all when the server does not say. Empty for `anthropic` or when the server does not answer.

## `GET /v1/verticals`

Any signed-in user. The verticals fbmcp-assist knows, with the description the model reads and the shipped starter questions: `[{"preset":"hotels","title":"Hotels","module":"...","starters":["..."]}]`. daph shows the description read-only in Settings > AI prompts, next to the installation's own notes, which fbmcp-c keeps. With houses, the list also has `houses`, which has no notes.

## `GET /v1/usage?days=30`

Admins only. Questions and model tokens per UTC day, user and model, for the last `days` (1-90):
`[{"day":"2026-12-12","userId":"…","userName":"ann","model":"qwen3-8b","questions":4,"inputTokens":18230,"outputTokens":1904}]`.
Only counts are kept, in `Llm:UsageFile` (default `data/usage.json`), for 90 days. No question or answer is written.

## `POST /internal/v1/report-summary`

For fbmcp-c only: the AI summary of an automatic report. It needs the header `X-Fbmcp-Internal-Secret` with `Internal:Secret`. The reverse proxy does not pass `/internal` on.

```json
{"preset":"monitoring","title":"ATM fleet: weekly report, 5–11 May 2025","facts":"## Summary\n164 outages, 85 hours in all...","notes":"..."}
```

`facts` (1-20,000 characters) is the report's own text and all the model gets: it has no tools. The answer is `{"text":"..."}`.

Every number written as digits in the text must be in `facts`. If one is not, the model is asked once more, and then the text is refused. The words around the numbers are not checked.

| Status | When |
|---|---|
| 400 | A field is missing or too long |
| 401 | The secret is wrong |
| 404 | `Internal:Secret` is empty |
| 409 | AI mode is off |
| 422 | No usable text. `detail` says why |

The tokens count in `/v1/usage` under the name "Scheduled reports".

## `POST /v1/chat`

```json
{
  "messages": [
    {"role": "user", "content": "Which terminals had more errors than last week?"}
  ],
  "dashboard": {"title": "October", "tiles": [{"title": "Errors", "kind": "total", "scope": "total · atm-errors · last_7d"}]}
}
```

- `messages`: 1-40, each `user` or `assistant` with 1-8000 characters. The last one is the user's. Send the earlier answers as `assistant` text.
- `dashboard` (optional): the dashboard the user has open, so the model knows what is there. `scope` (optional) says what a tile reads.
- `scope` (optional): where the user is in daph. `preset` (the vertical), `workspace` (its title), `workflows` (at most 20 ids), `range` or `from` and `to`, `filters` (the page's filters in words, at most 400 characters) and `entity` (the subject the page shows). The model reads it as "the user is looking at…" and uses it when a question does not say otherwise.
  `preset: "houses"` asks about the user's own houses: only mode `chat`, no `tile` events, and only `entity` (the house on the page) is read. Without houses it gets 400.
- `mode` (optional): `chat` (the default), `outline`, `section` or `rewrite`, for daph's reports:
  - `outline`: the model reads the data, then proposes a report title and at most 7 sections with `propose_outline`.
  - `section`: the model writes one section, given in `section` (`heading`, required; `reportTitle`, `ask`, and the report's `others` headings), with `write_section`. It shows 1-2 tiles for the section; a `write_section` call before any tile was shown is sent back once to add a chart. daph asks for the sections one at a time.
  - `rewrite`: the model rewrites the text in the last message as asked. It gets no tools, so it keeps the numbers as they are.
- `conversationId` (optional): 1-64 letters, digits, `-` or `_`, the same for one conversation. It goes to OpenCode as `x-opencode-session`, for routing and caching.
- A wrong request gets 400 with a validation problem. While AI mode is off it gets 409. A user past the daily limit (`Llm:DailyTokensPerUser`) gets 429 until the next UTC day. Otherwise the answer is `text/event-stream`:

| Event | Data | Meaning |
|---|---|---|
| `step` | `{"text":"Counting matches, per terminal, errors, last_7d"}` | A data tool started |
| `tile` | `{"id":"t3f9a1c2b0d","width":6,"spec":{...}}` | A tile spec that fbmcp-c accepted, with its defaults. `width` is columns of the 12-column dashboard grid. Save it in a dashboard as it is |
| `text` | `{"delta":"Mostly one terminal. "}` | A piece of the answer |
| `outline` | `{"title":"March occupancy","sections":[{"heading":"Summary","ask":"How did occupancy change?"}]}` | mode `outline`: the proposed outline |
| `section` | `{"text":"...","tiles":["t3f9a1c2b0d"],"sources":["Counting matches, ..."]}` | mode `section`: the section's text, the ids of the tiles it keeps (tiles of this answer only), and what data was read |
| `error` | `{"message":"..."}` | The answer failed. The message is safe to show; it holds no prompts or data |
| `done` | `{"tiles":1,"usage":{"inputTokens":18230,"outputTokens":1904}}` | The answer is complete, with the model tokens it used |

The stream ends after `done` or `error`. Closing the stream stops the answer.

In `outline` and `section` mode, a model that did not call `propose_outline` or `write_section` is asked once more; if it still did not, the stream ends with an `error` event.

If the model's answer shows the user nothing (no tile, and no text beyond `[Data read: ...]`, `[Tiles shown: ...]`
and `Follow-up:` lines, which daph hides), fbmcp-assist asks the model once more, with what it already read. It does
the same when the model's last text only says what it is about to do ("I'll compare totals with the previous week"),
with or without tiles: the model stopped before it answered. Such plan lines are English phrases without bold; a
finding is always bold. The second run streams on in the same answer (`ChatEndpoints.HasAnswer`,
`ChatEndpoints.IsPlanOnly`, `ChatEndpoints.Nudge`).

The retry shares the answer's budget: one question makes at most `Llm:MaxToolRounds` + 1 model calls (the rounds
of tool calls, and a last call that must write), with or without a retry. The retry gets only the rounds the first
run left, and none when it used them all. There is never a second retry.

The last call of each run is offered no tools (`CountingChatClient`), so a model that keeps reading data still has to
write its answer from what it read. Without this, a question that used every round ended with nothing.

If the answer still has no text and a model call ended on its output limit (`length`), the stream ends with an `error`
event that says so and names `Llm:MaxOutputTokens` (default 12000). A model that thinks first spends that limit
before it writes. The warning log "The answer had no text" gives the calls and how each ended.

## How one answer runs

1. The system prompt goes first (`Chat/Prompt.cs`): the fixed rules (or short ones for the `small` profile), the mode's
   rules, the vertical's description and the installation's notes for it ([verticals-and-profiles.md](verticals-and-profiles.md)), then the dates that "today", "this week" and "last
   month" mean, where the user is (`scope`), the section to write, the tool budget, and the open dashboard. Then the
   conversation, cut to the last answers the profile keeps.
2. The model calls fbmcp-query's tools (each one is a `step` event) and `propose_tile` (a `tile` event, after fbmcp-c checks it).
   A question with several parts gets one tile per part. A tile's `kind` is what it reads; its `chart` (line, area,
   bar, spread, pie, donut, histogram, heatmap, table, number) is how daph draws it, from the user's words ("a line graph").
   Questions a workflow's rules answer ("when were we quiet", "which terminal was down longest", "how many payments
   failed") use `list_rules` and `rule_results`, with `rule_totals`, `rule_outcomes` and `rule_durations` for more detail
   (and the row tools with `rule` for the cases themselves), and propose `ruleDurations` or `ruleOutcomes` tiles, which name
   the workflow and the rule.
   Questions about a dataset's numbers ("average grade per subject", "students per school") use `measure_stats`; comparing one subject with a group ("how does student X compare with their school") uses
   `compare_subjects`; a `measures` tile for a dimension that only a linked workflow has (average grade per school) names
   that workflow in `dimensionWorkflow`; two factors at once (study time by mother's education) are one `measures` tile with `dimension` and `dimension2` (and `dimension2Workflow`), drawn as a heatmap; "who are the best" is a `measures` tile with `top` (the N best by a measure, spread over a dimension, against everyone). The model proposes `measures` tiles (a measure, or the row count, per value of a dimension field) or `measureSpread` tiles
   (how one measure spreads). Both name one workflow and take no range when every row should count, which is always
   the case for records workflows. A workflow's `dataset.views`, from `list_workflows`, are the charts its owners
   chose; the model prefers them when the user asks what to look at.
   A tile can compare or add up several workflows with `workflows` (2 to 20 ids; not with `workflow`), on `total`,
   `timeline`, `terminals`, `workflows`, `attention` and `runs`. A category, number or rule tile names one
   workflow. A list of one id is sent to fbmcp-c as `workflow` (`ProposeTileFunction.OneWorkflowInSet`). fbmcp-query's
   data tools take a set as ids separated by commas (`count_matches` with `by=workflow` gives one row each); its rule
   tools take one workflow.
   "What needs attention" questions start with `workflow_overview`, which lists the unusual workflows and why, and
   propose `attention` or `workflows` tiles.
3. A refused spec goes back to the model with the wrong fields. After `Llm:MaxToolRounds` model calls, the loop stops.
4. Text from the model streams as `text` events. The answer ends with "Follow-up: ..." lines, which daph shows as buttons.
