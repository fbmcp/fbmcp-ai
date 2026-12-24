# Workflows: schools

Start from the workflow of the sector that the portal or the release already has (`list_workflows`, `get_workflow`; in a source checkout,
`fbmcp-workflows/school/`). Change only what the table says.

| Dataset role | Start from | Shape | Key |
|---|---|---|---|
| `directory` | `school-students` | `records` | `student_id`, and the school year when old years stay |
| `assessments` | `school-grades` | `measurements` | `["student_id", "subject", "period"]`, and the school year |
| `survey` | `school-wellbeing` | `measurements` | `["student_id", "@time"]` |
| `incidents` | `school-incidents` | `events` | `incident_id` |
| rules on incidents | `school-incident-flows` | `events` | none: it has rules and no rows |

All share `dataset.subject` `student_id` and `dashboard.title`, such as "School 2026/27".

## What to change

| Part | How |
|---|---|
| `extract` | `kind` `xlsx`, `sheets` with the one sheet that counts, `skipRows` for title rows |
| `parse.settings.columns` | `student_id=Student No,...` with the school's headers |
| Dates | `ts=Given on` for the time, `date_order` `dmy` for `15/09/2026`. `time_zone` only for the incidents, when they have a time of day |
| Marks | Letters become numbers with a `derive` `map`. Agree the numbers with the school first |
| `slots.passThreshold` | The school's pass mark |
| `slots.riskMeasures` | Those of `absences` and `past_failures` that exist |
| `dataset.order` | Levels from low to high, so charts read as a scale |
| Personal fields | Leave them out of `report.attributes`. Only one that an admin really needs stays, as `personal` |

The shipped incident workflow gives `reported_by` the role `dimension`, and keeps `description` and `other_students` as `text`. They are about
people. For a real school leave all three out, or make them `personal`.
