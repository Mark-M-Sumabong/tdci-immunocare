# Create Medical Request: Step 1 and Drafts (API Contract)

| | |
|---|---|
| **Status** | Contract accepted with the proposed answers to section 7 (2026-12-05). Modules 1–2 committed in b466eb5, Module 3 (API) in 96501fa, Module 4 in 587f948, Module 5 in c58f25b. Module 6 (Step 1 form) built, awaiting review; uncommitted. Frontend modules are documented in [docs/modules](../modules/README.md#create-medical-request) |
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

**Soft delete:** the repository has none (people are deactivated with `IsActive`), and no delete or discard action is in scope. Discarding a draft becomes the `Cancelled` status later, so no soft-delete column is added now.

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
| `Cancelled` | Withdrawn or discarded | Later |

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
