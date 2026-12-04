# Module 13a — Database Foundation

| | |
|---|---|
| **Status** | Built, awaiting review. The 17 real-database tests run in CI only for now; see §6 |
| **Scope** | Safe database updates as a deployment step, separate migration and runtime accounts, readiness that waits for migrations, tests against a real PostgreSQL in CI |
| **Depends on** | [Module 9](module-09-cloud-ready-foundation.md) (container image, health probes), [Module 12a](module-12a-audit-access-logging-backend.md) (append-only log tables) |
| **Next module** | 13b: CI security and production configuration |

## 1. Purpose

This module closes P0-3 and most of P1-6 in the [production readiness review](../architecture/production-readiness-review.md):

| Before | Now |
|---|---|
| Migrations were applied only by the demo-data command | `--migrate` is a deployment step, run once per release with the same image |
| The API's database account owned the tables and could drop them or empty the audit trail | Two accounts: the **migration owner** changes the schema; the **runtime** account the API uses can only read and write data, and only append to the logs |
| A new version could get traffic before its migration ran | `/health/ready` answers 503 until every migration the version needs is applied |
| Query filters, constraints and SQL were verified by hand | 17 tests against a real PostgreSQL 18, run in CI on every push and pull request, including client separation |

The step-by-step guide for operators is [docs/operations/database-accounts.md](../operations/database-accounts.md).

## 2. `--migrate`

```bash
dotnet ImmunoCare.Api.dll --migrate
```

It runs once per release, as a one-off job of the new image, before the new API version gets traffic:

1. Lists and applies the pending migrations, using `ConnectionStrings:ImmunoCareMigrations` (the migration owner).
2. Sets the rights of the runtime account named in `Database:RuntimeRole`:
   - read and write every table;
   - only `SELECT` and `INSERT` on `AuditLogs` and `AccessLogs`;
   - only `SELECT` on `__EFMigrationsHistory`;
   - no `TRUNCATE`, and no schema changes (it owns nothing).

   It runs after every migration, so new tables are covered without a manual grant.
3. Exits 0 on success and 1 on failure.

Safety rules:
- **It needs only the database settings.** It runs before the web host is built, so the migration job needs no token certificates or other API settings.
- **It never migrates with the runtime account.** Outside Development it refuses to start (and changes nothing) without both `ConnectionStrings:ImmunoCareMigrations` and `Database:RuntimeRole`.
- **It refuses a runtime role that the rights would not limit:** an unknown role, a superuser, the migration account itself, or a role that owns tables. On the development database, for example, `--Database:RuntimeRole=immunocare_app` is refused because that account owns the tables.
- **The role name is checked** (lower-case letters, digits and underscores) before it goes into SQL.
- **It is safe to run again,** and from two jobs at once (EF Core locks the migrations).
- **Errors print** the database's error code and message, or only the error type for connection problems, so connection details are never printed.

In Development nothing changes for developers: one account, and `--seed-demo-data` still migrates first.

## 3. Readiness waits for migrations

- **`/health/ready`** (and `--check-database`) now also checks that no migration of this version is missing. If one is, it answers 503 "Unhealthy" and the platform sends no traffic.
- **The check reads `__EFMigrationsHistory`** with the runtime account, which is allowed to read it.
- **Once the schema is confirmed, it isn't checked again** for the life of the process. Migrations only add, so it can't fall behind, and the probe stays a single connection.

## 4. CI

The backend job now has a PostgreSQL 18 service container (no Docker needed on developer machines).

| Step | What it does |
|---|---|
| Test (unit, API and real PostgreSQL) | Also runs the 17 database tests. CI sets `IMMUNOCARE_REQUIRE_DATABASE_TESTS=true`, so a missing database fails the build instead of skipping the tests |
| Check that every model change has a migration | `dotnet ef migrations has-pending-model-changes` fails the build when an entity change has no migration |
| Write the migration SQL script | `dotnet ef migrations script --idempotent`, attached to the run as the `migrations-sql` artifact for review, and for a database administrator if a job can't be used |

## 5. Real-database tests (`ImmunoCare.DatabaseTests`)

Each run builds a throwaway database the way production is set up:
- **Accounts:** the test server's account is the migration owner, and a separate runtime login gets its rights through `--migrate`'s own grant code.
- **Data:** the demo data is seeded (DEMO with crew, NEWCO empty), the standard roles synced, and one user created.
- **Clean-up:** the database and the login are dropped at the end.

| Area | Tests |
|---|---|
| Migrations | All migrations apply to an empty database; the model has no unmigrated change; migrate and grant can run again; the readiness check passes on the runtime account; the grant refuses the owner, an unknown role and a malicious name |
| Runtime account | Reads and writes data; can't drop, alter, truncate or create tables, or touch the migration history; can't update, delete or truncate the logs; even the owner can't change a log entry (trigger) |
| Client separation | Each client sees only its own crew; without a client nothing is visible; another client's record can't be loaded or saved; the database refuses a cross-client role assignment; the dashboard counts only the client's own crew; the audit trail and people search stay within the client; `%` and `_` in a search are text, not wildcards |
| Change history | A save writes its history (client, user, values); a failed save leaves neither the data nor the history |

The runtime-account and client-separation tests connect as the runtime account, the way the API does.

## 6. Verification

- **Backend tests: 138 pass** (61 unit, 77 integration; up from 137). The new one: `/health/ready` answers 503 when a migration is missing.
- **The 17 database tests have not run yet.**
  - Here they skip (as designed): the local dev account can't create databases or roles, and no test login was set up.
  - With `IMMUNOCARE_REQUIRE_DATABASE_TESTS=true` and no server, all 17 fail, as they would in CI.
  - **Decision:** CI verifies them on the first push. Any failure gets a follow-up commit.
  - To run them locally later, see the [operations guide](../operations/database-accounts.md#4-developer-machine).
- **Against the development database:**
  - `--migrate` reports the schema up to date and leaves the runtime rights alone (Development).
  - With `--Database:RuntimeRole=immunocare_app` it refuses: that account owns the tables.
  - `--check-database` passes.
- **In Production** without `ConnectionStrings:ImmunoCareMigrations`, `--migrate` refuses and changes nothing.
- **In Production with the migration settings but no token certificates,** `--migrate` goes straight to the database. (A first version needed the certificates; it now runs before the web host is built.) Against an unreachable server it prints only "Migration failed (NpgsqlException)".
- **EF tooling:**
  - `has-pending-model-changes` reports no changes.
  - The idempotent script (738 lines) generates without a database, including the append-only trigger.

## 7. Files

| File | Purpose |
|---|---|
| `Api/MigrateCommand.cs`, `Program.cs` | `--migrate`; the owner's connection for that command only |
| `Application/Abstractions/IDatabaseMigrator.cs` | Pending migrations, migrate, grant runtime access |
| `Infrastructure/Persistence/DatabaseMigrator.cs` | The grants and the role checks |
| `Application/Abstractions/IDatabaseConnectivityCheck.cs`, `Infrastructure/Persistence/DatabaseConnectivityCheck.cs` | Readiness also checks for missing migrations |
| `Api/Hosting/HealthEndpoints.cs`, `Api/DatabaseCheckCommand.cs` | Report an outdated schema |
| `tests/ImmunoCare.DatabaseTests/` | The real-database tests |
| `.github/workflows/ci.yml` | PostgreSQL service, missing-migration check, migration script artifact |
| `docs/operations/database-accounts.md` | Setup and release steps for operators |

## 8. Not in this module

| Item | Where |
|---|---|
| Dependency, code and secret scanning; frontend tests; settings checked at startup; secret store; pool and timeout tuning | 13b |
| Deployment stages (staging, production) and the migration job itself | Once the cloud is chosen (P1-1) |
| Encryption at rest, `SSL Mode=Require`, backups | P0-5 and P1-1 (the guide already asks for `SSL Mode=Require`) |
