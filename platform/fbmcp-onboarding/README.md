<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-onboarding

Skills for bringing in a new client, from the first visit to a portal they signed off. For our own people, not for clients.

## The three stages

```mermaid
flowchart LR
  exports[("client's exports<br/>and answers")] --> xray["xray-SECTOR<br/>what do they have?"]
  xray -- "xray.json, samples/" --> pains["pains-SECTOR<br/>what hurts, and what answers it?"]
  pains -- "pains.json" --> report["report.docx / .pdf"]
  report -- "client approves" --> setup["setup-SECTOR<br/>build it, prove it"]
  xray -- "control totals" --> setup
  setup -- "setup.json" --> done["signed off"]
```

| Skill | Result |
|---|---|
| `xray-<sector>` | What the data and the infrastructure look like, what is wrong with them, and which dashboard figures they can fill |
| `pains-<sector>` | The client's problems, what each costs, which part of the suite answers it, and the report |
| `setup-<sector>` | The installed suite, with workflows and rules, and proof that its numbers are the client's |

The sectors are `monitoring`, `hotels`, `schools`, `financial` and `real-estate`.

A stage starts only when `check.py` says the one before it is complete. Setup needs the client's approval of the report. It is
finished when the portal's rows and sums are those of the X-Ray, or each difference is explained.

## Install

```bash
claude plugin install fbmcp-onboarding@fbmcp
```

Setup also needs `fbmcp-admin`, `fbmcp-workflow-authoring` and the sector's own plugin. This plugin has no MCP server.

Start with: "X-Ray this hotel client, the folder is ~/clients/acme". One folder per client, outside every repository.

## What is where

| Folder | What |
|---|---|
| `skills/` | What is special about each sector: what to ask for, traps, questions, usual answers, which workflow to start from |
| `shared/method/` | How each stage works, the same for all sectors |
| `shared/schemas/` | The shape of `xray.json`, `pains.json` and `setup.json` |
| `shared/scripts/` | `profile_data.py` (reads exports, shows no personal data), `check.py`, `compare_totals.py`, `render_report.py` |
| `tests/` | Tests, and one broken export per sector in `tests/messy/`, all made up |

The scripts need Python 3.9. Only the Word and PDF reports need more (`shared/scripts/requirements.txt`).

## Personal data

The profiler runs where the files are. It writes counts, types, sums and made-up samples. It shows a value only when it repeats often in a
column with few different ones and does not look personal. This is careful, not perfect: a person reads the profile before it
leaves the client. See [privacy.md](shared/method/privacy.md).

## Test

```bash
python3 -m unittest discover -s tests
```
