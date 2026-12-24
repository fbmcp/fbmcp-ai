# The report

One document, for the person who decides. `render_report.py` builds it from `xray.json` and `pains.json`, so its numbers are
always theirs. You write only `report` in `pains.json`:

| Key | What |
|---|---|
| `title` | "X-Ray of <client>" |
| `summary` | Three short paragraphs: what hurts most and what it costs; what they get; what they do not get, or what must change first |
| `needs` | What we need from them: an export that runs every day, a read-only user, a decision |
| `steps` | The setup steps, each with who does it, and when if that is agreed |
| `headings` | Only for a report in another language: `render_report.py --words` lists the fixed words. The figures, notes and field names of `fit` can be keys here as well: `"RevPAR": "..."`. Write everything else in that language too |
| `approved` | `null` until the client approves |

The report holds, in this order: summary, problems by cost with what answers each, what the dashboards can show, what the client
does not get, the data today and what we found in it, the infrastructure, what we need, open questions, the setup steps, and data
protection.

## Words

Write for someone who has never heard of the suite. "Rule", "chart" and "report" are fine; "workflow", "slot", "dedupe" and "MCP" are
not. Say what they will see: "A list of the periods under 40% occupancy, per hotel, with the revenue of the year before".

Do not write a price, a saving or a date the operator did not give you.

## Make it

Word needs `python-docx`, PDF needs `reportlab`. Ask before installing them, and use a virtual environment:

```bash
python3 -m venv <client>/../.venv
```

```bash
<client>/../.venv/bin/pip install -r "${CLAUDE_PLUGIN_ROOT}/shared/scripts/requirements.txt"
```

```bash
<client>/../.venv/bin/python "${CLAUDE_PLUGIN_ROOT}/shared/scripts/render_report.py" <client> --format docx --brand "<our name>"
```

`--format pdf` makes the PDF. For Greek or Cyrillic, it uses a system font; `--font` and `--bold` name another.

Open it and look at every page. Then give it to the operator, who sends it. You do not send it.

When the client approves, set `report.approved` to the role and the date. If they want changes, change `pains.json` and make the
report again. Then:

```bash
python3 "${CLAUDE_PLUGIN_ROOT}/shared/scripts/check.py" ready setup <client>
```

It must say `ready` before `setup-<sector>` starts.
