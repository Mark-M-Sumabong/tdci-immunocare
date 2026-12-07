# ImmunoCare Dashboard — Module Log

The dashboard is built from the mockup one module at a time. Each module is reviewed and approved before the next one starts.

| # | Module | Contents | Status | Document |
|---|---|---|---|---|
| 1 | App shell | Top bar, sidebar menu, page layout, dashboard grid with placeholders | Built, awaiting review | [module-01-app-shell.md](module-01-app-shell.md) |
| 2 | KPI summary cards | The 7 summary cards across the top of the dashboard | Built, awaiting review | [module-02-kpi-cards.md](module-02-kpi-cards.md) |
| 3 | Readiness, pipeline, insights | Crew Medical Readiness donut, Medical Request Pipeline, ImmunoCare AI Insights | Built, awaiting review | [module-03-readiness-pipeline-insights.md](module-03-readiness-pipeline-insights.md) |
| 4 | Appointments, cases, compliance | Upcoming Appointments, Active Medical Cases table, PEME & Certificate Compliance | Built, awaiting review | [module-04-appointments-cases-compliance.md](module-04-appointments-cases-compliance.md) |
| 5 | Trend, TAT, request types | Medical Readiness Trend, Turnaround Time (TAT), Top Medical Request Types | Built, awaiting review | [module-05-trend-tat-request-types.md](module-05-trend-tat-request-types.md) |
| 6 | Quick Access | Quick Access shortcut bar; sidebar Quick Access button | Built, awaiting review | [module-06-quick-access.md](module-06-quick-access.md) |
| 7a | Database and dummy data | 7 tables, first migration, demo-data seeder command | Built, awaiting review | [module-07a-database-demo-data.md](module-07a-database-demo-data.md) |
| 7b | Dashboard API | `GET /api/dashboard`: every widget calculated from the tables, with tests | Built, awaiting review | [module-07b-dashboard-api.md](module-07b-dashboard-api.md) |
| 7c | Frontend on live data | Dashboard loads from the API, with loading, error and refresh states | Built, awaiting review | [module-07c-frontend-live-data.md](module-07c-frontend-live-data.md) |
| 8 | Database standards and clients | PascalCase names, integer keys, audit fields, `Clients` with per-client data separation | Built, awaiting review | [module-08-database-standards-clients.md](module-08-database-standards-clients.md) |
| 9 | Cloud-ready foundation | Health probes, OpenTelemetry, security headers, one container image for AWS or Azure | Built, awaiting review | [module-09-cloud-ready-foundation.md](module-09-cloud-ready-foundation.md) |
| 10a | Authentication (backend) | Own OIDC token server, users, secure passwords, lockout, rate limits; every endpoint closed by default | Built, awaiting review | [module-10a-authentication-backend.md](module-10a-authentication-backend.md) |
| 10b | Authentication (frontend) | Sign-in page, automatic token renewal, sign-out, the real user in the top bar | Built, awaiting review | [module-10b-authentication-frontend.md](module-10b-authentication-frontend.md) |
| 11a | Roles and permissions (backend) | Permissions, standard roles per client, a permission on every endpoint, user administration API | Built, awaiting review | [module-11a-roles-permissions-backend.md](module-11a-roles-permissions-backend.md) |
| 11b | Roles and permissions (frontend) | Menu and shortcuts by permission, "no access" page, Users & Roles screen | Built, awaiting review | [module-11b-roles-permissions-frontend.md](module-11b-roles-permissions-frontend.md) |
| 12a | Audit and access logging (backend) | Change history of every record, access log of sign-ins and of who saw which crew data, read-only audit API; logs cannot be changed | Built, awaiting review | [module-12a-audit-access-logging-backend.md](module-12a-audit-access-logging-backend.md) |
| 12b | Audit Log screen | Search the access log and the change history ("who saw crew member X"); names next to ids, people search | Built, awaiting review | [module-12b-audit-screen.md](module-12b-audit-screen.md) |
| 13a | Database foundation | Safe migrations as a deployment step (`--migrate`), separate migration and runtime accounts, readiness waits for migrations, tests against a real PostgreSQL in CI | Built, awaiting review | [module-13a-database-foundation.md](module-13a-database-foundation.md) |
| 13b | CI security and production configuration | Dependency and code scanning, secret scanning, frontend tests, settings checked at startup, production configuration | Planned | — |

## Create Medical Request

Built in eight modules (0–7), each reviewed before the next. The API contract and data model are in [../architecture/medical-request-draft.md](../architecture/medical-request-draft.md); Modules 0–3 (contract, domain, database, API) are documented there.

| # | Module | Contents | Status | Document |
|---|---|---|---|---|
| 0–3 | Contract, domain, database, API | Draft requests, request numbers, lookups, `/api/medical-requests` endpoints, denial logging | Committed | [medical-request-draft.md](../architecture/medical-request-draft.md) |
| 4 | Shared wizard and form components | Stepper, progress, footer; card and pill radio groups, server-side search box, text area with counter | Committed | [medical-request-04-shared-components.md](medical-request-04-shared-components.md) |
| 5 | Wizard skeleton | The Create Request page, five steps (placeholders), shared form, API services and mocks | Committed | [medical-request-05-wizard-skeleton.md](medical-request-05-wizard-skeleton.md) |
| 6 | Step 1 form, Request Summary, AI Assist | Request Details fields and validation, Save as Draft and Next on the real API, stale-version reload, reopening `?draft=`, i18next texts | Committed | [medical-request-06-step1-form.md](medical-request-06-step1-form.md) |
| 7 | Verification and docs | CI checks run locally, end-to-end steps, what was built, open TODOs | Committed | [medical-request-draft.md, sections 8–10](../architecture/medical-request-draft.md#8-what-was-built-modules-16) |

### Step 2: Service & Coverage

Built in seven modules (0–6). The contract, data model and API are in section 11 of [../architecture/medical-request-draft.md](../architecture/medical-request-draft.md).

| # | Module | Contents | Status | Document |
|---|---|---|---|---|
| 0–3 | Contract, domain, database, API | Service types, packages and inclusions, coverage policies, `service-coverage` endpoints | Committed | [medical-request-draft.md, section 11](../architecture/medical-request-draft.md#11-step-2-service--coverage) |
| 4 | Shared components | Multi-select cards, ChecklistGrid | Committed | [medical-request-04-shared-components.md, section 7](medical-request-04-shared-components.md#7-step-2-additions-step-2-module-4) |
| 5 | Service & Coverage screen | Step 2 fields, prefill, package inclusions, Package Recommendation panel, Summary rows, step-aware saving | Committed | [medical-request-step2-05-service-coverage.md](medical-request-step2-05-service-coverage.md) |
| 6 | Verification and docs | CI checks run locally, end to end against the local API, what was built, open TODOs | Done, awaiting review | [medical-request-draft.md, sections 11.11–11.14](../architecture/medical-request-draft.md#1111-what-was-built-step-2-modules-16) |

### Step 3: Clinic & Schedule

Built in seven modules (0–6). The contract, data model and API are in section 12 of [../architecture/medical-request-draft.md](../architecture/medical-request-draft.md).

| # | Module | Contents | Status | Document |
|---|---|---|---|---|
| 0 | Contract | Audit, six decisions, endpoints, validation and warning keys | Accepted | [medical-request-draft.md, section 12](../architecture/medical-request-draft.md#12-step-3-clinic--schedule) |
| 1 | Domain and application | Clinic details, slots, the appointment on the request, validation modes, warnings, availability, lookups, recommendation | Committed | [medical-request-draft.md, section 12](../architecture/medical-request-draft.md#12-step-3-clinic--schedule) |
| 2 | Database | `ClinicSchedule` migration, four clinic tables, appointment columns, PEME turnaround, sample clinics and `--seed-demo-clinics` | Committed | [medical-request-draft.md, section 12.2](../architecture/medical-request-draft.md#122-decision-1-where-clinics-live) |
| 3 | API | Clinic lookups, details, availability and slots, `PUT drafts/{id}/clinic-schedule`, the schedule recommendation, Step 3 in `GET drafts/{id}` | Committed | [medical-request-draft.md, section 12.9](../architecture/medical-request-draft.md#129-endpoints) |
| 4 | Shared frontend components | StatusChecklist (now also in Step 3's schedule panel), FileDropZone, FileList/FileRow, FilePreviewDialog, file size format; Dialog gains a wide size | Built | Section 13.10 |
| 4 | Shared frontend components | `MonthCalendar`, `TimeSlotGrid`, `FilterPopover`, `DetailPanel`, `useMediaQuery`; the Request Summary takes its rows from the wizard config | Committed | [medical-request-draft.md, section 12.11](../architecture/medical-request-draft.md#1211-changes-to-what-earlier-steps-built-need-approval) |
| 5 | Clinic & Schedule screen | Clinic list (search, filters, cards, details), calendar and time slots, Selected Schedule, warnings with acknowledgement, Schedule Optimization panel, Summary rows, Step 3 saving | Committed | [medical-request-draft.md, section 12.11](../architecture/medical-request-draft.md#1211-changes-to-what-earlier-steps-built-need-approval) |
| 6 | Verification | Full test run, developer database update, the browser end to end against the local API, open TODOs | Committed | [medical-request-draft.md, section 12.13](../architecture/medical-request-draft.md#1213-verification-step-3-module-6) |

### Step 4: Review & Attach

Built in seven modules (0–6). The contract, data model and API are in section 13 of [../architecture/medical-request-draft.md](../architecture/medical-request-draft.md).

| # | Module | Contents | Status | Document |
|---|---|---|---|---|
| 0 | Contract | Audit, seven decisions (storage, upload checks, UI, required documents, crew documents, concurrency, retention), endpoints, error keys, readiness rules | Accepted | [medical-request-draft.md, section 13](../architecture/medical-request-draft.md#13-step-4-review--attach) |
| 1 | Domain and application | Attachment, document type and package requirement entities; upload checks (magic bytes, damaged or encrypted files, SHA-256, file name cleaning); attachment, readiness and review services | Committed | Section 13.3, 13.9 |
| 2 | Database and storage | `ReviewAttach` migration (three tables, standard document types for existing clients), start-up sync, attachment store with a row lock, LocalDisk and InMemory storage, masked change history | Committed | Section 13.2, 13.9 |
| 3 | API | Document types, attachments (upload, change, content, delete), required documents, review (remarks) and readiness endpoints; Step 4 fields in the draft view; 413 for over-size uploads; served files audited before streaming; CSP for blob previews | Committed | Section 13.10 |
| 4 | Shared frontend components | `StatusChecklist`, `FileDropZone`, `FileList`/`FileRow`, `FilePreviewDialog`, `formatFileSize`; wide `Dialog`; Step 3's schedule panel uses `StatusChecklist` | Committed | Section 13.10 |
| 5 | Review & Attach screen | Read-only review with Edit links, Attach Documents (browser checks, upload per file, document type, Include in request, preview, remove), required documents, shared Remarks, Submission Readiness panel; `reviewAttach` draft part; reopened drafts open on Step 4 | Committed | Section 13.13 |
| 6 | Verification | Full local CI, idempotent script twice, developer database update (`--migrate`), the browser end to end against the local API (52 + 28 checks), logs without file names, open TODOs | Committed | [medical-request-draft.md, section 13.14](../architecture/medical-request-draft.md#1314-verification-step-4-module-6) |

For how the solution is structured, see [../architecture/application-architecture.md](../architecture/application-architecture.md).
