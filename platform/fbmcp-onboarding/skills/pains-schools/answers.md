# Answers: schools

The usual problems and what answers them. The fields are the names in `xray.json`. Check each one there: no field, no promise.
Limits in brackets are examples, to be replaced by the client's own.

| The client says | Kind | Fields | How |
|---|---|---|---|
| We notice struggling students too late | `chart` | `student_id`, `grade`, `absences` | Students at risk: marks under the pass mark, many absences, past failures. As ids, for those who may see them |
| Which subject is the problem? | `chart` | `grade`, `subject` | Average and spread by subject and period |
| Does it get better over the year? | `chart` | `grade`, `period` | Average by period |
| Does behaviour repeat after we act? | `duration` | `student_id`, `action_taken`, `incident_group` | From an incident to the next of the same student within [30 days], by the action taken. With the counts: groups are small, and it proves no cause |
| Where do incidents happen? | `chart` | `location`, `severity` | Incidents by place and severity |
| Weeks with many incidents | `condition` | `@time` | Days over [2] times the usual, counted |
| Does extra support help? | `chart` | `grade`, `school_support` | Average with and without. It shows a difference, not a reason: those who get support started lower |
| What do our best students share? | `assistant` | `student_id`, `grade` | A comparison with the student list. Needs AI mode and the same id in both |
| How are students doing apart from marks? | `chart` | `student_id`, `health` | Survey answers by group |
| The board report takes a week | `report` | `grade`, `subject` | List its figures, and mark which ones we have |
| Tell parents by itself | not answered | | The suite sends no messages |
| Who will fail? | not answered | | It shows who is at risk now. It does not predict |
