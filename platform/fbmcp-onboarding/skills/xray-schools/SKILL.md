---
name: xray-schools
description: X-Ray a school's or school group's data and infrastructure before installing fbmcp - profile its exports (students, grades, attendance, incidents, wellbeing) without reading personal data about children, check that one student id links them, find what is wrong, check the host and data protection, and show what the dashboards can fill. Use at the first visit to a school client, or for an X-Ray, data audit or fit check of a school.
---

# X-Ray: schools

You find out what a school records, and what fbmcp can show from it, without seeing a child's data.

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/xray.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the
first one step by step. This page adds what is special about schools. The result is `xray.json` in the client folder, with
`"sector": "schools"`. The figures and the fields they need are in [fit.json](fit.json).

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## Children's data: before any file

- Talk to whoever answers for data protection **first**. Record it as `data_protection`. No file is profiled before they agree in writing
  to what is read, where, and by whom.
- Run the profiler on the school's own machine. Bring back only the profile, after the operator looked through it.
- Do not ask for consent to see real rows. Work with made-up samples throughout. If something can only be settled on real rows, the
  school's own person looks and tells you.
- Health, religion, family circumstances and special needs: ask whether anybody needs them for a named question. If not, leave them out.
- In a small school, "one girl in class 3B with a hearing aid" is a name. Groups under 5 are not to be shown or written down.

## What to ask for

| Export | Role | One row is |
|---|---|---|
| Student list | `directory` | a student in this school year |
| Marks | `assessments` | a student, subject and period |
| Survey | `survey` | a student and survey day |
| Incident log | `incidents` | an incident |

Schools often keep these as Excel workbooks with an "About" and a "Summary" sheet. Only the sheet with one row per thing counts: use `--only`.

## Names

- `directory`: `student_id`, `school`, `classroom`, `sex`, `age`, `home_area`, `mother_education`, `father_education`, `internet_at_home`,
  `wants_higher_education`, `enrollment_date`
- `assessments`: `student_id`, `subject`, `period`, `grade`, `absences`, `past_failures`, `study_time`, `school_support`, `family_support`
- `survey`: `student_id`, `health`, `wellbeing`, `family_relationship`, `free_time`, `going_out`
- `incidents`: `incident_id`, `student_id`, `school`, `incident_group`, `category`, `severity`, `location`, `action_taken`, `follow_up`

## Traps

- **One student id everywhere?** The dashboards join on it. If marks use a name or a class number, the figures that need two exports are a
  "no". Never join on names.
- **Is the id itself personal**, such as a national number? Then it must not be shown. Ask for the school's own number.
- **Marks that are not numbers**: "A", "sehr gut", "absent". `not_numbers` shows how many. Ask for the scale and for the pass mark.
- **When was a mark given?** Marks often have only a period. Ask for the period's last day.
- **Absences**: hours or days? For the subject, the period or the year? A yearly total on every row must not be added up.
- **A new school year** starts new classes. Is the student the same person with the same id?
- **People in other columns**: "Reported by", "Other students", descriptions. All personal.
- **Formulas**: a workbook written by a program can hold formulas without values. Those columns come out empty.

## Done when

`check.py ready pains <client>` says `ready`, and the operator has heard the summary. Next: `pains-schools`.
