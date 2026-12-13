---
name: fbmcp-release
description: Release fbmcp (fbme, fbmp, fbmdr, fbmcp-w, fbmcp-a, fbmcp-ai, fbmcp-c, daph, fbmcp-l, fbmcp-docker). Use when asked to release, tag, publish or retry a release of any fbmcp repository or of the whole solution, when a release or CI run fails, or when changing a release.yml/ci.yml, release names, version sources, license secrets or repository settings.
---

# Releasing fbmcp

The repositories are in the GitHub organization `fbmcp` (`fbmcp/<repo>`). Check them out side by side in one
folder: some builds and scripts read their siblings as `../<repo>`.

## The rule

- A release starts only when a tag `vX.Y.Z` is pushed. The tag must equal the project version.
- `release.yml` runs three jobs: `version` (tag equals version), `ci` (calls `ci.yml`: build, test, package) and
  `publish` (checksums and the GitHub release). A release is created only when every test passes.
- Ask the user before every commit, push, tag push and tag move. One approval covers only what it names.

## Versions

| Repository | Version source |
|---|---|
| fbme, fbmp, fbmdr | `project(... VERSION X.Y.Z)` in `CMakeLists.txt`, the binding `.csproj`, and the version strings in code |
| fbmcp-a, fbmcp-c, fbmcp-w, fbmcp-l | `<Version>` in `Directory.Build.props` |
| fbmcp-ai | `<Version>` in every `mcp/*/` and `assist/*/` `Directory.Build.props`, the fallbacks in code, the agent-install docs |
| daph | `version` in `package.json` and `package-lock.json` |
| fbmcp-docker | `version` and the component tags in `components.json` |

Release files are named `<component>-X.Y.Z-<platform>.tar.gz` (`.zip` on Windows), with platforms `linux-x64`,
`linux-arm64`, `macos-arm64`, `windows-x64`, plus one `<repository>-X.Y.Z-SHA256SUMS.txt`.

## Licenses

Tests use real "fbmcp CI" licenses (`fbmcp-l/<product>/issued/fbmcp-ci.lic`) from these secrets:

| Secret | Repositories |
|---|---|
| `FBME_LICENSE` | fbme, fbmcp-w, fbmcp-c, fbmcp-ai |
| `FBMP_LICENSE` | fbmp, fbmcp-w, fbmcp-c, fbmcp-ai |
| `FBMDR_LICENSE` | fbmdr, fbmcp-w, fbmcp-c, fbmcp-ai |
| `FBMCP_W_LICENSE` | fbmcp-w, fbmcp-c, fbmcp-ai |
| `FBMCP_C_LICENSE`, `DAPH_LICENSE` | fbmcp-c |

The user sets secrets (`gh secret set <NAME> --repo fbmcp/<repo> < <file>`). Never print a license or key.

A new major version needs licenses with the new `max_major`:

1. Set `currentMajor` in every `fbmcp-l/<product>/module.json`, and the hard-coded majors: `kVersionMajor`
   (fbme, fbmp), `FBMDR_VERSION_MAJOR` (fbmdr), `DAPH_MAJOR` (daph).
2. Back up `fbmcp-l/<product>/issued/`, then reissue `fbmcp-ci.lic` and `expired.lic` with the same kid, customer
   and dates (`expired.lic`: `--nbf 2026-01-01 --expires 2026-01-31`). There are no demo licenses.
3. Copy `expired.lic` over the committed test fixtures.
4. The user updates every secret in the table.

## How to release

1. Release in this order; each step needs the releases of the one before:
   1. fbme, fbmp, fbmdr
   2. fbmcp-w (pins the libraries in `.github/dependencies.env`)
   3. fbmcp-a, then fbmcp-ai and fbmcp-c (they pin fbmcp-a and fbmcp-w in `.github/dependencies.env`), daph, fbmcp-l
   4. fbmcp-docker
2. Before tagging, run what CI runs: `format-check`, `lint`, build and tests (C++); a Release build and tests (.NET);
   `npm test` and `npm run build` (daph).
3. In each repository: set the version, update `.github/dependencies.env`, commit, push, then
   `git tag vX.Y.Z && git push origin vX.Y.Z`.
4. In fbmcp-docker: set `version` and the component tags in `components.json`, commit, push, tag. Its release
   builds and pushes the images to `ghcr.io/fbmcp`. The bundle ships no licenses: customers add the ones they were issued.

## Watching a release

- `gh run list --repo fbmcp/<repo> --workflow release.yml --limit 1` finds the run; `gh run view <id> --repo fbmcp/<repo>`
  shows its jobs.
- Logs are available when the run has finished: `gh run view --repo fbmcp/<repo> --job <job id> --log > job.log`.
- `gh release view vX.Y.Z --repo fbmcp/<repo>` must list a package for every platform.

## Fixing a failed release

- Runner capacity ("The job was not acquired by Runner") or an outdated secret: after the cause is fixed, re-run
  only the failed jobs with `gh run rerun <id> --repo fbmcp/<repo> --failed`. No tag move.
- A code failure: fix it, commit, push, then move the tag: `git tag -f vX.Y.Z && git push -f origin vX.Y.Z`.
- A release that already published cannot be redone: release the next patch version and point the dependants'
  `.github/dependencies.env` and `components.json` at it.

## Repository settings

- `FBMCP_REPOS_TOKEN` (fbmcp-w, fbmcp-ai, fbmcp-c, fbmcp-docker): a fine-grained token owned by the `fbmcp` organization
  with Contents: Read-only on the repositories it reads (fbmcp-l at least).
- `INTEGRITY_SIGNING_KEY` and `INTEGRITY_KEY_ID` (fbme, fbmp, fbmdr, fbmcp-w, fbmcp-a, fbmcp-ai, fbmcp-c, daph, fbmcp-docker): one
  Ed25519 key that signs every build's integrity manifest, the same values in all nine (fbmcp-docker passes it to the daph image
  as a build secret). Key id `int-2026-01`; the private key (32-byte seed, hex) is
  `fbmcp-l/integrity/keys/private/int-2026-01.key`, git-ignored; public key
  `37b048bd374b49d79cd7a64f068ac2f1b5f9c6ffa8f9b2d9f0916664a6e32ffa`. A new key gets a new id and is set in all eight.
- Images in `ghcr.io/fbmcp` must be public: Packages > the package > Package settings > Change visibility.
