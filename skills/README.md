# fbmcp skills

Skills for working on the fbmcp repositories with Claude Code. Each folder holds one skill (`SKILL.md`).

| Skill | Use it for |
|---|---|
| [fbmcp-release](fbmcp-release/SKILL.md) | Releasing any fbmcp repository or the whole solution, retrying a failed release, and the release conventions. |
| [fbmcp-deploy](fbmcp-deploy/SKILL.md) | Installing, running and upgrading a released fbmcp solution from the fbmcp-docker bundle. |
| [fbmcp-report](fbmcp-report/SKILL.md) | Date-range reports of fbmcp data (summary, periods, issues, worst and best terminals) as Markdown, Word or PDF, with charts. |

To use them, link each skill into a skills folder Claude Code reads, for example:

```bash
ln -s ~/Documents/GitHub/fbmcp-skills/fbmcp-skills/fbmcp-release ~/.claude/skills/fbmcp-release
ln -s ~/Documents/GitHub/fbmcp-skills/fbmcp-skills/fbmcp-deploy ~/.claude/skills/fbmcp-deploy
ln -s ~/Documents/GitHub/fbmcp-skills/fbmcp-skills/fbmcp-report ~/.claude/skills/fbmcp-report
```
