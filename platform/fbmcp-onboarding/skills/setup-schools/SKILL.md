---
name: setup-schools
description: Set up the fbmcp suite for a school client from its approved X-Ray report - install, build the student, grade, survey and incident workflows from its workbooks with personal data masked, link them by student id, add the promised charts and rules, load the history, and prove the counts. Use after pains-schools, or to install or configure fbmcp for a school.
---

# Setup: schools

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/setup.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. Which workflow to start from, and what to change in it, is in [workflows.md](workflows.md). The result is a working
portal and `setup.json` with `"sector": "schools"`.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For schools

- **Check the masking before anyone else signs in.** Sign in as a viewer, open one row of each workflow, and see that every personal field
  shows dots. The operator does this; you do not need to see the row. Record it in `installation.checks`.
- Text search still reads the raw line, so a viewer can guess a name by searching for it. Tell data protection. Fields that nobody needs
  are safest left out of the export; ask whether the school can leave them out of the file it gives us, or accept this in writing.
- Test with made-up samples only. The samples keep the same made-up id for the same student, so links between exports can be tried too.
- `dataset.subject` with `student_id` in all four workflows links them. Open one student's page and see that marks, incidents and answers
  are there.
- AI mode stays off unless data protection agreed in writing, and then with a model that runs at the school or under a contract they accept.

## Done when

The client signed off, `accepted` is set, and `check.py folder <client>` says `ok`.
