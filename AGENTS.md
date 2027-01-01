# Agent Instructions (`fbmcp-ai`)

Rules for agents reading, modifying, or documenting this repository.

## Documentation Rules

1. **Code is the sole source of truth.** Verify every endpoint, port, environment variable, CLI flag, tool name, file path, and behavior directly against source code and build files. Never rely on comments, assumptions, or outdated prose.
2. **Document only implemented behavior.** Never add roadmaps, future plans, or placeholders (`TODO`, `TBD`, `FIXME`, `planned`, `future`, `coming soon`, `left for later`).
3. **Keep documentation structure consistent.**
   - `README.md` stays short and starter-friendly, linking directly to `index.md`.
   - Detailed architecture belongs in `docs/architecture.md` and `docs/system-architecture.md`.
   - Detailed component documentation belongs in `docs/features/<feature>.md`.
   - Update `index.md` whenever a documentation file is added, renamed, or removed.
4. **Writing style.** Use direct, technical, plain, and grounded prose. Avoid marketing language and rhetorical filler (do not use constructions like "not only ... but also ...", "seamlessly", "leverages", or "empowers").
5. **Distinguish repository documentation from runtime application data.**
   - Repository documentation lives in `README.md`, `index.md`, `AGENTS.md`, and `docs/`.
   - Markdown files under `domains/*/assistant/`, `domains/*/skills/`, `platform/*/skills/`, and `platform/fbmcp-onboarding/shared/method/` are runtime prompts, skill definitions, and onboarding methodology data loaded by `fbmcp-assist` or agent clients. Do not treat them as repository documentation or rewrite them during documentation updates.
6. **No documents in code comments.** Never name, link to, or cite a documentation file (`*.md`) in a code comment, docstring, or configuration-file comment. Write the reason in the comment itself. When you edit a comment that names one, remove the reference. Files the program reads or packages at run time are not documentation files.

## Repository Layout

- `assist/fbmcp-assist/` — ASP.NET Core AI assistant and report-summary service (`Fbmcp.Assist`).
- `mcp/fbmcp-query/` — Read-only HTTP MCP server over `fbmcp-c` (`Fbmcp.Query`).
- `mcp/fbmcp-admin/` — Admin-only HTTP MCP server over `fbmcp-c` and `fbmcp-assist` (`Fbmcp.Admin`).
- `mcp/fbme-mcp/` — Stdio MCP server wrapping `libfbme` (`Fbmcp.FbmeMcp`).
- `mcp/fbmp-mcp/` — Stdio MCP server wrapping `libfbmp` (`Fbmcp.FbmpMcp`).
- `mcp/fbmdr-mcp/` — Stdio MCP server wrapping `libfbmdr` (`Fbmcp.FbmdrMcp`).
- `mcp/fbmcp-w-mcp/` — Stdio MCP server wrapping `fbmcp-w` (`Fbmcp.WorkerMcp`).
- `domains/<domain>/` — Domain packs (`financial`, `hotels`, `monitoring`, `real-estate`, `schools`). `domains/real-estate/mcp/fbmcp-houses-mcp/` holds the `Fbmcp.Houses` HTTP MCP server.
- `platform/` — Platform plugins (`fbmcp-admin`, `fbmcp-onboarding`, `fbmcp-workflow-authoring`).
- `shared/StartupIntegrity.cs` — Shared Ed25519 manifest and IL hash verifier compiled into all .NET binaries.
- `tools/IlHardenTool/` — Mono.Cecil IL obfuscator and method-body SHA-512 extractor.
- `scripts/` — `harden.mjs` and `verify-dist.mjs` release packaging scripts.
- `.claude-plugin/marketplace.json` — Plugin marketplace manifest for domain and platform plugins.

## Format and Lint

- Run `scripts/lint.sh --fix` after every change; `scripts/lint.sh` must pass. The release pipeline runs it as the `lint` job, and `.githooks/pre-commit` runs it before a commit in clones where `git config core.hooksPath .githooks` is set.
- The same `scripts/lint.sh` is used in every repository of the suite, with fixed tool versions. It skips vendored and generated files.
- Run `scripts/scan.sh` before a release and after changing packages; it needs Docker and `uv`. It looks for secrets, packages with known weaknesses, and dangerous code. `.github/workflows/security.yml` runs it on pull requests, on `main`, every week and in the release pipeline. An exception (`.gitleaks.toml`, or a `nosemgrep` comment on the line) says why.

## Build and Test Commands

All .NET projects target `net10.0` (SDK `10.0.100`) with `TreatWarningsAsErrors=true`.

```bash
# HTTP services (requires ../fbmcp-a; houses contract tests also read ../fbmcp-crud)
dotnet test mcp/fbmcp-query/fbmcp-query.slnx -c Release
dotnet test mcp/fbmcp-admin/fbmcp-admin.slnx -c Release
# The assistant also needs the key service (Docker)
eval "$(../fbmcp-docker/fbmcp-docker/scripts/test-key-service.sh start)"
dotnet test assist/fbmcp-assist/fbmcp-assist.slnx -c Release
dotnet test domains/real-estate/mcp/fbmcp-houses-mcp/fbmcp-houses-mcp.slnx -c Release

# Local stdio MCP servers (build native libs from sibling repos first)
(cd mcp/fbme-mcp && scripts/build-native.sh) && dotnet test mcp/fbme-mcp/fbme-mcp.slnx -c Release
(cd mcp/fbmp-mcp && scripts/build-native.sh) && dotnet test mcp/fbmp-mcp/fbmp-mcp.slnx -c Release
(cd mcp/fbmdr-mcp && scripts/build-native.sh) && dotnet test mcp/fbmdr-mcp/fbmdr-mcp.slnx -c Release
(cd mcp/fbmcp-w-mcp && scripts/build-native.sh) && dotnet test mcp/fbmcp-w-mcp/fbmcp-w-mcp.slnx -c Release

# Python skill unit tests
(cd domains/monitoring/skills/fbmcp-report && python3 -m unittest discover -s tests)
(cd platform/fbmcp-onboarding && python3 -m unittest discover -s tests)
```
