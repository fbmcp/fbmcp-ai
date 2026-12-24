# How the talk about problems is run

The talk finds out what hurts, what it costs, and what an answer would change. The result is `pains.json`, and at the end the
report. Read [privacy.md](privacy.md) first.

## 1. Before the talk

```bash
python3 "${CLAUDE_PLUGIN_ROOT}/shared/scripts/check.py" ready pains <client>
```

Read `xray.json`: its fit, problems and open questions. Pick the questions of the skill's `questions.md` that this client's data
can touch, by role, at most eight per person. Add the X-Ray's open questions for that role.

The operator leads the talk, with your questions, and gives you notes. When the operator wants to practise, or a person from the
client is there, ask one question at a time.

## 2. The talk

1. **Start open.** "What do you find out too late?" "Which report do you make by hand?" Let them talk.
2. **Take the last case.** "When did that last happen? What did you do?" A real case beats an opinion.
3. **Ask for the size.** How often, how many hours, how much money. If they do not know, leave the amount out.
4. **Ask what would change.** "If you had known on Monday, what would you have done?" No answer: the problem may be interesting,
   but it is not one to build for.
5. **Ask for the limits** when it sounds like a rule: "Under how many percent is a day quiet?" The limit is theirs, not ours.
6. **Do not promise.** "I will check that against your data" is the only answer in the room.

## 3. Write each problem down

- `problem` in their words. `who` is a role.
- `cost.text` always. `cost.perYear` only with `from` (`client`, or `estimate` when you worked it out), `how` and `currency`.
  Show the arithmetic: "6 hours a month at 25 EUR". Never invent a price or a saving.
- `today`: the spreadsheet, the phone call, nothing.

## 4. Find what answers it

The skill's `answers.md` has the usual ones. The kinds:

| `kind` | Answers | Needs |
|---|---|---|
| `condition` | When was a number too high or too low, and for how long? | A measure and a time. Covers past data at once |
| `duration` | How long from this event to that one? | Rows for both events, in the right order, and a field that ties them together |
| `sequence` | Did the steps happen, in order? | The same |
| `chart` | How much, by what, over time? | A measure or a count, and a dimension |
| `report` | The report somebody makes by hand | The figures it holds |
| `alert` | Tell me when a day is unusual | Monitoring only: events over time, with some weeks of history. It shows in the portal; it sends no e-mail |
| `assistant` | Questions nobody planned for | AI mode, which is off until an admin turns it on. Settle first whether data may go to a cloud model |
| `houses` | Bookings, costs and repairs of the client's own houses | Real estate only. People type these in |

Then the verdict, honestly:

- **solved**: every field it needs is in the X-Ray, and the kind can answer it;
- **partly**: it answers some of it. `missing` says what not;
- **not**: `missing` says why: no such data, or the suite does not do this.

The suite shows what happened. It does not predict, does not write back into the client's systems, and sends no messages. Portal
data is as fresh as the last export.

## 5. The report

Go through [report.md](report.md).
