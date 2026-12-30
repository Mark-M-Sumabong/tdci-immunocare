# Synapse ImmunoCare

Synapse ImmunoCare is a new application built on the same architecture as TDC Platform.
A React frontend calls an ASP.NET Core API, which stores data in PostgreSQL through EF Core and Dapper.

## Features

| Feature | Documentation |
| --- | --- |
| Sign-in, roles and permissions, user administration, audit trail | [Module log](docs/modules/README.md) |
| Medical dashboard | [Module log](docs/modules/README.md) |
| **Medical request lifecycle: statuses, permissions, data sensitivity, outbox events, adding a stage** | [Lifecycle overview](docs/architecture/medical-request-lifecycle.md) |
| Create Medical Request (Steps 1–5: drafts, attachments and submission) | [Draft contract, data model and verification](docs/architecture/medical-request-draft.md) |
| My Requests (the requests the user created, drafts included: status tabs with counts, search, sort and paging) | [Decisions, contract and verification](docs/architecture/medical-request-list.md) |
| Approvals (the requests waiting for the user's approval that someone else submitted: priority tabs with counts, most urgent and oldest first, search and paging; opened requests lead back to the queue) | [Decisions, contract and verification](docs/architecture/medical-request-approvals.md) |
| Team Requests and Track Another Request (the hub for a user's team or the whole company: tiles, filters, preview and CSV export; then Search Request, View Tracking, Full Details and Related Actions, with assigning, crew reminders and links; who sees which request) | [Decisions, contract and verification](docs/architecture/medical-request-tracking.md) |
| Crew Medical Records (the hub: compliance, certificates, preview, exports; the Create Medical Record wizard; records written when a request is finalized; health data at two access levels) | [Decisions, contract and verification](docs/architecture/crew-medical-records.md) |
| Workforce Readiness (who can join a vessel, who can't, and why; side panel, wizard start and CSV export; the dashboard's readiness and compliance on real records) | [Rules, decisions and what is built](docs/architecture/workforce-readiness.md) |
| PEME & Certificates (which certificates to renew next, where each PEME is waiting, and the certificate rules; side panel, wizard start and CSV exports) | [Rules, decisions and what is built](docs/architecture/peme-certificates.md) |
| Request Full Details (page shell; status-driven Overview for every stage from Pending Approval to Fit-to-Work / Final; Approve, Reject, Confirm Schedule, Reschedule, Upload Document, Check-in, Update Progress, Record Results and Finalize; the other tabs to follow) | [Decisions, contract and verification](docs/architecture/medical-request-detail.md) |
| Request actions (Edit, Reschedule, Escalate, Cancel and Reopen: change requests, the approval engine and its seed policies, the escalation levels, the header bell, final verification) | [Decisions, contract and verification](docs/architecture/medical-request-actions.md) |
| Request Details tab (the request profile, crew and employment, medical requirement, scheduling preference and submitted documents, with the Overview's timeline and Next Action; Download Summary through the browser's print-to-PDF) | [Decisions, contract and verification](docs/architecture/medical-request-details-tab.md) |
| Documents tab, as first shipped (documents grouped by stage, restricted rows, a document summary; its response and layout are replaced by document verification below) | [Decisions, contract and verification](docs/architecture/medical-request-documents-tab.md) |
| Document verification on the Documents tab (required-documents checklist with Required, Optional and Conditional levels, verify, reject and replace with history, missing and pending documents, compliance notes, approval waits on verified documents) | [Decisions, contract and verification](docs/architecture/medical-request-document-verification.md) |

## Technology stack

- **Frontend:** React 19, TypeScript (strict), Vite
- **Backend:** ASP.NET Core Web API on .NET 10, layered monolith
- **Persistence:** PostgreSQL; EF Core for transactional persistence and migrations; Dapper for SQL/reporting reads
- **Tests:** xUnit unit and integration test projects

## Repository structure

```text
ImmunoCare.slnx                          Backend solution
.config/dotnet-tools.json                Repository-local EF CLI tool (dotnet-ef 10.0.12)
backend/src/ImmunoCare.Api/              HTTP entry point and composition root
backend/src/ImmunoCare.Application/      Use cases and abstractions (references Domain)
backend/src/ImmunoCare.Domain/           Core domain concepts (no dependencies)
backend/src/ImmunoCare.Infrastructure/   EF Core DbContext, Npgsql data source, technical implementations
backend/tests/                           Unit, integration (API) and real-PostgreSQL test projects
frontend/                                React application (installed and run separately)
docs/architecture/                       Architecture notes
docs/modules/                            Module log (one document per module)
docs/operations/                         Guides for operators (database accounts and migrations)
.github/workflows/ci.yml                 CI: backend build/test (with PostgreSQL), migration check, frontend lint/build, container image build
Dockerfile                               Production image: API serving the built frontend (any cloud)
```

Dependencies point inward: `Api → Application, Infrastructure`; `Infrastructure → Application, Domain`;
`Application → Domain`. See [application architecture](docs/architecture/application-architecture.md).
For what remains before production, see the [production readiness review](docs/architecture/production-readiness-review.md).

## Ports

Chosen so ImmunoCare can run at the same time as TDC Platform (7296/5296/5173):

| What | Address |
| --- | --- |
| API (https profile) | `https://localhost:7396`, `http://localhost:5396` |
| Frontend (Vite) | `http://localhost:5174` (proxies `/api` to the HTTPS API) |

## Local setup (Windows / PowerShell)

Prerequisites: .NET 10 SDK, Node.js 22.13+ or 24 LTS, PostgreSQL (port 5432) with pgAdmin, Git.

### 1. Restore and build

From the repository root:

```powershell
dotnet tool restore
dotnet build ImmunoCare.slnx
dotnet test ImmunoCare.slnx
```

```powershell
cd frontend
npm.cmd ci
npm.cmd run lint
npm.cmd run build
```

Use `npm.cmd` in PowerShell so script execution policy does not block `npm.ps1`.

### 2. Create the database

In pgAdmin, connected as your PostgreSQL administrator:

1. **Login/Group Roles → Create**: name `immunocare_app`, a strong password of your choice,
   **Can login?** enabled. Leave Superuser / Create roles / Create databases off.
2. **Databases → Create**: name `immunocare`, owner `immunocare_app`.

### 3. Store the connection string in User Secrets

Never put credentials in `appsettings*.json`, source files or `VITE_` variables.
Use **single quotes** so PowerShell does not expand `$` in your password:

```powershell
dotnet user-secrets set "ConnectionStrings:ImmunoCare" 'Host=localhost;Port=5432;Database=immunocare;Username=immunocare_app;Password=<your-password>' --project backend/src/ImmunoCare.Api
```

Alternatively, in Visual Studio right-click `ImmunoCare.Api` → **Manage User Secrets**.

### 4. Verify database connectivity

```powershell
dotnet run --project backend/src/ImmunoCare.Api -- --check-database
```

Prints `Database connectivity check succeeded.` (exit code 0) or a generic failure message (exit code 1).
It never prints credentials or error details.

### 5. Create the tables and your user account

```powershell
dotnet tool restore
dotnet ef database update --project backend/src/ImmunoCare.Infrastructure --startup-project backend/src/ImmunoCare.Api
dotnet run --project backend/src/ImmunoCare.Api -- --seed-demo-data
dotnet run --project backend/src/ImmunoCare.Api -- --create-user --client DEMO --email you@example.com --name "Your Name" --role ADMINISTRATOR
```

`--seed-demo-data` (Development only) adds the fictional DEMO client and its crew.
A database seeded before Create Medical Request Step 3 gets the three sample clinics (hours, services, accreditations)
with `dotnet run --project backend/src/ImmunoCare.Api -- --seed-demo-clinics` (Development only; changes only the DEMO client's clinics, and can be run again).
`--create-user` asks for the password at a hidden prompt (twice; at least 12 characters, a passphrase is best).
It is never typed on the command line, so it stays out of shell history.
`--role` gives the user one of the client's standard roles: `ADMINISTRATOR`, `MEDICAL-OFFICER`, `CREWING-OFFICER` or `VIEWER`
(see [Module 11a](docs/modules/module-11a-roles-permissions-backend.md)). An administrator then manages other users' roles through `/api/users`.

### 6. Trust the HTTPS development certificate (once per machine)

```powershell
dotnet dev-certs https --trust
```

### 7. Run

Terminal 1 (repository root):

```powershell
dotnet run --project backend/src/ImmunoCare.Api --launch-profile https
```

Terminal 2:

```powershell
cd frontend
npm.cmd run dev
```

Open `http://localhost:5174` and sign in with a user created by `--create-user` (below). The Vite dev server
forwards `/api`, `/connect` and `/.well-known` to the API, so the app, the API and sign-in share one address
([Module 10b](docs/modules/module-10b-authentication-frontend.md)).
In Visual Studio, open `ImmunoCare.slnx`, set `ImmunoCare.Api` as the startup project and pick the **https** profile.

## Adding features

- **Entity:** add it in Domain, an `IEntityTypeConfiguration<T>` in `Infrastructure/Persistence`
  (applied automatically), and a `DbSet<T>` on `ImmunoCareDbContext`.
- **Migration:** `dotnet ef migrations add <Name> --project backend/src/ImmunoCare.Infrastructure --startup-project backend/src/ImmunoCare.Api`
- **Dapper query:** inject `NpgsqlDataSource` and call `OpenConnectionAsync()`; it shares the EF Core connection pool.
- **Endpoint:** add a controller under `Api/Controllers`, request/response records under `Api/Contracts`,
  and keep business logic in Application.

## Continuous integration

[`ci.yml`](.github/workflows/ci.yml) runs on pull requests and pushes to `main` and `develop`.
The backend job builds in Release and runs the tests, including the real-database tests against a throwaway
PostgreSQL 18 service container. It fails when a model change has no migration, and attaches the idempotent
`migrations.sql` to the run for review. The frontend job runs `npm ci`, lint and build. The container job builds
the production image from the [`Dockerfile`](Dockerfile) (nothing is pushed). CI needs no secrets.

Locally the real-database tests (`ImmunoCare.DatabaseTests`) are skipped unless `IMMUNOCARE_TEST_DATABASE` points to
a login that may create databases and roles; see [database accounts](docs/operations/database-accounts.md#4-developer-machine).

## Container and cloud

One image runs on AWS, Azure or on-premises: the API serves the built React app, so frontend and API share one origin.
Probes: `/health/live` (process) and `/health/ready` (database). Configuration comes from environment variables only,
for example `ConnectionStrings__ImmunoCare` and, to send telemetry, `OTEL_EXPORTER_OTLP_ENDPOINT`.
See [Module 9](docs/modules/module-09-cloud-ready-foundation.md) for the AWS and Azure mapping.

```powershell
docker build -t immunocare .
docker run -p 8080:8080 -e ConnectionStrings__ImmunoCare="<connection string>" `
  -e Authentication__SigningCertificate__Base64="<pfx as base64>" -e Authentication__SigningCertificate__Password="<pfx password>" `
  -e Authentication__EncryptionCertificate__Base64="<pfx as base64>" -e Authentication__EncryptionCertificate__Password="<pfx password>" `
  immunocare
```

Outside Development the API refuses to start without the token signing and encryption certificates.
In the cloud all of these values come from the secret store, never from the image.

**Database updates** run as a one-off job of the same image before each release, with the migration owner's account:
`dotnet ImmunoCare.Api.dll --migrate` (settings `ConnectionStrings__ImmunoCareMigrations` and `Database__RuntimeRole`;
no certificates needed). The API itself uses a runtime account that can't change the schema or the logs, and
`/health/ready` stays unhealthy until the migrations are applied. See [database accounts and migrations](docs/operations/database-accounts.md).
