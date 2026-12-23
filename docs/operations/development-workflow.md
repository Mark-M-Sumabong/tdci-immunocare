# Development workflow

**Status:** proposed 2026-12-21, from the architecture review (step 1). The repository settings below are made by the repository owner on GitHub; nothing in the code turns them on.

## Why

Until now every feature went straight to `main` as one large commit (14,000–17,000 lines), written and checked by the same assistant. For a system that holds crew medical records, a second pair of eyes and a green CI before merging are the cheapest protection there is.

## The flow

There is one long-lived branch, `main`. Merging to `main` deploys to staging, and an approval promotes the same image to production ([environments.md](../architecture/environments.md) Q7). There is no `develop` branch.

1. **One branch per module or fix:** `feature/<area>-<module>` or `fix/<topic>`, e.g. `feature/sla-weekend-stops`.
2. **One pull request per module.** Smaller is better: one module per pull request, not a whole feature (Modules 0 to 6).
3. **CI must be green before merging:**
   - backend build and tests, the migration check and the vulnerable-package check;
   - frontend lint, vulnerable-package check and build;
   - the container build;
   - CodeQL.
4. **A human review** is needed when the template's last section has a ticked box: permissions, clinical data, client separation, or changes to existing behaviour.
5. **Squash and merge**, with the module's summary as the message.

## Repository settings (owner)

| Where | Setting |
|---|---|
| Settings → Branches → Add rule for `main` | Require a pull request before merging; require status checks *Backend*, *Frontend*, *Container image*, *Analyze (csharp)*, *Analyze (javascript-typescript)*; require branches to be up to date; do not allow bypassing |
| Settings → Branches (same rule) | Require 1 approval once a second reviewer is available. Until then, leave it off and keep the checks required |
| Settings → Code security | Dependabot alerts **on**, Dependabot security updates **on**, Secret scanning and Push protection **on** (free for public repositories) |
| Settings → General → Pull Requests | Allow squash merging only; automatically delete head branches |
| Settings → Environments → New environment `staging` | Deployment branches: **Selected branches → `main`** only. No reviewers: every green `main` deploys there |
| Settings → Environments → New environment `production` | Deployment branches: `main` only. **Required reviewers:** the product owner plus one other named person (environments.md Q6); **prevent self-review** on. Then add the environment variable `APPROVAL_CONFIGURED` = `true`. Until it is set, the release stops before production on purpose |
| Packages → `immunocare` → Package settings (after the first release) | Visibility **private**; Manage Actions access → this repository with *Write* |

## What CI checks (`.github/workflows/`)

| Workflow | Checks |
|---|---|
| `ci.yml` | Build, unit, integration and real-PostgreSQL tests; every model change has a migration; the idempotent migration script as an artifact; no known-vulnerable NuGet package (direct or transitive); `npm audit` at high; lint; frontend build; container build |
| `ci.yml` (API types) | The committed API description (`frontend/src/api/generated/openapi.json`) matches the code, and `schema.d.ts` matches the description. After an API change: backend tests with `UPDATE_OPENAPI=true`, then `npm run api:types`; commit both ([platform-hardening.md](../architecture/platform-hardening.md) 2.4) |
| `codeql.yml` | CodeQL `security-extended` for C# and TypeScript, on pull requests, pushes and weekly |
| `release.yml` | Runs only after `ci.yml` passes on a push to `main` in this repository. It builds the image once and pushes `ghcr.io/<owner>/immunocare:sha-<commit>`. It then deploys that **digest** to `staging`, and the same digest to `production` after approval. Until the cloud is chosen, both deploy steps only record the digest ([environments.md](../architecture/environments.md) §9) |
| `dependabot.yml` | Weekly grouped updates for NuGet, npm, GitHub Actions (pinned by commit SHA) and the Docker base images |
