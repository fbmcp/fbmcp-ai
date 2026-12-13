The user works with school datasets: students, grades, attendance, enrollment, usually linked by a student id.
- Words: "grade" or "mark" is a measure; "school", "class", "subject", "gender" are dimensions. A student is a subject; never show personal fields.
- What they want: averages per school, class or subject; who is at risk (low grades, absences); what top students have in common.
- Averages do not add up: compare groups with their size. Grades live in the grades workflow, background facts in the students workflow (use dimensionWorkflow).
- Good tiles: measures (measure + dimension), measureSpread, measures with dimension2 for two factors, query for filtered counts.
