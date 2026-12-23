# Deployment runbook

How to set up an environment, release, promote, roll back and rotate certificates. The design and the reasons are in [environments.md](../architecture/environments.md). The settings are in [configuration.md](configuration.md), and the database accounts in [database-accounts.md](database-accounts.md).

**Status:** the steps below are cloud-neutral. Until the cloud is chosen (environments.md Q1, Module 5), the release workflow publishes the image but deploys nothing. "The platform" below means the container service that Module 5 sets up.

## 1. Environments at a glance

| | Development | Staging | Production |
|---|---|---|---|
| Where | A developer's machine | Cloud | Cloud |
| Deployed by | `dotnet run` / Vite | Every green push to `main`, automatically | The same image digest as staging, after approval |
| `ASPNETCORE_ENVIRONMENT` | `Development` | `Staging` | `Production` |
| Data | Demo seeds (`--seed-demo-*`) | Staging fixtures (`--seed-staging-fixtures`): fictional only | Real data, after the privacy decisions (P0-5) |
| Database, certificates, secrets, file storage | Local, User Secrets | Its own | Its own, **never shared with staging** |

## 2. Setting up a new environment (once)

1. **Database.** Create the server, the migration owner and the runtime account ([database-accounts.md](database-accounts.md) §2). Use the connection-string values in that section.
2. **Certificates.** Create two certificates, for token signing and for token encryption, in the environment's secret store. Use a new pair per environment; never copy production's to staging.
3. **File storage.** Mount a persistent, encrypted volume at `/var/lib/immunocare/attachments`, shared by every instance, and set `Attachments__Storage__LocalDisk__PersistentVolume=true`. Object storage replaces this once Module 4 is built.
4. **Settings.** Give the platform the variables in [configuration.md](configuration.md) §2, with this environment's values. The API refuses to start, and names every missing setting, until they are complete.
5. **GitHub.** Create the GitHub Environment with the same name, as described in [development-workflow.md](development-workflow.md) under "Repository settings". For production: required reviewers, then `APPROVAL_CONFIGURED=true`.
6. **First release.** Follow section 3. Then, **in staging only**, fill the database:

   ```text
   dotnet ImmunoCare.Api.dll --seed-staging-fixtures
   ```

   Run it with the runtime account's settings, once, after `--migrate`. What it does:
   - It writes the fictional demo records (clients marked "(fictional)", made-up crew, requests, clinics and prices).
   - It refuses to run in any other environment.
   - It stops without writing if a migration is pending.
   - It changes nothing if the database already holds clients.
7. **People.** Create each person's sign-in account with `--create-user` (see the README). The fixtures create no accounts and no shared passwords.

## 3. Every release (automatic, `.github/workflows/release.yml`)

1. A pull request is merged to `main`, and CI passes.
2. **Publish:** the image is built once and pushed as `ghcr.io/<owner>/immunocare:sha-<commit>`. The run's summary shows the **digest**.
3. **Staging:**
   1. Run `--migrate` as a one-off job with the same image and the **migration** settings (`ConnectionStrings__ImmunoCareMigrations`, `Database__RuntimeRole`). It applies the migrations and then re-grants the runtime account's rights.
   2. Roll out the new digest.
   3. Wait until `/health/ready` answers 200 on every instance. It reports the database and any missing migration.
   4. Smoke test: `/health/ready` and the sign-in page answer 200.
4. **Production:** the run waits for a required reviewer. **Before approving:**
   - Read the migration SQL script, which is the `migrations-sql` artifact of the CI run.
   - Check that staging works with this digest.
   - Check that every migration in the release is backward-compatible. It may add, but not remove or rename, anything the running version still uses.
   - Then approve. The same steps run with production's settings and **the same digest**.

Only the newest release waits for approval. A newer merge replaces an older pending one, and staging keeps deploying while production waits.

## 4. Rolling back

- **The application:** redeploy the previous digest, which is in the summary of an earlier release run. Re-run that run's deploy job, or, once Module 5 adds it, use the manual redeploy (environments.md Q-E3-1).
- **The database rolls forward only.** Never run a down-migration in production. A bad migration is fixed by a new migration in a new release. This is why migrations must be backward-compatible: the previous digest still works with the newer schema.
- If a release must be stopped before production, **reject** the pending approval.

## 5. Rotating certificates

| Certificate | Effect of replacing it | Steps |
|---|---|---|
| Token **signing** | Access tokens signed with the old certificate stop validating, so users sign in again | Replace `Authentication__SigningCertificate__*` in the secret store, then restart every instance at the same time (a normal deploy). Do it outside working hours |
| Token **encryption** | Refresh tokens and authorization codes encrypted with the old certificate can't be read, so users sign in again. The Data Protection keys encrypted with it can't be read either, so the library makes a new key and anyone in the middle of signing in starts again (environments.md §8, Q-E2-2) | Replace `Authentication__EncryptionCertificate__*`, then deploy. Do it outside working hours |

Rotate one certificate at a time, and never reuse a certificate across environments.

## 6. When the API won't start

The API stops with **one message that lists every problem**. It names the settings and never prints their values. The usual causes:

- A setting from [configuration.md](configuration.md) §1.1 is missing, or `PersistentVolume` isn't `true`.
- **`/health/ready` reports missing migrations:** the `--migrate` job didn't run or failed. Run it again; it's safe to repeat.
- **Sign-in fails right after a deploy and `DataProtectionKeys` errors appear in the log:** the encryption certificate doesn't match the one the keys were written with. See section 5.
