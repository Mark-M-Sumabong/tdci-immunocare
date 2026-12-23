# Database Accounts and Migrations

How ImmunoCare's database is set up and updated outside a developer's machine. Built in [Module 13a](../modules/module-13a-database-foundation.md).

## 1. Two accounts

| Account | Used by | Can |
|---|---|---|
| `immunocare_owner` (migration owner) | The deployment step `--migrate`, once per release | Everything on its own tables: create, change and drop them |
| `immunocare_runtime` (runtime) | The running API, all the time | Read and write data; only append to and read the log tables and the Data Protection key ring (`DataProtectionKeys`); read the migration history. **No** schema changes, no `TRUNCATE`, no changing or deleting log entries or keys |

If the API is ever compromised, the attacker gets the runtime account. It can't drop tables, change the schema or wipe the audit trail.

The runtime account's rights are set by `--migrate` itself, after every migration, so new tables are always covered and nobody has to remember a manual grant.

The log tables are `AuditLogs`, `AccessLogs`, `MedicalRequestStatusHistory` and the request journal: `MedicalRequestEvents`, `MedicalRequestVersions` and `AuditIntegrityChecks`. Each also has an append-only trigger that refuses changes even from the owner. For the request journal, an operator can restore both protections without a deployment with [`sql/audit-append-only.sql`](sql/audit-append-only.sql). It re-creates or re-enables the triggers and takes UPDATE, DELETE and TRUNCATE away from the runtime role, and it is safe to run again.

## 2. One-time setup (database administrator)

Run once per environment (staging, production) as the server administrator (on Azure or AWS, the admin login of the managed PostgreSQL):

```sql
-- Two logins. Passwords are set interactively below, so they never appear in a file or in the shell history.
CREATE ROLE immunocare_owner LOGIN;
CREATE ROLE immunocare_runtime LOGIN;
\password immunocare_owner
\password immunocare_runtime

-- The database belongs to the migration owner.
CREATE DATABASE immunocare OWNER immunocare_owner;
\connect immunocare
ALTER SCHEMA public OWNER TO immunocare_owner;
REVOKE ALL ON DATABASE immunocare FROM PUBLIC;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT CONNECT ON DATABASE immunocare TO immunocare_owner, immunocare_runtime;
```

Then store the two connection strings in the environment's secret store, never in the repository or the image. Add `SSL Mode=Require` in every environment except a developer's machine.

Also set the pool and timeouts in the runtime connection string. The Npgsql defaults (100 connections per instance, no keep-alive) don't suit a managed server:

| Keyword | Value | Why |
|---|---|---|
| `Maximum Pool Size` | Server's `max_connections` minus 10, divided by the most instances that can run at once (including a rollout's overlap). Example: 50 → `Maximum Pool Size=10` for 4 instances | Instances never exhaust the server together |
| `Timeout` | `15` (seconds to open a connection) | Fails fast while the server fails over |
| `Command Timeout` | `30` | No request waits on a stuck query for longer than the load balancer does |
| `Keepalive` | `30` | Managed servers and their gateways drop idle connections after a few minutes; keep-alives notice it first |
| `Connection Idle Lifetime` | `120` | Gives idle connections back before the gateway closes them |

Example: `Host=…;Database=immunocare;Username=immunocare_runtime;Password=…;SSL Mode=Require;Maximum Pool Size=10;Timeout=15;Command Timeout=30;Keepalive=30;Connection Idle Lifetime=120`.

There's no automatic retry of failed database commands: see [environments.md](../architecture/environments.md) §8.

| Setting | Given to | Value |
|---|---|---|
| `ConnectionStrings__ImmunoCare` | The API | The runtime account |
| `ConnectionStrings__ImmunoCareMigrations` | The migration step only | The migration owner |
| `Database__RuntimeRole` | The migration step only | `immunocare_runtime` |

## 3. Every release

1. **CI** builds and tests the image. It also checks that every model change has a migration, and attaches `migrations.sql` (an idempotent SQL script of all migrations) to the run so it can be reviewed.
2. **Migrate.** Run the new image once, as a one-off job (Azure Container Apps job, ECS task, Kubernetes Job), with the migration settings above:
   ```bash
   dotnet ImmunoCare.Api.dll --migrate
   ```
   - It applies the pending migrations, then sets the runtime account's rights.
   - It exits 0 on success and 1 on failure; stop the release on 1.
   - It is safe to run again, and safe to run twice at once (EF Core takes a database lock).
   - Outside Development it refuses to run without both migration settings, so it can never migrate with the runtime account.
   - It needs no other API settings (no token certificates): give the job only the two migration settings and the environment name.
3. **Deploy** the new version of the API.
   - Its `/health/ready` answers 503 until every migration it needs is applied, so the platform sends it no traffic if step 2 was skipped or failed.
   - `--check-database` reports the same.

**Migrations must not break the running version.** During a rolling deployment the old version runs on the new schema for a few minutes. Make changes in two steps: first add (a new column or table), and remove the old one in a later release once nothing uses it.

**There is no automatic rollback of a migration.** If a release must be undone, deploy the previous version (it still works on the new schema, by the rule above). If data was damaged, restore the database backup. The reviewed `migrations.sql` is also what a database administrator can run by hand if a job can't be used.

## 4. Developer machine

- **The development database stays as it is:** one account (`immunocare_app`) that owns the tables. `--migrate` and `--seed-demo-data` use it.
- **Real-database tests** (`ImmunoCare.DatabaseTests`) create a throwaway database and a runtime login for each run, and drop them at the end. They need a login that may create databases and roles. Once, as the `postgres` superuser (`psql -U postgres`):
  ```sql
  CREATE ROLE immunocare_test LOGIN CREATEDB CREATEROLE;
  \password immunocare_test
  ```
  Then tell the tests where to find it (PowerShell; stored for your Windows user only, not in the repository):
  ```powershell
  [Environment]::SetEnvironmentVariable("IMMUNOCARE_TEST_DATABASE", "Host=localhost;Port=5432;Database=postgres;Username=immunocare_test;Password=<the password>", "User")
  ```
  Open a new terminal, then `dotnet test`. Without this variable the 17 database tests are skipped locally. In CI they always run, against a PostgreSQL 18 container.
