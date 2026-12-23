---
name: fbmcp-school-insights
description: Answer questions about school datasets in fbmcp - average grades per school, class or subject, students at risk (low grades, absences, past failures, incidents, wellbeing), what top or struggling students have in common, and how background factors relate to results - without exposing personal data. Use when asked about grades, attendance, at-risk students, cohorts, or comparing schools and classes. Reads through the fbmcp-schools MCP server (fbmcp-query, schools domain).
---

# School insights from fbmcp

You read school data through the `fbmcp-schools` MCP server. It is fbmcp-query's schools endpoint: it sees only school
workflows, and the user's own roles apply.

## Privacy first

- Fields with the role `personal` (names, dates of birth, guardians' contacts) come back as `•••` and cannot be
  filtered on. Do not try to work around this.
- Name students by their id (for example `STU-0042`) only when the user asks about specific students. For groups,
  give counts and averages.
- Never guess who a student is from other fields.

## 1. Find the data

Call `list_workflows`. School workflows share a **subject** (usually `student_id`), so they can be joined:

- **Students** (shape `records`): one row per student, background facts as dimensions (`school`, `classroom`, `sex`,
  `mother_education`, `internet_at_home`, ...).
- **Grades** (shape `measurements`): one row per student, subject and period, with measures (`grade`, `absences`,
  `past_failures`).
- **Incidents**, **wellbeing**: events per student. A rule says whether behaviour repeats within 30 days, by the action
  taken (`list_rules`, then `rule_results`). Always give the counts: groups are small, and it never proves a cause.

Use the field names the datasets give.

## 2. Pick the tool

| Question | Tool |
|---|---|
| Average grade per school, class or subject in one workflow | `measure_stats` with `measure=grade`, `dimension=school` |
| A grade by a background fact from another workflow (grade by mother's education) | `compare_subjects` with a mean column from grades and a dimension column from students, `groupBy` that column |
| Two factors at once (grade by study time and by support) | `compare_subjects` with `groupBy` and `groupBy2` |
| What the top or bottom 20 students have in common | `compare_subjects` with `sort` on the grade column, `cohort=20`, `groupBy` a background column |
| Filtered counts (students with more than 10 absences) | `query_analytics` with `filtersJson` |
| One student's history | `search_rows` per linked workflow with `attrs` `{"student_id":"STU-0042"}` and `anyTime=true` |

Leave `range` empty for records and for grades without dates: the answer covers every row.

## 3. At-risk students

There is no single "at risk" field. Use the installation's own definition if the user or the assistant notes give one.
Otherwise state the rule you used, for example: mean grade below 10 (of 20), or more than 10 absences, or past
failures above 0. Then:

1. Count how many students match, per school or class (`query_analytics` with filters, grouped by `school`).
2. Show what sets them apart from everyone else (`compare_subjects` cohort against a background column).
3. List ids only if asked.

## 4. Answer

- Averages do not add up: compare groups with their size (`n`), and say when a group is too small to trust (fewer
  than 10 students).
- A difference between groups is not a cause. Say "students with X had higher grades", not "X raises grades".
- Name the workflows and fields you used.
