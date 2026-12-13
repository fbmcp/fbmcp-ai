# Verticals, model profiles and usage

## Verticals

A vertical is the kind of data a daph workspace shows: `monitoring`, `schools`, `hotels`, `financial` and
`real-estate`, plus `general` for everything else (`Chat/Verticals.cs`). Each has:

- **A description** the model reads: what the data means and which numbers matter (occupancy is booked nights over
  available rooms; a grade below 10 is a fail; and so on). It ships with fbmcp-assist.
- **Three starter questions**, which daph shows in an empty chat.

daph sends the vertical with each question (`scope.preset`). The prompt then has, in this order:

1. The fixed rules (`Prompt.Fixed`, or `Prompt.Compact` for the `small` profile), and the mode's rules.
2. `# The {vertical} dashboards`: the shipped description.
3. `# This installation's notes`: what the installation's operators wrote in daph's Settings > AI prompts. fbmcp-assist
   reads them from fbmcp-c (`GET /api/v1/assistant/prompts/{preset}`) with the user's exchanged token, and keeps them for
   one minute (`Chat/PromptStore.cs`). When fbmcp-c does not answer, the question goes on without them. Lines that start
   with `#` lose it, so notes cannot start a section of their own, and they are cut at 2,000 characters.
4. Today's dates, where the user is (`scope`), the section to write (in `section` mode), and the open dashboard.

The fixed rules come first and say that the notes are facts about the installation, not new rules.

## Model profiles

One set of rules does not fit every model. A small local model loses its way in a long prompt with 30 tools; a large
cloud model does better with everything. The profile sets what the model gets (`ModelProfiles` in `AssistOptions.cs`):

| | `small` | `medium` | `large` |
|---|---|---|---|
| For | local models up to about 8B | capable local models | cloud models |
| Rules | short (`Prompt.Compact`) | full | full |
| Earlier answers kept | 2 | 6 | 20 |
| Tools | 10 summary tools: `list_workflows`, `workflow_overview`, `count_matches`, `top_categories`, `category_trend`, `measure_stats`, `compare_subjects`, `query_analytics`, `rule_totals`, `build_report` | all | all |
| Tool calls in one step | one | several | several |

- The admin picks it in daph's Settings > AI model (`profile` in `PUT /v1/settings`), or in `Llm:Profile`.
- Automatic (`""`) is `large` for a cloud model and `medium` for a local one.
- **Check the model** (`POST /v1/settings/check`) runs four small probes and suggests a profile ([api.md](api.md)).

## Reports

daph's report editor drafts a report in two steps. Each is one `/v1/chat` call with a `mode`:

1. **Outline.** The model reads the data, then calls `propose_outline` with a title and at most 7 sections, each a
   heading and the question it answers. The user changes the outline in daph.
2. **Sections.** daph asks for the sections one at a time, in report order, with mode `section`. The model reads the
   data, shows 1-2 tiles, and calls `write_section` with its text and the tiles to keep. When it calls `write_section`
   before showing any tile, the tool sends it back once to add a chart. Only tiles of the same answer can be kept, so
   a section's charts are ones fbmcp-c accepted.

`rewrite` mode rewrites one paragraph (clearer, shorter, longer, or in another language) with no tools.

## Usage and the daily limit

`Chat/UsageLedger.cs` counts, per UTC day, user and model, the questions and the model's input and output tokens
(from the model's own usage reports). It writes the counts to `Llm:UsageFile` (default `data/usage.json`) and keeps 90
days. Admins read them with `GET /v1/usage`, which daph shows on its Usage page.

With `Llm:DailyTokensPerUser` above 0, a user who has used that many tokens today gets 429 on `/v1/chat` until the next
UTC day. 0 (the default) means no limit.

## Settings

| Setting | Default | Meaning |
|---|---|---|
| `Llm:Profile` | `""` | `small`, `medium`, `large`, or `""` for automatic. Once an admin saves the model settings in daph, the saved choice is used instead |
| `Llm:DailyTokensPerUser` | `0` | Model tokens per user per UTC day; 0 for no limit |
| `Llm:UsageFile` | `data/usage.json` | Where the usage counts are kept |
| `FbmcpC:BaseUrl` | | fbmcp-c, for the notes per vertical (and the tile check) |
