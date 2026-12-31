# Create Medical Request: Drafts, Step 1 and Step 2 (API Contract)

> For the whole lifecycle at a glance (statuses, permissions, sensitivity, outbox events), start with the [lifecycle overview](medical-request-lifecycle.md). This document holds the detailed decisions and contracts for the wizard.

| | |
|---|---|
| **Status** | Contract accepted with the proposed answers to section 7 (2026-12-05). Modules 1–2 committed in b466eb5, Module 3 (API) in 96501fa, Module 4 in 587f948, Module 5 in c58f25b, Module 6 in ca24fd2. Module 7 in 7952473: Step 1 complete. **Step 2 (Service & Coverage): contract in section 11, accepted with the proposed answers to 11.10 (2026-12-06). Module 1 (domain and application) committed in 307947e. Module 2 (database) committed in 9bb521d. Module 3 (API) committed in 7119df4, Module 4 (shared components) in 6a0853d. Module 5 (the Step 2 screen) in a9cc197. Module 6 (verification, sections 11.11–11.14) in 4e68e56: Step 2 complete. Step 3 (Clinic & Schedule): contract in section 12, accepted 2026-12-06. Module 1 (domain) in 1deb9b8, Module 2 (database) in a1812fa, Module 3 (API) in 13568b3, Module 4 (shared components) in 5e83a75, Module 5 (the Step 3 screen) in d7c5837. Module 6 (verification, sections 12.13–12.14) in 7271dd6: Step 3 complete. Step 4 (Review & Attach): contract in section 13, accepted 2026-12-07; Modules 1–5 in 8e6b4dc, Module 6 in 971e075: Step 4 complete. Step 5 (Submit Request & Confirmation): contract in section 14, accepted 2026-12-07.** Frontend modules are documented in [docs/modules](../modules/README.md#create-medical-request) |
| **Scope** | Step 1 "Request Details" of the 5-step Create Medical Request wizard, saving and reloading a draft, the lookups Step 1 needs, and a static recommendations stub |
| **Out of scope** | Steps 2–5, submitting a request, approvals, attachments, notifications, real AI |
| **Template feature** | User administration (Module 11): `UsersController` → `IUserAdministration` → `UserAdministration`; `frontend/src/api/administration.ts` and `UsersPage.tsx` |

## 1. Decisions taken before this contract

The task was written against Synapse platform conventions. On 2026-12-05 the user chose to map it onto ImmunoCare's own conventions:

| Task says | ImmunoCare does |
|---|---|
| Client database `SynapseClient_{Code}` | One database. Every row has `ClientId`; the client comes only from the signed-in user's token and is applied by the global query filter. It is never taken from the body, route or query |
| Level 3 Feature evaluator, module availability | `[RequirePermission]` with permission codes defined in code. A module's `.view` permission is its availability check (see `Permissions.cs`) |
| Trusted company ownership | The `ClientId` query filter, plus same-client composite foreign keys. Another client's record answers 404 |
| Reviewed scripts in `sqlscripts/` | EF Core migrations. CI publishes the idempotent `migrations.sql` for review, and `--migrate` applies it (Module 13a) |
| Atomic success auditing | The change-history interceptor (Module 12a) writes `AuditLogs` in the same transaction as the change |
| Independent denial auditing | **New (Module 3):** every 403 from `[RequirePermission]` is written to `AccessLogs` as `access.denied`, outside the request's transaction |
| Employees | `CrewMembers` (the contract says `crewMember`, not `employee`) |
| Deployment data | Doesn't exist yet. **New (Module 2):** `Vessels` and `CrewDeployments`, chosen by the user |
| Drafts | **Extend the existing `MedicalRequests` table** (chosen by the user), so a request keeps one record from draft to completion |
| Frontend libraries | Only `i18next` is added (chosen by the user; `react-i18next` was dropped in Module 6 because a plain `t()` is enough while there is one language). The date input, searchable select, form validation and toast are written in-house |

## 2. Data model

### 2.1 `MedicalRequests` (existing table, extended)

The dashboard (Module 7) already reads this table. Its `Type` column (PEME, Fit-to-Work, Periodic, Special Exam, Other) is what the task calls the **purpose**, and its `Stage` column is the request's lifecycle.

| Column | Type | Rule |
|---|---|---|
| `Id` | int | Existing |
| `ClientId` | int | Existing. From the token |
| `RequestNumber` | varchar(20), **new** | `MR-{yyyy}-{nnnnnn}`, unique per client (see 2.4) |
| `Stage` | enum, existing, **gains `Draft`** | API name: `status`. See 2.3 |
| `RequestType` | enum, **new** | `MedicalService`, `FollowUp`, `AdditionalTest`, `Other` |
| `RequestTypeOtherText` | varchar(200), **new** | Required when `RequestType` is `Other`; otherwise stored as null |
| `CrewMemberId` | int, existing | Required; an active crew member of the same client |
| `PurposeId` | int, **new** | Required; an active `MedicalRequestPurposes` row of the same client |
| `Type` | enum, existing | **Derived from the purpose** when saving, so the dashboard's "top request types" keeps working |
| `DeploymentId` | int?, **new** | Optional; a `CrewDeployments` row of the **same crew member** that is `Planned` or `Onboard` |
| `Priority` | enum, **new** | `Standard` (default), `Urgent`, `Critical` |
| `RequestingUnitId` | int, **new** | Required; an active `RequestingUnits` row of the same client |
| `TargetCompletionDate` | date, **new** | Required; not before the client's today (in the client's own time zone, as `ClientCalendar` defines) |
| `Remarks` | varchar(500)?, **new** | Optional |
| `RequestedAt` | timestamptz, existing, **becomes nullable** | Null while a draft; set on submission (a later module). Check: `("Stage" = 'Draft') = ("RequestedAt" IS NULL)` |
| `ClinicId`, `CompletedAt` | existing | Unchanged; null for drafts |
| `CreatedAt/By`, `ModifiedAt/By` | existing | Filled automatically |
| `xmin` | PostgreSQL system column | The concurrency token, exposed as `version` |

**Indexes:**
- unique (`ClientId`, `RequestNumber`);
- (`ClientId`, `Stage`), which already exists;
- **new:** (`ClientId`, `CrewMemberId`) and (`ClientId`, `CreatedBy`, `Stage`), for "my drafts" later.

**Existing rows:** these are fictional demo data only; there is no production data yet. The migration fills them in deterministically:
- the request number from `RequestedAt` (year, then order);
- `RequestType` `MedicalService` and `Priority` `Standard`;
- the purpose matching their `Type`;
- the unit "HR – Manning & Deployment";
- the target date as the request date plus 7 days.

The demo seeder is updated to match.

**Soft delete:** the repository has none (people are deactivated with `IsActive`), and no delete or discard action is in scope. No soft-delete column is added. Since 31 December 2026 a discarded draft is deleted for good (14.25).

**The dashboard** must ignore drafts. Its open-request queries change from `Stage != Completed` to `Stage NOT IN (Draft, Completed)`, and an integration test checks that a draft never moves a dashboard figure.

### 2.2 New tables (all client-owned, with the standard audit fields and same-client foreign keys)

| Table | Columns | Standard rows (English) |
|---|---|---|
| `MedicalRequestPurposes` | `Code` (unique per client), `Name`, `ReportingType` (the `Type` enum), `SortOrder`, `IsActive` | `PEME` PEME (Pre-Employment Medical Examination) → `Peme`; `FIT-TO-WORK` Fit-to-Work Clearance → `FitToWork`; `PERIODIC` Periodic Medical Examination → `Periodic`; `VACCINATION` Vaccination / Immunization → `Other`; `DIAGNOSTIC` Diagnostic Tests → `SpecialExam` (the dashboard's "Special Exam / Diagnostics"); `OTHER` Other Medical Service → `Other` |
| `RequestingUnits` | `Code` (unique per client), `Name`, `SortOrder`, `IsActive` | `HR-MANNING` HR – Manning & Deployment; `CREWING-OPS` Crewing Operations; `MEDICAL` Medical Department; `FLEET-PERSONNEL` Fleet Personnel |
| `Vessels` | `Name`, `ImoNumber` (unique per client, optional), `IsActive` | Demo data only |
| `CrewDeployments` | `CrewMemberId`, `VesselId`, `Position`, `JoiningDate` (date), `Status` (`Planned`, `Onboard`, `Completed`, `Cancelled`) | Demo data only |
| `RequestNumberCounters` | `ClientId`, `Year`, `LastNumber` (≥ 1); unique (`ClientId`, `Year`). Has the usual `Id` and audit fields, which the counter statement sets itself; not in the change history | Created on first use; the migration creates one per client and year for existing requests |

- `MedicalRequestType` (the dashboard categories) is unchanged. The dashboard already has a "Special Exam / Diagnostics" category, so Diagnostic is counted there and Vaccination under Others.
- In code, the request's kind (the "Request Type" cards) is the enum `MedicalRequestKind`, so it can't be confused with `MedicalRequestType`, the dashboard category. Its column and JSON field are still `RequestType`.
- The standard purposes and units are inserted for every existing client by the migration. Clients created later get them from a start-up sync (`IStandardLookupSync`, built in Module 2, called at start-up from Module 3), the same way roles are synced (`ISystemRoleSync`). The sync only adds missing codes and never changes rows a client has edited.
- **Existing requests (migration `MedicalRequestDrafts`).** Every existing request gets `RequestType` = `MedicalService`, `Priority` = `Standard`, the standard purpose matching its `Type`, the HR – Manning & Deployment unit, a target date of its requested date (client time zone) + 7 days, and a request number in order of `RequestedAt` within each client and year. The script is idempotent and was checked against a copy of the demo data (1,909 requests numbered, no duplicates).

### 2.3 Status

| Value | Meaning | Now |
|---|---|---|
| `Draft` | Being prepared; not yet submitted. Not counted anywhere on the dashboard | **Built** |
| `Requested` | Submitted | Existing (demo data); submission comes later |
| `Scheduled`, `InProgress`, `ForReview`, `Completed` | The existing workflow | Existing |
| `Cancelled` | Withdrawn after submission; a discarded draft is deleted instead (14.25) | Built with the request actions |

The task's `Submitted` is the existing `Requested`. Whether approval is a separate status (`Approved`) is decided with the submission workflow.

### 2.4 Request numbers

- **Format:** `MR-{yyyy}-{nnnnnn}`, e.g. `MR-2026-000123`.
- `yyyy` is the year in the client's time zone when the draft is created. `nnnnnn` restarts at 1 each year, and is zero-padded to 6 digits (it keeps counting past 999999).
- **Generation is safe under concurrent requests.** It happens in the same transaction as the insert:
  ```sql
  INSERT INTO "RequestNumberCounters" ("ClientId", "Year", "LastNumber", "CreatedAt") VALUES (@client, @year, 1, now())
  ON CONFLICT ("ClientId", "Year") DO UPDATE
      SET "LastNumber" = "RequestNumberCounters"."LastNumber" + 1, "ModifiedAt" = now()
  RETURNING "LastNumber";
  ```
  - The row lock serialises concurrent creates of one client and year for a few milliseconds only.
  - A failed save rolls the counter back too, so there are no gaps and no duplicates. The unique index is the final guarantee.
- The number is assigned when the draft is created and never changes.

## 3. Permissions

**No new permission codes and no new grants.** The existing codes cover Step 1:

| Endpoint group | Requires |
|---|---|
| Every endpoint below | `medical-requests.view` (module availability), **and** |
| Lookups, recommendations, create, update and get draft | `medical-requests.create` |

- Today Administrator, Medical Officer and Crewing Officer have both permissions. Viewer has neither.
- **Refusals are logged.** Every 403 to a signed-in user, on any endpoint, writes `access.denied` with the route template and the missing permission, e.g. `GET api/users: needs users.manage` (never ids, query values or search text). If that write fails the user still gets 403 and the error goes to the server log: a refusal shows no data, so it doesn't fail closed. 401s aren't logged here; sign-ins have their own events.
- **Who may open a draft:** only its creator (`CreatedBy` = the signed-in user). Other users, including other users of the same client, get 404. Drafts are work in progress. A shared "team drafts" view can come with My Requests and Team Requests.

## 4. Endpoints

**Shared conventions:**
- Base path `/api/medical-requests`. JSON is camelCase, and enums are strings.
- Dates are `yyyy-MM-dd`; instants are ISO 8601 with an offset.
- Errors are RFC 9457 problem details with a `traceId`, as elsewhere.

| Status | When |
|---|---|
| 400 | Validation failed. `ValidationProblemDetails`, with `errors` keyed by the field keys in section 5 |
| 401 | Not signed in |
| 403 | Missing permission. Logged as `access.denied` |
| 404 | Not found, another client's record, or another user's draft. These are indistinguishable on purpose |
| 409 | Stale `version` (section 4.6) |

**Reading personal data is logged**, failing closed as in Module 12a:
- the crew lookup logs `crew.searched`, with the crew members returned as subjects;
- getting a draft logs `medical-request.viewed`, with its crew member as the subject.

Search text is never logged.

### 4.1 `GET /api/medical-requests/lookups/crew?search=&page=1&pageSize=20`

Active crew members of the client, matching the family name, given name or employee number. Matching ignores case, and `%` and `_` are literal (as in the audit people search). Results are ordered by family name, then given name.

- `search`: optional, at most 100 characters. Empty returns the first page of all active crew.
- `page`: ≥ 1, default 1.
- `pageSize`: 1–50, default 20.

```json
{
  "items": [
    { "id": 458, "employeeNumber": "CRW-01458", "familyName": "Santos", "givenName": "Jhiron", "position": "Able Seaman",
      "displayName": "Santos, Jhiron (Crew ID: CRW-01458)" }
  ],
  "page": 1,
  "pageSize": 20,
  "hasMore": true
}
```

ImmunoCare has no middle name. The mockup's "Last, First M." is shown as "Family, Given". `hasMore` avoids a separate count query.

### 4.2 `GET /api/medical-requests/lookups/purposes`

Active purposes, in `sortOrder`.

```json
[ { "id": 1, "code": "PEME", "name": "PEME (Pre-Employment Medical Examination)" } ]
```

### 4.3 `GET /api/medical-requests/lookups/requesting-units`

Active units, in `sortOrder`.

```json
[ { "id": 1, "code": "HR-MANNING", "name": "HR – Manning & Deployment" } ]
```

### 4.4 `GET /api/medical-requests/lookups/deployments?crewMemberId=458`

The crew member's `Planned` and `Onboard` deployments, soonest joining date first.

- `crewMemberId` is required. An unknown crew member, another client's, or an inactive one returns an empty list.

```json
[ { "id": 31, "vesselName": "MV Ocean Star", "position": "Able Seaman", "joiningDate": "2026-03-15", "status": "Planned",
    "label": "MV Ocean Star / Joining – Mar 15, 2026" } ]
```

The label is formatted in the frontend from `vesselName`, `status` and `joiningDate`, so it can be translated. The API's `label` is the English fallback.

### 4.5 `POST /api/medical-requests/drafts`

Creates a draft. Every Step 1 rule (section 5) applies; see open question 1.

**Request:**
```json
{
  "requestType": "MedicalService",
  "requestTypeOtherText": null,
  "crewMemberId": 458,
  "purposeId": 1,
  "deploymentId": 31,
  "priority": "Standard",
  "requestingUnitId": 1,
  "targetCompletionDate": "2026-02-20",
  "remarks": "For PEME and regulatory clearance. Please ensure results are sent to HR upon completion."
}
```

**201 Created** (`Location: /api/medical-requests/drafts/{id}`):
```json
{ "id": 1012, "requestNumber": "MR-2026-000123", "status": "Draft", "version": 884213 }
```

### 4.6 `PUT /api/medical-requests/drafts/{id}`

Replaces every Step 1 field of the draft.

- **Request:** the same body as 4.5, plus a required `"version": 884213`.
- **200 OK:** the same shape as 4.5, with the new `version`.
- **409 Conflict**, when `version` doesn't match:
  ```json
  { "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10", "title": "Draft changed",
    "detail": "This draft was changed since you opened it. Reload it to see the latest version.",
    "status": 409, "code": "stale-version", "traceId": "…" }
  ```
- **404:** not found, or not the caller's draft.
- **409** with `"code": "not-a-draft"`: the request is no longer a draft (once submission exists).

### 4.7 `GET /api/medical-requests/drafts/{id}`

**200 OK:** the stored values plus display labels for the Request Summary panel.

```json
{
  "id": 1012, "requestNumber": "MR-2026-000123", "status": "Draft", "version": 884213,
  "requestType": "MedicalService", "requestTypeOtherText": null,
  "crewMember": { "id": 458, "displayName": "Santos, Jhiron (Crew ID: CRW-01458)" },
  "purpose": { "id": 1, "name": "PEME (Pre-Employment Medical Examination)" },
  "deployment": { "id": 31, "vesselName": "MV Ocean Star", "joiningDate": "2026-03-15", "status": "Planned",
                  "label": "MV Ocean Star / Joining – Mar 15, 2026" },
  "priority": "Standard",
  "requestingUnit": { "id": 1, "name": "HR – Manning & Deployment" },
  "targetCompletionDate": "2026-02-20",
  "remarks": "…",
  "createdAt": "2026-12-05T09:14:00+08:00",
  "modifiedAt": null
}
```

- `deployment` is null when none was chosen.
- A lookup that was deactivated after saving still shows its name.
- A target date that has passed since saving is shown as stored. It fails validation at the next save.

### 4.8 `GET /api/medical-requests/recommendations?crewMemberId=458&purposeId=1`

A **static-rules stub** (`TODO(recommendations)`). The answer depends only on the purpose's code, but the crew member is checked (404 if not visible), so the real version can use it without a contract change.

```json
{
  "basis": "Recommended based on company & flag state requirements",
  "items": [
    { "code": "procedures",  "text": "Required PEME procedures and tests" },
    { "code": "coverage",    "text": "Coverage & entitlement (Company Policy)" },
    { "code": "clinics",     "text": "Suggested accredited clinics (nearest to crew)" },
    { "code": "turnaround",  "text": "Estimated turnaround time: 2–4 working days" }
  ],
  "packageAvailable": false
}
```

- The frontend shows each item's `text`, because it carries specifics (such as the turnaround days) that a fixed key can't. The `code` is kept for when other languages need their own text.
- `items` is empty when there are no rules for the purpose, which is the panel's empty state.
- `packageAvailable: false` disables "View Recommended Package" until Step 2 exists.

## 5. Validation (shared by the API and the Step 1 form)

All the keys below are camelCase JSON field names. **Module 3** makes the API's automatic validation use the same names, so the `errors` keys always match the form fields: every automatic 400 renames its keys to the camelCase JSON name (`ValidationErrors` in the API project; MVC's `SystemTextJsonValidationMetadataProvider` doesn't rename errors of record constructor parameters). A value the JSON reader can't convert, such as `"targetCompletionDate": "next friday"`, is reported under its field (`targetCompletionDate`, not `$.targetCompletionDate`) with "This value is not valid."; an unreadable body is reported under `$`. An empty POST or PUT body is answered with every missing field.

| Key | Rule | Message (English) |
|---|---|---|
| `requestType` | Required; one of the four values | Choose a request type. |
| `requestTypeOtherText` | Required, 1–200 characters after trimming, when `requestType` is `Other`; otherwise ignored and stored as null | Describe the request type. / At most 200 characters. |
| `crewMemberId` | Required; an active crew member of the client | Choose a crew member. / This crew member is not available. |
| `purposeId` | Required; an active purpose of the client | Choose a purpose. |
| `deploymentId` | Optional; when set, a `Planned` or `Onboard` deployment of **that** crew member | This assignment does not belong to the selected crew member. |
| `priority` | Required; one of the three values (the form defaults to `Standard`) | Choose a priority. |
| `requestingUnitId` | Required; an active unit of the client | Choose who is requesting. |
| `targetCompletionDate` | Required; a valid date, not before the client's today | Choose a target date. / The target date cannot be in the past. |
| `remarks` | Optional; at most 500 characters | At most 500 characters. |
| `version` | PUT only; required | — |

Text is trimmed, and empty text is stored as null.

## 6. Frontend contract

**Route and menu:**
- The route is `medical-requests/create`, the existing menu key under Medical Requests → Create Request. It requires `medical-requests.create`.
- Reopening a draft: `medical-requests/create?draft={id}`.

**Strings:** i18next keys under `medicalRequests.create.*`, with English seeds.

**Error mapping:**
- 400 `errors[key]` → the field with that key.
- 409 `stale-version` → "Changed elsewhere", offering to reload.
- 404 → "This draft is not available".
- 403 → hide the actions.
- Client-side, the Step 1 form checks the same rules before saving (`requestDetailsSchema.ts`), so the server's 400 is a fallback. See [Module 6](../modules/medical-request-06-step1-form.md).

## 7. Open questions

1. **Partial drafts.** This contract requires every Step 1 field for both Save as Draft and Next, because the task's domain marks them required. If users should be able to save half-filled drafts, Purpose, Requested By and the target date become nullable for drafts, and only Next enforces them.
2. **Draft visibility.** Creator only (proposed), or everyone in the client with `medical-requests.create`?
3. **Purposes vs the dashboard's request types.** Resolved in Module 1: Diagnostic counts as "Special Exam / Diagnostics" and Vaccination as "Others", so the dashboard needs no new categories. Each purpose's `ReportingType` can be changed later without a code change.
4. **Standard purposes and units.** The lists in 2.2 are a proposal for the product owner.
5. **Backfilling demo rows.** The migration fills the new required columns of the existing demo requests (2.1). This is acceptable only because there is no production data yet.
6. **Denial logging (Module 3)** covers every permission-protected endpoint, not just these. A user's repeated 403s, such as a stale menu, each produce a log row.

## 8. What was built (Modules 1–6)

### 8.1 Schema

One EF Core migration, `20261205021332_MedicalRequestDrafts`:
- **`MedicalRequests` extended** as in 2.1: request number, request type and its Other text, purpose, assignment, priority, requesting unit, target date, remarks. `RequestedAt` becomes nullable, `Stage` gains `Draft`, and a check constraint ties the two together. Existing demo rows are filled in by the migration.
- **New tables:** `MedicalRequestPurposes`, `RequestingUnits`, `Vessels`, `CrewDeployments`, `RequestNumberCounters` (2.2). All are client-owned with same-client composite foreign keys, and all except the counters are in the change history.

### 8.2 Endpoints

All under `/api/medical-requests`, and all requiring `medical-requests.view` **and** `medical-requests.create` (section 4):

| Method | Path | Purpose |
|---|---|---|
| GET | `lookups/crew?search=&page=&pageSize=` | Crew search, 20 per page (at most 50); logs `crew.searched` |
| GET | `lookups/purposes` | Active purposes |
| GET | `lookups/requesting-units` | Active requesting units |
| GET | `lookups/deployments?crewMemberId=` | The crew member's Planned and Onboard assignments |
| GET | `recommendations?crewMemberId=&purposeId=` | AI Assist stub (fixed rules per purpose) |
| POST | `drafts` | Create a draft; assigns the request number |
| PUT | `drafts/{id}` | Update a draft; needs the current `version` (409 `stale-version` or `not-a-draft`) |
| GET | `drafts/{id}` | Reopen a draft (creator only); logs `medical-request.viewed` |
| DELETE | `drafts/{id}` | Discard a draft (creator only), for good (14.25) |

### 8.3 Permissions

**No permissions were created or granted.** The existing `medical-requests.view` and `medical-requests.create` cover everything (section 3). New audit events: `access.denied` (every 403 on any endpoint), `crew.searched`, `medical-request.viewed`.

### 8.4 Files

**Backend** (`backend/src/ImmunoCare.*`):
- Domain: `Medical/` (`MedicalRequestKind`, `MedicalRequestPriority`, `MedicalRequestPurpose`, `RequestingUnit`, `RequestNumber`; `MedicalRequest` and `MedicalRequestStage` changed), `Deployments/` (`Vessel`, `CrewDeployment`, `DeploymentStatus`).
- Application: `MedicalRequests/` (draft input, validator, draft service, lookups, recommendations, standard lookups); `Auditing/IAccessLog` gains three events.
- Infrastructure: `MedicalRequests/` (draft store, lookups, request numbers, standard lookup sync), `Persistence/` (`ClientCalendars`, `LikePattern`, `RequestNumberCounter`, deployment configuration, the migration). The dashboard and audit queries ignore drafts and label the new events; the demo seeder fills the new columns.
- Api: `MedicalRequestsController`, `Authorization/DenialLogging`, `Hosting/StandardLookupRegistration`, `Hosting/ValidationErrors`.
- Tests: unit (`MedicalRequests/*`: drafts, validator, service, lookups, request numbers), integration (`MedicalRequestEndpointTests`), real PostgreSQL (`MedicalRequestDraftStoreTests`, client separation).

**Frontend** (`frontend/src/`):
- Shared components: `components/wizard/` (Stepper, WizardProgress, WizardFooter), `components/form/` (card and pill radio groups, AsyncSearchSelect, TextareaWithCounter, SelectField, TextField, field labels and messages), `components/buttons.css`. See [Module 4](../modules/medical-request-04-shared-components.md).
- Feature: `features/medical-requests/` (types, services and mocks, i18n seeds, and the `create/` page with its wizard, Step 1 fields and schema, draft saving and panels). See [Module 5](../modules/medical-request-05-wizard-skeleton.md) and [Module 6](../modules/medical-request-06-step1-form.md).
- `i18n/i18n.ts` (i18next, the only new dependency). `App.tsx` routes `medical-requests/create` and reopens `?draft=` links.

## 9. Verification

### 9.1 Automated (the CI checks, run locally)

From the repository root:

```powershell
dotnet tool restore
dotnet restore ImmunoCare.slnx
dotnet build ImmunoCare.slnx --configuration Release --no-restore
dotnet test ImmunoCare.slnx --configuration Release --no-build --no-restore
$env:ASPNETCORE_ENVIRONMENT = 'Testing'; $env:ConnectionStrings__ImmunoCare = 'Host=localhost;Database=unused'
dotnet ef migrations has-pending-model-changes --project backend/src/ImmunoCare.Infrastructure --startup-project backend/src/ImmunoCare.Api --configuration Release --no-build
```

```powershell
cd frontend
npm.cmd ci          # stop the Vite dev server first: it locks a native file, and npm ci then fails half-way
npm.cmd run lint
npm.cmd run build
```

**Result on 2026-12-06** (commit ca24fd2 plus the Module 7 changes):
- The build is clean. 110 unit and 116 integration tests pass. There are no pending model changes. Frontend lint and build pass.
- The real-PostgreSQL tests (35 after Step 2, Module 2) skip locally unless `IMMUNOCARE_TEST_DATABASE` points at a server where a test login may create databases. CI runs them against a throwaway PostgreSQL 18, and they pass there.
- The container image build (`docker build`) runs only in CI.
- CI is green on every module commit.

### 9.2 Manual end-to-end

Start the API (`dotnet run --project backend/src/ImmunoCare.Api --launch-profile https`) and the frontend (`npm.cmd run dev`). Sign in at `http://localhost:5174` as an Administrator, Medical Officer or Crewing Officer, then:

1. **Open** Medical Requests → Create Request. "Step 1 of 5" shows, and AI Assist asks for a crew member and a purpose.
2. **Click Next on the empty form.** Five fields show errors (Priority defaults to Standard), and focus moves to Request type.
3. **Search crew.** Type part of a name. Results show name, employee number and position, 20 at a time. Choose one: the assignment list fills with their Planned and Onboard assignments.
4. **Fill the form:** purpose, requested by, a target date (past dates are refused) and remarks (with a counter). AI Assist shows recommendations for the purpose, and the summary fills in.
5. **Save as Draft.** The status line shows "Draft MR-2026-… saved at …", the address gains `?draft=<id>`, and the summary shows the number and Draft. In pgAdmin the row has `Stage` = `Draft` and `RequestedAt` null. The dashboard's figures don't change.
6. **Reload the draft.** Reload the page: the same draft opens with the same values.
7. **Conflict.** Open the same link in a second tab and save there, then save in the first tab. The stale-version banner appears, and Reload shows the second tab's values.
8. **Next.** Step 2 opens (a placeholder). Back returns to Step 1 with the values intact.
9. **Leave.** Change a field and click Cancel: "Leave without saving?" appears.
10. **Permissions.** As a Viewer, the menu item is missing. Calling an endpoint directly answers 403 and writes `access.denied`, which shows on the Audit page.

### 9.3 API end-to-end result (2026-12-06)

The flow behind steps 1–8 was run against the local API as an Administrator. The script used an access token from a real sign-in; the password was typed by the user in a separate window.

**26 of 26 checks passed:**
- **Lookups:** purposes (6), requesting units (4), recommendations (4 items, package not yet available).
- **Crew search:** paging, search by part of a name, search text over 100 characters and page size over 50 refused.
- **Validation:** an empty draft gets the six field errors by camelCase key. A past date, Other without a description, remarks over 500 characters and an unreadable date are each refused on their field.
- **Save:** request number `MR-2026-001910`/`001911`, status Draft. The dashboard's figures don't change (only `generatedAt` differs between reads).
- **Reopen:** the same values and version, and the `?draft=` link serves the app.
- **Update and conflicts:** an update with the current version passes. The old version is refused with 409 `stale-version` and changes nothing. An update without a version is refused.
- **Not found and audit:** an unknown draft gets 404. `crew.searched` and `medical-request.viewed` are logged.

**Not covered by this run:**
- **Assignments:** the developer database was seeded before Module 2, so it has no vessels or assignments (the seeder fills only an empty database). The assignment rules are covered by the integration and database tests.
- **The screen itself:** focus, banners and layout still need a look in the browser.

The run's two drafts (remark "E2E test draft") were deleted from the developer database afterwards (2026-12-06).

## 10. Open TODOs

- **TODO(recommendations):** AI Assist answers with fixed rules per purpose (`MedicalRequestRecommendations`). Real recommendations and the recommended package come later. The TODO is marked in the controller, the application service and the frontend service.
- **Steps 2–5** (Service & Coverage, Clinic & Schedule, Review & Attach, Submit) are placeholders. Submitting (Draft → Requested, setting `RequestedAt`) is not built.
- **Not guarded:** leaving through the sidebar menu with unsaved changes. Cancel and closing the tab are guarded.
- **Reopened drafts with inactive references:** an assignment that is no longer Planned or Onboard, or a deactivated purpose or unit, keeps its stored value. Its name doesn't show, and saving again is refused with a field error.
- **Partial drafts** are not supported (7.1). Drafts are visible only to their creator (7.2).
- **Discarding a draft:** since 31 December 2026 (14.25). It deletes the draft instead of marking it `Cancelled`. My Requests lists the drafts.
- **Other languages:** only English seeds exist, and AI Assist shows the API's English text.
- **Developer databases seeded before Module 2** have no vessels or assignments, so the assignment list is always empty there. Reseed (drop and recreate the database, then `--seed-demo-data`) to get demo assignments.

## 11. Step 2: Service & Coverage

Step 2 adds the medical services, the package and the coverage to a draft. This section is Module 0 of the Step 2 task. **Accepted on 2026-12-06 with the proposed answers to 11.10.**

### 11.1 What exists today

| Needed for | Existing data | Finding |
|---|---|---|
| Service types | None. The closest are the six **purposes** (2.2) and the dashboard's `MedicalRequestType` enum | New table. Its standard rows use **the same codes as the purposes**, so a purpose can preselect its service without a mapping table |
| Packages and inclusions | None | New tables |
| Coverage / entitlement policy | None. `CrewMembers` has no employment type, contract or rank category (only a free-text `Position`), and `Clients` has no policy settings | **No policy data exists.** A minimal model is proposed in 11.3; its values are a business decision (11.10) |
| Recommendations | `RecommendationRules` (4.8): fixed rules per purpose code, `packageAvailable: false` | The package recommendation is a second stub beside it |

The Step 1 conventions apply unchanged (section 1): one database with `ClientId` from the token instead of `SynapseClient_{Code}`, `[RequirePermission]` instead of the Level 3 evaluator, the change-history interceptor for success auditing, `access.denied` for denials, and EF Core migrations with the idempotent script CI publishes for review. **Names follow Step 1:** the task's `employeeId` is `crewMemberId` and `deploymentAssignmentId` is `deploymentId`.

### 11.2 Assumptions from the task

| Assumption | Proposal |
|---|---|
| Partially Covered reveals "Company share %" (1–99), crew share = the remainder | Confirmed as proposed; stored as `CompanySharePercent`, shown as "Company 70% · Crew 30%" |
| Request Summary gains Services, Package and Coverage rows | Yes: three rows, shown as "—" until chosen |
| Purpose → preselected services | The service type with **the same code** as the purpose (PEME → PEME, … OTHER → Other Medical). Applied only while the draft has no services yet, so a returning user's choice is never overwritten |

### 11.3 Data model

All new tables are client-owned, with the standard audit fields and same-client composite foreign keys, and are in the change history.

| Table | Columns | Standard rows (English) |
|---|---|---|
| `MedicalServiceTypes` | `Code` (unique per client), `Name`, `Description`, `RequiresOtherText`, `SortOrder`, `IsActive` | Name and description, as on the cards: `PEME` PEME / Pre-Employment Medical Examination; `FIT-TO-WORK` Fit to Work / Return to Work / Fitness Check; `PERIODIC` Periodic Medical / Annual / Regular; `VACCINATION` Vaccination / Immunization; `DIAGNOSTIC` Diagnostic Tests / X-ray, ECG, Lab, etc.; `OTHER` Other Medical / Specify, with `RequiresOtherText` |
| `MedicalPackages` | `Code` (unique per client), `Name`, `Description`, `PurposeId` (null = any purpose), `SortOrder`, `IsActive` | `PEME-SEAFARER-STD` Standard PEME Package – Seafarer (STCW / Flag State Compliant), purpose PEME |
| `MedicalPackageServiceTypes` | `PackageId`, `ServiceTypeId`; unique pair | PEME package → PEME |
| `MedicalPackageInclusions` | `PackageId`, `Name` (200), `IsConditional` ("if required"), `SortOrder` | Medical History & Physical Exam; Laboratory Tests (CBC, Urinalysis, etc.); Chest X-ray; ECG; Vision & Hearing Test; Drug & Alcohol Test (conditional); Seafarer Medical Certificate (STCW / Flag State); Digital Results to ImmunoCare |
| `MedicalRequestServices` | `MedicalRequestId`, `ServiceTypeId`, `OtherText` (200, only for a type with `RequiresOtherText`); unique pair | — |
| `CoveragePolicies` (**proposed minimal model**) | `PurposeId` (null = the client's default), `CoverageType`, `CompanySharePercent` (only for PartiallyCovered), `IsActive`; at most one active row per client and purpose | See 11.10, question 1 |

The standard service types and the PEME package are added for every client by the migration and by the start-up sync, exactly like purposes and units (2.2): the sync only adds missing codes and never changes a client's edited rows.

**`MedicalRequests` gains:**

| Column | Type | Rule |
|---|---|---|
| `PackageId` | int? | A package of the same client |
| `CoverageType` | enum? (`CompanyCovered`, `PartiallyCovered`, `SelfPay`) | Null until chosen |
| `CompanySharePercent` | integer? | 1–99 (check constraint); stored only with `PartiallyCovered`, otherwise null |
| `CoverageOverriddenFromPolicy` | bool, default false | **Set by the server**, never taken from the body: true when a policy default exists and the chosen coverage (or share) differs from it |

**Policy lookup** (`coverage-default`): the active policy for the purpose, else the client's default row, else none (no preselection, no hint). The crew member is checked (404 if not visible) but not used yet, since no crew attributes exist to base a policy on. `TODO(coverage-policy)`: per-crew rules (contract type, rank) when that data exists.

### 11.4 Rules: draft mode and advance mode

| Rule | Draft (Save as Draft) | Advance (Next) |
|---|---|---|
| Each service type exists, is active, belongs to the client (a duplicate id counts once) | ✓ | ✓ |
| Other text at most 200 characters; ignored and stored as null unless Other is selected | ✓ | ✓ |
| Package exists and belongs to the client | ✓ | ✓ |
| Company share 1–99 when given; ignored unless PartiallyCovered | ✓ | ✓ |
| At least one service | — | ✓ |
| Other selected → its text is required | — | ✓ |
| Package is required (see 11.10, question 2) and valid for the services and the purpose | — | ✓ |
| Coverage is required; PartiallyCovered requires the share | — | ✓ |

**Package validity (proposed):** a package is valid when it is active, its `PurposeId` is null or the draft's purpose, and **all of its service types are among the selected services**. The package list (`lookups/packages`) offers exactly the valid packages.

A Step 1 change of purpose doesn't touch Step 2's values. If the package is no longer valid, Step 2 shows the clearing notice and Next refuses it.

### 11.5 Endpoints

Same base path, conventions and permissions as section 4 (`medical-requests.view` **and** `medical-requests.create`).

**`GET lookups/service-types`**
```json
[ { "id": 1, "code": "PEME", "name": "PEME", "description": "Pre-Employment Medical Examination", "requiresOtherText": false },
  { "id": 6, "code": "OTHER", "name": "Other Medical", "description": "Specify", "requiresOtherText": true } ]
```

**`GET lookups/packages?serviceTypeIds=1,4&purposeId=1`**: the valid packages for that selection (11.4), by sort order. `serviceTypeIds` is comma-separated (empty gives an empty list); a part that isn't a positive whole number is a 400 under `serviceTypeIds`, and a missing `purposeId` a 400 under `purposeId`.
```json
[ { "id": 3, "code": "PEME-SEAFARER-STD", "name": "Standard PEME Package – Seafarer (STCW / Flag State Compliant)", "serviceTypeIds": [1] } ]
```

**`GET lookups/packages/{id}`**: one package with its inclusions; 404 if not visible.
```json
{ "id": 3, "code": "PEME-SEAFARER-STD", "name": "Standard PEME Package – Seafarer (STCW / Flag State Compliant)",
  "description": null, "purposeId": 1, "serviceTypeIds": [1],
  "inclusions": [ { "name": "Medical History & Physical Exam", "conditional": false },
                  { "name": "Drug & Alcohol Test", "conditional": true } ] }
```

**`GET coverage-default?crewMemberId=458&purposeId=1`**: 404 if the crew member or purpose isn't visible.
```json
{ "coverageType": "CompanyCovered", "companySharePercent": null, "source": "purpose" }
```
`source` is `purpose` or `client`. When no policy applies: `{ "coverageType": null, "companySharePercent": null, "source": null }`.

**`PUT drafts/{id}/service-coverage`**: replaces Step 2's values.
```json
{ "version": 884213, "mode": "advance",
  "serviceTypeIds": [1], "otherServiceText": null,
  "packageId": 3, "coverageType": "PartiallyCovered", "companySharePercent": 70 }
```
- `mode`: `draft` or `advance` (11.4).
- **200 OK:** `{ "id", "requestNumber", "status", "version" }` as in 4.6.
- **400**, **404**, **409** `stale-version` / `not-a-draft`: as in 4.6.

**`GET drafts/{id}`** (4.7) gains:
```json
"services": [ { "serviceTypeId": 1, "code": "PEME", "name": "PEME" } ],
"otherServiceText": null,
"package": { "id": 3, "name": "Standard PEME Package – Seafarer (STCW / Flag State Compliant)" },
"coverageType": "PartiallyCovered", "companySharePercent": 70, "coverageOverriddenFromPolicy": true,
"serviceCoverageComplete": true
```
`serviceCoverageComplete` says whether Step 2 passes the advance rules, so a reopened draft can mark Step 2 as done in the stepper. Deactivated lookups still show their names.

**`GET recommendations/package?crewMemberId=458&purposeId=1&deploymentId=31`**: a static-rules stub, `TODO(recommendations)`. `deploymentId` is optional and checked (404 if it isn't the crew member's).
```json
{ "package": { "id": 3, "name": "Standard PEME Package – Seafarer (STCW / Flag State Compliant)" },
  "serviceTypeIds": [1],
  "explanation": "This package meets STCW and common flag state requirements for your deployment type.",
  "highlights": [ { "code": "compliant", "text": "Complete and compliant for seafarer onboarding" },
                  { "code": "turnaround", "text": "Typical turnaround: 2–4 working days" },
                  { "code": "coverage", "text": "Covers required exams, tests and certification" } ] }
```
`package` is null (and the lists empty) when no rule applies: the panel's empty state. Rule for now: purpose PEME → the standard PEME package.

### 11.6 Validation keys

| Key | Messages (English) |
|---|---|
| `serviceTypeIds` | Choose at least one medical service. / A selected service is not available. |
| `otherServiceText` | Describe the other medical service. / At most 200 characters. |
| `packageId` | Choose a procedure or package. / This package does not match the selected services. / This package is not available. |
| `coverageType` | Choose the coverage. |
| `companySharePercent` | Enter the company share. / The company share must be between 1 and 99%. |
| `mode`, `version` | Required (no field on screen) |

### 11.7 Permissions and audit

- **No new permissions and no new grants.** Step 2 uses `medical-requests.view` and `medical-requests.create`, like Step 1.
- **Success audit:** the change-history interceptor writes every changed column of `MedicalRequests` and every added or removed `MedicalRequestServices` row in the same transaction. A coverage change away from the policy default appears there as `CoverageType` and `CoverageOverriddenFromPolicy` changes (see 11.10, question 4).
- **Denials:** `access.denied`, as for every endpoint (section 3).

### 11.8 Endpoint naming

The step gets its own action, **`UpdateServiceCoverage`** (`PUT drafts/{id}/service-coverage`), instead of widening `UpdateDraft`. `PUT drafts/{id}` replaces every Step 1 field, so adding Step 2 to it would make each step resend the other's values, and its two validation modes don't apply to Step 1.

### 11.9 Changes to what Step 1 built (need approval)

1. **`GET drafts/{id}`** gains the Step 2 fields (additive; Step 1 clients ignore them).
2. **Frontend form:** the shared form gains Step 2's values, and `useDraftSaving.save()` becomes step-aware: it calls the endpoint of the current step, in `draft` mode for Save as Draft and `advance` mode for Next.
3. **`wizardConfig.ts`** gains a `railPanel` per step, so Step 2 shows Package Recommendation instead of AI Assist.
4. **`SelectableCardGroup`** gains a multi-select mode (Module 4); Step 1's single-select use is unchanged.
5. **Reopening a draft** marks Step 2 as reached when `serviceCoverageComplete` is true.
6. **AI Assist (Step 1)** keeps `packageAvailable: false`; its "View Recommended Package" button stays disabled. The package is recommended on Step 2.

### 11.10 Decisions (accepted as proposed, 2026-12-06)

1. **Coverage policy values.** Without data there is nothing to preselect. Proposal: the `CoveragePolicies` table above, with demo rows **in the demo seeder only** (fictional client): client default Company Covered. Real clients get no rows until someone decides their policy (an admin UI is out of scope), so they see no preselection and no hint.
2. **Services without a package.** Only the PEME package is seeded, so Fit to Work, Vaccination and the others have none. Proposal: in advance mode the package is required **only when at least one valid package exists** for the selection; otherwise the step shows "No package for these services" and Next is allowed.
3. **The certification inclusion's name.** The mockup's text isn't readable; proposed "Seafarer Medical Certificate (STCW / Flag State)".
4. **Audit of a policy override.** Proposal: the change history (11.7) is the audit; no separate event. Alternative: also write a dedicated `medical-request.coverage-overridden` event.
5. **`AGENTS.md`** doesn't exist in this repository; these modules follow the docs and the Step 1 conventions.

### 11.11 What was built (Step 2, Modules 1–6)

**Schema.** One EF Core migration, `20261205183320_MedicalRequestServiceCoverage`:
- **New tables** (11.3): `MedicalServiceTypes`, `MedicalPackages`, `MedicalPackageServiceTypes`, `MedicalPackageInclusions`, `MedicalRequestServices`, `CoveragePolicies`. All are client-owned, with same-client composite foreign keys, and in the change history.
- **`MedicalRequests` gains** `PackageId`, `CoverageType`, `CompanySharePercent` (check constraint 1–99, only with `PartiallyCovered`) and `CoverageOverriddenFromPolicy` (default false).
- **Standard rows:** the migration adds the six service types and the PEME package with its inclusions to every existing client (idempotent SQL); the start-up sync adds them to new clients and never changes edited rows. `CoveragePolicies` gets a row only from the demo seeder (client default Company Covered, 11.10 question 1).

**Endpoints** (under `/api/medical-requests`, all requiring `medical-requests.view` **and** `medical-requests.create`):

| Method | Path | Purpose |
|---|---|---|
| GET | `lookups/service-types` | Active service types (the cards) |
| GET | `lookups/packages?serviceTypeIds=&purposeId=` | Packages valid for the selection and purpose (11.4) |
| GET | `lookups/packages/{id}` | One package with its inclusions |
| GET | `coverage-default?crewMemberId=&purposeId=` | The policy's coverage (all null without a policy) |
| GET | `recommendations/package?crewMemberId=&purposeId=&deploymentId=` | Package Recommendation stub, `TODO(recommendations)` |
| PUT | `drafts/{id}/service-coverage` | Save Step 2 in `draft` or `advance` mode (needs the current `version`) |
| GET | `drafts/{id}` | Unchanged route; now also returns Step 2 (11.5) |

**Permissions.** No new permissions, grants or audit events. Success is audited by the change history (11.7); a 403 writes `access.denied`.

**Files.**
- Backend:
  - Domain `Medical/`: `CoverageType`, `CoveragePolicy`, `MedicalServiceType`, `MedicalPackage`, `MedicalRequestService`; `MedicalRequest` changed.
  - Application `MedicalRequests/`: `ServiceCoverage`, `ServiceCoverageInput`, `ServiceCoverageValidator`, `ServiceCoverageLookups`, `PackageRecommendations`, `StandardServiceCoverage`; `MedicalRequestDrafts` changed.
  - Infrastructure: `MedicalRequests/` (`ServiceCoverageStore`, `ServiceCoverageLookups`, `StandardServiceCoverageSync`), `Persistence/Configurations/ServiceCoverageConfiguration`, the migration, and changes to the DbContext, DI and demo seeder.
  - Api: `MedicalRequestsController` and `StandardLookupRegistration` changed.
  - Tests: unit `ServiceCoverageDomainTests`, `ServiceCoverageServiceTests`, `ServiceCoverageValidatorTests`; integration `ServiceCoverageEndpointTests`; real PostgreSQL `ServiceCoverageTests`.
- Frontend:
  - Shared components: `ChoiceGroupBase`, multi-select `SelectableCardGroup`, `ChecklistGrid` ([Module 4](../modules/medical-request-04-shared-components.md#7-step-2-additions-step-2-module-4)).
  - Step 2 screen: `create/steps/ServiceCoverageStep/`, `PackageRecommendationPanel`, `useServiceCoverageData`, plus changes to the wizard, form model, draft saving, services and i18n ([Step 2 Module 5](../modules/medical-request-step2-05-service-coverage.md)).

### 11.12 Verification

**Automated:** the commands in 9.1. Add the real-PostgreSQL tests by pointing them at a throwaway server where the login may create databases:

```powershell
$env:IMMUNOCARE_TEST_DATABASE = 'Host=localhost;Port=5439;Database=postgres;Username=postgres'
$env:IMMUNOCARE_REQUIRE_DATABASE_TESTS = 'true'
dotnet test ImmunoCare.slnx --configuration Release --no-build --no-restore
```

**Result on 2026-12-06** (commit a9cc197):
- The Release build has one warning, ASP0000 in `Program.cs`, which predates Step 2 (Module 13a).
- Tests: 167 unit, 144 integration and 35 real-PostgreSQL tests pass (the last on a throwaway PostgreSQL 18 server).
- No pending model changes. The idempotent migration script generates.
- Frontend `npm ci`, lint and build pass.

**Updating a developer database:** `dotnet run --project backend/src/ImmunoCare.Api -- --migrate` (Development uses the user-secrets connection). Databases seeded before Step 2 get the service types and the PEME package from the migration, but **no coverage policy**, so Step 2 preselects no coverage there and shows no policy hint.

**Manual end to end.** Start the API and the frontend as in 9.2, sign in as an Administrator, Medical Officer or Crewing Officer, then:

1. **Prefill.** On Step 1 choose purpose PEME and click **Next: Service & Coverage**. Step 2 opens with PEME checked, and the address gains `?draft=<id>` (Step 1 was saved). With a policy, its coverage is chosen and "Based on company policy" shows.
2. **Package.** Next without a package says "Choose a procedure or package." Choose the Standard PEME Package: its 8 inclusions show in three columns, Drug & Alcohol Test marked "If required".
3. **Recommendation.** Uncheck PEME: the package is cleared with a notice. **Apply recommendation** checks PEME and selects the package again, keeping other services.
4. **Policy override.** With a policy (the demo database), choose another coverage: "Changed from policy default (…)" shows. After saving, `GET drafts/{id}` has `coverageOverriddenFromPolicy: true`, and Audit → Changes shows `CoverageType` and `CoverageOverriddenFromPolicy` on the request.
5. **Share rule.** Partially Covered: Next asks for the share; 0 or 100 is refused even by Save as Draft; 70 shows "Company 70% · Crew 30%".
6. **Other.** Check Other Medical: Next asks for its description (at most 200 characters).
7. **Save and reload.** Save as Draft, then reload the page. Click Service & Coverage in the stepper: every Step 2 value is back.
8. **Step 3.** Next opens the Clinic & Schedule placeholder, with Steps 1 and 2 completed.
9. **Permissions.** As a Viewer, `PUT drafts/{id}/service-coverage` answers 403 and writes `access.denied`.

**Result on 2026-12-06** against the local API and developer database, as an Administrator, in a visible Edge window (the user signed in; the script used the app's own token in memory). **42 of 43 checks passed:**
- **Lookups:** 6 service types, every purpose with a service type of the same code; the PEME package for PEME, none for Vaccination alone; 8 inclusions; malformed `serviceTypeIds` refused; the package recommendation.
- **Screen:** steps 1–3 and 5–8 above, with no console errors.
- **Saved values:** `GET drafts/{id}` returned PEME, the package, Partially Covered 70% and `serviceCoverageComplete: true`.
- **Change history:** `CoverageType` (Partially Covered, then Self-Pay), `CompanySharePercent` 70 and the `MedicalRequestServices` row were recorded on the draft.
- **API rules on a second draft:** advance-mode required fields; a package that doesn't match; Vaccination accepted without a package (none exists); share 100 and Other text over 200 refused; an empty draft-mode save.
- **The one failure was the test's:** its stale-version request also had invalid fields, so the API answered 400 for the fields before comparing versions (as on Step 1). The stale version with a valid body is covered by the endpoint and real-PostgreSQL tests.
- **Not covered by this run:** step 4 with a policy, and step 9. The developer database has no `CoveragePolicies` row (seeded before Step 2), so no hint or note appeared and `coverageOverriddenFromPolicy` stayed false, as it should. The flag with a policy is covered by the real-PostgreSQL tests, and the 403 by the endpoint tests.

The run's two drafts (remark "E2E test draft (Step 2)", ids 1913 and 1914) were deleted from the developer database afterwards (2026-12-06).

### 11.13 Open TODOs (Step 2)

- **TODO(recommendations):** the Package Recommendation is a fixed rule (PEME → the standard PEME package). The crew member and deployment are already in the API.
- **TODO(coverage-policy):** policies exist per client and purpose only. Rules per crew member (contract type, rank) need data that doesn't exist yet. There is no admin screen for policies: real clients have none until someone decides them.
- **Only one package** (PEME) is seeded; other services continue without one (11.10, question 2).
- **Deactivated service types or packages** saved in a draft aren't offered on the screen; the draft still shows them, and Next refuses them.
- **A reopened draft's stale package** is cleared, with the notice, as soon as the package list loads, even while Step 1 is shown.
- **The share box** has no numeric keyboard on phones (`inputMode` on the shared `TextField`).
- **Steps 3–5** remain placeholders; submitting is not built (section 10).

### 11.14 Points to review

- **Not in 11.9:** Next names the next step on every step, and a changed value now clears its error when the value and error keys differ (kept on 2026-12-06).
- **Validation before the version:** a stale request with invalid fields gets 400, not 409, on both steps. The user fixes the fields, then sees the conflict on the next save.
- **No separate override event:** the change history is the audit of a policy override (11.10, question 4).

## 12. Step 3: Clinic & Schedule

Step 3 adds the clinic and the appointment (date and start time) to a draft. This section is Module 0 of the Step 3 task: the audit, the decisions and the contract. **Accepted on 2026-12-06 with all six proposed decisions (12.12).**

The Step 1 conventions apply unchanged (section 1): one database with `ClientId` from the token instead of `SynapseClient_{Code}` and SynapsePlatform, and `[RequirePermission]` instead of the Level 3 evaluator and module availability check. Ownership comes from the `ClientId` query filter and same-client foreign keys. Success is audited by the change-history interceptor and denials by `access.denied`. Schema changes are EF Core migrations, with the idempotent script CI publishes for review. `AGENTS.md` still doesn't exist.

### 12.1 What exists today

| Needed for | Existing data | Finding |
|---|---|---|
| Clinics | `Clinics`: `ClientId`, `Name` (unique per client), `City`. **Client-owned**; documented as "a clinic the client has accredited". The demo seeder adds 8 fictional clinics | Extend this table; don't add a second one |
| The request's clinic | `MedicalRequests.ClinicId` (nullable, same-client foreign key). Demo requests past Requested already have one | Reuse it as Step 3's clinic |
| Bookings | `Appointments` (`ClinicId`, `CrewMemberId`, `Type`, `ScheduledAt` in UTC). **Not linked to requests**. Demo data only; since 31 December 2026 nothing reads it, and the dashboard's "appointments today" reads the requests' confirmed bookings | Not used for capacity (12.3) |
| Time | `Clients.TimeZoneId` (IANA, e.g. `Asia/Manila`) and `ClientCalendar` decide the client's "today". Dates without time are `DateOnly` (`TargetCompletionDate`, `JoiningDate`) | Follow this (12.5) |
| Operating hours, slots, closures, services offered, accreditations, contact details | None | New (12.2) |
| Ratings, review counts, completion rate, photos and logos | None. No reviews and no file storage exist | Hidden (12.6) |
| Turnaround | Only as text: AI Assist's fixed rules ("2–4 working days" for PEME) and the package recommendation's highlight | New package column (12.7) |
| Permissions | `clinics.view` and `clinics.manage` exist for the future Clinic Management module | Not used by Step 3 (12.9) |

### 12.2 Decision 1: where clinics live

**Recommendation: keep clinics client-owned and extend the existing `Clinics` table.** There is no SynapsePlatform database or global catalog in ImmunoCare. Even permissions are constants in code, not a published catalog. A global clinic catalog with client copies would be a new architecture: a second database or a publication job, for one screen. With client-owned rows, the accreditation is simply the client's own record of the clinic, so "accredited for this company" is a column, not a link table. A shared catalog can come later, if clinics are ever shared between clients, by adding a `CatalogClinicId`.

**Data model (all client-owned, same-client composite foreign keys, in the change history):**

| Table | Columns | Notes |
|---|---|---|
| `Clinics` (extended) | + `Address` (300), `Phone` (50), `Email` (254), `TimeZoneId` (IANA, default the client's), `SlotLengthMinutes` (default 30; 10–240), `CapacityPerSlot` (default 4; 1–100), `IsAccredited` (bool), `IsActive` (bool) | Existing rows are migrated as accredited and active (they are, by definition), with the client's time zone. They have no services or hours yet, so Step 3 doesn't offer them (12.4) |
| `ClinicAccreditations` | `ClinicId`, `Code` (40, e.g. `DOH`, `MARINA`; upper-case letters, digits and hyphens), `Name` (100); unique (`ClinicId`, `Code`) | The tags on the card and the accreditation filter |
| `ClinicServiceTypes` | `ClinicId`, `ServiceTypeId` (Step 2's `MedicalServiceTypes`); unique pair | What the clinic can deliver |
| `ClinicOperatingHours` | `ClinicId`, `DayOfWeek` (stored as its name, e.g. `Monday`, like every enum), `OpensAt`, `ClosesAt` (local times, `OpensAt < ClosesAt`); unique (`ClinicId`, `DayOfWeek`, `OpensAt`) | **Several rows per day allowed**, so a lunch break is two intervals. Overlaps are refused by the application (`ClinicSlots.AreValid`); a database exclusion constraint would need the `btree_gist` extension |
| `ClinicClosures` | `ClinicId`, `Date`, `Reason` (100, optional); unique (`ClinicId`, `Date`) | Holidays and other closed days |

The spec's `CompanyClinicAccreditations` is not needed, because the clinic row is already the company's own (the flags are on it). `ClinicSlotSettings` becomes two columns on `Clinics`, because there is exactly one setting per clinic.

**"Can deliver the selection":** the clinic offers **every** service type selected in Step 2. A valid package's service types are always among the selected ones (11.4), so the package is covered too. No separate `ClinicPackages` table is needed.

**`MedicalRequests` gains:**

| Column | Type | Rule |
|---|---|---|
| `ClinicId` | (exists) | A clinic of the same client |
| `AppointmentDate` | date? | Clinic-local calendar date |
| `AppointmentStartTime` | time? | Clinic-local start time; together with the date, or both null |
| `AppointmentTimeZoneId` | text? | **Copied from the clinic when the schedule is saved**, so the stored time stays unambiguous even if the clinic's zone is changed later |
| `ScheduleWarningsAcknowledged` | bool, default false | Taken from the body on every save (each save replaces all of Step 3), and stored as true only while the saved schedule has warnings. The screen clears its checkbox whenever the clinic, date or time changes |

`MedicalPackages` gains `TypicalTurnaroundWorkingDays` (int?, 1–30). The PEME package gets 4 (12.7).

**Indexes:** (`ClientId`, `ClinicId`, `AppointmentDate`) on `MedicalRequests`, to count bookings (it replaces the foreign key's index on (`ClientId`, `ClinicId`), which it starts with); (`ClientId`, `IsActive`, `IsAccredited`) on `Clinics`.

**Database checks (Module 2):** slot length 10–240 and capacity 1–100; a clinic always has a time zone (no default, not empty); the package turnaround 1–30; on `MedicalRequests`, `CK_MedicalRequests_Appointment` keeps the appointment whole (date and time together, with the zone and a clinic; an acknowledgement only with an appointment). Every new table refers to the clinic and the service type with `ClientId`, so a link to another client's row is refused. The existing (`ClientId`, `Name`) index serves the name search. Clinic lists per client are small (tens), so `ILIKE` needs no trigram index.

### 12.3 Decision 2: the availability model

- **Slots** are generated per day from the clinic's intervals for that weekday. Starting at each `OpensAt`, there is one slot every `SlotLengthMinutes`, as long as the slot ends by `ClosesAt`. Example: 08:00–12:00 and 13:00–17:00 with 30 minutes gives 08:00 … 11:30 and 13:00 … 16:30.
- **Closed day:** no intervals that weekday, or a `ClinicClosures` row.
- **Bookings** are the requests of the client with the same clinic, date and start time whose `Stage` is **not Draft**. Drafts are preferences and hold nothing (12.4). The request being edited never counts against itself. `Appointments` isn't counted: it isn't linked to requests, and counting both would double-count once Step 5 books.
- **Slot status:** `available` (bookings < capacity), `full` (bookings ≥ capacity), `past` (today in the clinic's zone and the start time has passed).
- **Day status** (monthly view): `closed`; `past`; `unavailable` (after the joining date, 12.8); `full` (every slot full or past); otherwise `available`.

### 12.4 Decision 3: holding a slot

- **No holds or reservations.** In a draft the slot is a preference. It is checked again on every Next (advance mode) and will be checked again at submission (Step 5).
- **Next when the slot has filled:** 400 with `appointmentStartTime: "This time is no longer available."`. The screen refreshes the slots, clears the time and explains.
- **Preventing double booking at submission (Step 5, not built now).** Submission runs in one transaction:
  1. Take a transaction-scoped PostgreSQL advisory lock on (client, clinic, date, start time): `pg_advisory_xact_lock`.
  2. Count the non-draft bookings for that slot.
  3. If below capacity, change the stage to Requested; otherwise refuse.

  Two submissions for the same slot are serialised by the lock, so capacity can't be exceeded, and other slots aren't blocked. Nothing in this step's model has to change for it: the counted columns and the index above are what Step 5 needs. Holds (temporary reservations with an expiry) can be added later as a separate table if you approve them.

### 12.5 Decision 4: time zones

- **Stored:** the clinic-local wall time (`AppointmentDate` + `AppointmentStartTime`) plus the IANA zone it is in (`AppointmentTimeZoneId`), not a UTC instant. An appointment is a time on the clinic's clock, and storing the zone keeps it convertible to UTC when needed (for example by Step 5 to create an `Appointment`, whose `ScheduledAt` is UTC).
- **Clinic zone:** `Clinics.TimeZoneId`, set to the client's zone when a clinic is created or migrated.
- **"Today" and "past"** for slots use the clinic's zone. Comparisons with the target completion and joining dates (client calendar dates) compare dates directly. For a clinic in the client's own zone, which is every clinic today, there is no difference.
- **Displayed** as the clinic's local time with no conversion: "Fri, Feb 20, 2026 · 09:00 AM". The zone's abbreviation is shown only when the clinic's zone differs from the client's.
- **API format:** `date` as `YYYY-MM-DD`, `startTime` as `HH:mm` (24-hour). The browser formats it for display.

### 12.6 Decision 5: ratings, reviews, completion rate, photos

- **No real data exists** for ratings, review counts or completion rates, so they are **not shown** and not in the API. `TODO(clinic-metrics)` marks the card, the details panel and the AI Assist checklist.
- **No fake ratings are seeded.**
- **No photos or logos:** there is no file storage. Cards and details show the clinic's initials instead. `TODO(clinic-media)`.
- The AI Assist "High completion rate" line is hidden for the same reason.

### 12.7 Decision 6: warning thresholds

| Warning (key) | Rule | Value |
|---|---|---|
| `turnaround-after-target` | The appointment date plus the package's `TypicalTurnaroundWorkingDays` (Monday–Friday, no holiday calendar) falls after Step 1's target completion date | PEME package: 4 working days. **No package, or no turnaround: no warning** |
| `close-to-joining` | The appointment is fewer than **X** days before the deployment's joining date | **X = 3 calendar days**, a setting (`MedicalRequests:MinDaysBeforeJoining`, default 3) rather than a per-client column, since no client settings exist yet |

Both are warnings only. Next refuses them until the user acknowledges them, and nothing else.

### 12.8 Rules: draft mode and advance mode

| Rule | Draft (Save as Draft) | Advance (Next) |
|---|---|---|
| The clinic exists in the client | ✓ | ✓ |
| Date and time are well formed; both or neither | ✓ | ✓ |
| A clinic, a date and a time are given | — | ✓ |
| The clinic is active and accredited | — | ✓ |
| The clinic offers every selected Step 2 service | — | ✓ |
| The date isn't in the past (clinic zone) | — | ✓ |
| The date isn't after the deployment's joining date (when Step 1 has a deployment) | — | ✓ |
| The day is open (operating hours, no closure) | — | ✓ |
| The time is one of that day's slots (hours, slot length) | — | ✓ |
| The slot has capacity (non-draft bookings < capacity) | — | ✓ |
| Every computed warning is acknowledged | — | ✓ |

Each save replaces all of Step 3, including `scheduleWarningsAcknowledged`, and the screen clears its checkbox whenever the clinic, date or time changes, so an acknowledgement never carries over to a different schedule. **Step 3 needs Step 2 complete:** advance mode on Step 3 refuses a draft whose Step 2 isn't (`serviceTypeIds` error). Draft mode doesn't.

### 12.9 Endpoints

Same base path, conventions and permissions as section 4: `medical-requests.view` **and** `medical-requests.create`. Step 3 doesn't use `clinics.view`, which belongs to the future Clinic Management module, so **no grants change**. Every lookup applies the client filter, and clinic lookups only ever return **active, accredited** clinics of the session's client. Any other clinic id answers 404.

**`GET lookups/clinics?search=&city=&accreditation=&serviceTypeIds=1,4&packageId=3&page=1&pageSize=10`**
- `search` (≤ 100) matches the name, city or an accreditation code or name, ignoring case.
- `city` and `accreditation` (a code) filter exactly.
- `serviceTypeIds` keeps clinics offering all of them. `packageId` adds the package's service types.
- Page size 10, at most 50. Ordered by name.
- `filters` lists the cities and accreditations of the eligible clinics, for the filter popover.
```json
{ "items": [ { "id": 7, "name": "HealthFirst Medical Center", "city": "Pasay City", "accredited": true,
               "accreditations": [ { "code": "DOH", "name": "DOH" }, { "code": "MARINA", "name": "MARINA" } ],
               "serviceTypes": [ { "id": 1, "code": "PEME", "name": "PEME" } ] } ],
  "page": 1, "pageSize": 10, "hasMore": false,
  "filters": { "cities": ["Makati City", "Parañaque City", "Pasay City"], "accreditations": [ { "code": "DOH", "name": "DOH" } ] } }
```

**`GET lookups/clinics/{id}`**: details. `hours` lists each weekday's intervals; `hoursSummary` is left to the browser.
```json
{ "id": 7, "name": "HealthFirst Medical Center", "city": "Pasay City", "address": "…", "phone": "…", "email": "…",
  "accredited": true, "active": true, "timeZoneId": "Asia/Manila", "slotLengthMinutes": 30,
  "accreditations": [ … ], "serviceTypes": [ … ],
  "hours": [ { "dayOfWeek": 1, "opensAt": "07:00", "closesAt": "12:00" }, { "dayOfWeek": 1, "opensAt": "13:00", "closesAt": "17:00" } ] }
```

**`GET lookups/clinics/{id}/availability?month=2026-02&draftId=1913`**: every day of the month. `draftId` (optional, the caller's own draft) adds the joining-date limit and excludes the draft's own booking.
```json
{ "month": "2026-02", "days": [ { "date": "2026-02-01", "status": "closed" }, { "date": "2026-02-20", "status": "available" } ] }
```
`status`: `available`, `full`, `closed`, `past` or `unavailable` (after the joining date).

**`GET lookups/clinics/{id}/slots?date=2026-02-20&draftId=1913`**
```json
{ "date": "2026-02-20", "slots": [ { "startTime": "08:00", "status": "available" }, { "startTime": "08:30", "status": "full" } ] }
```
`status`: `available`, `full` or `past`. A closed day gives an empty list.

**`PUT drafts/{id}/clinic-schedule`**
```json
{ "version": 884213, "mode": "advance", "clinicId": 7, "appointmentDate": "2026-02-20", "appointmentStartTime": "09:00",
  "scheduleWarningsAcknowledged": true }
```
- **200 OK:** `{ "id", "requestNumber", "status", "version", "warnings": [ … ] }`. `warnings` are the current schedule's computed warnings, also in draft mode, so the screen can show them right after a save.
- **400:** field errors (12.10). In advance mode, unacknowledged warnings are also a 400: the error key is `scheduleWarningsAcknowledged`, and the response's `warnings` lists them.
- **404, 409** `stale-version` / `not-a-draft`: as in 4.6.

Each warning: `{ "code": "turnaround-after-target", "message": "…", "date": "2026-02-26" }`. `date` is the projected completion date or the joining date.

**`GET drafts/{id}`** (4.7) gains:
```json
"clinic": { "id": 7, "name": "HealthFirst Medical Center", "city": "Pasay City" },
"appointmentDate": "2026-02-20", "appointmentStartTime": "09:00", "appointmentTimeZoneId": "Asia/Manila",
"scheduleWarningsAcknowledged": true, "scheduleWarnings": [ … ], "clinicScheduleComplete": true
```
`clinicScheduleComplete` says whether Step 3 passes the advance rules **except slot capacity**, which is checked live on Next. It marks Step 3 as reached in the stepper when a draft is reopened. Names show even for a clinic deactivated since.

**`GET recommendations/schedule?draftId=1913`**: a static-rules stub, `TODO(recommendations)`.
- **Suggestion:** the earliest available slot, within the next 60 days, at an active, accredited clinic offering every selected service, that raises no warning. Ties go to the clinic name.
- **Checklist for the draft's current schedule:**
  - `shortest-wait`: no eligible clinic has an earlier available date;
  - `accredited-for-services`: the clinic offers every selected service and is accredited;
  - `within-target`: no warning.
  - The completion-rate item is omitted (`TODO(clinic-metrics)`).
- `optimal` is true when every item holds. `suggestion` is null when the schedule is optimal or nothing qualifies.
```json
{ "optimal": false,
  "checks": [ { "code": "shortest-wait", "ok": false, "text": "Shortest waiting time" },
              { "code": "accredited-for-services", "ok": true, "text": "Accredited for PEME" },
              { "code": "within-target", "ok": true, "text": "Within target completion date (Mar 15, 2026)" } ],
  "suggestion": { "clinic": { "id": 7, "name": "HealthFirst Medical Center", "city": "Pasay City" },
                  "date": "2026-02-18", "startTime": "08:00", "explanation": "Earliest available slot at an accredited clinic for the selected services." } }
```
With no schedule yet, `checks` is empty, `optimal` is false and `suggestion` is the earliest slot. A draft without a complete Step 2 gets an empty answer, the panel's empty state.

**Endpoint naming:** a new action, **`UpdateClinicSchedule`**, beside `UpdateServiceCoverage`, for the same reason as 11.8. `PUT drafts/{id}` replaces all of Step 1, and Step 3 has its own validation modes.

**As built (Module 3):**
- **Infrastructure:** `ClinicScheduleStore` (Step 3 of drafts, bookings, offered clinics) and `ClinicLookups` (list and details). Both rely on the client filter, and drafts are limited to the caller's own.
- **Bookings:** counted in one grouped query over every request of the client past Draft: clinic, date and start time, without the draft being edited.
- **Step 2 complete:** worked out from the saved Step 2 values with Step 2's own advance rules, as `serviceCoverageComplete` is.
- **Clinic list:**
  - `filters` covers every clinic that offers the services, before `search`, `city` and `accreditation` are applied.
  - A `packageId` that isn't the client's gives an empty page.
  - Service types on the cards are the active ones, by sort order.
- **Query checks:**
  - `month` must be `yyyy-MM` and `date` `yyyy-MM-dd`, with the year from 2000 to 2100, so the date arithmetic can't overflow ("Enter a valid month." / "Enter a valid date.").
  - `draftId` must be positive.
  - A `draftId` that isn't the caller's own answers 404, like a clinic that isn't offered.
- **Warnings in the response:** every 400 from `PUT drafts/{id}/clinic-schedule` carries `warnings`, not only the unacknowledged-warnings case.
- **Settings:** `MedicalRequests:MinDaysBeforeJoining` is read once at startup (default 3); a negative value stops the startup.
- **Audit:** a save's change history (including `ScheduleWarningsAcknowledged`) is written in its transaction by the interceptor. Denials are `access.denied`. The clinic lookups show no crew data, so they aren't access-logged.

### 12.10 Validation and warning keys

| Key | Messages (English) |
|---|---|
| `clinicId` | Choose a clinic. / This clinic is not available. / This clinic does not offer all the selected services. |
| `appointmentDate` | Choose a date. / Enter a valid date. / The date is in the past. / The date is after the crew member's joining date. / The clinic is closed on this date. |
| `appointmentStartTime` | Choose a time. / Enter a valid time. / Choose one of the clinic's time slots. / This time is no longer available. |
| `scheduleWarningsAcknowledged` | Review and acknowledge the schedule warnings. |
| `serviceTypeIds` | Complete Service & Coverage first. (advance mode, Step 2 incomplete) |
| `mode`, `version` | Required (no field on screen) |

| Warning code | Message (English) |
|---|---|
| `turnaround-after-target` | With a typical turnaround of {days} working days, results are expected on {date}, after the target completion date ({target}). |
| `close-to-joining` | The appointment is less than {days} days before the joining date ({date}). |

Frontend keys go under `medicalRequests.create.clinicSchedule.*`, with the same texts.

### 12.11 Changes to what earlier steps built (need approval)

1. **`Clinics`** gains the columns in 12.2. Existing rows become accredited and active, with the client's time zone and default slot settings. Nothing else changes.
2. **`MedicalPackages`** gains `TypicalTurnaroundWorkingDays`. The migration sets 4 on the standard PEME package of every client, where it is still null.
3. **`GET drafts/{id}`** gains the Step 3 fields (additive).
4. **The demo seeder:** the three sample clinics from the task replace three of the existing demo clinics. **HealthFirst Medical Center**, Pasay City, takes over "HealthFirst Clinic – Pasay"; **MetroHealth Diagnostic Center**, Parañaque City, takes over "MetroHealth Clinic"; **WellCare Family Medical Clinic**, Makati City, takes over "PrimeCare Medical Center". Each gets fictional contact details, hours, services and accreditations, marked as development seed data. The dashboard's demo appointment names change accordingly. **A developer database seeded earlier** gets them through a new Development-only command, `--seed-demo-clinics`. It is idempotent and touches only the demo client's clinics, adding or updating these three by name.
5. **Frontend** (Module 4): `RequestSummaryPanel` takes its rows from `wizardConfig.ts`. Steps 1–2 keep their current rows.
6. **Frontend:** `useDraftSaving` and the wizard learn the third part (`clinicSchedule`), as Step 2 did.

**As built (Module 4, shared frontend components).** None of these import from features, and every visible text comes from the caller (translated).
- `components/calendar/MonthCalendar`: an inline month grid for choosing one date.
  - Keyboard: arrow keys move by day and week, Home and End to the start and end of the week, PageUp and PageDown by month (with Shift, by year), Enter or Space chooses. Moving past the month's edge shows the next or previous month.
  - Days can be disabled and still focused, so screen readers announce why. Each day can have a tone (available, limited or unavailable) with a description that is read aloud, and today is marked.
  - `calendarDates.ts` does the date arithmetic in UTC on `YYYY-MM-DD` strings, so a date never shifts with the browser's time zone.
- `components/form/TimeSlotGrid`: a day's slots as native radio buttons, through `ChoiceGroupBase` with a new `slots` variant. Full or past slots are shown disabled with their status. There is an empty text (closed day) and a loading state.
- `components/FilterPopover`: a button with a count badge that opens a non-modal panel of filters. Escape, Done or a click outside closes it and returns the focus to the button.
- `components/DetailPanel`: a panel in the page on wide screens and a modal drawer (`<dialog>`) at 1100px and below, where the page's right rail stacks. Escape closes it either way, and the focus goes back to where it was. It uses the new `hooks/useMediaQuery`.
- **Request Summary (item 5):** each step's config may give `summaryRows`. The panel shows the request number and status, then each step's rows in step order. Steps 1 and 2 keep their rows and their order (`requestDetailsSummary.ts`, `serviceCoverageSummary.ts`).

**As built (Module 5, the Clinic & Schedule screen, item 6).** In `features/medical-requests/create/`:
- **Form plumbing.** `formModel.ts` gains the Step 3 values and the third part, `clinicSchedule`. `useDraftSaving` saves the step through `PUT drafts/{id}/clinic-schedule`, checks it with `clinicScheduleSchema.ts` (advance mode only) and loads it from `GET drafts/{id}`. A reopened draft whose schedule is complete opens on Step 3.
- **Kept across steps.** `useClinicScheduleData`, in the provider, keeps the search, filters, calendar month and the cached availability and slots (per clinic, month or date, and draft). Going back to Step 2 and forward again keeps them.
- **Warnings.** They come from the API: in a save's answer and in the 400's `warnings`. The browser has no turnaround data, so it doesn't work them out. Changing the clinic, date or time clears the warnings and the acknowledgement.
- **Slot taken.** When the 400 has an `appointmentStartTime` error, the clinic's cached days and slots are reloaded and the time is cleared, with the error kept on the field.
- **Screen.** `steps/ClinicScheduleStep/`:
  - The clinic list: a search that waits 300 ms after typing and cancels the older request, a `FilterPopover` for city and accreditation, cards as native radios, "Show more" and a `DetailPanel` with the clinic's details.
  - The calendar (`MonthCalendar`) and time slots (`TimeSlotGrid`).
  - Selected Schedule, and the warnings box with its checkbox.
  - Choosing another clinic clears the date and time, with a notice.
- **Rail panel.** `panels/ScheduleRecommendationPanel` asks `GET recommendations/schedule` again after each save (per draft version). "Apply suggestion" fills in the clinic, date and time.
- **Request Summary.** `clinicScheduleSummary.ts` adds the Clinic and Appointment rows.

### 12.12 Decisions (accepted as proposed, 2026-12-06)

1. **Clinics client-owned** (12.2) rather than a global catalog: approve?
2. **Bookings counted from non-draft requests only**, not from `Appointments` (12.3): approve?
3. **No holds**, with the advisory-lock plan for Step 5 (12.4): approve?
4. **Thresholds** (12.7): 4 working days for the PEME package, X = 3 days as a setting: approve, or other values?
5. **Seed data** (12.11, item 4): rename three demo clinics, plus `--seed-demo-clinics` for existing developer databases: approve?
6. **Default slot settings** for existing clinics, 30 minutes × 4 per slot: approve?

### 12.13 Verification (Step 3, Module 6)

**Automated** (commit d7c5837, 2026-12-07):
- The Release build has one warning, ASP0000 in `Program.cs`, which predates Step 3.
- Tests: 273 unit, 182 integration and 48 real-PostgreSQL tests pass (the last on a throwaway PostgreSQL 18 server, as in 11.12).
- No pending model changes.
- Frontend lint, type check and build pass.

**Updating a developer database:** `dotnet run --project backend/src/ImmunoCare.Api -- --seed-demo-clinics`. It applies the pending migrations, then gives the demo client the three sample clinics (12.11, item 4). It is idempotent. The developer database was updated this way on 2026-12-07.

**End to end on 2026-12-07** against the local API and developer database, as an Administrator, in a visible Edge window. The user signed in; the script used the app's own token in memory. **37 of 39 checks passed; the two failures were the script's (below).**
- **Clinic list:** only HealthFirst and MetroHealth, the clinics that offer PEME and its package. Typing "metro" sent one search, after the pause, and found MetroHealth only. The city filter (Pasay City) showed HealthFirst only, with a badge of 1, and Clear filters showed both again.
- **Details:** the panel showed the clinic, opening hours and services. "Select this clinic" chose it and closed the panel. At 900 px the panel opened as a modal drawer, and Escape closed it.
- **Date and time:** an available day and a slot could be chosen, and Selected Schedule showed them. Choosing another clinic cleared the date and time with the notice.
- **Saving:** after Save as Draft, `GET drafts/{id}` had the clinic, date and time, `clinicScheduleComplete: true` and no warnings. Schedule Optimization answered for the saved schedule.
- **State kept:** Back to Step 2 and Next again kept the search text, the clinic, the date and the time.
- **Warnings:** with a date on the target date, Next stayed on Step 3 and showed the turnaround warning with "Review and acknowledge the schedule warnings." After the box was checked, Next reached Step 4. The API stored the acknowledgement and the date.
- **Reopened draft:** after a reload, Step 3 showed the clinic, date, time and the acknowledged warning. Apply suggestion filled in the suggested schedule and cleared the old acknowledgement.
- **Request Summary:** the Clinic and Appointment rows were shown.
- **API rules on a second draft:** advance before Step 2 is complete is refused under `serviceTypeIds`. A draft-mode save with only the clinic is accepted. A stale version gets 409 `stale-version`.
- **The two failures were the script's:**
  - It expected three completed steps after the reload. The stepper never marks the step shown as complete, so Steps 1 and 2 were complete and Step 3 was reached, as it should be.
  - "No console errors" caught the one 400 Edge logs for the Next that returned the warning. That 400 is the expected answer. The script now allows it.
- **Not covered by this run:**
  - **A slot taken by someone else.** Bookings count only from requests past Draft, and nothing moves a request past Draft until Step 5. The endpoint and real-PostgreSQL tests cover it.
  - **The close-to-joining warning.** The test crew member had no deployment. The unit tests cover it.

The run's drafts (remark "E2E test draft (Step 3)", ids 1917–1919) were deleted from the developer database afterwards (2026-12-07), with drafts 1915 and 1916 left over from Step 2's override check.

### 12.14 Open TODOs (Step 3)

- **TODO(recommendations):** Schedule Optimization uses fixed rules. It suggests the earliest suitable slot in the next 60 days.
- **TODO(clinic-metrics), TODO(clinic-media):** no ratings, reviews, completion rate or photos (12.6).
- **No holds** (12.4): a slot can still be taken by someone else between choosing it and Step 5. Next catches that, and Step 5 will lock it.
- **Warning texts** are the API's English sentences. The browser doesn't translate them.
- **The calendar** goes 12 months ahead. The contract sets no limit.
- **A reopened draft** opens on Step 3 even when it was advanced to Step 4, because Step 4 saves nothing yet.

## 13. Step 4: Review & Attach

**Status:** accepted 2026-12-07, with every recommendation in 13.12 (answers recorded there).

Step 4 shows the saved request read-only, takes the supporting documents, and edits the remarks. A rules-based readiness check decides whether the user may go on to Step 5. Out of scope: submitting and booking (Step 5), sending documents to the clinic, OCR, real AI, a document library or admin screen, and antivirus scanning (a `TODO(av-scan)` hook only).

### 13.1 What exists today (audit)

- **No AGENTS.md** in the repository. The ground rules are mapped onto ImmunoCare's conventions as in section 1, the same as Steps 1–3.
- **No file storage.** Nothing in the solution stores or serves files: no `IFormFile`, multipart handling or storage abstraction. Request body limits are the ASP.NET Core defaults; nothing is configured.
- **No stored crew documents.** `MedicalCertificate` holds a type and dates only, with no file. The Crew Medical Records module has no documents to attach instead (13.6).
- **Remarks:** `MedicalRequests.Remarks`, at most 500 characters (`MedicalRequest.RemarksMaxLength`), saved by Step 1's `PUT drafts/{id}`.
- **Concurrency:** `MedicalRequests.Version` is PostgreSQL's `xmin`. It changes on every update of the request row, and on nothing else.
- **Auditing:**
  - The change-history interceptor writes `AuditLogs` for every `AuditableEntity` in the same transaction. Values of columns in its `Masked` list are shown as "(changed)".
  - `IAccessLog` writes read events at once, outside the request's transaction, and fails closed. Existing reads use it: `medical-request.viewed`, `crew.searched`.
  - `[RequirePermission]` refusals are written as `access.denied`.
- **Draft view:** `GET drafts/{id}` already has every display label the review needs, except the crew member's employee number (13.10).
- **Content Security Policy** (`SecurityHeaders.cs`): `img-src 'self' data:`, `object-src 'none'`, and no `frame-src`, so `default-src 'self'` applies. A preview of a downloaded blob therefore needs `blob:` added (13.11).
- **The PEME package** is `PEME-SEAFARER-STD`, "Standard PEME Package – Seafarer (STCW / Flag State Compliant)", added to every client by the Step 2 migration and its start-up sync.

### 13.2 Decision 1: file storage and encryption at rest

**`IFileStorage`** (Application), with three operations:
- `SaveAsync(key, Stream)`: the caller generates the key with `StorageKeys.New` (below); a key is never overwritten.
- `OpenReadAsync(key) → Stream?`: null when nothing is stored under the key.
- `TryDeleteAsync(key) → bool`: never throws; a failure is logged with the key (never the file name) for `TODO(orphan-sweep)`.

**Storage keys** are generated: `{clientId}/{yyyy}/{MM}/{random 128-bit id}`. They never contain the file name, the crew member or the request, and they never leave the server. There are no public URLs; every read goes through the authorized content endpoint.

**Providers**, chosen by `Attachments:Storage:Provider`:

| Provider | Where | Use |
|---|---|---|
| `LocalDisk` | `Attachments:Storage:LocalDisk:RootPath`. In Development the default is `%LOCALAPPDATA%/ImmunoCare/attachments`, outside the repository and the web root. Outside Development the path is required. | Development; production only on a mounted, encrypted volume, declared with `LocalDisk:PersistentVolume=true` (checked at start-up, [environments.md](environments.md) §7) |
| `ObjectStorage` | Placeholder: start-up fails with a clear message if it is chosen | Production once the cloud is chosen (S3 or Azure Blob); needs your approval for its SDK |
| `InMemory` | Tests only | CI, with no disk and no PostgreSQL |

`.gitignore` gains `.data/`, in case someone points `RootPath` inside the repository.

**As built (Module 2):**
- `appsettings.Development.json` sets `RootPath` to `%LOCALAPPDATA%/ImmunoCare/attachments`. Environment variables are expanded, and the result must be an absolute path. `appsettings.json` has no path, so outside Development it must be configured.
- An unknown provider, or `ObjectStorage`, stops start-up. A missing or relative `RootPath` fails when storage is first used, so `--migrate` doesn't need it. The API resolves storage at start-up (Module 3).
- LocalDisk writes to a temporary `.partial` file next to the target and moves it into place when complete. It refuses any key that isn't in the generated format, so a key can't point outside the root.

**Encryption at rest.** I recommend **platform encryption** for now:
- Development: the disk's own encryption (BitLocker).
- Production: the storage service's encryption with a managed key (S3 SSE-KMS, or Azure Storage encryption with a customer-managed key), or an encrypted volume.

`IFileStorage` is shaped so that **application-level encryption** (AES-256-GCM per file, with a key from the secret store) can be added later as a wrapper, without touching its callers. It needs no new package. This choice belongs with the open privacy decision P0-5 and the Data Protection Officer.

**Not in PostgreSQL:** no `bytea`. Rows hold only metadata.

### 13.3 Decision 2: upload validation

All checks run on the server; the browser repeats them only to answer sooner. In order:

1. **Draft:** it exists, the user owns it, and it is still a draft. Otherwise 404, or 409 `not-a-draft`.
2. **Size:** 1 byte to **10 MB** (10 × 1024 × 1024 bytes). Only the upload endpoint gets a larger request size limit (10 MB plus 64 KB for the form); the global limits don't change.
3. **Count:** at most **10** attachments per request that aren't deleted. The request row is locked (`SELECT … FOR UPDATE`, which doesn't change its `Version`) while counting and inserting, so parallel uploads can't pass the limit together.
4. **Type by magic bytes.** The file name and the browser's `Content-Type` are ignored for this check.
   - PDF: starts with `%PDF-` and has `%%EOF` in its last 1 KB.
   - JPEG: starts `FF D8 FF`.
   - PNG: the 8-byte signature, followed by an `IHDR` chunk.

   Anything else answers `file-type`, including a renamed `.exe`.
5. **Damaged or encrypted files.** A truncated PDF, or one containing an `/Encrypt` dictionary (password-protected), answers `file-corrupt`. A PNG without `IHDR` or a JPEG cut short also answers `file-corrupt`. Images aren't decoded: that would need a new package.
6. **Duplicates:** the same SHA-256 already attached and not deleted on this request answers `file-duplicate`.
7. **The file name is cleaned:**
   - only the last path segment is kept (`..\`, `/` and drive letters are dropped);
   - NFC normalization;
   - control characters and `<>:"/\|?*` are removed;
   - leading and trailing dots and spaces are trimmed;
   - Windows reserved names (`CON`, `NUL`, …) get a `_` prefix;
   - the name part is cut to 120 characters;
   - the extension is **replaced by the detected type's** (`.pdf`, `.jpg` or `.png`);
   - an empty result becomes `document`.
8. **`TODO(av-scan)`:** an `IAttachmentScanner` hook runs before the file is stored. Today it is a no-op that accepts everything.
9. **Stored:** the file is saved first, then the row is inserted. If the database work fails, the stored file is deleted. If that deletion fails too, the storage key (never the file name) is logged for a later clean-up, `TODO(orphan-sweep)`.

The detected content type and SHA-256 are computed while the upload streams into a temporary file, which is deleted afterwards.

### 13.4 Decision 3: UI questions

1. **The checkbox** means **"Include in request"** and is checked by default.
   - An unchecked file stays on the draft but doesn't count towards the required documents, and Step 5 won't send it.
   - Changing it is `PATCH`. It is labelled for screen readers as "Include {file name} in the request".
2. **Document type per file:** yes, a select on each row.
   - New files are preselected with the first required type still missing, otherwise "Other".
   - The user can change it at any time (`PATCH`).
   - The required-documents count needs it.
3. **Remarks:** **the same field** as Step 1 (`MedicalRequests.Remarks`, 500 characters), shown on Step 4 to edit. Saving on Step 4 sends it with `PUT drafts/{id}/review`. Step 1 shows the same value.
4. **Edit links:** yes, one per group of the review.
   - "Request details" (crew, purpose, deployment, priority, requested by, target date) opens Step 1.
   - "Service & coverage" (services, package, coverage) opens Step 2.
   - "Clinic & schedule" opens Step 3.

   They use the stepper's own navigation, so nothing is lost; Next returns through the steps to Step 4.
5. **"Service / Purpose"** in the mockup shows the services and the purpose on one row, as there.

### 13.5 Decision 4: required documents

- **`DocumentTypes`** is per client, like `MedicalServiceTypes`. The standard rows are added by the migration and by the start-up sync, by code, and edited rows are never changed:

  | Code | Name |
  |---|---|
  | `CREW_INFO_SHEET` | Crew Information Sheet |
  | `PREVIOUS_MEDICAL_RECORD` | Previous Medical Record |
  | `VALID_ID_PASSPORT` | Valid ID / Passport |
  | `VACCINATION_RECORD` | Vaccination Record |
  | `OTHER` | Other |

- **`PackageRequiredDocumentTypes`** (package, document type): the standard PEME package requires the first four.
- **Without a package**, or with a package that has no rows, nothing is required. "Required documents" then shows "0 of 0" and passes.
- **A required type is satisfied** by at least one attachment of that type that is included and not deleted.
- **Deactivated types** aren't offered for new files. Existing attachments keep their type.

### 13.6 Decision 5: existing crew documents

There are none to reuse: crew records hold no files today. **Follow-up:** when Crew Medical Records stores documents, Step 4 can offer "Attach from crew records". That would add a reference to the crew document, not a copy. Not built now.

### 13.7 Decision 6: concurrency

- **Uploads and deletes don't use or change the request's `Version`.** They touch only `MedicalRequestAttachments`. The row lock in 13.3 keeps the count and the draft status consistent. Several files can upload in parallel without anyone getting a 409.
- **`PATCH` of an attachment** sends that **attachment's own `version`** (its `xmin`). A stale one answers 409 `stale-version` for that row only. The browser reloads that row.
- **`PUT drafts/{id}/review`** (remarks) uses the **request's `version`**, like Steps 1–3. Its 409 shows the same "Reload draft" dialog.
- **Readiness** is worked out fresh on every call. It is never stored.

### 13.8 Decision 7: retention (proposal, `TODO(retention)`; no clean-up jobs now)

| Case | Proposal |
|---|---|
| Attachment deleted on a draft | Soft delete: the row stays (`DeletedAt`, `DeletedBy`) and is never served again. The file is purged **30 days** later. |
| Draft abandoned (unchanged for **90 days**) | Its attachments' files are purged, and the rows are marked purged. What happens to the draft itself is decided with My Requests. |
| Request submitted | The attachments follow the medical-record retention period. That is still to be decided (P0-5, with the Data Protection Officer). |

### 13.9 Domain and rules

**`MedicalRequestAttachment`** (`AuditableEntity`, `IClientOwned`):

| Field | Notes |
|---|---|
| `Id`, `ClientId`, `MedicalRequestId` | Same-client composite foreign key to the request |
| `DocumentTypeId` | Same-client composite foreign key |
| `OriginalFileName` | Cleaned (13.3), at most 130 characters. **Masked** in the change history. |
| `ContentType` | The detected type: `application/pdf`, `image/jpeg` or `image/png` |
| `SizeBytes` | |
| `Sha256` | 64 hexadecimal characters |
| `StorageKey` | Unique. **Masked** in the change history, and never returned by the API. |
| `IncludeInRequest` | Default true |
| `UploadedAt`, `UploadedBy` | From `CreatedAt` and `CreatedBy` |
| `DeletedAt`, `DeletedBy` | Soft delete |
| `Version` | `xmin` |

Index on (`ClientId`, `MedicalRequestId`) for rows that aren't deleted. As built (Module 2), this is one unique index on (`ClientId`, `MedicalRequestId`, `Sha256`), filtered to `"DeletedAt" IS NULL` (`IX_MedicalRequestAttachments_Active`). It serves listing and counting, and it is the final guarantee against duplicates.

**Database checks (Module 2):**
- `ContentType` is one of the three detected types.
- `SizeBytes` is from 1 to 10 MB.
- `Sha256` is 64 lower-case hexadecimal characters.
- The file name isn't blank.
- `DeletedBy` is set only together with `DeletedAt`.
- `StorageKey` is unique.
- Document type codes match `^[A-Z0-9_]+$`.
- Every reference includes `ClientId`. The request reference is `Restrict`, not cascade, so rows and files are never lost silently.

**Migration `20261207035444_ReviewAttach`:**
- Creates the three tables.
- Gives every existing client the five document types.
- Gives the PEME package its four required types, but only where the package has none yet.

The start-up sync (`StandardDocumentTypeSync`, run at the end of the Step 2 sync) does the same for clients created later, and never changes rows a client has edited.

**Readiness rules** live in one place, `SubmissionReadiness` (named so it isn't confused with the crew's `MedicalReadiness`). Step 5 will reuse it. Each rule is a small class that returns its key, whether it passed, the step it belongs to, and its message and details. The checklist in the mockup shows five lines:

| Checklist line | Rule key(s) | Step | Passes when |
|---|---|---|---|
| All required details are complete | `request-details`, `service-coverage`, `clinic-schedule` | 1, 2, 3 | Each step's advance-mode rules pass on the saved draft today (crew still active, target date not past, Step 2 complete, schedule warnings acknowledged, …) |
| Clinic is accredited and active | `clinic-active` | 3 | The clinic is still active and accredited and offers the services |
| Required documents are attached (n/m) | `required-documents` | 4 | Every required type has an included attachment |
| Schedule is available and confirmed | `slot-available` | 3 | The slot is still in the future, open, and below capacity (bookings as in 12.3) |
| Meets company package and coverage rules (the mockup's "Compliant with company & STCW requirements", 13.12 question 4) | `company-requirements` | 2 | The package is valid for the purpose and services, and the coverage follows the client's policy rules (Step 2). **There is no STCW data:** `TODO(compliance-rules)` (13.12, question 4) |

A sixth rule, `remarks-length` (Step 4: at most 500 characters), shows only when it fails.

### 13.10 Endpoints

Same base path, conventions and permissions as section 4: `medical-requests.view` **and** `medical-requests.create`. Everything is for the caller's own draft only; another user's or client's draft, or an attachment that isn't on that draft, answers 404. **No new permission codes and no grants change** (13.12, question 3).

**`GET lookups/document-types`** returns the active types:
```json
[ { "id": 1, "code": "CREW_INFO_SHEET", "name": "Crew Information Sheet" }, … ]
```

**`GET drafts/{id}/required-documents`** returns the package's required types and what is attached for each:
```json
{ "required": [ { "documentType": { "id": 1, "code": "CREW_INFO_SHEET", "name": "Crew Information Sheet" }, "attached": true } ],
  "attachedCount": 3, "requiredCount": 4 }
```

**`GET drafts/{id}/attachments`** returns the attachments that aren't deleted, oldest first. There is no storage key and no URL.
```json
[ { "id": 31, "fileName": "Crew Information Sheet.pdf", "contentType": "application/pdf", "sizeBytes": 251904,
    "documentType": { "id": 1, "code": "CREW_INFO_SHEET", "name": "Crew Information Sheet" },
    "includeInRequest": true, "uploadedAt": "2026-12-07T09:15:00Z", "version": 1234 } ]
```

**`POST drafts/{id}/attachments`**, `multipart/form-data` with the fields `file`, `documentTypeId` and `includeInRequest` (default true).
- **201:** the attachment, as in the list.
- **400:** a problem with `errors` and an extra `code`:

  | `code` | `errors` key | Message |
  |---|---|---|
  | `file-required` | `file` | "Choose a file to upload." |
  | `file-type` | `file` | "Only PDF, JPG and PNG files can be attached." |
  | `file-too-large` | `file` | "The file is larger than 10 MB." (a 413 from the server's size limit is answered the same way) |
  | `file-empty` | `file` | "The file is empty." |
  | `file-corrupt` | `file` | "The file is damaged or password-protected." |
  | `file-duplicate` | `file` | "This file is already attached." |
  | `too-many-files` | `file` | "A request can have at most 10 attachments." |
  | `document-type` | `documentTypeId` | "Choose a document type." / "This document type is not available." |

- **404:** the draft. **409:** `not-a-draft`.

**`PATCH drafts/{id}/attachments/{attachmentId}`**, with the body `{ "version": 1234, "documentTypeId": 2, "includeInRequest": false }` (either field may be left out).
- **200:** the attachment. **400:** `documentTypeId`. **404**. **409:** `stale-version` (this attachment's version) or `not-a-draft`.

**`GET drafts/{id}/attachments/{attachmentId}/content?disposition=inline|attachment`** (default `inline`) streams the file.
- **Headers:**
  - `Content-Type`: the detected type.
  - `Content-Disposition`: the given disposition, with the cleaned name (RFC 6266 `filename*`).
  - `X-Content-Type-Options: nosniff`.
  - `Cache-Control: no-store`.
  - `Content-Security-Policy: default-src 'none'; sandbox`.
- **Audit:** every call writes an access event *before* streaming, and fails closed. The event is `medical-request.attachment-viewed` (inline) or `medical-request.attachment-downloaded`, with `SubjectType` CrewMember, `SubjectIds` [the crew member] and `Detail` "draft 12, attachment 31". **The file name is never logged.**
- A deleted attachment answers 404.

**`DELETE drafts/{id}/attachments/{attachmentId}`**: soft delete. **204**, also when it was already deleted. **404**. **409:** `not-a-draft`.

**`PUT drafts/{id}/review`**, with the body `{ "mode": "draft"|"advance", "version": 5678, "remarks": "…" }`.
- In both modes `remarks` must be at most 500 characters. It is stored trimmed, and null when empty.
- **`advance`** also runs the readiness check after saving. If any rule fails, the save is undone and the answer is 400, with `errors` (`remarks` and/or `readiness`) and a `readiness` extension holding the result below.
- **200:** `{ id, requestNumber, status, version, readiness }`. **404**. **409:** `stale-version` or `not-a-draft`.

**`GET drafts/{id}/readiness`**:
```json
{ "ready": false,
  "rules": [
    { "key": "request-details", "step": "requestDetails", "passed": true, "message": null },
    { "key": "required-documents", "step": "reviewAttach", "passed": false,
      "message": "Attach the required documents: Vaccination Record.",
      "attached": 3, "required": 4, "missing": [ "VACCINATION_RECORD" ] } ] }
```
The rule keys are in 13.9. A failed rule's `message` is English, from the API. The browser shows its own translated text, by key, when it has one.

**`GET drafts/{id}`** gains (additively):
- `crewMember.employeeNumber`, for "Santos, Jhiron D. (CR-10456)";
- `attachments` (as in the list);
- `requiredDocuments` (`attachedCount`, `requiredCount`);
- `reviewAttachComplete` (readiness passes).

**Logging:** server logs show attachment ids and storage keys only. File names and file contents are never logged.

**As built (Module 3):**
- **Controller:** the endpoints are in `ReviewAttachController`, on the same route and with the same two permissions as `MedicalRequestsController`. `GET drafts/{id}` is extended there.
- **Draft view:** `requiredDocuments` is the full required-documents answer, not just the two counts: `required`, `missing`, `attachedCount`, `requiredCount`.
- **`PUT review` in advance mode:** runs the readiness check *before* saving, with the remarks being sent, and saves nothing if a rule fails. The outcome is the one described above. A failed `remarks-length` rule is reported under `remarks`, every other failed rule under `readiness`.
- **Over-size uploads:** an upload body over 10 MB plus 64 KB answers **413** with the `file-too-large` problem. The action reads the form itself (`[ReadsFormItself]`), so model binding can't turn the over-size body into a generic 400.
- **Upload stream:** the file goes through the framework's own temporary buffer (on disk above 64 KB, deleted after the request), which supports the seeking the checks need.
- **`Content-Disposition`:** carries a quoted ASCII fallback (accents removed, for example "Jose n passport.pdf") and the UTF-8 `filename*`.
- **CSP:** the site-wide policy gains `blob:` in `img-src` and `frame-src 'self' blob:` (13.11). The content endpoint replaces it with `default-src 'none'; sandbox`.
- **Start-up:** the API resolves the file storage at start-up, so a missing `RootPath` stops it with a clear message. The test host uses `InMemory`.
- **Audit page:** labels the two new access events and the `MedicalRequestAttachments` records.

**Shared frontend components (Module 4, as built).** None imports from `features/`, and every visible text comes from the caller:
- **`components/StatusChecklist`:** lines that are passed, failed or pending, each with an optional detail and an optional action (for example an Edit link). The status is read out as text, so it never depends on colour alone. Step 3's Schedule Optimization panel now uses it; that was the only direct swap (13.11, item 5), because the Step 1 and 2 panels list recommendations and inclusions, not statuses.
- **`components/files/FileDropZone`:** drop files, or use the Browse button, which is the way for keyboard and screen-reader users. The file input itself is hidden from them. Choosing the same file twice works.
- **`components/files/FileList` and `FileRow`:**
  - Each row can have its own checkbox (named by the caller, for example "Include Passport.pdf in the request") and a type icon.
  - It has a slot for a control (the document type select) and one for actions.
  - Its second line shows "Uploading…" or an error in place of the file details.
  - Long names wrap.
- **`components/files/FilePreviewDialog`:**
  - Shows a PDF in a frame (the browser's viewer) or an image, from a `blob:` URL that the caller fetches with the user's token and revokes when the dialog closes.
  - Has Download and Close buttons.
  - It uses `Dialog`, which gains an optional `size="wide"`.
- **`components/files/fileSize`:** `formatFileSize` gives "2.4 MB", "246 kB" or "512 bytes", in binary multiples like the limits.

### 13.11 Changes to what earlier steps built (need approval)

1. **`GET drafts/{id}`:** add `crewMember.employeeNumber` (13.10).
2. **The change-history interceptor:** add `OriginalFileName` and `StorageKey` to `Masked`.
3. **Content Security Policy:** add `blob:` to `img-src`, and add `frame-src 'self' blob:`. This lets the preview show images and PDFs fetched as blobs; `object-src` stays `'none'`.
4. **Frontend:** `useDraftSaving` learns a fourth part, `reviewAttach`. Remarks edited on Step 4 are saved by `PUT review`, and a change made only to remarks no longer resends Step 1. A draft whose Step 3 is complete reopens on Step 4.
5. **Frontend:** `StatusChecklist` replaces the checklists of the Step 1–3 rail panels where that is a direct swap (Module 4).
6. **`.gitignore`:** add `.data/`.

### 13.12 Decisions (accepted as recommended, 2026-12-07)

1. **Encryption at rest (13.2):** platform encryption now, with application-level AES-GCM as a later option tied to P0-5. Approve, or build the application-level encryption now?
2. **Limits (13.3):** 10 MB per file, at most 10 files per request, and duplicates refused. Approve, or other numbers?
3. **Permissions (13.10):** no new codes. Drafts are owner-only, and uploading, deleting and viewing are part of creating your own request. A separate code (for example `medical-requests.attachments.view`) would be needed once someone else reads the attachments of a submitted request (approvers, Step 5 and later). Approve?
4. **"Compliant with company & STCW requirements" (13.9):** there is no STCW data. I propose that this line checks the company's own package and coverage rules, with the label **"Meets company package and coverage rules"** and `TODO(compliance-rules)`. Alternatively, keep the mockup's wording, or drop the line. Which do you want?
5. **Retention (13.8):** 30 days for deleted attachments and 90 days for abandoned drafts, as a recorded proposal only. Approve?
6. **UI (13.4):** the checkbox means "Include in request"; each file has a document type select; Remarks is one shared field; Edit links per group. Approve?

**Answers (2026-12-07):** all six as recommended:
1. Platform encryption now.
2. 10 MB, 10 files, duplicates refused.
3. No new permission codes.
4. The line reads "Meets company package and coverage rules", with `TODO(compliance-rules)`.
5. The retention proposal is recorded.
6. The UI as described in 13.4.

The changes in 13.11 are approved.

### 13.13 The Review & Attach screen (Module 5, as built)

- **Screen** (`steps/ReviewAttachStep/`): three sections.
  - **Review:** three read-only groups (Request Details, Service & Coverage, Clinic & Schedule), each with an Edit link that opens the step through the stepper's own navigation. The rows are the Request Summary's; the services and the purpose share the "Service / Purpose" row.
  - **Attach Documents:** the required documents ("Required documents: 3 of 4 attached", with each type marked attached or missing), the drop zone and the files.
    - The browser checks each file first (empty, over 10 MB, not PDF/JPG/PNG by type or name, more than 10 files). A refused file stays in the list with the reason and a Dismiss button. The API repeats every check and reads the content.
    - Accepted files upload one at a time, each with its own "Uploading…" state. The document type is preselected: the first required type that no included file covers yet, otherwise Other.
    - Each saved file has "Include {name} in the request", a document type select, View and Remove (with a confirmation). Changes are `PATCH`ed at once with the attachment's own version; a 409 reloads the list and says the file changed elsewhere.
    - View fetches the file with the user's token (`disposition=inline`) and shows it in `FilePreviewDialog` from a `blob:` URL, revoked on close. Download fetches it again with `disposition=attachment`, so the access log records a download.
  - **Remarks:** Step 1's `RemarksField`, the same value.
- **Rail:** the Request Summary gains a "Documents" row (files included). Step 4's panel is **Submission Readiness**: the verdict, then the five checklist lines of 13.9 (plus remarks when they fail), each failed line with its reason and an Edit link to the step that fixes it. It is asked again after every file change and every save. Rules with one fixed message use the screen's own text; `clinic-active` and `slot-available` show the API's message, which says which case applies.
- **Data** (`wizard/useReviewAttachData.ts`, in the form provider): document types, attachments, files being uploaded or refused, required documents and readiness. It loads only once Step 4 opens. Files are saved as they change, so Save as Draft and Next don't send them.
- **Saving** (13.11, item 4): `FormPart` gains `reviewAttach`, which owns the remarks. Step 4's Save as Draft and Next send `PUT drafts/{id}/review` (draft or advance). Step 1's `PUT` still sends the remarks, so saving Step 1 also clears the remarks' unsaved state. Next waits while files upload. An advance-mode 400 that only fails readiness shows "The request isn't ready for submission yet" and updates the panel; a remarks error goes on the field.
- **Reopening:** a draft whose Step 3 is complete opens on Step 4. Step 5 is reached only through Next, so the stepper never shows it as done before it is. Reloading after a conflict stays on the current step.
- **Services:** `services/attachmentService.ts` (list, required documents, upload, update, remove, content); `drafts.updateReview` and `drafts.readiness`; `lookups.documentTypes`. `http.ts` gains PATCH, DELETE, form-data bodies, blob downloads, a 120-second timeout for uploads and file content, and the problem's `code` and `readiness`. A 413 is treated as a validation problem. The mocks implement all of it.
- **Texts:** under `medicalRequests.create.reviewAttach.*`.
- **Checked on 2026-12-07** against the local API and developer database (the `ReviewAttach` migration was applied with `--migrate`). The user signed in, and a script drove a visible Edge window. 52 of 52 checks passed:
  - the review, the Edit links and the readiness;
  - Next refused while not ready;
  - preselected types;
  - refusals of an empty file, a file over 10 MB, a renamed program, a duplicate and an 11th file;
  - type and Include changes;
  - PDF and image previews and a download, logged as `draft N, attachment M` without the file name;
  - removing a file, the remarks, and Edit and back;
  - reopening on Step 4;
  - 390 px without sideways scrolling;
  - Next to Step 5.

  The run found and fixed one problem: the Include checkbox and type select only changed after the API answered. A row now shows the change at once and reverts it if the save fails.

### 13.14 Verification (Step 4, Module 6)

**Automated** (2026-12-07, after commit 8e6b4dc):
- The Release build has one warning, ASP0000 in `Program.cs`, which predates Step 4.
- Tests: 380 unit, 224 integration and 63 real-PostgreSQL tests pass (the last on a throwaway PostgreSQL 18 server, as in 11.12).
- No pending model changes.
- The idempotent migration script runs twice on a fresh database without errors.
- Frontend lint, type check and build pass.

**Updating a developer database:** `dotnet run --project backend/src/ImmunoCare.Api -- --migrate`. It applies `ReviewAttach`, which adds the document types to every client. Files go to `Attachments:Storage:LocalDisk:RootPath`, which is `%LOCALAPPDATA%/ImmunoCare/attachments` in `appsettings.Development.json`. The developer database was updated this way on 2026-12-07.

**End to end on 2026-12-07** against the local API and developer database, as an Administrator, in a visible Edge window. The user signed in; the scripts used the app's own token in memory.
- **Module 5 run, 52 of 52 checks** (13.13):
  - review, Edit and back, readiness, and Next refused until ready;
  - PDF, JPG and PNG uploads with preselected types;
  - refusal of an empty file, a file over 10 MB, a renamed program, a duplicate and an 11th file;
  - type and Include changes;
  - preview and download;
  - remove;
  - remarks;
  - reopening on Step 4;
  - 390 px;
  - Next to Step 5.
- **Module 6 run, 28 of 28 checks:**
  - **Readiness through the API:** advance-mode `PUT review` is refused with `errors.readiness` and the `readiness` result while documents are missing, and saves nothing.
  - **Remarks are one field:** remarks typed on Step 4 show on Step 1. Step 1's Next saves them and leaves no unsaved changes.
  - **Edit links:** Request Details and Service & Coverage open their steps, and Next returns through the steps to Step 4. Clinic & Schedule was covered by the Module 5 run.
  - **Served file:**
    - `application/pdf`, `nosniff`, `no-store` and `default-src 'none'; sandbox`;
    - `inline; filename="…"; filename*=UTF-8''…`;
    - the same bytes as uploaded.
    - An unknown `disposition` answers 400.
  - **Real server limit:** an 11 MB body answers **413** `file-too-large` from Kestrel itself.
  - **A file changed in another tab:**
    - an old attachment version answers 409 `stale-version`;
    - the page says the file changed elsewhere and shows the latest version;
    - the next change is saved.
  - **Remarks changed in another tab:** Save as Draft shows the "Reload draft" banner. Reload shows the other tab's remarks and stays on Step 4 with the files.
  - **Delete** answers 204 twice; the content is then 404.
  - **Readiness answer:** the rules, with `attached`, `required` and the missing codes for documents.
- **Logs:** none of the test file names appear in the API's log (about 30,800 lines). SQL parameters are logged as `@p`. The only warnings were the untrusted developer certificate and an EF Core split-query warning from Step 2's packages query, which also appeared before Step 4.
- **Not covered here, covered by tests:**
  - another user's or client's draft (integration tests);
  - parallel uploads at the limit (real-PostgreSQL tests);
  - damaged and password-protected PDFs (unit tests);
  - the access log failing closed (integration tests).

The runs' drafts (remarks "E2E test draft (Step 4…)", ids 1920–1923) were deleted from the developer database afterwards (2026-12-07), with their 20 attachment rows and stored files.

### 13.15 Open TODOs (Step 4)

- **TODO(av-scan):** `IAttachmentScanner` accepts every file (`AcceptAllScanner`). A real scanner, for example ClamAV, plugs in there and answers `file-rejected`.
- **TODO(orphan-sweep):** if the database work fails after a file was stored and deleting that file fails too, its storage key is logged (event 4201). A clean-up job that removes stored files no row refers to is still to be built.
- **TODO(retention):** the 13.8 proposal is recorded, but no purge jobs exist yet:
  - files of soft-deleted attachments after 30 days;
  - abandoned drafts after 90 days;
  - submitted requests: the medical-record retention period (P0-5).
- **TODO(compliance-rules):** "Meets company package and coverage rules" checks the company's package and coverage rules only. There is no STCW or flag-state data.
- **TODO(object-storage):** the `ObjectStorage` provider stops start-up until a cloud SDK is approved. Production needs it, or LocalDisk on an encrypted volume (13.2).
- **Follow-ups:**
  - "Attach from crew records" once crew records hold documents (13.6);
  - a separate permission to read the attachments of submitted requests (approvers, Step 5 and later; 13.12, question 3);
  - application-level encryption, if P0-5 requires it (13.12, question 1).

## 14. Step 5: Submit Request & Confirmation

**Status:** accepted 2026-12-07, with every recommendation in 14.17 and the changes in 14.16.

Step 5 turns a ready draft into a submitted request in one transaction, books its slot without double-booking, and shows a confirmation page with its own address.

**Out of scope:**
- sending anything to clinics, or any notifications (outbox events are recorded instead, 14.7);
- the request tracking and detail page (a placeholder only);
- clinic confirmation, results and clearance;
- cancelling a submitted request;
- real AI.

The Step 1 conventions apply unchanged (section 1).

### 14.1 What exists today (audit)

- **Prerequisites are in place.** Steps 1–4 are committed (971e075): the wizard, the draft API, Service & Coverage, Clinic & Schedule, Review & Attach, the readiness rules (`SubmissionReadiness`, 13.9) and this document. `AGENTS.md` still doesn't exist.
- **Statuses:** `MedicalRequestStage` is `Draft`, `Requested`, `Scheduled`, `InProgress`, `ForReview` and `Completed`, stored by name. The dashboard counts every stage except `Draft` and `Completed` as open, and has 316 demo requests in `Requested`. Section 2.3 already maps the task's "Submitted" to `Requested`.
- **Request numbers:** `MR-{yyyy}-{nnnnnn}`, given when the draft is created, from `RequestNumberCounters` (one row per client and year, taken with `INSERT … ON CONFLICT … RETURNING` inside the transaction).
- **The post-submit lock already exists.** Every draft write (Steps 1–3 `PUT`s, `PUT review`, attachment upload, `PATCH` and `DELETE`) answers **409 `not-a-draft`** for a request past Draft. `GET drafts/{id}` filters on `Stage = Draft`, so a submitted request answers **404** there today.
- **Bookings** (12.3) are requests past Draft with the same clinic, date and start time. 12.4 already planned the slot lock for Step 5: a PostgreSQL advisory lock.
- **No outbox, no idempotency store and no status history** exist.
- **Permissions** are constants in `Permissions.cs`. `SystemRoleSync` keeps the standard roles in step at every start-up. The **Administrator role is defined as every permission**, so any new code is granted to Administrator automatically (14.10).
- **Auditing:**
  - `AuditLogs` is written by the change-history interceptor in the change's transaction.
  - `AccessLogs` holds reads (failing closed) and `access.denied` (independent of the request's transaction).
- **The frontend has no URL router.** Pages are chosen by a menu key. `?draft=` reopens a draft, and `/login` is the only path. The API serves `index.html` for every unknown path (`MapFallbackToFile`), so path-based pages work after a refresh.
- **The footer:** `WizardFooter` already makes `back`, `cancel` and `secondary` optional. Only the wizard decides which ones to pass.

### 14.2 Decision 1: the two states of Step 5

- **State 1, before submitting (final confirmation).** Reached by Step 4's Next. It shows:
  - the read-only summary (the Request Summary's rows, through `ReadOnlyDetailList`);
  - the live readiness checklist (`GET drafts/{id}/readiness`);
  - the attestation checkbox: **"I confirm the details are correct and the crew member has been informed."**;
  - **Submit Request**, enabled only when readiness passes and the box is checked. While it works it shows a spinner, and every footer button is disabled.

  Previous returns to Step 4. Cancel and Save as Draft stay as on Steps 1–4. The attestation isn't saved in the draft: it is sent with the submission only.
- **State 2, after submitting** (the mockup). Its own address, `/medical-requests/{id}/submitted` (14.15):
  - Steps 1–5 show as completed, with the progress bar at 100%;
  - the success banner (14.8), the request card, the Next Steps timeline, and the rail panels (Request Insights, What's Next).
- **The footer after submitting:** Cancel, Save as Draft and Previous are **hidden** (not disabled), unlike the mockup, because the request can't be edited any more. The primary button is **View Request & Tracking →** (the placeholder page), and the secondary is **Create Another Request**, which starts an empty wizard.

### 14.3 Decision 2: the status model

**Recommendation: map the task's statuses onto the existing stages instead of adding parallel ones.** The existing stages already describe the same lifecycle, the dashboard and 1,900 demo requests use them, and 2.3 made the same choice for Step 1.

| Task's status | Stored stage | Label (frontend config) |
|---|---|---|
| (draft) | `Draft` | Draft |
| `SubmittedForClinicConfirmation` | **`Requested`** (set by Step 5) | Submitted – For Clinic Confirmation |
| `ClinicConfirmed` | `Scheduled` | Clinic Confirmed |
| `InProgress` | `InProgress` | In Progress |
| `ResultsUploaded` | `ForReview` | Results Uploaded |
| `Cleared`, `Completed` | `Completed` | Completed |
| `Cancelled` | **`Cancelled`, new** (added to the enum now, used by nothing yet) | Cancelled |

The API keeps sending the stored name (`"status": "Requested"`), and the browser's `StatusBadge` config turns it into the label. The dashboard doesn't change. `Cancelled` must not count as open, so the dashboard's open-request queries gain it beside `Draft` and `Completed` (14.16, item 2).

*Alternative:* rename `Requested` to `SubmittedForClinicConfirmation`, with a data migration of the stored values. Same behaviour, more churn. I don't recommend it.

**Transitions (Domain).**
- `MedicalRequest.Submit(...)` allows `Draft → Requested` only. Any other starting stage throws, which the application reports as 409 `not-a-draft`.
- The other transitions come with their own workflows, later.
- Every transition appends a `MedicalRequestStatusHistory` row (14.11). Creating a draft isn't a transition, so a draft has no history yet. Demo requests have none either; their timeline falls back to `RequestedAt` for "Request Submitted".
- **No approval step.** In the mockup the request goes straight to the clinic. Using `medical-requests.approve` is left for the approvals workflow, `TODO(approvals)`.

### 14.4 Decision 3: the request number

**Recommendation: option (b).** Keep `MR-yyyy-nnnnnn` as the **draft number**, and assign the final **`IMC-REQ-{yyyy}-{nnnnnn}`** at submission.
- Final numbers then have no gaps, because abandoned drafts never use one.
- The year is the year of submission (client time zone).
- Steps 1–4, their tests and their contract are untouched.

**Storage and generation:**
- **New column** `MedicalRequests.SubmissionNumber` varchar(25) (`IMC-REQ-`, the year, `-` and up to 12 digits), unique per client, null exactly while the request is a draft (check `("Stage" = 'Draft') = ("SubmissionNumber" IS NULL)`).
- **Generation** reuses `RequestNumberCounters`. A new `Series` column (`MR` or `IMC-REQ`) joins the unique key: (`ClientId`, `Series`, `Year`). The same `INSERT … ON CONFLICT … DO UPDATE … RETURNING` statement runs **inside the submission transaction**. The counter row stays locked until commit, so concurrent submissions of one client get distinct numbers, and a failed submission rolls the number back. The unique index is the final guarantee.
- **Existing demo requests past Draft** get final numbers in the migration: by client and year of `RequestedAt`, in `RequestedAt` order, with the `IMC-REQ` counters set to match (as 2.1 did for `MR`).

**In the API:**
- `requestNumber` always means "the number to show": the `MR` number while a draft (every draft endpoint, unchanged) and the `IMC-REQ` number once submitted.
- The submit and confirmation answers also carry `draftNumber` (`MR`).

*Option (a), one number with a new format, is not recommended:* it renumbers every existing request and still leaves gaps from abandoned drafts.

### 14.5 Decision 4: no double booking

The order of the submission transaction (Module 1). It runs at the database's default `READ COMMITTED` isolation, so each statement sees what other transactions committed before it started.

1. **Idempotency.** Read the request (client filter, own request). If it is already submitted with the **same** `Idempotency-Key`, return the stored result (14.6). This happens before any lock or version check.
2. **Lock the request row** (`SELECT … FOR UPDATE`, as uploads already do; it doesn't change `Version`). This serialises two tabs submitting the same draft and stops uploads, deletes and edits while the readiness check reads the request.
   - Check again under the lock: same key and already submitted → replay; a different key and not a draft → 409 `not-a-draft`.
   - Then check the `version` → 409 `stale-version`, and the attestation → 400.
3. **Lock the slot:** `pg_advisory_xact_lock(hashtextextended('slot:{clientId}:{clinicId}:{date}:{HH:mm}', 0))`.
   - It only serialises submissions **for the same slot**, and is released at commit or rollback.
   - A hash collision only makes two unrelated slots wait for each other briefly; it never lets capacity be exceeded.
   - **Lock order** is always request row, then slot, then crew member and purpose (14.24), so nothing can deadlock (uploads take only the row lock).
4. **Run the Step 4 readiness rules** (`ISubmissionReadiness`, unchanged) **after** the slot lock. `slot-available` counts the bookings (requests past Draft for that slot, 12.3) in a statement that starts after the lock was granted. It therefore sees any submission for the same slot that committed first, and is the authoritative capacity recount.
   - Only `slot-available` failing because the slot is **full** → **409 `slot-taken`**.
   - Any other failure (including a slot now in the past or no longer offered) → **400 `not-ready`**, with every rule result.
   - Passing readiness is followed by the **duplicate warning** (14.24): another open request and no reason → **409 `duplicate-request`**.
5. Take the `IMC-REQ` number (14.4).
6. `Submit` in the Domain: stage `Requested`, `RequestedAt` (= submittedAt), `SubmittedBy`, `SubmissionAttested`, `SubmissionNumber`, `SubmissionIdempotencyKey` and `ReadinessSnapshot`.
7. Status history row, outbox row (14.7) and `SaveChanges`. The change-history interceptor writes the success audit (14.14) in the same transaction. Commit.

Any failure rolls everything back. **This keeps Step 3's model** (12.3, 12.4): drafts hold nothing, the slot counts as taken once a request leaves Draft, and no new capacity table is needed. **No `Appointments` row is created:** that table holds demo data only, and the booking belongs to clinic confirmation (`Scheduled`), later.

### 14.6 Decision 5: idempotency

- **`Idempotency-Key` header, required:** a UUID. A missing or malformed key → 400 `errors.idempotencyKey`.
- **Stored on the request** (`SubmissionIdempotencyKey`, uuid, null while a draft). A request is submitted once, so the key is unique per request by construction. Checks:
  - `SubmissionIdempotencyKey` and `SubmittedBy` are set together;
  - both are null while a draft, except on demo requests, which have neither.
- **Only successes are remembered.** A refused attempt saves nothing, so retrying with the same key after fixing the problem runs the submission again.

| Situation | Answer |
|---|---|
| Same key, request already submitted by it | **200**, the same body as the first time (rebuilt from the stored submission), with the header `Idempotent-Replayed: true`. The body's `version` isn't checked on a replay |
| Different key, request already submitted | **409 `not-a-draft`** (the standard invalid-state answer) |
| Same key, two requests in flight (double click) | The second waits on the row lock, then is a replay |
| The key was used on another request | Irrelevant: keys are only compared on their own request |

The browser makes one key per click of Submit Request and reuses it for retries after a network error or timeout.

### 14.7 Decision 6: the outbox

**None exists, so I propose a minimal one.** `OutboxMessages` is not client-filtered, because a future dispatcher reads every client's rows:

| Column | Type | Notes |
|---|---|---|
| `Id` | int identity | Like every business table (the database standards); 64-bit keys are for the log tables only |
| `ClientId` | int | Foreign key to `Clients` |
| `Type` | varchar(100) | `MedicalRequestSubmitted` |
| `PayloadVersion` | int | 1 |
| `Payload` | jsonb | **IDs only** (14.13) |
| `OccurredAt` | timestamptz | |
| `ProcessedAt` | timestamptz? | Set by the dispatcher |
| `Attempts` | int, default 0 | |
| `LastError` | varchar(1000)? | Never personal data |

- A partial index on (`OccurredAt`) `WHERE "ProcessedAt" IS NULL`, for the dispatcher.
- The row is written in the submission transaction, so the event exists only if the submission does.
- It has the standard audit fields like every table (the database standards test requires them), so its insert is in the change history. The payload holds ids only.
- **No dispatcher is built** in this module. The [outbox dispatcher](outbox-dispatcher.md) followed on 2026-12-28, for in-app notices; `TODO(clinic-integration)` marks what clinics still need.

### 14.8 Decision 7: the success banner's wording

The mockup says "…created and **sent to the clinic**…", but nothing is sent yet: there is only the outbox row. **I propose honest wording:**
- **Title:** "Medical Request Submitted Successfully!"
- **Message:** "The request has been submitted and is waiting for the clinic to confirm the schedule."

The mockup's wording can return once `TODO(clinic-integration)` sends the request.

### 14.9 Decision 8: the readiness snapshot

**Recommendation: a `jsonb` column**, `MedicalRequests.ReadinessSnapshot`, rather than a child table. It is written once, always read whole, and never queried by rule.
- **What it holds:** the rule keys and outcomes, not the API's English messages. The browser shows its own text by key.
- **No personal data.**

```json
{ "schemaVersion": 1, "evaluatedAt": "2026-12-07T09:30:12Z", "ready": true,
  "rules": [ { "key": "request-details", "step": "requestDetails", "passed": true },
             { "key": "required-documents", "step": "reviewAttach", "passed": true, "attached": 4, "required": 4 } ] }
```

The Request Insights panel shows it as the mockup's five lines, with the same mapping and labels as Step 4's checklist (13.9). The "STCW / company policy" line reads **"Meets company package and coverage rules"** (13.12, question 4).

### 14.10 Decision 9: the SubmitRequest permission

- **New code: `medical-requests.submit`**, "Submit medical requests", in `Permissions.All`, the existing way codes are published. The submit endpoint needs `medical-requests.view` + `medical-requests.create` + `medical-requests.submit`. The confirmation endpoint needs only `medical-requests.view`.
- **Consequence to approve:** `SystemRoles` defines Administrator as **every** permission, so at the next start-up `SystemRoleSync` adds `medical-requests.submit` to every client's Administrator role. Nothing in `SystemRoles` changes, but it is a new grant on an existing role.
- **Medical Officer and Crewing Officer do not get it.** They can still prepare drafts but can't submit until you decide otherwise (14.17, question 9).
- **Without it,** Step 5 hides Submit Request and says "You don't have permission to submit medical requests. Ask an administrator." The API answers 403, logged as `access.denied`.

### 14.11 Data model

**`MedicalRequests` gains:**

| Column | Type | Rule |
|---|---|---|
| `SubmissionNumber` | varchar(25)? | 14.4; unique (`ClientId`, `SubmissionNumber`) |
| `SubmittedBy` | int? | User id. Null on drafts and on demo requests |
| `SubmissionAttested` | bool, default false | Check: `"SubmittedBy" IS NULL OR "SubmissionAttested"` |
| `SubmissionIdempotencyKey` | uuid? | 14.6 |
| `ReadinessSnapshot` | jsonb? | 14.9; set with `SubmittedBy` |

`RequestedAt` (existing) is the **submittedAt**. It already has the check `("Stage" = 'Draft') = ("RequestedAt" IS NULL)`, so no second timestamp is added.

**`MedicalRequestStatusHistory`** (client-owned, same-client foreign key, `Restrict`, with the standard audit fields; append-only):

| Column | Type |
|---|---|
| `Id` | int identity |
| `ClientId`, `MedicalRequestId` | int |
| `FromStatus` | varchar(30)?, a stage name |
| `ToStatus` | varchar(30), a stage name |
| `ChangedAt` | timestamptz |
| `ChangedBy` | int?, the user |
| `Note` | varchar(500)? |

- Index on (`ClientId`, `MedicalRequestId`, `ChangedAt`).
- Like `AuditLogs`, the table refuses `UPDATE` and `DELETE` through a trigger (`PreventLogChange`), and the runtime account gets no `UPDATE` or `DELETE` on it.

**`MedicalRequestStage`** gains `Cancelled` (stored by name, unused for now).

**`RequestNumberCounters`** gains `Series` (varchar(10), default `'MR'`). The unique key becomes (`ClientId`, `Series`, `Year`).

**`OutboxMessages`:** 14.7.

### 14.12 Endpoints

The same base path, conventions and errors as section 4.

**`POST /api/medical-requests/drafts/{id}/submit`**
- **Needs:** `medical-requests.view`, `.create` and `.submit`. Only the caller's own draft; anything else answers 404.
- **Header:** `Idempotency-Key: 3f0c…` (a UUID).
- **Body:** `{ "version": 884213, "attested": true }`.
- **200** (and an identical replay, 14.6):
  ```json
  { "id": 1924, "requestNumber": "IMC-REQ-2026-000001", "draftNumber": "MR-2026-000231", "status": "Requested",
    "submittedAt": "2026-12-07T09:30:12.418Z", "version": 884290,
    "readiness": { "schemaVersion": 1, "evaluatedAt": "…", "ready": true, "rules": [ … ] } }
  ```
- **Errors:**

  | Status, `code` | When | Body |
  |---|---|---|
  | 400 `attestation-required` | `attested` isn't true | `errors.attested`: "Confirm the details before submitting." |
  | 400 `idempotency-key` | Missing or not a UUID | `errors.idempotencyKey` |
  | 400 `not-ready` | A readiness rule fails (other than a full slot alone) | `errors.readiness` and the `readiness` extension (rules as in 13.10, with messages) |
  | 409 `slot-taken` | Only `slot-available` failed, because the slot filled | `errors.appointmentStartTime`: "This time is no longer available." and the `readiness` extension |
  | 409 `duplicate-request` | Another request is open and no reason was sent (14.24) | `errors.duplicateReason` and the `duplicates` extension |
  | 409 `stale-version` | The draft changed since it was loaded | As in 4.6 |
  | 409 `not-a-draft` | Already submitted with another key, or past Draft | As in 4.6 |
  | 403, 404 | | As in section 4 |

**`GET /api/medical-requests/{id}/confirmation`**
- **Needs:** `medical-requests.view`. Only requests past Draft that the caller created; anything else, including a draft, answers 404. Team visibility comes with Team Requests and the detail page.
- **Access log:** `medical-request.viewed` (failing closed), with the crew member as subject, because the card shows the crew member.

```json
{ "id": 1924, "requestNumber": "IMC-REQ-2026-000001", "draftNumber": "MR-2026-000231",
  "status": "Requested", "submittedAt": "2026-12-07T09:30:12.418Z",
  "crewMember": { "id": 458, "name": "Santos, Jhiron D.", "employeeNumber": "CR-10456" },
  "purpose": { "id": 1, "name": "PEME (Pre-Employment Medical Examination)" },
  "services": [ { "id": 1, "name": "PEME" } ],
  "package": { "id": 3, "name": "Standard PEME Package – Seafarer (STCW / Flag State Compliant)" },
  "clinic": { "id": 7, "name": "HealthFirst Medical Center", "city": "Pasay City" },
  "appointment": { "date": "2026-02-20", "startTime": "09:00", "timeZoneId": "Asia/Manila" },
  "coverage": { "type": "CompanyCovered", "companySharePercent": null },
  "timeline": [ { "key": "submitted", "state": "completed", "at": "2026-12-07T09:30:12.418Z" },
                { "key": "clinic-confirmation", "state": "current", "at": null },
                { "key": "medical-procedure", "state": "upcoming", "at": null },
                { "key": "results-clearance", "state": "upcoming", "at": null },
                { "key": "completion", "state": "upcoming", "at": null } ],
  "readiness": { "schemaVersion": 1, … },
  "whatsNext": [ "clinic-schedule-confirmation", "results-and-evaluation", "fit-to-work-clearance" ] }
```

Texts for `timeline[].key` and `whatsNext[]` are the browser's (i18n), so the future detail page reuses the same keys.

**The post-submit lock.** After submission every draft endpoint refuses the request, as it already does for any non-draft (14.1):

| Endpoint | Answer |
|---|---|
| `PUT drafts/{id}`, `PUT drafts/{id}/service-coverage`, `PUT drafts/{id}/clinic-schedule`, `PUT drafts/{id}/review` | 409 `not-a-draft` |
| `POST drafts/{id}/attachments`, `PATCH` and `DELETE drafts/{id}/attachments/{aid}` | 409 `not-a-draft` |
| `POST drafts/{id}/submit` with a new key | 409 `not-a-draft` |
| `GET drafts/{id}`, `GET drafts/{id}/readiness`, `GET drafts/{id}/attachments…`, the content endpoint, `GET drafts/{id}/required-documents` | **Changed: 409 `not-a-draft`** for the caller's own submitted request (14.16, item 1), with the extension `request: { "id": 1924, "status": "Requested" }` so the browser can redirect (not a top-level `status`, which is the problem's HTTP status). Still 404 for anyone else's |

Reading the attachments of a submitted request needs the separate permission from 13.12 (question 3). That is a follow-up with the detail page.

### 14.13 Milestones, What's Next and the outbox event

**Milestone config** (Application, static). The timeline is built from the request's status history and this list:

| Order | `key` | Completed when the request has reached | Timestamp |
|---|---|---|---|
| 1 | `submitted` | `Requested` | The history row into `Requested` (or `RequestedAt` for demo requests) |
| 2 | `clinic-confirmation` | `Scheduled` | The history row into `Scheduled` |
| 3 | `medical-procedure` | `InProgress` | Likewise |
| 4 | `results-clearance` | `ForReview` | Likewise |
| 5 | `completion` | `Completed` | Likewise |

- "Reached" follows the stage order Requested < Scheduled < InProgress < ForReview < Completed.
- The first milestone not completed is `current`; the rest are `upcoming`.
- A `Cancelled` request: every unreached milestone is `upcoming`, and no milestone is `current` (not used yet).

**What's Next config:** `clinic-schedule-confirmation`, `results-and-evaluation`, `fit-to-work-clearance`. A static list in Application, returned as keys.

**The outbox event** (`Type` `MedicalRequestSubmitted`, `PayloadVersion` 1). It carries IDs only: no names, numbers, remarks or file names.
```json
{ "medicalRequestId": 1924, "clientId": 3, "clinicId": 7, "crewMemberId": 458, "submittedBy": 12,
  "submittedAt": "2026-12-07T09:30:12.418Z", "attachmentIds": [ 41, 42, 43, 44 ] }
```
`attachmentIds` are the included, not-deleted attachments at submission, so the clinic hand-off knows which files belong to the request.

### 14.14 Audit

- **Success, in the submission transaction:** the change-history interceptor writes the `MedicalRequests` update. It records `Stage` Draft → Requested, `SubmissionNumber`, `RequestedAt`, `SubmittedBy`, `SubmissionAttested` true and the snapshot. If the audit can't be written, the submission isn't either. The inserts of the `MedicalRequestStatusHistory` row and the outbox message are in the change history of the same save.
- **Denied (403):** `access.denied`, as today.
- **Refused attempts:** a new access-log event, `medical-request.submit-refused`, with `Detail` such as `draft 1924: not-ready (required-documents, slot-available)`, `draft 1924: slot-taken` or `draft 1924: attestation-required`.
  - The application decides the detail (`SubmitResult.Refusal`), and the API writes it **outside** the transaction, after the rollback. The application layer has no logger, and the existing access events are written by the API.
  - If writing it fails, the answer stays the same and the error goes to the server log, as with `access.denied`.
  - It never contains names, file names or the idempotency key.
  - `stale-version` and replays aren't logged as refusals.

### 14.15 Frontend

- **Addresses (no router package).** A small `appRoute.ts` reads `window.location.pathname`:
  - `/medical-requests/{id}/submitted` opens `SubmittedPage`;
  - `/medical-requests/{id}` opens `RequestDetailPlaceholder`;
  - anything else keeps today's menu-key pages, including `?draft=`.

  Navigation uses `history.pushState` or `replaceState`, plus a `popstate` listener. The server already serves `index.html` for these paths.
- **On success,** `history.replaceState` changes the address from `/?draft={id}` to `/medical-requests/{id}/submitted`, and the wizard's form state is cleared. Back therefore never returns to the editable wizard, and nothing can be resubmitted. A refresh reloads the page from `GET {id}/confirmation`.
- **A submitted request opened in the wizard** (`?draft={id}` answers 409 `not-a-draft`) is replaced by its submitted page.
- **Errors:**
  - `not-ready`: the failed rules, each with an Edit link to its step.
  - `slot-taken`: an explanation, plus a link that opens Step 3 with the time cleared.
  - `duplicate-request`: the open requests, linked, and a field for the reason (14.24).
  - A network error or timeout: Retry, with the same key.
  - `stale-version`: the same "Reload draft" banner as earlier steps.
- **Texts:** under `medicalRequests.create.submit.*`. The status labels, milestones and What's Next texts are config keyed by the API's values.

### 14.16 Changes to what earlier steps built (need approval)

1. **`GET drafts/{id}`** (and the other draft reads in 14.12) answers **409 `not-a-draft`**, with `{ id, status }`, instead of 404 for the caller's own submitted request, so the wizard can redirect. Another user's or client's request still answers 404.
2. **`MedicalRequestStage`** gains `Cancelled`, and the dashboard's open-request queries exclude it (it has no rows yet, so no figure changes).
3. **`RequestNumberCounters`** gains `Series`, and its unique key becomes (`ClientId`, `Series`, `Year`). The draft-number statement adds `Series = 'MR'`; draft numbers don't change.
4. **The migration backfills `SubmissionNumber`** for existing demo requests past Draft (14.4), and the demo seeder gives new demo requests one.
5. **Frontend:**
   - The wizard footer's buttons come from step config (Module 4).
   - `useDraftSaving` and the wizard handle 409 `not-a-draft` on load by redirecting.
   - `App` gains the two path-based pages (14.15).
6. **The draft Request Summary** keeps showing the `MR` number. After submission, the `IMC-REQ` number is shown as the Request ID.

### 14.17 Decisions to approve

1. **Two-state Step 5 (14.2):**
   - the attestation wording "I confirm the details are correct and the crew member has been informed.";
   - after submitting, Cancel, Save as Draft and Previous are hidden.

   Approve?
2. **Status model (14.3):** map onto the existing stages (`Requested` = Submitted – For Clinic Confirmation) and add only `Cancelled`? Or rename `Requested` to `SubmittedForClinicConfirmation`?
3. **Request number (14.4):** option (b), `MR` as the draft number and `IMC-REQ-yyyy-nnnnnn` at submission, with existing demo requests numbered by the migration. Approve?
4. **Double booking (14.5):** request row lock, then advisory slot lock, then the readiness recount, with no capacity table and no `Appointments` row. Approve?
5. **Idempotency (14.6):** the key is stored on the request, only successes are replayed, and a different key answers 409 `not-a-draft`. Approve?
6. **Outbox (14.7):** the minimal `OutboxMessages` table, no dispatcher, and an IDs-only payload. Approve?
7. **Banner wording (14.8):** the honest message, or the mockup's text?
8. **Snapshot (14.9):** a `jsonb` column with rule keys and outcomes only. Approve?
9. **Permission (14.10):** a new `medical-requests.submit` code. Administrator gets it automatically through its "every permission" definition. Medical Officer and Crewing Officer **do not**, so they can't submit until you grant it. Approve? Or also grant it to those two roles (a grant change), or put submission under `medical-requests.create` with no new code?

**Answers (2026-12-07):** all nine as recommended:
1. Two states, with the attestation wording above and the post-submit footer hidden.
2. Statuses mapped onto the existing stages, with `Cancelled` added.
3. Option (b): `MR` draft number, `IMC-REQ` final number.
4. Row lock, then the slot lock, then the readiness recount.
5. The key stored on the request, with only successes replayed.
6. The minimal outbox.
7. The honest banner wording.
8. A `jsonb` snapshot.
9. `medical-requests.submit` for Administrator only. *(Medical and Crewing Officer since 2026-12-25: medical-request-lifecycle.md.)*

The changes in 14.16 are approved.

### 14.18 As built: Module 1 (domain and application)

- **Domain:**
  - `MedicalRequestStage.Cancelled`.
  - `SubmissionNumber` (`IMC-REQ-{yyyy}-{nnnnnn}`, at most 25 characters).
  - `MedicalRequestStatusChange` (the history row).
  - `Messaging/OutboxMessage`.
  - Module 2 made both standard `AuditableEntity` tables with `int` ids (14.19).
- **`MedicalRequest`:**
  - gains the submission fields and `StatusHistory`;
  - `CanTransition` holds the lifecycle table (forward moves, and cancelling before the exam);
  - `Submit(SubmissionDetails)` allows only Draft → Requested, needs the attestation, a valid number, a key, the submitter and the snapshot, and appends the history entry;
  - the Step 1–3 updates already refused non-drafts, and still do.
- **Application** (`Submission.cs`):
  - `SubmitMedicalRequestService` runs the order of 14.5 over `ISubmissionStore` and `ISubmissionSession`, which Module 2 implements.
  - **Replays:** a replay is answered before the body is checked, and again under the row lock.
  - **Year of the final number:** the client's today.
  - **Readiness:** the snapshot is `SubmissionReadinessSnapshot`, named apart from the crew's `ReadinessSnapshot`.
  - **Outbox event:** `MedicalRequestSubmittedEvent`.
- **Application** (`SubmissionConfirmation.cs`):
  - `RequestMilestones` and `WhatsNextItems` (the config);
  - `RequestTimeline.Build` (history plus config; a demo request without history uses `RequestedAt` for "submitted");
  - `SubmissionConfirmationView` and `ISubmissionConfirmationStore`.
- **Other:**
  - **Access event:** `medical-request.submit-refused`.
  - **Dashboard:** excludes `Cancelled` with `Draft` (14.16, item 2).
  - **EF:** the new members and `MedicalRequestStatusChange` are ignored by EF until Module 2's migration, so there are no pending model changes.
- **Tests:** 63 new unit tests (transitions, `Submit`, the number format, the command's order, replays, attestation, the readiness gate, slot taken, the snapshot and outbox JSON, the timeline). 443 unit and 224 integration tests pass.

### 14.19 As built: Module 2 (database)

**Migration `20261207071548_Submission`:**
- **`MedicalRequests`:**
  - gains `SubmissionNumber` (varchar(25)), `SubmittedBy`, `SubmissionAttested` (default false), `SubmissionIdempotencyKey` (uuid) and `ReadinessSnapshot` (jsonb);
  - a unique index on (`ClientId`, `SubmissionNumber`);
  - check `CK_MedicalRequests_SubmissionNumber`: a final number exactly when past Draft, in the `IMC-REQ` format;
  - check `CK_MedicalRequests_Submission`: submitter, key and snapshot together, only with the attestation and past Draft; requests without a submitter are never attested.
- **`RequestNumberCounters`:**
  - gains `Series` (`MR` by default; check `MR` or `IMC-REQ`);
  - the unique key becomes (`ClientId`, `Series`, `Year`);
  - the draft-number statement now names the series.
- **`MedicalRequestStatusHistory`:**
  - the table of 14.11, with a foreign key to the request (`ClientId`, `MedicalRequestId`), `Restrict`;
  - an index on (`ClientId`, `MedicalRequestId`, `ChangedAt`);
  - check: `FromStatus` differs from `ToStatus`;
  - the trigger `TR_MedicalRequestStatusHistory_AppendOnly`.
- **`OutboxMessages`:**
  - the table of 14.7, with `IX_OutboxMessages_Pending` (`OccurredAt` where `ProcessedAt` is null);
  - checks: `PayloadVersion` ≥ 1, `Attempts` ≥ 0.
- **Backfill:** existing requests past Draft get `IMC-REQ` numbers by client and year of `RequestedAt` (client time zone), in request order, and the `IMC-REQ` counters are set to match. This runs before the checks are added.
- **`Down`:** deletes the `IMC-REQ` counters before the old (`ClientId`, `Year`) index returns.

**Changes outside the migration:**
- **Runtime rights:** `DatabaseMigrator` adds `MedicalRequestStatusHistory` to the append-only tables, so the runtime account gets no `UPDATE` or `DELETE` on it. Existing grants are unchanged.
- **Demo seeder:** gives every demo request its final number in the same order as its draft number, and both counters.

**Stores** (Infrastructure, registered with the services):
- **`SubmissionStore`:**
  - `BeginAsync` opens the transaction on the scoped DbContext, so the readiness check reads inside it.
  - It locks the caller's request row (`SELECT … FOR UPDATE`) and loads it under the lock.
- **The session:**
  - `LockSlotAsync`: `pg_advisory_xact_lock(hashtextextended('slot:{client}:{clinic}:{date}:{HH:mm}', 0))`.
  - `NextSubmissionNumberAsync`: the `IMC-REQ` counter.
  - `CommitAsync`: `MedicalRequest.Submit`, the outbox message, one save, commit.
  - Disposing without a commit rolls back and clears the change tracker.
- **`SubmissionConfirmationStore`:** the caller's own request past Draft, with names, services, package, clinic, appointment, coverage, snapshot and history.

**Verified (2026-12-07):**
- **Real-PostgreSQL tests:** 70 pass on the throwaway PostgreSQL 18 server (7 new), as the runtime account. The new ones cover:
  - a submission's number, history, outbox payload (ids only, the four attachment ids) and change history in one transaction;
  - replay, another key, and draft edits and uploads refused afterwards;
  - the confirmation (another user and a draft see nothing);
  - **two parallel submissions for the last place: exactly one succeeds, the other is `slot-taken`, and the slot holds exactly its capacity**;
  - a double click: one submission and one replay;
  - two tabs: one submission and one `not-a-draft`;
  - a refused submission saves nothing (stage, version, history, outbox and counter unchanged);
  - the history is refused updates and deletes, for the runtime account and the owner;
  - every demo request past Draft has a final number, and the checks hold.
- **Other checks:** 443 unit and 224 integration tests pass, there are no pending model changes, and the Release build passes.
- **Idempotent script, fresh database:** runs twice without errors.
- **Idempotent script, existing data:** applied to a throwaway database migrated and seeded by the code before Step 5 (971e075, 1,909 demo requests), it ran twice without errors:
  - every request past Draft got a final number, with no duplicates;
  - the `IMC-REQ` 2026 counter is 1,909;
  - each final number follows the same order as its draft number.

  The throwaway databases and the worktree were removed afterwards.
- **Developer database:** not migrated yet. That waits for your go-ahead (Module 3 or 5).

### 14.20 As built: Module 3 (API)

- **Permission:** `medical-requests.submit` (`Permissions.MedicalRequestsSubmit`), listed under Medical Requests after Create. Only Administrator has it, through its "every permission" definition; no other role was changed.
- **`SubmissionController`** (`api/medical-requests`, class-level `medical-requests.view`):
  - **`POST drafts/{id}/submit`** also needs `.create` and `.submit`. It reads the `Idempotency-Key` header and maps the service's outcome:

    | Outcome | Answer |
    |---|---|
    | Submitted | 200 with `SubmissionResult` |
    | Replayed | 200 with the first answer and `Idempotent-Replayed: true` |
    | Invalid, NotReady | 400 validation problem with `code` and, for not-ready, `readiness` |
    | SlotTaken | 409 validation problem: `errors.appointmentStartTime`, `code: slot-taken`, `readiness` |
    | StaleVersion, NotADraft | 409 `stale-version`, 409 `not-a-draft` |
    | NotFound | 404 |
  - **Refusals** (attestation, not ready, slot taken) go to the access log as `medical-request.submit-refused` after the transaction has ended, so a rollback can't lose them. The detail holds ids and rule keys only, e.g. `draft 1924: not-ready (required-documents)`. If that write fails, the error is logged without the detail and the refusal is still the answer, because nothing was saved or shown.
  - **Successes** are audited by the change history inside the submission's transaction.
  - **Denials** (403) are logged by the existing permission filter (`access.denied`, "needs medical-requests.submit").
  - **`GET {id}/confirmation`** needs only `.view`. It writes `medical-request.viewed` with the crew member as subject, failing closed, before anything is returned. A draft, or anyone else's request, answers 404.
- **The post-submit lock (14.16, item 1):**
  - `DraftProblems` builds the shared 409 `not-a-draft`.
  - `MissingDraftAsync` answers 409 with `request: { id, status }` only for the caller's own request past Draft (`ISubmittedRequests`, over `ISubmissionStore.FindAsync`). Otherwise the answer stays the endpoint's 404.
  - `GET drafts/{id}`, `/readiness`, `/attachments`, `/required-documents` and the content endpoint use it.
- **Attachment reads are draft-only now:** a submitted request's files are no longer served by the draft endpoints (found in this module). Reading them waits for the detail page and its own permission (13.12, question 3).
- **Tests:** `ApiFactory` registers `NoSubmissions` (no request visible), so the existing tests never reach a database. `SubmissionEndpointTests` has 27 tests: the real service over an in-memory store whose row and slot locks are semaphores. They cover:
  - success, including the history and outbox;
  - not-ready and slot-taken, each logged and saving nothing;
  - two drafts racing for the last place, with exactly one submitted;
  - replay, a new key, a stale version, a missing key and a missing attestation;
  - a refusal whose log write fails;
  - the 409 on every draft read for the owner, and 404 for a colleague;
  - another company;
  - a missing `submit`, `create` or `view` permission;
  - the confirmation's timeline and access log, a draft's 404, and failing closed.

**Verified (2026-12-07):**
- Release build: only the known ASP0000 warning.
- Tests: 443 unit, 251 integration and 70 real-PostgreSQL tests pass.
- No pending model changes.

### 14.21 As built: Module 4 (shared frontend components)

None of these import from `features/`, and every visible text comes from the caller (translated). They are in `components/feedback/`:

- **`SuccessBanner`:** a green banner with a headline and a message. Its headline takes focus when it first shows (`tabIndex={-1}`, no focus ring, since it isn't a control), which announces the outcome without a live region repeating it. Choose `h2` or `h3` to fit the page.
- **`VerticalTimeline`:** an `<ol>` of milestones in three states (`completed`, `current`, `upcoming`), the same names as the API's `timeline[].state`.
  - Each milestone has a label, an optional description and an optional time.
  - The current milestone has `aria-current="step"`.
  - Each state is read out as caller text, so it never depends on colour or shape.
  - The line to the next milestone is green after a completed one.
- **`CopyableValue`:** the value as selectable text, plus a copy button named by the caller.
  - "Copied" or a failure text is announced politely for two seconds.
  - If the clipboard isn't available (it needs a secure context), the failure text says so, and the value can still be selected by hand.
- **`StatusBadge`:** a rounded label with tones `neutral`, `info`, `success`, `warning` and `danger`, and an optional screen-reader prefix (for example "Status:").
  - The caller maps its status values to a label and a tone.
  - The text colours have at least 4.5:1 contrast.
  - Its classes are `ui-status-badge…`, so the Users page's own `.status-badge` is unaffected.
- **Footer from step config (14.16, item 5):**
  - A step may set `footer: { cancel?, back?, saveDraftPart? }`, and `stepFooter()` fills in the defaults: Cancel always, Previous except on the first step, and Save as Draft for the step's `draftPart`.
  - The Submit step sets `saveDraftPart: 'reviewAttach'`, so Save as Draft stays on Step 5 as on Steps 1–4 (14.2).
  - The submitted page (Module 5) uses `WizardFooter` with only the primary and secondary buttons.
- **The stepper and progress line after submission** need no change: the submitted page passes `currentIndex = steps.length` and `reachedIndex = steps.length - 1`, which shows every step as completed, and "Step 5 of 5" fills the bar.

**Verified (2026-12-07):**
- `npm run lint`, the type check and `npm run build` pass. There is no frontend test runner, and none was added (no new dependencies).
- Checked in headless Edge on a temporary page, deleted afterwards:
  - the banner headline is an `h2` with `tabindex="-1"` and takes focus;
  - the copy button has its name, and its status is an empty polite live region until used;
  - the badge prefix is visually hidden;
  - the timeline is a labelled `<ol>` with `aria-current="step"` on the current milestone and the state text on each one;
  - at 320 px the banner and the badges wrap.


### 14.22 As built: Module 5 (Submit step, submitted page, detail placeholder)

**Routes** (`routes/appRoute.ts`; there is no router package, so this is a small reader of `location.pathname`):
- `/medical-requests/{id}/submitted` opens the submitted page.
- `/medical-requests/{id}` opens the request detail placeholder.
- Both need `medical-requests.view`; without it the No access page is shown.
- `navigate(path, { replace })` changes the address and tells the app.
- Back from one of these pages to `/` returns to the start page, and choosing a menu item from them goes to `/`.

**Submitting** (`create/wizard/useSubmissionData.ts`, in the form context as `submission`):
- **Idempotency key:** one key per attempt, sent as `Idempotency-Key`.
  - It is kept only when no answer arrived (a network failure, or `unavailable`). Try again then sends the same key, and the API replays the first answer instead of submitting twice.
  - Any answer from the API ends the attempt; the next click makes a new key.
- **Double clicks:** a running flag ignores a second click while one is in flight, and the button is disabled while busy.
- **The Submit Request button** (the last step's primary) is shown only with `medical-requests.submit`. It is enabled only when:
  - the draft is saved;
  - Submission Readiness is ready;
  - the attestation is ticked;
  - nothing is saving or checking.
  
  Without the permission, a note explains why in place of the attestation.
- **Success:** the address is replaced with the submitted page (`replace`, so Back never returns to the wizard and never submits again). The new page loads the confirmation, so the form state is gone with the wizard.
- **Refusals,** each shown above the attestation:
  - **Not ready** (400 with `readiness`): the failed rules, each with a link to its step. The rail's readiness is updated from the answer.
  - **Slot taken** (409 `slot-taken`): explained, with "Choose another time". That clears the appointment time and opens Clinic & Schedule.
  - **Stale version** (409 `stale-version`): the same banner and Reload draft as earlier steps.
  - **Already submitted** (409 `not-a-draft` with `request`): "Open the submitted request".
  - **Network:** Try again with the same key.
  - **Forbidden** (403) and other errors: a message.
- **A submitted draft opened in the wizard** (`?draft={id}`): loading it answers 409 `not-a-draft` with `request`, and the wizard replaces the address with the submitted page.

**Step 5** (`steps/SubmitStep/`):
- `PreSubmitReview` shows the Step 4 review summary plus Documents & Remarks (Edit opens Step 4), the problem, and the attestation.
- The rail shows Submission Readiness. Its fix links leave out the step you are on.
- Save as Draft stays (saves the remarks, as on Step 4).

**Submitted page** (`submitted/SubmittedPage.tsx`):
- **Content:** the stepper with every step completed and "Step 5 of 5", the success banner (focused), the request card (number with copy, details, status badge, submitted time), and the Next Steps timeline from the API.
- **Footer:** Create Another Request (a fresh wizard) and View Request & Tracking (shown once loaded).
- **Rail:** Request Insights (the readiness snapshot taken at submission: rules-based, not AI) and What's Next (what happens to this request; no notifications are promised, since none are sent yet).
- **Refresh** loads it again from `GET /api/medical-requests/{id}/confirmation`, which is audited as `MedicalRequestViewed`.
- **Errors:** a request that isn't available (another user's, or not submitted) shows "not available", the same answer for both. Other errors offer Try again.

**Detail placeholder** (`detail/RequestDetailPlaceholder.tsx`):
- It shows the number and status from the confirmation, says tracking is coming, and links back to the submitted page.
- AppShell marks "My Requests" as active.

**Changes to earlier work:**
- `WizardFooter`'s `primary` is optional.
- `StepProps` gains `currentStepId`.
- `ReviewGroup` is exported from `ReviewSummary`.
- The rail on Step 5 is Submission Readiness (was the AI assist panel).
- `ApiProblem` carries `submitted` (from a 409's `request`).
- The mock services refuse draft calls on a submitted request as the API does.
- The unused `StepPlaceholder.tsx` is deleted.

### 14.23 As built: Module 6 (verification)

**Checks (2026-12-07):**
- `dotnet build ImmunoCare.slnx -c Release` succeeds, with only the known ASP0000 warning.
- Tests: 443 unit, 70 database (PostgreSQL 18) and 251 integration tests pass.
- `dotnet ef migrations has-pending-model-changes` reports no changes.
- Frontend: `npm run lint`, `tsc -b` and `npm run build` pass.

**Browser checks against the local API** (visible Edge, the user signing in; requests marked "E2E test draft (Step 5…)" in the dev database). Two runs, 28 and 33 checks: all pass except one console check, which caught an expected 409 (see Known behaviour).
- **Submitting end to end:** Steps 1→5. Save as Draft stays on Step 5. Submit Request is disabled until the attestation is ticked.
  - A double click sends one request.
  - The address becomes `/medical-requests/{id}/submitted`, showing the number (`IMC-REQ-…`), the status "Submitted – For Clinic Confirmation", the submitted time and the timeline, and focus moves to the banner.
  - The API's confirmation matches.
- **No duplicates:**
  - A retry with the same Idempotency-Key replays the answer (`Idempotent-Replayed: true`, same number).
  - A new key is 409 `not-a-draft`.
  - Every submitted request has its own number.
- **Blocked without the attestation:** the button is disabled, and the API answers 400 `attestation-required` (audited as a refusal).
- **Blocked while readiness fails** (a required document excluded in another tab):
  - the refusal lists the failed rule with a link to its step;
  - Submit Request disables, and the rail says not ready;
  - nothing is submitted.
- **Two tabs on one draft:** one submits. The other gets "already submitted (for example in another tab)" with a link that opens the submitted page.
- **Slot taken by another request** (MetroHealth, 3 per slot: three other requests filled it):
  - the refusal explains it and nothing is submitted;
  - "Choose another time" opens Clinic & Schedule with the time cleared and the taken time shown as full;
  - a new time is saved, and the request submits.
- **After submitting:** draft edits (409 `not-a-draft`) and uploads (409) are refused.
- **Navigation:**
  - The submitted page survives a refresh.
  - Back never returns to the wizard or submits again.
  - The old `?draft=` link opens the submitted page.
  - View Request & Tracking opens the placeholder.
  - Create Another Request opens an empty Step 1.
- **Audit:** the access log records each confirmation read as `medical-request.viewed` against the crew member, and each refusal as `medical-request.submit-refused` with its code. None carries file names.

**Fixed during verification:**
1. **A "not ready" refusal didn't refresh Step 4.** Files changed in another tab stayed as first loaded, so the fix link opened a Step 4 that disagreed with the rail. The refusal now also reloads the file list and the required-document checks (`MedicalRequestFormProvider`).
2. **"Choose another time" didn't refresh the clinic's cached times.** Step 3 showed the taken time as still free until its own save was refused. It now drops the clinic's cached days and times first (`clinicSchedule.refresh`), as Step 3 already does after its own slot-taken refusal.

**Known behaviour (unchanged, outside Step 5):**
- **Every full page load signs in again.** Tokens are kept in memory only, so a refresh or a typed address goes through the sign-in redirect.
- **Back across such a load** can land on the page the sign-in returns to (seen once as the submitted page itself), rather than the page before it. The forward entry may be dropped.
- Neither case opens the wizard or submits again.
- **Choosing Create Request in the menu while the wizard is open** keeps the open draft (it doesn't start a new one). Create Another Request on the submitted page starts a fresh wizard.
- **The browser logs a 409 when an old wizard link** (`?draft=` of a submitted request) is opened before it redirects. This is expected, and not an app error.

### 14.24 The duplicate warning (2026-12-31)

**Why:** a full test of the system could submit three requests for the same crew member, purpose, clinic and time. Nothing told the requester or the approver.

**Rule:** a request is a possible duplicate when another one for the **same crew member and purpose** is still open: past Draft, and not Completed, Rejected or Cancelled. The clinic and time don't matter, because a second booking elsewhere costs just as much. It is a **warning, never a block**: a second request can be right.

**The requester:**
- The first Submit answers 409 `duplicate-request` and saves nothing. `duplicates` lists each open request (id, number, status, clinic, date, time).
- Requests the requester may not open are only counted (`hidden`): no number, status or clinic.
- Submitting again with `duplicateReason` (up to 500 characters) goes through. The reason is kept as the note of the Draft → Pending Approval history entry, so no new column was needed. A reason sent when nothing else is open is not kept.
- The refusal is written to the access log as `draft {id}: duplicate-request`.

**The approver:** the Approval Summary has a new item, "Other open requests" (`duplicate`), with the numbers the approver may open and the requester's reason. A duplicate is a warning, so the suggestion becomes Review and **bulk approval skips the request**: it is opened and decided by itself. Both requests of a pair show the warning.

**At the same moment:** submissions for one crew member and purpose are serialised with `pg_advisory_xact_lock`, always after the slot lock, so of two submitted at once the second sees the first.

**Not covered:** changing the crew member or purpose of a submitted request, and requests submitted before this change, have no reason to show. The approver still sees the warning for them.

### 14.25 Discarding a draft (2026-12-31)

**Why:** a draft could not be removed, so mistakes stayed in My Requests, with their files, for good.

**The requester:** Discard Draft is at the top of the wizard once the request is saved as a draft. It asks first, then returns to My Requests. No new permission: it needs `medical-requests.view` and `medical-requests.create`, like saving.

**`DELETE /api/medical-requests/drafts/{id}`**
- 204 when the draft is deleted; 404 for another user's or an unknown draft; 409 `not-a-draft` for a submitted request, which is cancelled instead; 409 `stale-version` when one of its files changed at the same moment.
- It takes the same row lock as an upload and a submission, so a request can't be submitted and discarded at once.

**It is a real delete, not a `Cancelled` status.** The draft goes with its services, attachments (also those removed earlier) and its link to a renewed record; the files are deleted from storage afterwards. Crew medical record drafts work the same way. Reasons:
- The database requires a final number and a submission time for everything past Draft, and a draft has neither.
- Drafts are private to their creator, and every list and count treats "not a draft" as visible to others.
- Health data that nobody needs should not be kept.

**What stays:** the change history has a Delete entry with who, when and the old values (file names and storage keys masked, as always). The draft's `MR-` number is not used again.

**A draft made by reopening a cancelled request:** discarding it lets the cancelled request be reopened again.
