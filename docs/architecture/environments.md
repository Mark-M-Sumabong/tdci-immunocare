# Development, staging and production environments

Status: Module 0 (design) approved 2026-12-22 with every recommendation in section 5. Modules 1–3 done. **Module 6 built, awaiting review.** Modules 4 and 5 wait for the cloud choice (Q1). Runbook: [deployment.md](../operations/deployment.md).

This design covers production-readiness items P1-7 (deployment stages) and P1-8 (separate environments and a secret store). It also covers the open part of P1-1 (`AllowedHosts` per environment). See [production-readiness-review.md](production-readiness-review.md).

## 1. What already exists

| Area | Today | Source |
|---|---|---|
| Environment names | The code knows `Development`, `Testing` (automated tests only) and "anything else", which is treated as staging or production | `ConfigurationChecks.cs`, `Program.cs` |
| Start-up checks | Outside Development and Testing, the API refuses to start without: an `https` issuer and redirect URIs; `AllowedHosts` (not `*`); signing and encryption certificates; a connection string | [configuration.md](../operations/configuration.md) §1 |
| Demo data | `--seed-demo-data`, `--seed-demo-clinics`, `--seed-demo-costs`, `--seed-demo-crew-records` and `--seed-demo-joinings` refuse to run outside Development | `Program.cs` |
| Database accounts | A migration account and a runtime account. `--migrate` uses the migration account only | [database-accounts.md](../operations/database-accounts.md) |
| Health | `/health/live` (the process is running) and `/health/ready` (the database is reachable and migrated) | `HealthEndpoints.cs` |
| Image | One Dockerfile. The API serves the built frontend; it listens on HTTP port 8080 behind a TLS load balancer; JSON logs; runs as non-root; configuration comes only from environment variables | `Dockerfile` |
| CI | Backend, frontend and container build on every PR and every push to `main`/`develop`. **The image is never pushed and nothing is deployed** | `.github/workflows/ci.yml` |
| Settings files | `appsettings.json` (logging only) and `appsettings.Development.json` (localhost). There is no file for Staging or Production | `ImmunoCare.Api/` |

## 2. Gaps found in the survey (these block a real deployment)

| # | Gap | Why it matters | Fix |
|---|---|---|---|
| G1 | **Attachments are stored only on the local disk** (`Attachments:Storage:Provider` supports `LocalDisk` only) | A container's disk is lost on every restart or redeploy, and two instances can't see each other's files. Clinical documents would be lost | Add an object-storage provider (S3 or Azure Blob). This needs a new package, so it **needs your approval and the cloud choice** (Q1, Q4) |
| G2 | **Data Protection keys aren't persisted.** The sign-in session cookie (`LoginSession`) is protected by keys kept in the container's memory or disk | A sign-in in progress fails when a redeploy happens between the password form and the authorization step, and, with two or more instances, whenever those two requests reach different instances. (Correction in Module 2: tokens already issued are unaffected, because OpenIddict protects them with the encryption certificate, not Data Protection.) | Persist the keys to the database (EF Core key store, a Microsoft package; needs approval) and protect them with the existing encryption certificate (Q5) |
| G3 | No Staging or Production settings files | Non-secret settings such as `AllowedHosts`, the issuer and the redirect URIs exist only in documentation | Add `appsettings.Staging.json` and `appsettings.Production.json` with non-secret values only (D3) |
| G4 | The image is built but never published | There is nothing to deploy, and nothing to promote from staging to production | Publish to a registry, tagged with the commit SHA (D5) |
| G5 | No database pool, timeout or retry settings | Managed PostgreSQL drops idle connections and fails over. Without retries, a failover becomes a burst of 500 errors | Set them in the connection string per environment, and decide on an EF retry policy (D7) |

## 3. Decisions

**D1. Three environments, one image.**
- **Development** is each developer's machine: `dotnet run`, Vite, the local PostgreSQL and User Secrets. This doesn't change.
- **Staging** is a cloud copy of production, with its own database and its own secrets. Every merge to `main` deploys there automatically.
- **Production** runs **the same image digest** that passed in staging, promoted by a person's approval. We never rebuild for production.
- `Testing` stays as the name used only by automated tests.

**D2. Strict isolation between environments.** Each environment gets its own:
- database server, or at least its own database plus its own migration and runtime accounts;
- signing and encryption certificates;
- secret store;
- attachment storage bucket or container;
- domain.

Staging **never** holds production data. Its data comes from fixtures that create made-up crew, made-up documents and made-up costs (D6). This rule follows from the medical-data constraints (P0-5): a copy of production data in staging is a second copy of medical records.

**D3. Configuration has three layers. Secrets are only ever in the third.**
1. `appsettings.json`: shared defaults.
2. `appsettings.{Staging|Production}.json` (new): non-secret, environment-specific values, which are reviewed in pull requests. These are `AllowedHosts`, `Authentication:Issuer`, the redirect URIs, the log levels and `Attachments:Storage:Provider`.
3. Environment variables, set by the platform from the secret store: the connection strings, the certificates and their passwords, and the storage credentials.

The existing start-up checks already refuse to start a Staging or Production instance with a missing or insecure value, so a wrong layer fails loudly at deploy time instead of silently.

**D4. Domains (placeholders until Q2 is answered):**
- `staging.immunocare.<domain>`
- `immunocare.<domain>`

Each is a single origin, because the API serves the frontend, so `Cors:AllowedOrigins` stays empty.

**D5. Pipeline.** The release workflow is new. It uses only `docker` and the GitHub actions already pinned in the repo, so it adds no new actions.

```text
PR ──► CI (backend, frontend, container build)                   unchanged
main ─► CI ─► publish image ghcr.io/<owner>/immunocare:<sha> ─► deploy STAGING ─► smoke test
                                                                     │
                                              manual approval (GitHub Environment "production")
                                                                     ▼
                                                     deploy PRODUCTION (same digest) ─► smoke test
```

- **GitHub Environments.** There are two, `staging` and `production`, each with its own secrets. `production` requires a named reviewer, and only `main` can deploy to it.
- **Deploy order** in each environment:
  1. `--migrate`, run with the migration account as a one-off job using the same image;
  2. roll out the new revision;
  3. wait for `/health/ready`;
  4. run the smoke test (`/health/ready` plus the sign-in page returns 200).
- **Migrations must be backward-compatible**, adding columns and tables before removing anything, so the old revision keeps working while the new one rolls out. The CI already uploads the migration SQL script, so the reviewer reads it before approving production.
- **Rollback** means redeploying the previous digest. Database changes roll forward only; we never run a down-migration in production.

**D6. Staging data.** A new `--seed-staging-fixtures` command runs only in Staging. It refuses Production by name and does nothing in Development, where the demo seeds already exist. It creates obviously fake records (for example `STAGING-` crew numbers). The existing demo seeds stay Development-only and unchanged.

**D7. Database resilience.**
- `Maximum Pool Size`, `Timeout` and `Command Timeout` are set in each environment's connection string.
- `EnableRetryOnFailure` is added for the runtime connection. It is compatible with our explicit transactions only through the execution-strategy pattern, so Module 2 checks every `BeginTransaction` call first.

**D8. What doesn't change:**
- the local developer workflow;
- the existing CI jobs and the tests;
- the demo seeds;
- every API behaviour.

The only code changes are G1, G2, G5 and the staging fixture command.

## 4. Modules (proposed)

| Module | Content | Needs the cloud choice? |
|---|---|---|
| 1. Environment configuration | `appsettings.Staging.json` and `appsettings.Production.json` (placeholders for the domain); a start-up check that refuses `LocalDisk` attachments outside Development and Testing (G1 made loud); a configuration test for each environment; an update to [configuration.md](../operations/configuration.md) | No |
| 2. Multi-instance safety | Data Protection keys in the database (G2); pool, timeout and retry settings (G5); a test that two app instances accept each other's session cookie | No (but needs your package approval) |
| 3. Image publishing and promotion | A release workflow: build once, push to GHCR by SHA, and the `staging` and `production` GitHub Environments with an approval gate. The deploy step is a stub that prints the digest until Q1 is answered | No |
| 4. Object storage provider | An S3 or Azure Blob provider behind the existing `IFileStorage`, with signed reads kept server-side (no public URLs, as the constraint requires) | **Yes** |
| 5. Cloud deployment | Infrastructure as code (Bicep or Terraform) for both environments; the real deploy steps; the secret store wiring; alerts (P1-3) | **Yes** |
| 6. Staging fixtures and runbook | `--seed-staging-fixtures`; `docs/operations/deployment.md` (deploy, promote, roll back, rotate certificates) | No |

Modules 1, 2, 3 and 6 can be built now. Modules 4 and 5 wait for Q1.

## 5. Open questions (each with my recommendation)

**Q1. Which cloud provider?**
- **Recommendation: Azure, specifically Container Apps, Azure Database for PostgreSQL Flexible Server, Key Vault and Blob Storage.**
- Why:
  - The stack is .NET, Azure has a Southeast Asia (Singapore) region close to Manila, and Key Vault certificates map directly onto our signing and encryption certificate settings.
  - Container Apps runs our existing image unchanged, with revision-based rollout and rollback.
  - AWS (App Runner or ECS, RDS, Secrets Manager, S3) works equally well with this design. Choose it instead if your organisation already has an AWS account and contracts, because the existing contracts matter more than the technical difference.

**Q2. What domain do we use?**
- **Recommendation:** a subdomain of the company domain, `immunocare.<company>` and `staging.immunocare.<company>`, with TLS at the platform.
- Why: one origin per environment keeps CORS empty and cookies simple.

**Q3. Where do we publish images?**
- **Recommendation: GitHub Container Registry, as a private package.**
- Why:
  - It uses the workflow's own `GITHUB_TOKEN`, so there are no extra credentials or third-party actions.
  - Both clouds can pull from it.
  - We can mirror the images to ACR or ECR later if the platform needs it.

**Q4. Do you approve one storage SDK for G1?**
- The package would be `Azure.Storage.Blobs` (if Azure) or `AWSSDK.S3` (if AWS).
- **Recommendation: approve it, once Q1 is decided.**
- Why: without it, attachments can't survive a redeploy. This is a hard blocker for any cloud deployment.

**Q5. Do you approve `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` for G2?**
- **Recommendation: approve it.**
- Why:
  - It's a first-party Microsoft package that stores the keys in our existing database. The alternative is a cloud-specific key store, which ties us to Q1.
  - Without it, every deployment signs every user out.

**Q6. Who approves production deployments?**
- **Recommendation: you, plus one other named reviewer.** Configure this in GitHub, under Settings → Environments → production → Required reviewers.
- Why: medical data. Make this the same person or people who approve the migration SQL.

**Q7. Do we need a `develop` branch?**
- CI still triggers on `develop`.
- **Recommendation: no.** Keep trunk-based development: `main` goes to staging, and approval promotes to production.
- Why: staging *is* the integration environment, and a second long-lived branch only adds merge work. In Module 3, I would remove `develop` from the CI triggers.

## 6. What you need to do (I can't do these)

- **Choose the cloud (Q1) and the domain (Q2)**, and create the cloud subscription or account.
- **Create the GitHub Environments**, `staging` and `production`, under repository Settings → Environments, and add the required reviewers (Q6). Module 3's workflow references them by name.
- **Branch protection and secret scanning** on `main`. These are still open from P1-7. Production promotion depends on `main` being protected.
- **The privacy decisions (P0-5)** before real crew data goes into production.

## 7. As built: Module 1 (environment configuration)

- **Settings files.** `appsettings.Staging.json` and `appsettings.Production.json` were added. They contain log levels, an empty `Cors:AllowedOrigins`, and `LocalDisk` attachments at `/var/lib/immunocare/attachments`. They contain no secret and no domain. The domain values wait for Q2 and come from the platform until then, so a forgotten setting stops the start instead of silently using a placeholder.
- **G1 is now loud, not fixed.** Outside Development and Testing, the start-up check adds two problems:
  - `Attachments:Storage:Provider` = `InMemory`;
  - `LocalDisk` without `Attachments:Storage:LocalDisk:PersistentVolume=true`.

  The flag is the operator's statement that the folder is a mounted, encrypted, shared volume. This keeps the earlier storage decision ([medical-request-draft.md](medical-request-draft.md) §13.2: "production only on a mounted, encrypted volume") instead of forbidding `LocalDisk`. Object storage (Module 4) remains the cloud answer.
- **Tests** (`ConfigurationCheckTests`):
  - the new rules, checked one at a time;
  - Development and Testing accept any storage;
  - for Staging and for Production, the shipped files alone fail with exactly the seven settings the platform must set;
  - the shipped files plus the platform's settings pass.
- **Docs.** [configuration.md](../operations/configuration.md) gains the two rows, §1.4 (the files in the image), the staging note and the upgrade note.
- **Unchanged.** Development settings, the tests' configuration, CI and API behaviour stay as they were. The only behaviour change is the new start-up refusal in Staging and Production.

## 8. As built: Module 2 (multi-instance safety)

**G2: the Data Protection key ring is in the database.**
- `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` 10.0.16 (approved, Q5) was added to Infrastructure.
- `ImmunoCareDbContext` implements `IDataProtectionKeyContext`.
- The migration `20261222132353_DataProtectionKeys` adds one table, with no data change.
- `DataProtectionSetup.AddImmunoCareDataProtection` is called from `AuthenticationSetup` and works as follows:
  - the application name `ImmunoCare` is fixed;
  - the keys are stored in the database, except in the API tests, which have no database;
  - outside Development, the keys are encrypted with the token encryption certificate (`ProtectKeysWithCertificate`). The same certificate is named for decryption, because a Linux container has no certificate store.
- `DataProtectionKeys` is **append-only** for the runtime account, like the log tables. The library never updates or deletes a key (a revocation is a new row), and the rule stops a compromised API from removing keys.
- What the session cookie needs is kept: one instance starts a sign-in, another finishes it, and a redeploy doesn't interrupt it.

**Certificate rotation.** The keys are encrypted with the current encryption certificate. After a rotation the old keys can't be read, so the library makes a new key. The only effect is that sign-ins in progress at that moment start again. Tokens already issued are not affected, because OpenIddict reads them with the certificates it is given. The runbook (Module 6) will describe the rotation.

**G5: database settings, as configuration, not code.**
- Pool size depends on the server's `max_connections` and the number of instances, which only the environment knows. [database-accounts.md](../operations/database-accounts.md) §2 gives the values (`Maximum Pool Size`, `Timeout=15`, `Command Timeout=30`, `Keepalive=30`, `Connection Idle Lifetime=120`) and how to size the pool.
- **No EF retry strategy (D7 resolved).** `EnableRetryOnFailure` refuses transactions the code opens itself unless every one is wrapped in the execution strategy. The code opens 13 such transactions in the stores, plus the change-history interceptor's own. Replaying a write after an unclear failure could also record an action or an audit entry twice.
  - The safe behaviour is to fail the request with the usual 500, which shows the trace id. The user retries, and Npgsql drops broken connections from the pool by itself.
  - Revisit this only if failovers prove frequent (Q-E2-1).

**Tests.**
- `DataProtectionTests`, with the runtime account:
  - two instances share a payload, and so does a third "next release" instance;
  - outside Development the stored keys are encrypted;
  - the runtime account can add a key but not change or delete one.
- The API tests run with keys in memory, as before.

**Development.** The API now reads `DataProtectionKeys` from the local database. **The dev database needs `--migrate`** before signing in, and the readiness check reports the missing migration until then. In Development the keys are stored unencrypted, in the developer's own database.

## 9. As built: Module 3 (image publishing and promotion)

**`.github/workflows/release.yml` (new) has three jobs.**

| Job | What it does |
|---|---|
| `publish` | Checks out the exact commit CI tested and builds the image with the `source` and `revision` labels. It pushes `ghcr.io/<owner>/immunocare:sha-<commit>` using the workflow's own `GITHUB_TOKEN` (`packages: write` on this job only). It outputs the **digest** |
| `staging` | Environment `staging`. Deploys the digest. *Placeholder until Module 5:* it only records which digest it would deploy |
| `production` | Environment `production`, after `staging`. Stops with an error until the environment variable `APPROVAL_CONFIGURED=true` is set (see below), then deploys **the same digest**. *Placeholder until Module 5* |

**When it runs.** Only after `ImmunoCare CI` finishes **successfully** on a **push** to `main` in **this** repository. It never runs for a pull request or a fork. A fork's pull request can't reach the package-write token, even from a branch named `main`.

**No new actions.** The workflow uses `docker` on the runner and `actions/checkout` at the SHA the other workflows already pin, so Dependabot updates them together.

**Concurrency is per environment, not per workflow.**
- Staging deploys one at a time, and a newer one waits instead of interrupting a rollout.
- Production keeps only the newest release waiting for approval, so an approver always promotes the latest digest.
- A release waiting for production approval never blocks staging.

**The approval interlock.** GitHub creates an environment *without* protection the first time a workflow names it. A forgotten setting would therefore deploy to production without review. The `production` job refuses to run until someone has set the required reviewers and then the environment variable `APPROVAL_CONFIGURED=true`. Until then, every release ends with a red production job, which is deliberate. The owner's steps are in [development-workflow.md](../operations/development-workflow.md) under "Repository settings".

**`develop` removed (Q7).** `ci.yml` and `codeql.yml` no longer trigger on `develop`. Pull requests into `main` and `feature/**` still run CI.

**Image visibility.** The repository is public, and GHCR may make the first package public too. Set it to private in the package settings after the first release. The image holds no secrets (configuration comes only from the environment), so a public image doesn't expose credentials, but private matches the rest of the design.

**Checks.** No YAML linter is available on this machine. The workflow was reviewed by hand, and its first run on `main` validates it.

## 10. As built: Module 6 (staging fixtures and runbook)

**`--seed-staging-fixtures`** is handled by `SeedStagingFixturesCommand` (Api) and `StagingFixtures` (Infrastructure).
- **D6 changed while building it.** The design planned new `STAGING-` records. Instead, the command reuses the developers' demo seed, which is already wholly fictional: companies named "(fictional)", made-up crew, requests, clinics, the PEME policy and prices. It creates **no sign-in accounts**. A second set of fake data would have added code and tests without making staging safer.
- **Staging only.** Production, Testing and any other name are refused with "fictional records must never reach production". Development is pointed to the `--seed-demo-*` commands. The comparison ignores case, as ASP.NET Core's does.
- **Runtime account, no migrations.** The command stops with exit code 1, writing nothing, if any migration is pending. The demo commands migrate first, but the runtime account isn't allowed to migrate, so the command doesn't.
- **Runs once.** A database that already holds clients is left untouched.
- After seeding, it runs the cost-estimate backfill, as the API does at start-up. The seeded requests have no package, so there is nothing to price, as on a fresh developer database. Requests created in staging are priced from the seeded policy and prices.

**Tests** (`StagingFixturesTests`):
- the environment rule;
- on a new, empty database migrated by the owner, the **runtime account** seeds everything: every client is fictional, there are no users, and the prices and policy are present;
- a second run changes nothing;
- with a pending migration, nothing is written.

**Runbook.** [deployment.md](../operations/deployment.md) covers: environments at a glance, setting up an environment, every release and what to check before approving production, rollback (application by digest, database forward only), certificate rotation and its effects (Q-E2-2), and what to do when the API won't start.
