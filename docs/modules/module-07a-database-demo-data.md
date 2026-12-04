# Module 7a — Database Tables and Dummy Data

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Backend only: database schema, first migration, demo-data seeder |
| **Depends on** | [Module 1](module-01-app-shell.md) to [Module 6](module-06-quick-access.md); PostgreSQL `immunocare` database |
| **Next module** | 7b: Dashboard API |

> **Superseded by [Module 8](module-08-database-standards-clients.md).** Module 8 rebuilt the schema to the shared standards: quoted PascalCase names, integer keys, audit fields, and a `ClientId` on every row. The table and column names and the "start over" SQL below are out of date. Use Module 8's instructions. The dummy data itself is unchanged.

## 1. Purpose

Modules 1–6 show sample data stored in the frontend. Module 7 moves that data into PostgreSQL. It has three steps:

| Step | What it does |
|---|---|
| **7a (this one)** | Creates the tables and fills them with realistic **dummy data** |
| 7b | API endpoints that calculate each dashboard widget from the tables |
| 7c | The dashboard calls the API instead of the sample files |

> **Dummy data only.** The real data source is still undecided: data entered in ImmunoCare, or imported from TDC Platform or HR/crewing systems. It is being discussed with the dev leads. The tables are designed so that either option can fill them later. Every name, employee number and clinic in the dummy data is invented.

## 2. Tables

All table and column names are snake_case. Enum values are stored as readable text (for example `Ready`, `ForReview`), not numbers. IDs are time-ordered UUIDs (version 7).

| Table | One row per | Main columns | Feeds the widgets |
|---|---|---|---|
| `crew_members` | Crew member | `employee_number` (unique), `family_name`, `given_name`, `position`, `readiness` (Ready / InProcess / ForAction), `available_for_deployment`, `is_active`, `joined_on` | KPI cards, Readiness donut |
| `clinics` | Partner clinic | `name` (unique), `city` | Upcoming Appointments |
| `medical_requests` | Medical request | `crew_member_id`, `type` (Peme / FitToWork / Periodic / SpecialExam / Other), `stage` (Requested / Scheduled / InProgress / ForReview / Completed), `clinic_id`, `requested_at`, `completed_at` | Pipeline, TAT, Request Types |
| `appointments` | Clinic appointment | `crew_member_id`, `clinic_id`, `type`, `scheduled_at` | Upcoming Appointments |
| `medical_cases` | Item needing action | `crew_member_id`, `requirement`, `status`, `due_date`, `opened_at`, `resolved_at` | Active Medical Cases |
| `medical_certificates` | Certificate held | `crew_member_id`, `type` (Peme / MedicalCertificate / Vaccination / TrainingMedicalFit), `issued_on`, `expires_on` | Compliance bars |
| `readiness_snapshots` | Month | `month` (key, always the 1st), `total_crew`, `medically_ready`, `compliance_percent`, `target_percent` | Readiness Trend |

### Rules enforced by the database

- **Foreign keys** cannot be deleted while other rows point to them (`RESTRICT`). This prevents a crew member with history from being deleted by accident.
- `ck_medical_requests_completed_at`: a request has a `completed_at` **only** when its stage is `Completed`.
- `ck_medical_certificates_dates`: `expires_on` cannot be before `issued_on`.
- `ck_readiness_snapshots_month_start`: `month` must be the first day of a month.
- Unique indexes on `crew_members.employee_number` and `clinics.name`.

## 3. The dummy data

The data is generated around **today's date**, so "today's appointments" and "due in 3 days" always make sense when you look at it. It uses a fixed random seed, so every fresh database gets the same pattern.

Verified after seeding on 2026-12-03:

| Figure | Value | Matches the mockup |
|---|---|---|
| Crew | 1,248 | ✔ |
| Ready / In process / For action | 982 / 201 / 65 | ✔ (78.7% ready) |
| Available for deployment | 92 | ✔ |
| Clinics | 8 | — |
| Appointments today | 37 (08:00 ×12, 10:30 ×8, 13:30 ×15, 15:00 ×2) | ✔ |
| Appointments in total | 298 (the rest over the next 1–9 days) | — |
| Open cases | 65 (one per "for action" crew member), plus 150 resolved | ✔ |
| Pipeline: Requested / Scheduled / In progress / For review | 316 / 298 / 201 / 112 | ✔ |
| Completed requests | 982 (within the last 180 days) | — |
| Compliance: PEME / Medical cert / Vaccination / Training fit | 96.2 / 98.1 / 94.7 / 97.4% | ✔ |
| Certificates | 4,992 (4 per crew member) | — |
| Monthly snapshots | 6 | ✔ |

**Small differences from the mockup**, because the request types and turnaround times are drawn at random:

- Request type shares are 40.2 / 26.2 / 15.7 / 11.3 / 6.7% (mockup: 42.3 / 23.5 / 15.8 / 11.2 / 7.2%).
- Average turnaround over the last 30 days is **4.2 days** ✔. The 30 days before that average 4.6 days (mockup: 5.1). What counts as the "previous period" is decided in 7b.

## 4. How to create and fill the database

From the repository root:

```powershell
dotnet run --project backend/src/ImmunoCare.Api -- --seed-demo-data
```

This does two things:

1. **Applies migrations.** It creates or updates the tables.
2. **Seeds the data.** This only happens if `crew_members` is empty, and everything is written in one transaction: either all of it is saved or none of it.

It prints the row count for each table. If crew already exist it prints *"The database already contains crew. Nothing was changed."* It is safe to run again.

**To start over with fresh dummy data:** in pgAdmin, right-click the `immunocare` database → **Query Tool**, then run:

```sql
TRUNCATE appointments, medical_cases, medical_certificates, medical_requests,
         readiness_snapshots, crew_members, clinics;
```

Then run the seed command again.

**To change the schema later** (developers):

```powershell
dotnet tool run dotnet-ef migrations add <Name> --project backend/src/ImmunoCare.Infrastructure --startup-project backend/src/ImmunoCare.Api --output-dir Persistence/Migrations
```

## 5. Files

Paths are relative to `backend/src/`.

| File | Change | Role |
|---|---|---|
| `ImmunoCare.Domain/Crew/`, `Clinics/`, `Medical/`, `Readiness/` | New | Entities and enums |
| `ImmunoCare.Application/Abstractions/IDatabaseMigrator.cs` | New | "Apply migrations" contract |
| `ImmunoCare.Application/Abstractions/IDemoDataSeeder.cs` | New | "Seed demo data" contract and result |
| `ImmunoCare.Infrastructure/Persistence/ImmunoCareDbContext.cs` | Changed | Tables, enums stored as text |
| `ImmunoCare.Infrastructure/Persistence/Configurations/` | New | One configuration file per table: lengths, keys, indexes, checks |
| `ImmunoCare.Infrastructure/Persistence/Migrations/` | New | `InitialSchema` migration |
| `ImmunoCare.Infrastructure/Persistence/DatabaseMigrator.cs` | New | Applies migrations |
| `ImmunoCare.Infrastructure/Persistence/Seeding/DemoDataSeeder.cs` | New | Generates the dummy data |
| `ImmunoCare.Infrastructure/DependencyInjection.cs` | Changed | snake_case naming, `TimeProvider`, migrator and seeder |
| `ImmunoCare.Infrastructure/ImmunoCare.Infrastructure.csproj` | Changed | Added `EFCore.NamingConventions` 10.0.1 |
| `ImmunoCare.Api/SeedDemoDataCommand.cs` | New | The `--seed-demo-data` command |
| `ImmunoCare.Api/Program.cs` | Changed | Recognises `--seed-demo-data` |

## 6. How to check it

- [ ] In pgAdmin: **immunocare → Schemas → public → Tables** shows the 7 tables plus `__EFMigrationsHistory`.
- [ ] Right-click `crew_members` → **View/Edit Data → First 100 Rows** shows invented names and `readiness` values such as `Ready`.
- [ ] Running the seed command a second time prints "Nothing was changed."
- [ ] The dashboard still shows the sample data. It switches to the database in 7c.

Build: 0 warnings, 0 errors. `dotnet test`: 5 of 5 passed.

## 7. Known limitations

| Limitation | Planned in |
|---|---|
| Nothing reads the tables yet. | 7b |
| Who enters or imports the real data is undecided. | After the talk with the dev leads |
| No audit columns (created by / updated by) yet. | When data entry or import is designed |
| The API does not apply migrations on startup. Run the seed command (or an EF migration) after pulling schema changes. | By design |
