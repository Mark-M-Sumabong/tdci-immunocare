# Medical Request: Request Full Details page

> For the whole lifecycle at a glance (statuses, permissions, sensitivity, outbox events, how to add a stage layout), start with the [lifecycle overview](medical-request-lifecycle.md). This document holds the detailed decisions, contracts and verification for each stage.

The page at `/medical-requests/{id}`: a header, a crew and request summary strip, a six-step workflow tracker, routed tabs, and the Overview tab. The other seven tabs are placeholders. The design follows `medical-request-draft.md` (the wizard, Steps 1–5) and reuses what it built.

**Status:** Module 0 approved on 2026-12-07: all nine decisions as recommended, including the Step 5 change (decision 1). The summary PDF is postponed (`TODO(pdf)`). Modules 1–7 built and verified on 2026-12-08 (section 7); verification steps in section 8.

## 1. Audit of the repository (2026-12-07)

| The task asks for | What the repository has | Used as |
|---|---|---|
| `AGENTS.md` | Doesn't exist | The conventions in `medical-request-draft.md` section 1 |
| Level 3 Feature evaluator, module availability | `[RequirePermission]` with permission codes defined in code (`Permissions.cs`) | The same, as for Steps 1–5 |
| Trusted company scope, ownership | The `ClientId` query filter from the token, plus same-client foreign keys | The same; another company's request answers 404 |
| `ReadOnlyDetailList` | Doesn't exist (`ReviewGroup` is inside the wizard feature) | A new shared `KeyValueCard` (Module 4); the wizard stays unchanged |
| `FileListItem` | `FileRow` in `components/files/FileList.tsx` | `FileRow` |
| `VerticalTimeline`, `StatusBadge`, `CopyableValue` | `components/feedback/` | Reused |
| Status history, readiness snapshot, confirmation endpoint | `MedicalRequestStatusHistory`, `MedicalRequests.ReadinessSnapshot` (`jsonb`), `GET {id}/confirmation` | Reused |
| Approvals | A `medical-requests.approve` permission (Administrator, Medical Officer) and an "Approvals" menu item that opens "coming soon". No approval status, entity or screen. | Decision 1 |
| An approver such as "HR Manager" | No such role. The roles are Administrator, Medical Officer, Crewing Officer and Viewer. | Decision 1 |
| A working calendar with holidays | None. Working days are Monday–Friday in code (`ScheduleWarnings.AddWorkingDays`). Clinics have their own closure days, and each client has `TimeZoneId` (Asia/Manila). | Decision 2 |
| SLA settings | None | Decision 2 |
| Employee photos | None: `CrewMember` has no photo, and there is no store or endpoint | Decision 4 |
| A PDF library | None (backend: EF Core, Npgsql, OpenIddict, OpenTelemetry, Dapper) | Decision 6 |
| Dapper for read models | Referenced by Infrastructure | Allowed for the detail queries (Module 2) |
| Crew role, vessel, employment status | `CrewMember.Position`, `IsActive`; the vessel and joining date come from the request's `CrewDeployment` | The summary strip |
| "Requested By" | The request's requesting unit (e.g. "HR – Manning & Deployment") | Creation details and the timeline's first "By" |

## 2. Decisions to approve

### Decision 1: the approval step and status model (this changes Step 5)

**Today:** submission moves the request Draft → `Requested`. After that come `Scheduled`, `InProgress`, `ForReview`, `Completed` and `Cancelled`. Statuses are stored by name.

**Proposal:** add three statuses and keep the existing ones (no renames of the existing names except `Requested`, below):

| Status (stored name) | Shown as | Milestone it completes |
|---|---|---|
| `Draft` | Draft | — |
| `PendingApproval` (new) | Pending Approval | Request Created |
| `Approved` (new) | Approved | Approved |
| `Scheduled` | Clinic Scheduled | Clinic Scheduled |
| `InProgress` | Medical Examination | Medical Examination |
| `ForReview` | Results & Clearance | Results & Clearance |
| `Completed` | Fit-to-Work / Final | Fit-to-Work / Final |
| `Rejected` (new) | Rejected | — (ends the request) |
| `Cancelled` | Cancelled | — (ends the request) |

The task's suggested names (`ClinicScheduled`, `InExamination`, `ResultsUploaded`, `Cleared`) map onto the existing `Scheduled`, `InProgress`, `ForReview` and `Completed`. Renaming those would change stored data and the dashboard for no gain, so only the labels change.

**Transitions:** Draft → PendingApproval (submission). PendingApproval → Approved, Rejected or Cancelled. Approved → Scheduled or Cancelled. Scheduled → InProgress or Cancelled, or back to Approved when an approved reschedule moves it to another clinic (medical-request-actions.md, X-4). Then InProgress → ForReview → Completed, as today. Only submission is built here; the approval workflow is out of scope.

**What happens to `Requested`:** the migration changes every stored `Requested` to `PendingApproval`, both on requests and in the status history (`FromStatus`, `ToStatus`), and the enum member is removed. This affects the demo requests and the requests submitted while testing Step 5. The alternative is to keep `Requested` and only show it as "Pending Approval", but the stored name would then mean something different from what it says.

**The approver:** a role, not a person. Anyone holding `medical-requests.approve` can approve: today that is Medical Officer and Administrator. The page names the approver by the roles that hold the permission in that client (Administrator left out), e.g. "Medical Officer". The mockup's "HR Manager" doesn't exist; renaming or adding a role is a grant change and not proposed. **Four-eyes rule:** the person who submitted a request can't approve it (used by the Next Action card's "your turn" now, and by the approval workflow later).

**The clinic slot:** a request waiting for approval keeps its slot (it is counted as booked today, as every non-draft request is), so approval can't lose it. `Rejected` and `Cancelled` requests release their slot; today `Cancelled` is still counted, which Module 1 fixes. Nothing sets either status yet.

**The Step 5 change this needs (needs approval):**
1. **Submission:** sets `PendingApproval` instead of `Requested` (domain, submit service, store, tests).
2. **Outbox:** submission still writes `MedicalRequestSubmitted`, ids only (it is what an approver notification will use later). The clinic hand-off moves to a future `MedicalRequestApproved` event, written by the approval workflow. Nothing consumed either event then (the [outbox dispatcher](outbox-dispatcher.md) now tells people in the app), so `TODO(clinic-integration)` moves from submission to approval.
3. **Texts:**
   - the success banner: "The request has been submitted and is waiting for approval."
   - What's Next: approval, then clinic scheduling, the examination, results and clearance
   - the status label: "Pending Approval"
4. **Timeline:** the confirmation page's timeline uses the six milestones below instead of its five, so Step 5 and the detail page show the same steps.
5. **Dashboard:** what it counts as "Requested" (open, not yet booked) becomes PendingApproval + Approved.
6. **Mocks and the frontend's status type:** follow these changes.

### Decision 2: SLA rules

1. **When the clock starts:** at approval, as the mockup says ("5 working days (from approval)"). Before approval the SLA status is **Not Started**, and Remaining shows "Starts at approval". The mockup's "On Track, 1.2 days" before approval doesn't fit its own rule, so it isn't copied.
2. **The target:** a number of working days per purpose. This is a new nullable column `MedicalRequestPurposes.SlaTargetWorkingDays`, defaulting to 5 in code when it is empty. It is per purpose, not per package: the mockup states one SLA per service/purpose, and packages already carry their own turnaround.
3. **The due time:** the end of the Nth working day after the approval day, in the client's time zone (Asia/Manila). The approval day itself doesn't count. If approval falls on a weekend or holiday, counting starts from the next working day.
4. **Working days:**
   - Monday to Friday, except the client's holidays: a new `ClientHolidays` table with `ClientId`, `Date` and `Name`.
   - The Philippine regular holidays for 2026 are seeded as development data, editable later:
     - Jan 1 (New Year's Day);
     - Apr 2 (Maundy Thursday) and Apr 3 (Good Friday);
     - Apr 9 (Araw ng Kagitingan);
     - May 1 (Labor Day);
     - Jun 12 (Independence Day);
     - Aug 31 (National Heroes Day);
     - Nov 30 (Bonifacio Day);
     - Dec 25 (Christmas Day);
     - Dec 30 (Rizal Day).
   - **Left out until confirmed:** Eid'l Fitr and Eid'l Adha (proclaimed each year), and the special non-working days (e.g. Aug 21, Nov 1, Dec 8, Dec 24, Dec 31).
   - The task's `CompanyWorkingCalendars` table isn't needed while every client works Monday to Friday. It can be added later without changing the holiday table.
   - Step 3's turnaround warning keeps its Monday–Friday rule (unchanged wizard).
5. **Remaining time:** the working time from now until the due time, in days with one decimal, rounded down. Each working day counts as a whole day, so 14:24 on a Tuesday with the due time at the end of Wednesday is 1.4 days. After the due time it is "Overdue by n days", counted the same way. It is worked out on the server only, at the time of the request, with an injected clock.
6. **The statuses:**

   | SLA status | When |
   |---|---|
   | `NotStarted` | Not approved yet (PendingApproval) |
   | `OnTrack` | Started, not finished, and not At Risk |
   | `AtRisk` | Started, not finished, and the remaining time is at most 1 working day or at most 20% of the target, whichever is larger |
   | `Breached` | Not finished by the due time, or finished after it |
   | `Met` | Finished (Completed) by the due time |
   | `NotApplicable` | Rejected or Cancelled |

   The task lists four statuses; `Met` and `NotApplicable` are added so a finished or ended request doesn't show a misleading On Track. The SLA stops at `Completed` (Fit-to-Work / Final).
7. **Estimated completion:**
   - with an appointment: the appointment date plus the package's typical turnaround (working days, holidays included);
   - otherwise, after approval: the SLA due date;
   - before approval: none ("After approval").

### Decision 3: allowed actions (buttons only; the logic is `TODO(actions)`)

No new permission codes, so no grants are needed. One policy function decides, using the status, the viewer's permissions and whether the viewer created the request:

| Action | Allowed when |
|---|---|
| Edit Request | Status `PendingApproval`, and the viewer created the request and has `medical-requests.create`. After approval, editing would need a change-request flow (later), so the button is hidden. |
| Escalate | The request is open (PendingApproval, Approved, Scheduled, InProgress or ForReview), and the viewer either created it (with `medical-requests.create`) or has `medical-requests.approve` |
| Cancel | PendingApproval, Approved or Scheduled (before the examination, as the existing transition rules say), and the viewer either created it (with `medical-requests.create`) or has `medical-requests.approve` |

What "Edit Request" will mean: while the request is pending approval, reopening the request for changes and resubmitting, with its approval reset. That is for the later actions task; for now each button opens a "Coming soon" dialog.

### Decision 4: crew photo

No photo store or endpoint exists. The page shows initials, with `TODO(photo)`. No photo endpoint is added.

### Decision 5: documents ("Request Form (PEME).pdf")

Only uploaded attachments are listed, with `TODO(request-form-pdf)`. A generated request form needs a PDF library (decision 6) and a template signed off by the business. Generating it from the stored data at submission would be the natural place later.

**What "at request creation" means:** the attachments marked "Include in request" when the request was submitted. Attachments are locked at submission, so their current state is their state at submission.

### Decision 6: Print and Download Summary (PDF)

- **Print:** a print stylesheet only (Module 4). The browser's own "Save as PDF" also works from it.
- **Download Summary (PDF):** recommended **postponed** with `TODO(pdf)`, the button hidden behind a frontend flag (`features.requestSummaryPdf`, off). Two options if you want it now (each is a new dependency):
  - **PDFsharp + MigraDoc** (MIT licence up to version 6.2.4: free for any use; 6.5.0 and later are AGPL or commercial; layout written in code).
  - **QuestPDF** (a nicer API, but its Community licence is free only for organisations under USD 1M annual revenue, otherwise a paid licence).

> **Update (2026-12-16):** Download Summary (PDF) now prints the Request Details tab through the browser's print dialog, and `features.requestSummaryPdf` is removed (medical-request-details-tab.md, Q7). A server-side PDF stays postponed.

### Decision 7: audit once per page load

- `GET /api/medical-requests/{id}` (the page frame) writes `medical-request.viewed`, with the detail `request {id}: detail` and the crew member as subject, before returning (fail closed, as Step 5).
- **Tab endpoints** (only Overview for now) write their own `medical-request.viewed` only if this user has no `medical-request.viewed` for this request in the last 30 minutes. This is one indexed lookup in the access log. Opening the page writes one entry. Switching tabs writes none. Someone calling a tab endpoint directly is still audited.
- **Document downloads are always audited**, as in Step 4 (`medical-request.attachment-downloaded`, never with the file name).
- **Denials** are audited on their own (`access.denied`), as everywhere.

### Decision 8 (not in the task): who can open a request

Today only the request's creator can read a submitted request. The page belongs to "My Requests", but approvers must also see requests they approve. **Proposal:** the creator, or anyone with `medical-requests.approve`, within the same client. Everyone else gets 404, the same answer as for another company's request, so the page doesn't reveal whether a request exists. A broader "Team Requests" visibility comes with that page.

### Decision 9 (not in the task): which tabs each user sees

Worked out on the server (`visibleTabs`). Everyone who can open the request sees Overview, Request Details, Documents, Process Tracking, SLA & Performance, Cost & Coverage and Notes & Communication. Audit Trail also needs `audit.view` (Administrator today). Cost & Coverage needs `medical-requests.view-cost` (granted to no role; Administrator through all permissions); without it the tab is not in `visibleTabs` (medical-request-cost-tab.md, E1, approved 2026-12-21).

The task's "ViewDocuments" action would be a new permission code. Without grants, only Administrator would have it, which would hide documents from the people who uploaded them. So documents follow the request's visibility instead. A separate code can be added later together with a decision about grants.

> **Update (2026-12-18):** the Documents tab is built (medical-request-documents-tab.md). It follows this decision: everyone who can open the request sees it, and clinical and clearance files stay restricted by `ClinicalAccess`.

## 3. Contract

All paths are under `/api/medical-requests`. They are authenticated and scoped to the client in the token. Every endpoint needs `medical-requests.view` and the visibility rule of decision 8. Anything else answers 404.

### 3.1 `GET /{id}`: the page frame

A draft answers `200` with only `{ "id", "status": "Draft", "draftNumber" }`, and the client opens it in the wizard (`/?draft={id}`). The view isn't audited, because the wizard's draft read audits it. Otherwise:

```json
{
  "id": 1945,
  "status": "PendingApproval",
  "requestNumber": "IMC-REQ-2026-001925",
  "draftNumber": "MR-2026-001945",
  "crew": {
    "id": 8, "displayName": "Aquino, Alvin", "employeeNumber": "CRW-00815", "initials": "AA",
    "position": "Seafarer", "vesselName": "MV Ocean Star", "employment": "Active"
  },
  "servicePurpose": { "purpose": "PEME (Pre-Employment Medical Examination)", "services": ["PEME"] },
  "deployment": { "vesselName": "MV Ocean Star", "joiningDate": "2026-12-20" },
  "requestedAt": "2026-12-07T10:31:39Z",
  "targetCompletion": { "date": "2026-12-28", "workingDays": 14 },
  "sla": {
    "status": "NotStarted", "targetWorkingDays": 5, "startsAt": "approval",
    "startedAt": null, "dueDate": null, "remaining": null
  },
  "milestones": [
    { "key": "created", "state": "completed", "actualAt": "2026-12-07T10:31:39Z", "expectedOn": null },
    { "key": "approved", "state": "current", "actualAt": null, "expectedOn": null },
    { "key": "clinic-scheduled", "state": "upcoming", "actualAt": null, "expectedOn": null },
    { "key": "medical-examination", "state": "upcoming", "actualAt": null, "expectedOn": "2026-12-08" },
    { "key": "results-clearance", "state": "upcoming", "actualAt": null, "expectedOn": null },
    { "key": "fit-to-work", "state": "upcoming", "actualAt": null, "expectedOn": null }
  ],
  "allowedActions": ["edit", "escalate", "cancel"],
  "visibleTabs": ["overview", "request-details", "documents", "process-tracking", "sla", "cost-coverage", "notes"]
}
```

Field notes:
- **`crew`:**
  - `employment` is `Active` or `Inactive` (`CrewMember.IsActive`).
  - `vesselName` comes from the request's deployment, and is null without one.
- **`targetCompletion.workingDays`:** the working days from the submission date to the target date.
- **`sla.dueDate`:** the last working day of the SLA; it ends at the end of that day, Manila time. Null before approval.
- **`sla.remaining`:** `{ "days": 1.4, "overdue": false }` while the clock runs on an open request, otherwise null.
- **`milestones`:**
  - `actualAt` comes from the status history (when the status that completes the milestone was reached).
  - `expectedOn` (a date) is only filled where the data gives one: for Medical Examination, the appointment date, until the examination starts. It is never shown as if it had happened.
  - A Rejected or Cancelled request has the milestone it stopped at in the state `stopped`, and the rest `upcoming`.
- **`allowedActions`:** a subset of `edit`, `escalate` and `cancel` (decision 3).
- **`visibleTabs`:** decision 9.

### 3.2 `GET /{id}/overview`

```json
{
  "creation": {
    "requestNumber": "IMC-REQ-2026-001925", "requestedAt": "2026-12-07T10:31:39Z",
    "requestedBy": "HR – Manning & Deployment",
    "requestType": { "kind": "MedicalService", "otherText": null },
    "purpose": "PEME (Pre-Employment Medical Examination)", "vesselName": "MV Ocean Star",
    "priority": "Standard", "coverage": { "type": "CompanyCovered", "companySharePercent": null }
  },
  "initiation": {
    "callout": { "key": "pending-approval", "params": { "purpose": "PEME (Pre-Employment Medical Examination)", "approverRoles": ["Medical Officer"] } },
    "checklist": [
      { "key": "information-captured", "done": true },
      { "key": "priority-and-target-set", "done": true },
      { "key": "documents-listed", "done": true },
      { "key": "submitted-to-approval", "done": true }
    ]
  },
  "timeline": [
    { "key": "created", "state": "completed", "at": "2026-12-07T10:31:39Z", "expectedOn": null, "by": "HR – Manning & Deployment" },
    { "key": "approved", "state": "next", "at": null, "expectedOn": null, "by": null },
    { "key": "clinic-scheduled", "state": "after-approval", "at": null, "expectedOn": null, "by": null },
    { "key": "medical-examination", "state": "pending", "at": null, "expectedOn": null, "by": null },
    { "key": "results-clearance", "state": "pending", "at": null, "expectedOn": null, "by": null },
    { "key": "fit-to-work", "state": "pending", "at": null, "expectedOn": null, "by": null }
  ],
  "informationAtCreation": {
    "purpose": "PEME (Pre-Employment Medical Examination)",
    "targetCompletion": { "date": "2026-12-28", "workingDays": 14 },
    "slaTargetWorkingDays": 5, "slaStartsAt": "approval", "slaStatus": "NotStarted",
    "estimatedCompletion": null
  },
  "initialDocuments": [
    { "id": 77, "fileName": "Crew Information Sheet.pdf", "documentType": "Crew Information Sheet", "contentType": "application/pdf", "sizeBytes": 407 }
  ],
  "nextAction": { "key": "approval-required", "params": { "approverRoles": ["Medical Officer"] }, "yourTurn": false }
}
```

Field notes:
- **`requestType.kind`:** the stored enum, translated by the client (`medicalRequests.detail.requestType.*`).
- **The checklist comes from the stored snapshot and the status history, never from a live re-check:**
  - `information-captured` and `priority-and-target-set`: the snapshot's `request-details` and `service-coverage` rules passed;
  - `documents-listed`: `required-documents` passed;
  - `submitted-to-approval`: the history has a `PendingApproval` entry.
- **Timeline `state`:** `completed`, `next` (the current step, e.g. "Next step – Pending Approval"), `after-approval` (e.g. "Pending (After Approval)"), `pending`, or `stopped`.
- **Timeline `by`:**
  - the first step: the requesting unit;
  - later steps: the display name of the user who made the change.
- **Callout keys, one per status:** `pending-approval`, `approved`, `scheduled`, `in-examination`, `results-review`, `completed`, `rejected`, `cancelled`. The client builds the text from the key and its parameters.
- **Next action keys:**
  - `approval-required`: `yourTurn` if the viewer has `medical-requests.approve` and didn't submit it;
  - `awaiting-clinic-scheduling`;
  - `examination-scheduled` (with the date and clinic);
  - `awaiting-results`;
  - `clearance-review`: `yourTurn` with `medical-requests.approve`;
  - `none` (Completed);
  - `request-rejected`;
  - `request-cancelled`.
- **`initialDocuments`:** the attachments marked "Include in request", ordered by upload.
- **Audit:** this endpoint audits only as decision 7 says.

### 3.3 `GET /{id}/documents/{attachmentId}/content?disposition=inline|attachment`

Serves an included attachment of a submitted request that the viewer can open (decision 8). Same headers as Step 4's draft content endpoint: exact type, `nosniff`, `no-store`, sandbox CSP, and `filename*`. It is audited before streaming (`medical-request.attachment-viewed` or `-downloaded`, without the file name). The client fetches it as a blob with the normal bearer token, so no token or signed link is ever in a URL.

### 3.4 Not added

- `GET .../employees/{id}/photo` (decision 4).
- `GET /{id}/summary.pdf` (decision 6, unless approved).

### 3.5 Errors

- `401`: not signed in.
- `403 access.denied` (audited): signed in without `medical-requests.view`.
- `404`: anything outside the client, anything the viewer can't open (decision 8), an unknown id, and documents not included at submission.

## 4. Milestones (one configuration, shared with Step 5)

| Key | Completed when the status reaches | `actualAt` from |
|---|---|---|
| `created` | `PendingApproval` | the history entry Draft → PendingApproval (the submission time) |
| `approved` | `Approved` | the entry → Approved |
| `clinic-scheduled` | `Scheduled` | the entry → Scheduled |
| `medical-examination` | `InProgress` | the entry → InProgress |
| `results-clearance` | `ForReview` | the entry → ForReview |
| `fit-to-work` | `Completed` | the entry → Completed |

The current milestone is the first one not completed; the rest are upcoming. For requests migrated from `Requested`, `created` is completed with `RequestedAt`.

## 5. Routes (frontend)

| Route | Shows |
|---|---|
| `/medical-requests/{id}` | The detail page, Overview tab |
| `/medical-requests/{id}/{tab}` | The detail page with a tab: `overview`, `request-details`, `documents`, `process-tracking`, `sla`, `cost-coverage`, `notes` or `audit-trail` |
| `/medical-requests/{id}/submitted` | The Step 5 confirmation (unchanged; `submitted` is not a tab id) |
| `/medical-requests/mine` | The My Requests placeholder (breadcrumb and Back to List; any list filters stay in its query string) |

A tab that isn't in `visibleTabs` opens Overview instead, with the address corrected; it is never rendered. The sidebar highlights Medical Requests → My Requests.

## 6. Open questions

1. Who approves: is "Medical Officer" (the roles holding `medical-requests.approve`) the right approver, or should a role be renamed or added later (a grant change)?
2. Is the SLA target of 5 working days from approval to Completed right for every purpose, until it is configured per purpose?
3. Should Eid'l Fitr, Eid'l Adha and the special non-working days be in the seeded calendar?
4. Rounding: the remaining time is rounded down before the At Risk check. So, for example, 2.04 days left on a 10-day target shows as 2.0 and counts as At Risk. The intent is that the badge always agrees with the number shown.

## 7. Built so far

### Module 1: domain and application (2026-12-07)

**Statuses and transitions**
- The statuses and transitions follow decision 1.
- `MedicalRequest.HoldsSlot` decides which statuses keep a clinic slot.

**Pure rules in the application layer**
- `WorkingCalendar`, `SlaCalculator` and `RequestWorkflow` (the six milestones).
- `RequestActionPolicy` and `RequestDetailTabs`.
- `NextActionResolver` and `InitiationSummary`.

`RequestDetailService` turns the store's facts into the views in section 3.

### Module 2: infrastructure (2026-12-07)

**Migration `RequestDetail`**
- Adds the `ClientHolidays` table: `ClientId`, `Date` and `Name`. Each date is unique per client.
- Adds `MedicalRequestPurposes.SlaTargetWorkingDays`. It is nullable, and a check limits it to 1–60. Null means the default of 5.
- Adds the index `IX_AccessLogs_ClientId_UserId_Event_OccurredAt`, used by the recent-view lookup in decision 7.
- Renames every stored `Requested` to `PendingApproval`, on the requests and in their status history.
  - The history is append-only, so its trigger is switched off for those two updates and back on in the same transaction.
  - The change history records nothing for this data migration.
- Adds the ten 2026 holidays to every existing client on `Asia/Manila`. Other clients get none, so they work Monday to Friday.
- Down refuses to run once any request has been approved or rejected.
- **Idempotent:** a test runs the script twice over pre-existing `Requested` data and checks the trigger is back on.

**Demo seeder:** both demo clients get the same ten holidays.

**Reads**
- `RequestDetailStore` implements `IRequestDetailStore`.
- `WorkingCalendars` reads the client's time zone and holidays.
- `RequestViewHistory` checks the access log for a view of this request by this user in the last 30 minutes. It matches the detail prefix `request {id}:`.
- **EF queries instead of Dapper:**
  - Dapper was allowed in section 1, but the `ClientId` query filter only protects EF queries.
  - With Dapper, every hand-written query would need its own client condition, so one missing condition would leak another client's requests.
  - The access log isn't client-filtered, so its query names the client explicitly.

**Updating a developer database:** `dotnet run --project backend/src/ImmunoCare.Api -- --migrate`. Restart the API afterwards, because a build from before Module 1 can't read `PendingApproval`.

### Module 3: API, authorization and audit (2026-12-08)

**`RequestDetailController`** (all under `/api/medical-requests`, and all need `medical-requests.view`)
- **`GET {id}`:**
  - Answers the page frame.
  - For a draft the caller created, it answers only `{ id, status, draftNumber }`. That shows no personal data, so it isn't logged.
- **`GET {id}/overview`:** answers the Overview tab.
- **`GET {id}/documents/{attachmentId}/content?disposition=inline|attachment`:**
  - Serves a file only if it is included in a submitted request the caller can open.
  - Uses the same response headers as Step 4: `nosniff`, `no-store`, the attachment CSP, and an ASCII-safe file name.
- **Not allowed** (another user's request without approve, a draft's overview or files, an unknown id): 404, as if the request didn't exist. Nothing is logged.

**Audit (decision 7)**
- **The page frame** writes `medical-request.viewed` with the detail `request {id}: detail`, and the crew member as subject. It is written before the answer; if the write fails, the answer is a 500 and nothing is shown.
- **The overview** writes `request {id}: overview`, but only if this user has no view of the request in the last 30 minutes.
- **Files** always write `medical-request.attachment-viewed` or `-downloaded` with `request {id}, attachment {attachmentId}`. The file name is never logged.

**Permissions**
- `ICurrentPermissions` is `AccessTokenPermissions` in the API. It reads the same permission claims as `[RequirePermission]`, and grants nothing without a user and a client.
- `RequestDetailService` uses it to tell the store whether the viewer can approve, and to build the viewer's actions and tabs.

### Module 4: shared frontend building blocks (2026-12-08)

These are generic components with no built-in text. Every label comes from the page.

**`components/layout`**
- `PageHeader`: breadcrumbs, the h1, a meta slot and the actions. Its classes are `detail-header*`, so they don't clash with the older pages' `.page-header`.
- `EntitySummaryStrip` with `InitialsAvatar`.
- `KeyValueList` and `KeyValueCard`.
- `ActionCard`.

**`components/navigation`**
- `HorizontalWorkflowTracker`.
- `RoutedTabs`: links with `aria-current="page"`, not an ARIA tablist, because each tab has its own address.

**`components/feedback/InfoCallout`**

**`components/print.css`**
- Hides the top bar, the sidebar and anything marked `.print-hidden`.
- Shows anything marked `.print-only`.
- Keeps cards whole across page breaks.

### Module 5: page shell and Overview tab (2026-12-08)

**Routes** (`routes/appRoute.ts`)
- The `request` route carries the tab segment as written. The page checks it against `visibleTabs`.
- An unknown or hidden tab, or an explicit `/overview`, is replaced by `/medical-requests/{id}` (history replace).
- `/medical-requests/mine` is a placeholder (`TODO(my-requests)`). The breadcrumb and Back to List lead there.

**Data** (`services/requestDetailService.ts`, `detail/useRequestDetail.ts`)
- The frame loads once per page load. The page is keyed by request id only, so switching tabs keeps the frame and makes no new frame request.
- The Overview request starts only after the frame has loaded. The frame's `medical-request.viewed` entry is therefore already written, and the overview doesn't add a second one (decision 7).
- A draft answer sends the user to `/?draft={id}` (history replace).

**The page** (`detail/RequestDetailPage.tsx`)
- Header: breadcrumbs, the request number with a copy button, the status badge, and the allowed actions. Each action opens a "coming soon" dialog (`TODO(actions)`).
- Summary strip: crew initials (`TODO(photo)`), service and purpose, deployment, requested on, target completion, SLA status, and remaining time.
- The six-step tracker.
- The visible tabs. The other seven tabs show "coming soon".
- Footer: Back to List and Print. Download Summary (PDF) is behind `config/features.ts` → `requestSummaryPdf: false` (`TODO(pdf)`).

**The Overview tab** (`detail/OverviewTab.tsx`) has six cards:
- creation details;
- the initiation summary (a callout by key, plus the checklist);
- the timeline (`VerticalTimeline`, which now has a `stopped` state);
- information at creation;
- documents at creation (`FileRow`, with View and Download through the audited content endpoint);
- the next action.

**Texts**
- The page's texts are in `i18n/detail.en.ts`, under `medicalRequests.detail.*`.
- Milestone names, statuses, request types, priorities and coverage types reuse the Create Medical Request texts.
- The placeholder page and its texts (`create.submit.detail.*`) are removed.

### Module 6: print (2026-12-08)

**Print rules**
- `@page { size: A4; margin: 12mm }` is at the top level of `print.css`, so every browser reads it. An open dialog is never printed.
- **Tracker:** stays a row of chevrons on paper, with smaller text. A4's printable width (about 703 CSS px) is under its 900 px breakpoint, so without this it would print as a vertical stack.
- **Summary strip:** prints the crew block above its facts, in three columns.
- **Copy button:** not printed.
- **The detail page:**
  - prints two columns of cards, with tighter spacing;
  - adds a print-only note, "Printed {time} from ImmunoCare. Contains personal medical information: keep it confidential." The time is set on `beforeprint`.

**Summary PDF:** still postponed. It stays behind `features.requestSummaryPdf` (off) with `TODO(pdf)`. The browser's own "Save as PDF" works from the print layout.

**Checked on 2026-12-08, request 1949**
- Headless Edge 158 and Chrome 158, using the sign-in cookie of a visible session.
- Every Overview card is shorter than one A4 page; the tallest is 341 of 1031 CSS px. The cards are `break-inside: avoid`, so none is cut.
- Nothing is wider than the page.
- The saved PDFs are A4, with 2 pages each:
  - page 1: the header, the summary, the tracker and the first row of cards;
  - page 2: the rest.

### Module 7: verification (2026-12-08)

**Decision 1 labels:** the status badges now read as decision 1 says:
- `InProgress`: "Medical Examination";
- `ForReview`: "Results & Clearance";
- `Completed`: "Fit-to-Work / Final".

Module 1 had changed only `Scheduled` ("Clinic Scheduled"). These labels appear on the Step 5 request card and on this page. The dashboard has its own labels.

## 8. Verification

### 8.1 Automated checks (the local equivalent of CI)

From the repository root:

```bash
dotnet tool restore
dotnet build ImmunoCare.slnx -c Release
# Needs a disposable PostgreSQL where immunocare_ci may create databases (see docs/operations/database-accounts.md).
IMMUNOCARE_TEST_DATABASE="Host=localhost;Port=5439;Username=immunocare_ci;Database=postgres" \
IMMUNOCARE_REQUIRE_DATABASE_TESTS=true dotnet test ImmunoCare.slnx -c Release --no-build
ASPNETCORE_ENVIRONMENT=Testing ConnectionStrings__ImmunoCare="Host=localhost;Database=unused" \
  dotnet ef migrations has-pending-model-changes --project backend/src/ImmunoCare.Infrastructure \
  --startup-project backend/src/ImmunoCare.Api --configuration Release --no-build
ASPNETCORE_ENVIRONMENT=Testing ConnectionStrings__ImmunoCare="Host=localhost;Database=unused" \
  dotnet ef migrations script --idempotent --project backend/src/ImmunoCare.Infrastructure \
  --startup-project backend/src/ImmunoCare.Api --configuration Release --no-build --output artifacts/migrations.sql
cd frontend && npm ci && npm run lint && npx tsc -b && npm run build
```

Stop the Vite dev server before `npm ci`: on Windows it locks Rolldown's native module, and `npm ci` then fails half way.

**Results on 2026-12-08**
- Build: succeeded, with only the known `ASP0000` warning.
- Tests: 543 unit, 265 integration and 79 database tests pass.
- No pending model changes, and the idempotent script was written.
- `npm ci` reports 0 vulnerabilities; lint, type check and build pass.
- The container image step (`docker build`) wasn't run, because Docker isn't installed on this machine.

### 8.2 By hand, in the browser

**Before you start**
- The developer database must be migrated (`dotnet run --project backend/src/ImmunoCare.Api -- --migrate`).
- Restart the API afterwards.
- Run the API on the `https` profile and Vite on `http://localhost:5174`.

| # | Do | Expect |
|---|---|---|
| 1 | Create a request in the wizard, submit it, and choose **View Request & Tracking** | `/medical-requests/{id}`, with the same request number. The status is Pending Approval. Request Created is done, with the submission time; Approved is the current step. |
| 2 | Compare the tracker with `MedicalRequestStatusHistory` for that request | Each completed milestone's time is its history entry's `ChangedAt` |
| 3 | Look at the SLA before approval | "Not Started", with Remaining "Starts at approval" |
| 4 | Open a request in each status, as its creator and as someone else | The buttons follow decision 3. For example, Edit appears only for the creator while the request is pending approval, and a completed request has none. |
| 5 | Sign in as a user without `audit.view` and open `/medical-requests/{id}/audit-trail` | The address is replaced by `/medical-requests/{id}` and Overview opens. `/bogus` and `/overview` are corrected in the same way. |
| 6 | Download a document from Documents at Request Creation | The file downloads. The access log has `medical-request.attachment-downloaded` with `request {id}, attachment {n}`, and no file name. |
| 7 | Open another company's request id, an unknown id, or another user's request without `medical-requests.approve` | "This request is not available" (404) |
| 8 | Print, or Save as PDF, in Chrome and Edge | A4. No app chrome, tabs, buttons or footer. No card is cut across pages. |
| 9 | Open the page once, then switch tabs | One `medical-request.viewed` entry ("request {id}: detail"). Switching tabs adds none. |

**Results on 2026-12-08** (visible Edge, signed in as the Administrator; scripted with Playwright, 52/52)
- **Rows 1–3:** test request 1950 (IMC-REQ-2026-001929). Its single history row (Draft → PendingApproval at 00:41:28.48862 UTC) equals the page's Request Created time.
- **Row 4, by status, with the Administrator as a non-creator:** the button sets matched decision 3 for demo requests 983 (PendingApproval), 1299 (Scheduled), 1597 (InProgress), 1798 (ForReview) and 1 (Completed). The tracker, SLA badge, next action and tabs all agreed with the API. As the creator of request 1950, the Administrator saw Edit, Escalate and Cancel.
- **Row 6:** passed. The log entry's detail was `request 1950, attachment 121`.
- **Rows 8 and 9:** passed (Modules 5 and 6).

**Not run in the browser; covered by automated tests:**
- **Rows 4 (by role), 5 (hidden tab) and 7 (another company):** the developer database has only the Administrator user, and only one client with requests.
- **Where they are covered:**
  - `RequestActionPolicy` and `RequestDetailTabs` unit tests;
  - `RequestDetailEndpointTests`: 404 for another user, a draft's overview and unknown ids;
  - `RequestDetailTests`: another client's request isn't found.
- The unknown id was checked in the browser (404).

**About the demo data:** the seeded requests have no status history, because they predate it. Their past milestones show as done without dates. For requests past approval with no approval time, the SLA clock starts at submission (`Sla.cs`), so most of them show as Breached.

## 9. Status-driven Overview and the Approved stage

**Status:** Module 0 approved on 2026-12-08: decisions A1–A6 and frame change F1 as proposed (including the 403 for `own-request`), plus the rejection-reason warning in A6.

### 9.1 Audit of the repository (2026-12-08)

| Needed | What the repository has | Used as |
|---|---|---|
| The `PendingApproval → Approved / Rejected` transitions | Allowed in `MedicalRequest.CanTransition` (Module 1). No command, endpoint or button. | A1, A4 |
| Who approved, when, with what note | `MedicalRequestStatusHistory` has `ChangedBy`, `ChangedAt` and a `Note` (max 500). It is append-only. | A1 |
| Idempotency | Submission keeps its key on the request (`SubmissionIdempotencyKey`). There is nothing for later transitions. | A1 |
| Concurrency token | `MedicalRequests.Version` (`xmin`). The page frame doesn't send it. | Frame change F1 |
| Locking and outbox | Submission locks the row (`FOR UPDATE`) in a transaction, and writes the outbox message and the change history in the same save | Reused |
| Approvers | `medical-requests.approve`, held by Administrator and Medical Officer. There is no other user in the developer database. | A4 |
| Attachment stage | None. Attachments are locked at submission, so every existing attachment is from request creation. | A3 |
| SLA elapsed time | Not calculated. `SlaCalculator` gives the start, due date and remaining time. | A5 |
| Clinic for the requested schedule | `Clinic` has `Name`, `City`, `Address`, `Phone`, `Email` and `TimeZoneId`. The request keeps `AppointmentDate`, `AppointmentStartTime` and `AppointmentTimeZoneId`. | The `requestedSchedule` section |
| The Overview | A fixed object with six parts (section 3.2) | A2 |

### 9.2 Decisions to approve

**A1. Where approval data lives: the status history, plus one new column.**
- The approver and the time come from the history row of the transition (`ChangedBy`, `ChangedAt`). The note or rejection reason goes in that row's existing `Note`.
- The history stays append-only, because the row is written once, at the transition.
- **New:** a nullable `MedicalRequestStatusHistory.IdempotencyKey` (uuid), unique per client and request when set.
  - A retry with the same key finds that row and answers the same result again.
  - The Clinic Scheduled task's confirmation (and any later transition) can reuse it.
- **Rejected alternative:** a `MedicalRequestDecisions` table. It would repeat what the history already records.

**A2. The section contract.**
- **The response:** `GET /{id}/overview` answers `{ "layout": "<name>", "sections": [ { "type": "<type>", "data": { … } } ] }`.
- **Type names** are constants in one place on the server (`OverviewSectionTypes`) and a union type in the frontend. This document lists them (9.4). A unit test checks that every type a layout uses is in that list.
- **Layouts (9.5):** PendingApproval, Approved and Rejected. **Every other status** (Scheduled, InProgress, ForReview, Completed, Cancelled) **uses the PendingApproval layout**, which is what they show today.
- **PendingApproval stays identical:**
  - Each of today's six parts becomes one section, with **exactly the same data shape** (section 3.2).
  - A unit test captures today's overview for fixed facts before the refactor, and compares it with the PendingApproval sections afterwards.
  - Module 5 compares screenshots from before and after.

**A3. Stage documents: everything up to the current stage, each with its stage.**
- "Documents at this Stage" lists every included attachment up to now. Each one carries the stage it belongs to and when it was uploaded. This matches the Clinic Scheduled mockup, which still shows the creation documents.
- **No stage column in this task:** every attachment so far is from request creation (`request-creation`).
- The column is added in the Clinic Scheduled task. That task uploads the first document after submission, the appointment confirmation, with stage `clinic-scheduling`. Existing rows then get `request-creation`.

**A4. Allowed actions: approve and reject.**
- **Approve and Reject** are allowed when all of these hold:
  - the status is PendingApproval;
  - the viewer has `medical-requests.approve`;
  - the viewer isn't the submitter: `SubmittedBy`, or `CreatedBy` for older data without one.
- No new permission codes and no grants.

The full matrix after this task:

| Status | Edit | Approve / Reject | Escalate | Cancel |
|---|---|---|---|---|
| PendingApproval | the creator, with `create` | an approver who didn't submit it | the creator (with `create`), or an approver | the same as Escalate |
| Approved | — | — | the same as above | the same as above |
| Scheduled | — | — | the same | the same |
| InProgress, ForReview | — | — | the same | — |
| Completed, Rejected, Cancelled | — | — | — | — |

- **Header order:** Edit Request, Approve, Reject, Escalate, Cancel.
- **The submitter trying to approve their own request** answers `403` with code `own-request`. It is logged as `access.denied` (detail `request {id}: approve refused, own-request`), separately from the attempt.
  - This differs from the task, which said 409. 403 is the answer for "not allowed", and only the status and version problems are conflicts.

**A5. Elapsed time.**
- **Counting:** working time, with the same calendar and rules as Remaining (decision 2). It runs from the start of the SLA window, which is the start of the first working day after approval, because the approval day doesn't count.
- **Before approval:** none ("Starts at approval").
- **Open and not yet due:** elapsed = target − remaining, so the two always add up to the target, both with one decimal.
- **Overdue:** elapsed = target + overdue.
- **Completed:** the working time from the window start to completion, rounded down to one decimal.
- **Rejected or Cancelled:** none.
- **Older data without an approval time:** the same fallback as the SLA (the submission time).

**A6. The layouts.**
- **Approved and Rejected:** as in the task (9.5).
- **Approval Details' "approver role":** the approving user's own roles in the client that hold `medical-requests.approve`, Administrator included, because it is a fact about who approved.
- **The Next Action for Approved** (`awaiting-clinic-scheduling`): its params gain the requested clinic's name and date. Its texts become "Clinic Scheduling" and "Waiting for the clinic to confirm the appointment at {clinic} on {date}."
- **The Reject dialog** shows under the reason: "Don't include medical details in the reason." The requester and anyone who can open the request will see it, and it is kept in the append-only history.
- **The Next Action for PendingApproval** stays the same, except for approvers: the "It's your turn… coming soon" note is replaced by the **Approve** and **Reject** buttons. This is the only visible change to the Pending Approval page, as the task asks.

**Frame change F1 (needs approval):** `GET /{id}` gains `"version"`, the concurrency token the dialogs send. `allowedActions` can now include `approve` and `reject`. Both are additions; nothing else in the frame changes.

### 9.3 Endpoints

Both endpoints:
- require `[RequirePermission(medical-requests.approve)]` and the visibility rule (decision 8);
- need the header `Idempotency-Key: <uuid>`.

**Requests**

| Endpoint | Body |
|---|---|
| `POST /api/medical-requests/{id}/approve` | `{ "version": 123, "note": "optional, at most 500 characters" }` |
| `POST /api/medical-requests/{id}/reject` | `{ "version": 123, "reason": "required, 1–500 characters" }` |

**200:** `{ "id": 1950, "status": "Approved", "version": 124 }` (or `"Rejected"`). The client then reloads the frame and the Overview.
- A replay with the same key and the same decision answers the same body.
- **One transaction:**
  - lock the row;
  - check the key, then the status, the four-eyes rule and the version;
  - write the transition with its history row (note or reason, plus the key);
  - write the outbox event;
  - save; the change history is written in the same save.

**Errors**

| Status | When |
|---|---|
| `400` | Field errors: `reason` missing or too long, `note` too long, `version` missing. Code `idempotency-key` when the header is missing or isn't a uuid. |
| `403` | No `medical-requests.approve` (`access.denied`, by the filter). Code `own-request` (A4). |
| `404` | The viewer can't open the request, or it doesn't exist |
| `409` | `not-pending-approval` (the body includes the current `status`), `stale-version`, or `idempotency-key-reused` (the key was used for the other decision) |

**Outbox:** written in the same transaction, ids only. `TODO(clinic-integration)` moves onto `MedicalRequestApproved`.

| Event | Payload |
|---|---|
| `MedicalRequestApproved` | `{ requestId, clientId, crewMemberId, approvedBy, approvedAt }` |
| `MedicalRequestRejected` | `{ requestId, clientId, crewMemberId, rejectedBy, rejectedAt }` |

### 9.4 Section types

**Today's six cards, with unchanged data (section 3.2):**

| Type | Data |
|---|---|
| `creationDetails` | `creation` |
| `initiationSummary` | `initiation` |
| `requestTimeline` | `{ "items": timeline }` |
| `informationAtCreation` | `informationAtCreation` |
| `initialDocuments` | `{ "documents": initialDocuments }` |
| `nextAction` | `nextAction` |

**New:**

```json
{ "type": "approvalDetails", "data": {
    "approvedAt": "2026-12-09T02:15:00Z", "approvedBy": "Reyes, Ana", "approverRoles": ["Medical Officer"], "note": null } }

{ "type": "requestedSchedule", "data": {
    "clinic": { "name": "WellCare Medical Clinic", "address": "2206 Taft Ave.", "city": "Pasay City" },
    "date": "2026-12-15", "startTime": "10:15", "timeZoneId": "Asia/Manila", "packageName": "PEME Standard",
    "status": "requested" } }

{ "type": "slaTurnaround", "data": {
    "status": "OnTrack", "targetWorkingDays": 5, "elapsedDays": 1.8, "remaining": { "days": 3.2, "overdue": false },
    "startedAt": "2026-12-09T02:15:00Z", "dueDate": "2026-12-16" } }

{ "type": "stageDocuments", "data": { "documents": [
    { "id": 77, "fileName": "Crew Information Sheet.pdf", "documentType": "Crew Information Sheet",
      "contentType": "application/pdf", "sizeBytes": 407, "stage": "request-creation", "uploadedAt": "2026-12-07T10:20:00Z" } ] } }

{ "type": "rejectionDetails", "data": {
    "rejectedAt": "2026-12-09T02:15:00Z", "rejectedBy": "Reyes, Ana", "reason": "Wrong purpose: this crew member needs a periodic exam." } }
```

**Field notes**
- **`approvedBy` / `rejectedBy`:** the user's display name, or null when that user no longer exists.
- **`elapsedDays` and `remaining`:** follow A5. Either can be null.
- **`stageDocuments`:** downloads use the existing audited content endpoint.

### 9.5 Layouts (three across, in two rows)

| Layout | Sections, in order |
|---|---|
| PendingApproval (and every status without its own layout) | `creationDetails`, `initiationSummary`, `requestTimeline`, `informationAtCreation`, `initialDocuments`, `nextAction` |
| Approved | `approvalDetails`, `requestedSchedule`, `requestTimeline`, `slaTurnaround`, `stageDocuments`, `nextAction` |
| Rejected | `creationDetails`, `initiationSummary`, `requestTimeline`, `informationAtCreation`, `initialDocuments`, `rejectionDetails` |

In the Rejected layout, `rejectionDetails` takes the Next Action card's place, and the Initiation Summary's callout says the request was rejected. There are no header actions.

### 9.6 Implementation notes

**Module 1 (Domain and Application):**
- **Domain:** `MedicalRequest.Approve` and `Reject` check the status, the four-eyes rule (`Submitter` = `SubmittedBy ?? CreatedBy`), the key and the text length. They write the history row with the note or reason and the key.
- **Decisions:** `RequestDecisionService` runs the checks in the 9.3 order. Field errors are answered before the row is locked.
  - A replay answers the status the key set and the request's current version.
  - Outbox payloads carry ids only, never the note or reason.
- **Overview:** `OverviewSectionTypes`, `OverviewLayouts` (config) and `OverviewBuilder` (one builder per section) build it. The service reads documents and the approver's roles only when the layout shows them.
- **Elapsed:** on the approval day the remaining time can exceed the target, because the rest of that day is counted. Elapsed is then 0, never negative.
- **`requestedSchedule.startTime`** is sent as `HH:mm`, as in 9.4.
- **The `IdempotencyKey` column and its migration** (`ApprovalDecision`) were moved forward from Module 2. Without them the model has a pending change and the database tests can't run.
- **The regression:** `OverviewBaseline.json` holds the overview captured before the refactor, for fixed facts, in four statuses, as the requester and as an approver. `OverviewBuilderTests.TodaysCards_AreUnchanged` compares the sections with it. For Rejected it compares the first five cards.

**Module 2 (Infrastructure):**
- **`RequestDecisionStore`** opens a transaction and locks the request row (`FOR UPDATE`, limited to the client). For an approver it sees any submitted request; a draft only for its creator, who is then refused as `not-pending-approval`.
  - The session looks up the key in the request's history.
  - It commits the domain decision and the outbox message in one save, which also writes the change history.
  - If it isn't committed, it rolls back and clears the change tracker.
- **The detail store** also reads:
  - the history note;
  - the requested schedule: the clinic's address and city, the start time, the time zone and the package name;
  - the version;
  - the approving user's own approver roles.
- **Registration:** `IRequestDecisions` and its store are registered. `TODO(clinic-integration)` now points at `MedicalRequestApproved`.
- **Database tests (6):**
  - the approval with its history, outbox and change history;
  - a rejection, its replay, its key used for the other decision, and a later attempt;
  - the submitter, a stale version and another client refused, with nothing saved;
  - a draft;
  - a double click (one decision, one replay) and two approvers racing (one decision, one `not-pending-approval`);
  - the unique key in the database.

**Module 3 (API, authorization and audit):**
- **`RequestDecisionController`:** `POST /api/medical-requests/{id}/approve` and `/reject` need both `medical-requests.view` and `medical-requests.approve`. The filter refuses and logs a missing permission (`access.denied`).
- **The answers follow 9.3:**
  - A replay answers 200 with `Idempotent-Replayed: true`, as submission does.
  - `own-request` is a 403 with that `code`. It is written to the access log as `access.denied` (detail `request {id}: approve refused, own-request`) on its own, so a failed log write never turns the refusal into a 500.
  - The 409s carry their `code`. `not-pending-approval` also carries the current `status`.
- **Integration tests (9 new):**
  - approve and its replay, and reject;
  - every 400 (key, reason, note, version);
  - 401, the filter's 403 and `own-request` with its log entry;
  - 404, and the three 409s;
  - the Approved layout and the frame's `version` over HTTP.

**Module 4 (frontend shared building blocks):**
- **`components/FormDialog.tsx`** is built on the existing `Dialog`, which gives the native `<dialog>`, focus kept inside, Escape to close, and the page hidden from screen readers. On top it adds:
  - a real `<form>`, so the submit button and Enter submit it. The caller validates.
  - a busy state: both buttons are disabled, Escape and Cancel don't close, and a spinner shows. Screen readers hear the busy label. The outcome of a running request is never left unknown.
  - an optional description;
  - a form-level error (`role="alert"`) for problems that aren't one field's, such as a conflict;
  - a `danger` tone for Reject.
  - Every text comes from the caller.
- **The KeyValueCard footer** already existed (Request Full Details, Module 4). **ActionCard's `actions` slot**, which the Next Action buttons use, also already existed and is hidden in print. Neither needed a change.

**Module 5 (frontend):**
- **Types:** `RequestOverview` is `{ layout, sections }`, with `OverviewSection` a union of the 9.4 types and their data. The frame has `version`, and `RequestAction` includes `approve` and `reject`.
- **Section registry:** `OverviewTab` renders the sections in the API's order, through one switch from type to card. Today's six cards are unchanged. The new cards:
  - Approval Details, Requested Clinic Schedule, SLA & Turnaround and Rejection Details, each a `KeyValueCard`;
  - Documents at this Stage, which reuses the documents card (view and download through the audited endpoint) and shows each file's stage and upload time. The mockup's table comes with the Clinic Scheduled task.
- **Decisions:**
  - Approve and Reject show in the header (in the A4 order) and in the Next Action card, only when `allowedActions` includes them. They replace the "It's your turn" note.
  - **`DecisionDialog`** is built on `FormDialog`. Approve takes an optional note and Reject a required reason, both up to 500 characters, and both warn against medical details.
  - **The key:** one `Idempotency-Key` per attempt, kept for the next attempt only when no answer came back. Submission works the same way.
  - **Errors:**
    - a field error shows under the field;
    - `own-request` and a missing permission get their own messages;
    - any 409 reloads the page and keeps the dialog open with a message.
  - **After a decision:** a success banner shows, and the frame and the Overview load again. The page stays on screen while they load (`refresh`, as opposed to `retry`).
- **`http.ts`** keeps a 403's `code`.
- **Regression (2026-12-08):** request 1950 (Pending Approval) was opened in Edge before and after the change, at desktop and phone width. Every card and every text line is the same, and there were no page errors. The user signed in each time.
- The developer database got the `ApprovalDecision` migration with `--migrate` on 2026-12-08.

**Module 6 (verification, 2026-12-08):**
- **Full local test run:** the Release build has no errors (only the known ASP0000 warning). Unit 608, database 85 and integration 274 tests passed, against the local test PostgreSQL.
- **Test user:** a Medical Officer was created in the DEMO client with `--create-user` (`medical.officer@demo-maritime.test`, "Test Medical Officer", role `MEDICAL-OFFICER` only). The user typed the password at the hidden prompt. It is the approver who didn't submit the test requests, so the four-eyes rule lets it decide them.
- **The browser, end to end:** the local API and Vite, with Edge driven by a script after the user signed in as that Medical Officer. 26 of 26 checks passed, with no page errors:
  - **Approve (request 1949):**
    - the header shows Approve, Reject, Escalate and Cancel Request, in that order;
    - Next Action shows Approve and Reject, and the "coming soon" note is gone;
    - the Reject dialog warns about medical details, and refuses an empty reason without sending anything;
    - Cancel closes the dialog;
    - the Approve dialog names the request; approving with a note shows "Request approved";
    - the Approved layout's six cards are in order, with the note, the approver and their role (Medical Officer);
    - Next Action reads "Clinic Scheduling" with the clinic and date;
    - no decision buttons are left;
    - exactly one POST was sent, with an `Idempotency-Key`;
    - a stage document opens through the audited endpoint;
    - the page still shows Approved after a reload.
  - **Reject (request 1947):**
    - the success banner and the Rejected layout, with Rejection Details in Next Action's place;
    - the reason is shown;
    - the Initiation callout says the request was rejected;
    - there are no header actions.
  - **Changed by someone else (request 1946):** with the Approve dialog open, the request was rejected through the API. Approving then showed "changed by someone else", the page reloaded to Rejected, and no decision buttons were left.
  - Screenshots: Approved (desktop and phone) and Rejected (desktop).
- **The database afterwards (read-only):**
  - each decision has one history row, with the note or reason, the decider (user 22) and an idempotency key;
  - one outbox event each (`MedicalRequestApproved` or `MedicalRequestRejected`), with ids only;
  - the change history records the stage change, the history row and the outbox row;
  - the access log records every page view and the document view.
- **Your own request:** as the Administrator who submitted request 1950, the page shows no decision buttons (Module 5 regression). The API's `own-request` 403 and its `access.denied` entry are covered by the integration tests.
- **Test data left in the developer database:** requests 1949 (Approved), 1947 and 1946 (Rejected), and the Medical Officer test user.
- **Open TODOs (unchanged scope):**
  - the Approvals queue, notifications and clinic integration (`TODO(clinic-integration)` on `MedicalRequestApproved`);
  - the Clinic Scheduled task: confirming the schedule, the documents table, and the `clinic-scheduling` document stage;
  - Edit, Escalate and Cancel still open "coming soon".

## 10. The Clinic Scheduled stage

**Task:** confirm the schedule, reschedule, and upload documents after submission, then show the Clinic Scheduled Overview (mockup 8). The clinic doesn't use ImmunoCare: staff record its confirmation on its behalf.

**Status: decisions S1–S12 approved on 2026-12-08, with the recommended defaults: rescheduling may change the clinic, at most 3 reschedules, and the documents table applies to the Approved page too.**

### 10.1 Audit of the repository (2026-12-08)

| Area | What exists | What this task needs |
|---|---|---|
| Status | `Scheduled` ("Clinic Scheduled") exists. The transitions `Approved → Scheduled`, `Scheduled → InProgress` and `Scheduled → Cancelled` exist. Nothing sets `Scheduled` yet. | No new status, no rename |
| The slot | The request holds `ClinicId`, `AppointmentDate`, `AppointmentStartTime` and `AppointmentTimeZoneId` from Step 3. A slot's bookings are the requests in a status that holds it (`MedicalRequest.HoldsSlot`, which includes `Approved` and `Scheduled`). Submission serialises a slot with `pg_advisory_xact_lock`. `ClinicAvailability` and `ClinicScheduleValidator` check hours, closures, slot length and capacity. | Reuse all of it. Moving the request to another slot frees the old one automatically, because it is counted from the requests. |
| `Appointments` table | A separate table used only by the dashboard and its demo data, not linked to requests | Not used |
| Packages | `MedicalPackageInclusions` (name, `IsConditional`, sort order). There is **no procedure kind**. The standard PEME package also lists two items that aren't tests: "Seafarer Medical Certificate (STCW / Flag State)" and "Digital Results to ImmunoCare". The request's `PackageId` is optional. | A kind on each inclusion, and the request's own copy of its procedures |
| Attachments | Uploaded only on drafts (Step 4). There is no stage column; the Overview labels every document `request-creation` (A3). `DocumentType` has a code, name, order and active flag. | A stage column, and an upload endpoint for submitted requests |
| Permissions | `medical-requests.view`, `create`, `submit` and `approve`. Administrator holds every permission by definition. | New permission codes, no grants |
| Overview today | `Scheduled` uses the PendingApproval layout. Its Next Action is `examination-scheduled`, with the date and clinic. Its actions are Escalate and Cancel (the creator or an approver). | A Clinic Scheduled layout |
| **Developer data** | 298 seeded requests in `Scheduled`, none with a package or slot (likewise the 201 `InProgress`, 112 `ForReview` and 982 `Completed`). The only `Approved` request is 1949 (Module 6 test). | See S10 |

### 10.2 Decisions to approve

**S1. Status.** `Scheduled` is this stage, so nothing is renamed. Rescheduling stays in `Scheduled`. The next statuses stay as they are: `InProgress` (check-in, in the Medical Examination task) and `Cancelled`.

**S2. Who confirms and reschedules.**
- **Two new permissions,** granted to no existing role: administrators assign them on Users & Roles, and Administrator has them by definition.
  - `medical-requests.schedule` ("Confirm and reschedule clinic appointments"). One permission is enough: both actions are the same job.
  - `medical-requests.upload-documents` ("Upload documents to a submitted request"). The Medical Examination task reuses it.
- **Recommendation for administrators** (not applied): a Crewing Officer gets both. *(Granted to roles on 2026-12-25: medical-request-lifecycle.md.)*
- **The four-eyes rule** doesn't apply, because scheduling isn't an approval.
- `TODO(clinic-integration)`: a future clinic integration calls the same commands.

**S3. Confirming the schedule (`Approved → Scheduled`).**
- **The slot:**
  - The default is the requested slot. Keeping it needs no new capacity check (the request already holds it), only a check that the clinic hasn't closed that day since.
  - **Another time at the same clinic** goes through the Step 3 hard rules (open hours, closures, slot length, capacity, not in the past), under the same slot lock as submission.
  - **Another clinic** is a reschedule after confirmation (S5); at confirmation only the time can change.
  - The Step 3 warnings (after the target completion, too close to joining) are shown in the dialog but don't block it.
- **The clinic's reference number:** required, 1–50 characters, letters, digits and `-/_.` only.
- **An optional appointment confirmation:** uploaded first (S6), then linked by its id.
- **One transaction:**
  - the status, the confirmed slot and reference, `ConfirmedAt`, `ConfirmedBy`
  - the procedures (S4)
  - the status history row with the idempotency key
  - the outbox event, and the change history
- **Older Approved requests** without a slot (none in the developer data) can't be confirmed until the slot is chosen in the dialog.

**S4. Procedures.**
- **Kinds:** each inclusion gains a `Kind`: `Examination`, `Laboratory`, `Imaging`, `Diagnostic` (e.g. ECG), `DrugTest`, `Evaluation` (the clinician's Fit-to-Work evaluation), or `Deliverable` (e.g. a certificate or digital results: not a procedure, not copied).
- **Seeding the kinds:**
  - The standard package's items get kinds by name. "Seafarer Medical Certificate" and "Digital Results to ImmunoCare" are `Deliverable`.
  - **A "Fit-to-Work Evaluation" (`Evaluation`) inclusion is added** to the standard package, because the mockup lists it.
  - A client's own inclusions get `Examination` until an administrator changes them (**marked for review**).
- **At confirmation:** every inclusion except `Deliverable` is copied into `MedicalRequestProcedures` (name, kind, conditional flag, order). Later package changes don't alter the request.
  - A procedure starts as `Scheduled`; the `Evaluation` starts as `Pending`.
  - A conditional one is shown with "(if required)".
  - **Without a package:** there are no procedures, and the card says "The clinic confirms the procedures at the visit."
- The Medical Examination task adds In Progress, Completed, Waived and Not Required to the same model.

**S5. Rescheduling (stays `Scheduled`).**
- **The new slot:** any accredited, active clinic that offers the request's services, through the Step 3 hard rules and the slot lock. The old slot is freed in the same transaction.
- **A reason code:** `crew-unavailable`, `clinic-request`, `vessel-schedule-change` or `other`, seeded and **marked for review**.
- **An optional note,** up to 500 characters, with the warning not to include medical details.
- **A new reference number:** required when the clinic changes, optional otherwise.
- **Limits:**
  - at most 3 reschedules per request (a setting, `Scheduling:MaxReschedules`);
  - not after the appointment has started.
- **Changing the clinic** keeps the procedures, because they come from the package, not the clinic.
- **History:** each reschedule is one `MedicalRequestScheduleChanges` row (old and new clinic, date and time, reason, note, by, at), with the idempotency key.
- **The SLA keeps running.**

**S6. Stage uploads.**
- **The stage column:** `MedicalRequestAttachments.Stage` (`request-creation`, `clinic-scheduling`; the Medical Examination task adds `medical-examination`). Existing rows get `request-creation`, which is what A3 already shows.
- **The upload:** `POST /{id}/documents` on a request in `Approved` or `Scheduled`, with `upload-documents`. It uses the Step 4 checks (content type, size, damaged or encrypted files, SHA-256, cleaned file name) and the same storage.
  - A stage upload is always included. It can't be changed or deleted in this task (`TODO(stage-document-replace)`).
- **Document types:** the client's existing ones, plus a new standard type "Appointment Confirmation" (`APPOINTMENT_CONFIRMATION`: document type codes allow only capitals, digits and `_`).
- **Reading:** downloads use the existing audited content endpoint.

**S7. The documents card as a table (changes the Approved page; needs approval).**
- Documents at this Stage becomes a table: Document, Status ("Uploaded"), Uploaded On, and Action (View, Download).
- It is the same section (`stageDocuments`), so the Approved page shows it too. The documents and actions are the same; only the layout changes.
- On a phone each document stacks as a block.
- The PendingApproval layout's **Documents at Request Creation** card doesn't change.

**S8. View Clinic Location and Contact Clinic.**
- **View Clinic Location** opens the clinic's details in the existing `DetailPanel` from Step 3 (address, hours, services). No external map service.
- **Contact Clinic** shows `tel:` and `mailto:` links when the clinic has a phone or email.

**S9. SLA and the tracker.**
- The SLA keeps running through this stage.
- The tracker shows Clinic Scheduled as reached, with its time and the confirmed date. The later milestones keep their expected dates, now counted from the confirmed date.

**S10. Older Scheduled requests (the 298 seeded ones).**
- **Rule:** a `Scheduled` request with **no confirmation record** keeps today's layout (PendingApproval) and today's Next Action. They have no slot, package or reference, so the new cards would be empty.
- **No backfill:** existing data isn't changed.
- **After this task:** every request confirmed with Confirm Schedule shows the Clinic Scheduled layout.

**S11. Outbox (ids and times only).**
- `MedicalRequestScheduled`: requestId, clientId, crewMemberId, clinicId, appointmentDate, appointmentStartTime, timeZoneId, confirmedBy, confirmedAt.
- `MedicalRequestRescheduled`: requestId, clientId, crewMemberId, old and new clinicId, date and start time, timeZoneId, reasonCode, changedBy, changedAt. The note is never included.
- `TODO(clinic-integration)` moves onto these.

**S12. Allowed actions and Next Action.**

| Status | Edit | Confirm Schedule | Reschedule | Upload Document | Escalate | Cancel |
|---|---|---|---|---|---|---|
| Approved | — | `schedule` | — | `upload-documents` | as today | as today |
| Scheduled (confirmed) | — | — | `schedule`, under the limit, before the appointment | `upload-documents` | as today | as today |

- **Header order:** Edit, Approve, Reject, Confirm Schedule, Reschedule, Upload Document, Escalate, Cancel.
- **Edit Request** stays PendingApproval-only, although the mockup shows it: editing after approval needs a change-request flow (`TODO(change-request)`).
- **Next Action:**
  - **Approved:** "Clinic Scheduling" (unchanged), plus a **Confirm Schedule** button for users with `schedule`.
  - **Scheduled (confirmed):** "Proceed to Medical Examination — Crew to attend the scheduled {purpose} at {clinic} on {date}, {time}." The time is on the clinic's clock.

### 10.3 Endpoints

All of them:
- need `medical-requests.view` plus their own permission;
- follow the visibility rule (decision 8);
- need the header `Idempotency-Key: <uuid>` (except the upload, which is checked by SHA-256);
- answer 409 `stale-version` when `version` is old.

| Endpoint | Body | 200 |
|---|---|---|
| `POST /api/medical-requests/{id}/confirm-schedule` | `{ "version": 812, "appointmentDate": "2026-12-15", "appointmentStartTime": "10:15", "referenceNumber": "WC-PEME-2026-10402", "documentId": 140 }` (`documentId` optional) | `{ "id", "status": "Scheduled", "version" }` |
| `POST /api/medical-requests/{id}/reschedule` (removed: now a change request, medical-request-actions.md, X-3) | `{ "version", "clinicId", "appointmentDate", "appointmentStartTime", "reasonCode", "note", "referenceNumber" }` | `{ "id", "status": "Scheduled", "version" }` |
| `POST /api/medical-requests/{id}/documents` | multipart: `file`, `documentTypeId` | `{ "id", "fileName", "documentType", "contentType", "sizeBytes", "stage", "uploadedAt" }` |
| `GET /api/medical-requests/{id}/schedule-options?clinicId=&month=` | — | the clinic's slots for the month (as Step 3), for the dialogs; shape below |
| `GET /api/medical-requests/{id}/document-types` (added in Module 3) | — | `[{ "id", "code", "name" }]`: the client's active types, for the upload dialog; needs `upload-documents` |

**Errors**

| Status | Code or field | When |
|---|---|---|
| 400 | field errors | slot, reference, reason, note, version, or the document type not allowed |
| 400 | `idempotency-key` | header missing or not a uuid |
| 403 | — | a missing permission (`access.denied`, by the filter) |
| 404 | — | the viewer can't open the request |
| 409 | `not-approved` (confirm), `not-scheduled` (reschedule) | the wrong status, with the current `status` |
| 409 | `slot-taken` | the slot is full or closed |
| 409 | `stale-version` | the request changed |
| 409 | `idempotency-key-reused` | the key was used for another action |
| 409 | `reschedule-limit` | the limit is reached |
| 409 | `appointment-started` | the appointment time has passed |
| 409 | `document-not-on-request` | the linked document isn't one of this request's own uploads |
| 409 | `not-schedulable` (schedule-options) | neither Approved nor a confirmed schedule, with the current `status` |
| 409 | `documents-closed` (upload) | the request doesn't take documents now, with the current `status` |

A replay with the same key answers 200 with `Idempotent-Replayed: true`.

### 10.4 Section types (new)

```json
{ "type": "clinicScheduleDetails", "data": {
    "clinic": { "id": 4, "name": "WellCare Medical Clinic", "address": "2206 Taft Ave.", "city": "Pasay City",
                "phone": "+63 2 8812 5566", "email": "bookings@wellcare.example" },
    "appointmentDate": "2026-12-15", "appointmentStartTime": "10:15", "timeZoneId": "Asia/Manila",
    "purpose": "PEME (Pre-Employment Medical Examination)", "coverage": { "type": "CompanyCovered", "companySharePercent": null },
    "referenceNumber": "WC-PEME-2026-10402", "confirmedAt": "2026-12-09T03:00:00Z", "confirmedBy": "Cruz, Ana",
    "rescheduleCount": 0 } }

{ "type": "scheduledProcedures", "data": { "procedures": [
    { "id": 1, "name": "Medical History & Physical Exam", "kind": "Examination", "conditional": false, "status": "Scheduled" },
    { "id": 6, "name": "Drug & Alcohol Test", "kind": "DrugTest", "conditional": true, "status": "Scheduled" },
    { "id": 7, "name": "Fit-to-Work Evaluation", "kind": "Evaluation", "conditional": false, "status": "Pending" } ] } }
```

`stageDocuments` items gain no fields: their `stage` is now read from the column.

### 10.5 Layouts

| Layout | Sections, in order |
|---|---|
| `Scheduled` (confirmed requests only, S10) | `clinicScheduleDetails`, `scheduledProcedures`, `requestTimeline`, `slaTurnaround`, `stageDocuments`, `nextAction` |

PendingApproval, Approved and Rejected are unchanged, except for the documents table (S7, needs approval).

### 10.6 Data (Module 2)

| Table | Columns |
|---|---|
| `MedicalPackageInclusions` (extended) | + `Kind` (stored by name; existing rows get their kind by name for the standard package, `Examination` otherwise) |
| `MedicalRequests` (extended) | + `ScheduleReference` (50), `ScheduleConfirmedAt`, `ScheduleConfirmedBy`, `ScheduleConfirmationDocumentId`, `RescheduleCount` |
| `MedicalRequestProcedures` (new) | `MedicalRequestId`, `Name` (200), `Kind`, `IsConditional`, `SortOrder`, `Status`, `StatusChangedAt`, `StatusChangedBy`; client-scoped |
| `MedicalRequestScheduleChanges` (new) | the old and new clinic, date, time and time zone, `ReasonCode`, `Note` (500), `ChangedBy`, `ChangedAt`, `IdempotencyKey` (unique per client and request when set) |
| `RescheduleReasons` (new) | per client: `Code`, `Name`, `SortOrder`, `IsActive`; seeded, marked for review |
| `MedicalRequestAttachments` (extended) | + `Stage` (default `request-creation`) |
| `DocumentTypes` | + the standard type `APPOINTMENT_CONFIRMATION` for every client |

The migration adds a reviewed idempotent script. No existing request, grant or status is changed.

### 10.7 Module 1: domain and application (2026-12-08)

**Built**
- **Domain:** `ProcedureKind` and `ProcedureStatus`; `MedicalRequestProcedure`, `MedicalRequestScheduleChange` and `RescheduleReason`; `ScheduleReferenceNumber`; `DocumentStage` and the attachment's `Stage`; the inclusion's `Kind`. `MedicalRequest.ConfirmSchedule` (Approved → Scheduled, with the procedures and a history row holding the key) and `MedicalRequest.Reschedule` (stays Scheduled; one change row; the count goes up).
- **Application:**
  - `RequestSchedulingService` (confirm and reschedule) and `RequestSlotRules`, behind `IRequestSchedulingStore`.
  - `StageDocumentService` (the upload) behind `IStageDocumentStore`. Step 4's file checks moved into `UploadChecks`, shared by both uploads.
  - The `Scheduled` layout with `clinicScheduleDetails` and `scheduledProcedures`; the Next Action and allowed actions (S12); `SchedulingSettings` (`Scheduling:MaxReschedules`, default 3).
  - The two permissions, granted to no role (Administrator has them by definition).
  - The standard package's kinds and its new Fit-to-Work Evaluation inclusion, and the `APPOINTMENT_CONFIRMATION` type, for clients added from now on. Existing clients get them from the Module 2 migration.
- **Brought forward from Module 2,** so every commit builds and its tests pass: the EF mapping and the schema migration `ClinicScheduling` (columns, tables, check constraints, indexes; no data). The detail store's new reads (procedures, confirmation, clinic phone and email, document stage).

**Contract details settled in this module**
- **Action names** in `allowedActions`: `confirm-schedule`, `reschedule`, `upload-document`.
- **Next Action** for a confirmed schedule: key `proceed-to-examination`, params `purpose`, `clinicName`, `appointmentDate` and `startTime`. The two new params are left out of every other Next Action, so the earlier pages' JSON is unchanged. On an Approved request it is the turn of whoever holds `schedule`.
- **Confirming the requested slot:** if its time has passed, 409 `appointment-started`; if the clinic has closed that day since, 409 `slot-taken`. Another time: past date, not a slot or after the joining date are field errors; a full slot is 409 `slot-taken`.
- **Reschedule:** choosing the current slot again is a field error; a new clinic must be active, accredited and offer the request's services.
- **Upload:** only on an Approved request or a confirmed schedule; otherwise 409 `documents-closed` with the current `status`. The 20-file limit counts every stage.
- **The linked confirmation** (`documentId`) is kept in `ScheduleConfirmationDocumentId`. It must be one of the request's own `clinic-scheduling` uploads (409 `document-not-on-request`).
- **The Documents at Request Creation card** shows only `request-creation` documents.

**Left for later modules**
- **Module 2:** the stores, the data part of the migration (kinds by name, the Fit-to-Work inclusion for existing clients, the reasons, the document type), append-only protection for the reschedule history, and the database tests.
- **Module 3:** `GET schedule-options` with the endpoints.
- **Between modules:** administrators (who have the new permissions) see the new header actions with untranslated labels until Module 5.

### 10.8 Module 2: infrastructure (2026-12-08)

**Built**
- **`RequestSchedulingStore`:**
  - Locks the request row `FOR UPDATE`. A request is visible only if it is past Draft and the viewer created it or may approve, so another client's request, or someone else's request, reads as not found.
  - Takes the same slot advisory lock as submission, so a confirm, a reschedule and a new request cannot fill one slot twice.
  - Counts bookings with the submission rule, leaving this request out.
  - Checks the version against `xmin`. It writes the domain change, the outbox row (ids, dates and times only) and the change history in one `SaveChanges`.
  - Idempotency: a key already used for a confirmation, in the status history, replays the result. A key used for a reschedule, in the change rows, replays that result. A key used for anything else is 409.
- **`StageDocumentStore`:** locks the row and checks the stage, the 20-file limit and duplicates again inside the transaction. Saves the attachment with `Stage = clinic-scheduling`.
- **Registration:** both services and stores are registered in `DependencyInjection`.
- **Migration `ClinicSchedulingData`** (idempotent, safe to run twice; Down reverses it):
  - Sets the inclusion kinds by name for `PEME-SEAFARER-STD`. It changes only rows still marked `Examination`.
  - Adds the Fit-to-Work Evaluation inclusion to every client that lacks it. Its sort order is the drug test's plus 5, or 65.
  - Adds the four reschedule reasons and the `APPOINTMENT_CONFIRMATION` type for every client.
  - Makes `MedicalRequestScheduleChanges` append-only with the `PreventLogChange` trigger, as for the other history tables.
- **Standard data:** the reschedule reasons (`crew-unavailable`, `clinic-request`, `vessel-schedule-change`, `other`) are in `StandardLookups`, marked for product review. `StandardLookupSync` adds them for new clients.

**Tests**
- New `ClinicSchedulingTests`, against PostgreSQL:
  - a confirmation writes 7 procedures, the history, the outbox row and the change history;
  - a double click, a reused key and a stale version;
  - another client's request, and a request-creation document;
  - a reschedule, its append-only history, a replay and the limit;
  - the unique key and the check constraints;
  - stage uploads;
  - every client has the reasons and the kinds;
  - the data migration run twice on a fresh database.
- The older migration-script tests now expect the extra inclusion and document type.
- Results: 710 unit, 94 database and 274 integration tests passed. No model changes are pending.

**Not done**
- The dev database does not have either ClinicScheduling migration yet. It will be migrated only when asked.

### 10.9 Module 3: API, authorization and audit (2026-12-08)

**Built**
- **`ClinicSchedulingController`:** the endpoints of 10.3. All need `medical-requests.view`. Confirm, reschedule and `schedule-options` also need `schedule`; the upload and `document-types` also need `upload-documents`. A missing permission is refused (403) and logged by the filter, as elsewhere.
- **`schedule-options`** (`ScheduleOptionsService` and `ScheduleOptionsStore`). It reuses Step 3's availability calculator and booking count, leaving this request's own booking out.
  ```json
  { "requestId": 1949, "action": "confirm-schedule",
    "current": { "clinicId": 4, "appointmentDate": "2026-12-15", "appointmentStartTime": "10:15", "timeZoneId": "Asia/Manila" },
    "clinic": { "id": 4, "name": "WellCare Medical Clinic", "city": "Pasay City", "timeZoneId": "Asia/Manila" },
    "month": "2026-12",
    "days": [ { "date": "2026-12-15", "status": "available", "slots": [ { "startTime": "10:15", "status": "available" } ] } ],
    "clinics": [], "reasons": [],
    "targetCompletionDate": "2026-12-31", "turnaroundWorkingDays": 4, "joiningDate": null,
    "rescheduleCount": 0, "maxReschedules": 3 }
  ```
  - `action` is `confirm-schedule` on an Approved request and `reschedule` on a confirmed schedule. Any other status is 409 `not-schedulable`.
  - **Confirm:** only the request's own clinic (another `clinicId` is a field error, S3). `clinics` and `reasons` are empty. The held clinic is shown even if it has since stopped being offered.
  - **Reschedule:** `clinics` lists every active, accredited clinic offering the request's services, and `reasons` the client's active reasons. A chosen clinic must be one of them (field error otherwise).
  - **Days:** Step 3's statuses; days after the joining date are `unavailable`. Only `available` and `full` days carry slots.
  - **Month:** defaults to the held appointment's month, or the clinic's current month if that has passed.
  - **Warnings:** the browser works them out from `targetCompletionDate`, `turnaroundWorkingDays` and `joiningDate`, as in Step 3. They don't block.
- **`document-types`:** the upload dialog's list. The general `lookups/document-types` needs `create`, which a scheduler may not have. 404 when the viewer can't open the request.
- **Audit:**
  - Confirmations and reschedules: the status history or schedule change, the outbox and the change history, in their transaction (Module 2).
  - **New access event `medical-request.schedule-refused`:** a refusal by a rule (slot taken, limit reached, appointment started), written after the transaction, e.g. `request 1949: reschedule refused, reschedule-limit`. If the write fails, the error is logged without the detail and the refusal still stands.
  - **New access event `medical-request.document-uploaded`:** against the crew member, detail `request 1949, attachment 301, stage clinic-scheduling`. Never the file name.
- **Answers:** a replay is 200 with `Idempotent-Replayed: true`. A 409 with a wrong status carries `status`. An upload over the request limit is 413 `file-too-large`. The upload answers 200 (the contract), not Step 4's 201.

**Tests**
- Unit: `ScheduleOptionsServiceTests` (21) and the document type list (2).
- Integration: `ClinicSchedulingEndpointTests` (14), with the real services over in-memory stores. Covers permissions, 404, field errors, the key and its replay, slot taken, the limit, the wrong status, stale version, key reuse, the options' JSON, the upload with its access event, 413 and `documents-closed`.
- Integration, `RequestDetailEndpointTests` (2): a confirmed schedule's Overview over HTTP (the Scheduled layout, its sections, Next Action and header actions), and an older Scheduled request without a confirmation keeping the PendingApproval layout (S10).
- Database: the options against PostgreSQL (visibility, own booking left out, reasons after confirmation) and the type list. Another client's request is refused in the Module 2 tests.
- Results: 733 unit, 96 database and 290 integration tests passed. No model changes are pending.

**Left for Module 4 onwards:** the frontend. The dev database still doesn't have the ClinicScheduling migrations.

### 10.10 Module 4: frontend shared building blocks (2026-12-08)

**Built** (not used by any page yet; Module 5 uses them):
- **`DocumentTable`** (`components/files`):
  - a real table: Document, Status, Uploaded On, Action;
  - each row's document name is its row header, and the caption is visually hidden;
  - the buttons in the Action cell come from the caller and are reached with Tab;
  - on a phone (640 px or less) each document stacks as a block, each cell labelled with its column's name;
  - the Action cell is hidden when printed.
- **`SlotPicker`** (`components/calendar`):
  - Step 3's `MonthCalendar` and `TimeSlotGrid`, driven by one month of data (each day with its state and slots), as `schedule-options` returns it;
  - controlled; choosing another day clears the time;
  - a chosen time the day no longer lists stays shown, disabled;
  - side by side when the picker itself is 560 px wide or more (a container query, so it works in a dialog), stacked otherwise.
- **`ContactLinks`** (`components/feedback`):
  - `tel:` and `mailto:` links, each with an accessible name from the caller (e.g. "Call WellCare Medical Clinic at …");
  - `telHref` keeps only the digits and a leading `+`;
  - `mailtoHref` accepts one address only, without `?`, `#`, `,` or `;`, so a stored value can't add a subject, body or recipients;
  - anything else is shown as plain text, and nothing is shown when there is neither a phone nor an email.
- **Procedure statuses:**
  - `StatusBadge` needed no change: it already takes a label and a tone;
  - `statusConfig.ts` gains `procedureStatusLabel` and `procedureStatusTone`: Scheduled is info (blue), Pending is neutral (grey);
  - the texts are `medicalRequests.detail.procedureStatus.*`;
  - the type is `ProcedureStatus`.
- `FileList` now exports its type icon as `FileTypeIcon`, so the table shows the same icons. This doesn't change any page.

**Checks:** lint, type check and build pass. No page imports the new components yet, so every existing page is unchanged.

### 10.11 Module 5: frontend sections and dialogs (2026-12-08)

**API change:** `schedule-options` now also returns `minDaysBeforeJoining` (from `ClinicScheduleSettings`), so the browser can show the "close to joining" warning without hard-coding the setting.

**Overview cards** (`detail/scheduledCards.tsx`):
- **Clinic Schedule Details:**
  - the clinic, address, date, time (in the clinic's time zone), purpose, coverage, reference number, status, and who confirmed it and when;
  - Contact Clinic shows `ContactLinks`, or "no contact details" when there are none;
  - View Clinic Location opens a side panel with the address, time zone and contact. It shows only the card's own data, because `lookups/clinics/{id}` needs the `create` permission. TODO(clinic-map).
- **Scheduled Procedures:** one row per procedure with its status badge; conditional procedures are marked "(if required)".
- **Stage documents:** shown in `DocumentTable` with View and Download. An Upload button appears in the panel when the viewer may upload. `DocumentTable` now stacks when its own box is 520 px wide or less (a container query), so it also fits a narrow Overview column.
- The preview and download logic used by both document cards is in `useDocumentViewer`.
- The Next Action card shows Confirm Schedule only for `awaiting-clinic-scheduling`, and describes `proceed-to-examination` with its purpose and start time.

**Dialogs:** all three are opened from the header actions and from the cards.
- **Confirm Schedule:**
  - the calendar starts on the requested slot, marked "Current"; another time at the same clinic can be chosen;
  - keeping the requested slot sends a null date and time, so no new capacity check is made;
  - the reference number is required (letters, digits and `- / _ .`, up to 50);
  - a clinic-scheduling upload can be linked as the confirmation;
  - warnings (results expected after the target date, close to the joining date) are shown but don't block.
- **Reschedule** (this dialog was replaced by the Reschedule page, medical-request-actions.md, Module C2):
  - clinic (any clinic offering the request's services), date and time, reason, an optional note (up to 500, with a warning against medical details), and the reference number, which is required when the clinic changes;
  - shows how many reschedules are left, and refuses the same slot;
  - changing the clinic resets the month and the choice.
- **Upload Document:**
  - document type (defaults to Appointment Confirmation) and one file (PDF, JPG or PNG, up to 10 MB, checked in the browser first);
  - uploads carry no Idempotency-Key, so after no answer the dialog says the file may already be on the request instead of promising a safe retry.
- **Shared rules** (`scheduleDialogShared.ts`):
  - Confirm and Reschedule use one Idempotency-Key per attempt, reused only after no answer;
  - `slot-taken` reloads the month; `stale-version` and the other state conflicts reload the page and keep the dialog open;
  - field errors from the server are shown at their field.
- After success the dialog closes, a success banner is shown, and the frame and the Overview load again.
- Confirm Schedule is a primary button in the header, like Approve.

**Checks:** lint, type check and build pass; the backend builds and its tests pass.

### 10.12 Module 6: verification (2026-12-09)

**Automated checks** (the commands in 8.1), run on 2026-12-09:
- Build: succeeded, with only the known `ASP0000` warning.
- Tests: 733 unit, 290 integration and 96 database tests pass.
- No pending model changes.
- Frontend lint, type check and build pass.

**Developer database:** migrated on 2026-12-09 with `--migrate`, applying `ClinicScheduling` and `ClinicSchedulingData`. Restart the API afterwards.

**By hand, in the browser** (API on the `https` profile, Vite on `http://localhost:5174`):

| # | Do | Expect |
|---|---|---|
| 1 | Open an Approved request with a requested slot; choose **Confirm Schedule** and keep the slot | The status becomes Scheduled. The Overview shows Clinic Schedule Details, Scheduled Procedures and the stage documents. The Next Action is Proceed to Medical Examination. |
| 2 | Confirm another Approved request, choosing a different time at the same clinic | The new time is shown, and the clinic's capacity for the old and new slots is correct |
| 3 | (Replaced by the Reschedule page.) **Reschedule** to another clinic, without and then with a reference number | Without one, "Enter the clinic's reference number." With one, the new clinic and time are shown, and the history has the reason |
| 4 | (Replaced by the Reschedule page.) Reschedule until the limit, then try once more | The dialog says the limit is reached, and the access log has `medical-request.schedule-refused` (`request {id}: reschedule refused, reschedule-limit`) |
| 5 | **Upload Document** a PDF, then a file over 10 MB | The PDF appears in the stage documents table with "Uploaded". The large file is refused in the dialog before sending. |
| 6 | View and download the uploaded document | The access log has the view and the download, with `request {id}, attachment {n}`, and no file name |
| 7 | As a user without the schedule permission, call `confirm-schedule` | 403, logged as `access.denied` by the filter (10.3). The buttons aren't shown to that user. |
| 8 | Open another client's Scheduled request | "This request is not available" (404) |
| 9 | Print a Scheduled request | A4. No buttons or dialogs, and no card cut across pages |
| 10 | Compare the Pending Approval and Rejected pages before and after | Unchanged |
| 11 | Look at the stage documents card at desktop width | Decide whether it should span two columns of the Overview grid |

**Results:** not run yet. The browser tools weren't available in this session.

## 11. The Medical Examination stage

**Task:** record the crew member's check-in at the clinic and the progress of each test, take the clinic's reports as stage uploads, and show the Medical Examination Overview. As before, the clinic doesn't use ImmunoCare: staff record what it reports.

**Source:** no task brief was given for this stage. These decisions are drafted from this document (sections 9 and 10) and from what the Results & Clearance brief expects to find already built: "procedures with kinds and statuses, check-in, Update Progress, stage uploads, document sensitivity, and ViewClinicalDocuments", and a Next Action "Awaiting Clinician Evaluation" once every test is Completed, Waived or Not Required. Recording clinical result values is **out of scope** here; Results & Clearance brings in summary-level results.

**Status: decisions M1–M13 approved on 2026-12-09, with the recommended options: the milestone rule stays as it is (M9), and Reschedule is allowed after a missed appointment until check-in (M10).**

### 11.1 Audit of the repository (2026-12-09)

| Area | What exists | What this task needs |
|---|---|---|
| Status | `InProgress` ("Medical Examination") exists. The transitions `Scheduled → InProgress` and `InProgress → ForReview` exist. There is **no** `InProgress → Cancelled`. Nothing sets `InProgress` yet. | No new status, no rename |
| Procedures | `MedicalRequestProcedures` with `Kind` and `Status` (`Pending`, `Scheduled`), copied at confirmation (S4). The `Evaluation` starts `Pending`. Requests without a package have none. | The statuses In Progress, Completed, Waived and Not Required, and their history |
| Stage uploads | `POST /{id}/documents` in `Approved` and `Scheduled`, with `upload-documents`. Stages `request-creation` and `clinic-scheduling`. | The stage `medical-examination`, and uploads in `InProgress` |
| Document types | `Code`, `Name`, `SortOrder`, `IsActive`. **No sensitivity.** | A sensitivity, and the clinic's report types |
| Permissions | `view`, `create`, `submit`, `approve`, `schedule`, `upload-documents`. **No clinical permission.** | New permissions, no grants |
| Reschedule | Refused once the appointment time has passed (`appointment-started`). | See M10 (no-shows) |
| Overview today | `InProgress` uses the PendingApproval layout. Next Action `awaiting-results`; tracker label `in-examination`. Actions: Escalate only (Cancel isn't allowed after the examination starts). | A Medical Examination layout |
| Tracker | `medical-examination` is completed when the status reaches `InProgress`, so during the examination the current milestone is Results & Clearance. | See M9 |
| **Developer data** | 201 seeded requests in `InProgress`, none with a package, slot or check-in. | See M11 |

### 11.2 Decisions (approved)

**M1. Status.** `InProgress` is this stage; nothing is renamed. Check-in moves `Scheduled → InProgress`. The request leaves this stage only through Record Results & Clearance (`InProgress → ForReview`, the Results & Clearance task). **Cancel stays unavailable** after check-in, as the existing transition rules say.

**M2. Who records check-in and progress.**
- **New permissions,** granted to no existing role (administrators assign them; Administrator has them by definition):
  - `medical-requests.track-examination` ("Record check-in and examination progress"). One permission for both: they are the same job.
  - `medical-requests.view-clinical-documents` ("View clinical documents"), see M6.
- `upload-documents` is reused for the clinic's reports.
- **Recommendation for administrators** (not applied): a Crewing Officer gets `track-examination`; a Medical Officer gets `view-clinical-documents`. *(Granted to roles on 2026-12-25: medical-request-lifecycle.md.)*
- `TODO(clinic-integration)`: a future clinic integration calls the same commands.

**M3. Check-in (`Scheduled → InProgress`).**
- Only for a **confirmed** schedule (S10), and only **on or after the appointment date**, on the clinic's clock.
- **The check-in time:** defaults to now; editable for late entry; not in the future and not before the appointment day starts. Stored with who recorded it.
- **One transaction:** the status, `CheckedInAt`, `CheckedInBy`, the status history row with the idempotency key, the outbox event, and the change history.
- Every `Scheduled` procedure stays `Scheduled` until progress is recorded. The `Evaluation` stays `Pending`.

**M4. Update Progress (stays `InProgress`).**
- One dialog lists every procedure; each can be set to:
  - **In Progress** or **Completed** (with a completed time: default now, not in the future, not before check-in; the field has no seconds, so the check-in's own minute counts as the check-in itself, since 31 December 2026);
  - **Not Required**: conditional procedures only;
  - **Waived**: non-conditional procedures, with a **reason code** (`clinic-unable`, `crew-declined`, `valid-recent-result`, `not-indicated`, `other`; seeded and **marked for review by the medical officer**).
- **No free text**: no notes, so no medical details can be typed in. Results and findings stay in the uploaded reports.
- The **Fit-to-Work Evaluation** is not changed here: it stays `Pending` and is recorded by Record Results & Clearance.
- **Corrections:** while the request is `InProgress`, a status can be changed again (e.g. Completed back to In Progress). Every change is kept in `MedicalRequestProcedureChanges` (old and new status, reason, by, at, idempotency key).
- Only the procedures sent are changed, and only if something changed.

**M5. Stage uploads.**
- The upload endpoint also accepts `InProgress`, storing the stage `medical-examination`.
- **New standard document types** for every client, **marked for review**: Medical Examination Report (`MEDICAL_EXAM_REPORT`), Laboratory Results (`LABORATORY_RESULTS`), Radiology Report (`RADIOLOGY_REPORT`), ECG Report (`ECG_REPORT`), Drug Test Result (`DRUG_TEST_RESULT`). All are **clinical** (M6).
- Still no replace or delete (`TODO(stage-document-replace)`).

**M6. Document sensitivity and ViewClinicalDocuments.**
- `DocumentTypes` gains `Sensitivity`: `Standard` or `Clinical`.
  - **Every existing type stays `Standard`**, so the Pending Approval, Approved and Clinic Scheduled pages don't change. Only the new types in M5 are `Clinical`. Administrators can change a type later (`TODO(document-type-admin)` if there's no screen).
- **Without `view-clinical-documents`**, a clinical document is **left out of the API response's details**: it is listed as its document type, stage and upload time, with `restricted: true`, **no file name, size or id**, and no View or Download.
  - The content endpoint refuses it (404, as for a document the viewer can't see), and the refusal is logged as `medical-request.clinical-document-refused`.
- **With it**, the document is listed and read as today; every read is audited with the existing view and download events.
- The uploader without the permission can upload a clinical document but not read it back. The upload dialog says so.

**M7. Requests without procedures** (no package). After check-in the Next Action goes straight to "Awaiting Clinician Evaluation". Update Progress isn't offered. The procedures card keeps saying "The clinic confirms the procedures at the visit."

**M8. Next Action.**
- **Tests still open:** "Examination in progress — {done} of {total} tests complete at {clinic}." (`examination-in-progress`)
- **All tests Completed, Waived or Not Required** (the Evaluation excepted): "Awaiting Clinician Evaluation — the medical officer reviews the reports and records the results." (`awaiting-clinician-evaluation`). The Record Results button arrives with the Results & Clearance task.
- **Scheduled (confirmed), on or after the appointment date:** the existing card gains a **Check In** button for users with `track-examination`.

**M9. SLA and the tracker.**
- The SLA keeps running through this stage.
- **Recommended:** keep the milestone rule as it is (S9 did the same for Clinic Scheduled). Medical Examination is reached at check-in and shows its check-in time; Results & Clearance is next, with its expected date (the appointment date plus the package's turnaround).
- **Alternative** (changes the shared milestone configuration and the Step 5 tracker; needs approval): Medical Examination stays the current milestone until results are recorded, shown "In progress since {check-in}".

**M10. No-shows (changes S5; needs approval).** Today a crew member who misses the appointment leaves the request stuck in `Scheduled`, because Reschedule is refused once the appointment time has passed. **Recommended:** allow Reschedule while `Scheduled` and **not checked in**, even after the appointment time, with a new reason code `crew-no-show` (seeded, marked for review). The limit of 3 still applies.

**M11. Older InProgress requests (the 201 seeded ones).** As S10: an `InProgress` request with **no check-in record** keeps today's layout and Next Action. No backfill.

**M12. Outbox (ids, codes and times only).**
- `MedicalRequestCheckedIn`: requestId, clientId, crewMemberId, clinicId, checkedInAt, checkedInBy.
- `MedicalRequestProgressUpdated`: requestId, clientId, for each changed procedure its id, kind and new status (and reason code), changedBy, changedAt. No names of tests, no file names.

**M13. Allowed actions.**

| Status | Check In | Reschedule | Update Progress | Upload Document | Escalate | Cancel |
|---|---|---|---|---|---|---|
| Scheduled (confirmed) | `track-examination`, on or after the appointment date | as S12, plus M10 | — | `upload-documents` | as today | as today |
| InProgress (checked in) | — | — | `track-examination`, while procedures are open | `upload-documents` | as today | — |

- **Header order:** Edit, Approve, Reject, Confirm Schedule, Check In, Reschedule, Update Progress, Upload Document, Escalate, Cancel.

### 11.3 Contract sketch (detailed after approval)

| Endpoint | Body | 200 |
|---|---|---|
| `POST /api/medical-requests/{id}/check-in` | `{ "version", "checkedInAt" }` + `Idempotency-Key` | `{ "id", "status": "InProgress", "version" }` |
| `POST /api/medical-requests/{id}/progress` | `{ "version", "procedures": [{ "id", "status", "completedAt", "reasonCode" }] }` + `Idempotency-Key` | `{ "id", "status": "InProgress", "version" }` |
| `GET /api/medical-requests/{id}/waive-reasons` | — | `[{ "code", "name" }]`, for the dialog |
| `GET /api/medical-requests/{id}/document-types` (existing) | — | gains `"clinical": true` on a clinical type (left out otherwise); clinical types are listed only once checked in (see 11.7) |

New 409 codes: `not-scheduled` (check-in), `before-appointment`, `not-in-examination` (progress), `procedure-not-on-request`. A status that doesn't fit the procedure (Waived or Not Required on the wrong kind, or the evaluation) is a 400 field error on `procedures[i].status`, not a 409 (see 11.5).

**Layout `InProgress` (checked-in requests only, M11):** `clinicScheduleDetails` (gains `checkedInAt` and `checkedInBy`, shown only when set; the Scheduled layout is unchanged), `examinationProgress` (new: each procedure's status, completed time and waive reason, plus "{done} of {total}"; no result values), `requestTimeline`, `slaTurnaround`, `stageDocuments` (with `restricted` items, M6), `nextAction`.

**Data:** `MedicalRequests` + `CheckedInAt`, `CheckedInBy`; `MedicalRequestProcedures` + `CompletedAt`, `WaiveReasonCode`; `MedicalRequestProcedureChanges` (new); `WaiveReasons` (new, per client, seeded); `DocumentTypes` + `Sensitivity` (default `Standard`) and the five clinical types; `RescheduleReasons` + `crew-no-show`. A reviewed idempotent script; no existing request, grant or status changed.

### 11.4 Modules (after approval)

0. These decisions and the contract. 1. Domain and application. 2. Infrastructure. 3. API, authorization and audit. 4. Frontend shared building blocks. 5. Frontend sections and dialogs (Check In, Update Progress, restricted documents). 6. Verification and docs.

### 11.5 Module 1: domain and application (2026-12-09)

**Built**
- **Domain:**
  - `ProcedureStatus` gains `InProgress`, `Completed`, `Waived` and `NotRequired`; `ProcedureStatuses.IsFinished` and `Settable`.
  - The procedure gains `CompletedAt` and `WaiveReasonCode`. New `MedicalRequestProcedureChange` (one row per changed procedure) and `WaiveReason` (per client, as `RescheduleReason`).
  - `DocumentType.Sensitivity` (`Standard` or `Clinical`, default `Standard`); `DocumentStage.MedicalExamination` (`medical-examination`).
  - `MedicalRequest.CheckIn` (a confirmed schedule → InProgress, with `CheckedInAt` and `CheckedInBy`) and `MedicalRequest.UpdateProgress` (checked in; skips unchanged procedures; one change row each).
- **Application:**
  - `RequestExaminationService` (check-in and progress) behind `IRequestExaminationStore`. The key is checked first, then the permission, the version and the fields.
  - The two permissions (M2, M6), granted to no role. Two refusal events: `medical-request.examination-refused` and `medical-request.clinical-document-refused`.
  - The `InProgress` layout with `examinationProgress`; the Next Action (M7, M8); `CheckIn` and `UpdateProgress` in the allowed actions (M13); uploads to `medical-examination` once checked in.
  - `ClinicalAccess.CanRead` is the one place that decides who reads a clinical document. The document endpoint returns a `DocumentReadOutcome`; a refusal is logged (crew member as subject, request and attachment ids only) and answered 404.
  - Reschedule no longer refuses once the appointment time has passed (M10).
- **Brought forward from Module 2,** as in 10.7: the EF mapping and the schema migration `MedicalExamination` (columns, the two tables, check constraints, indexes, the attachment stage check; no data). The detail store's new reads: check-in, procedure progress (the waive reason's name, or its code if the reason is gone) and document sensitivity. `RequestKeyUses` finds which command used an idempotency key, for both the scheduling and the examination stores.

**Contract details settled in this module**
- **Action names:** `check-in`, `update-progress`.
- **Check-in:** `checkedInAt` is optional (default now). Before the appointment day on the clinic's clock: 409 `before-appointment`, logged as a refusal. A time in the future, or before the appointment day: field error on `checkedInAt`.
- **Progress:** status names are exact (`Scheduled`, `InProgress`, `Completed`, `Waived`, `NotRequired`). Problems with one procedure are 400 field errors on `procedures[i].<field>`: unknown status, the evaluation, `NotRequired` on a procedure that isn't "if required", `Waived` on one that is, `Waived` without an active reason, a completed time in the future or before the check-in. A procedure id that isn't on the request is 409 `procedure-not-on-request`. A `Completed` item without a time gets now. When nothing changes, nothing is saved: 200 with the same version, and the key is not used up.
- **Outbox:** `MedicalRequestProgressUpdated` also carries `crewMemberId`, as `MedicalRequestCheckedIn` does (ids and codes only).
- **Next Action:** `examination-in-progress` with `clinicName`, `done` and `total` (`done` and `total` are left out of every other Next Action); `awaiting-clinician-evaluation` with `approverRoles`, nobody's turn yet. Without procedures (M7) check-in goes straight to `awaiting-clinician-evaluation`. `proceed-to-examination` is now the turn of whoever holds `track-examination`, from the appointment day.
- **Restricted documents:** in `stageDocuments` a clinical document the viewer can't read has no `id`, `fileName`, `contentType` or `sizeBytes`, and has `restricted: true` (left out when false). The **Documents at Request Creation** card has no restricted row, so it **leaves such a document out**.
- **`clinicScheduleDetails`** gains `checkedInAt` and `checkedInBy`, left out until checked in. Procedures gain `completedAt` (Completed only) and `waiveReason` (Waived only).

**Departure from M13 (for review)**
- **Update Progress stays available once every test is finished,** so a mistake can be corrected until the results are recorded (Results & Clearance). M13 said "while procedures are open". It is still not offered without procedures (M7).

**Left for later modules**
- **Module 2:** the store and session implementations, the data part of the migration (the five clinical types, the waive reasons, `crew-no-show`), append-only protection for the procedure changes, and the database tests.
- **Module 3:** the endpoints (with `GET waive-reasons`), DI, the audit and the integration tests.
- **Between modules:** administrators (who have the new permissions) may see Check In and Update Progress in the header with untranslated labels until Module 5. The endpoints arrive in Module 3.

### 11.6 Module 2: infrastructure (2026-12-09)

**Built**
- **`RequestExaminationStore`:**
  - Locks the request row `FOR UPDATE`, with the same visibility as scheduling: past Draft, and created by the viewer or the viewer may approve. Another client's request reads as not found.
  - Reads the request with its procedures under the lock. Check In and Update Progress apply the domain change, add the outbox row and save the change history in one `SaveChanges`, with the version checked against `xmin`.
  - **Update Progress touches the request's own row** (`ModifiedAt`), so its version moves on even though only procedure rows changed. A tab still holding the old version gets 409 `stale-version`.
  - Idempotency uses `RequestKeyUses`, shared with scheduling. A check-in key is found in the status history, a progress key in the procedure changes; either replays the result, and a key used for anything else is 409.
- **Stage uploads** after check-in need no store change: `StageDocumentStore` already rechecks the stage with the check-in under the row lock and saves `medical-examination`.
- **Registration:** `IRequestExaminationStore` and `IRequestExamination` are registered in `DependencyInjection`.
- **Migration `MedicalExaminationData`** (idempotent, safe to run twice; Down removes only what nothing refers to):
  - Adds the five waive reasons to every client (`clinic-unable`, `crew-declined`, `valid-recent-result`, `not-indicated`, `other`).
  - Adds the reschedule reason `crew-no-show` ("Crew member did not attend", sort order 40) to every client.
  - Adds the five clinical document types to every client (sort orders 60–64, before Other). A client that already has a type with one of these codes keeps its own row unchanged.
  - Makes `MedicalRequestProcedureChanges` append-only with the `PreventLogChange` trigger.
  - Changes no existing document type: all of them stay `Standard`.
- **Standard data for new clients:** the waive reasons and `crew-no-show` are in `StandardLookups`, and the clinical types (with their sensitivity) in `StandardDocumentTypes`. All are marked for product review. `StandardLookupSync` and `StandardDocumentTypeSync` add them.

**Tests**
- New `MedicalExaminationTests`, against PostgreSQL. The commands run on a fixed clock on the appointment day, so no data is backdated.
  - a check-in writes the status, its history at the check-in time with the key, the outbox row and the change history, and the procedures keep their status;
  - a double click is one check-in; the key is refused for progress; a second check-in is 409 `not-scheduled`;
  - before the appointment day, a stale version and another client are refused, and nothing is saved;
  - a progress update (Completed, Waived, Not Required, In Progress) moves the version and writes one change row per procedure; the store reads the completed time and the reason's name; the outbox has no test names; a replay answers the same; the history is append-only;
  - an unchanged update saves nothing, and a correction is kept in the history;
  - an inactive waive reason, the evaluation, and another request's procedure are refused;
  - the check constraints;
  - a clinical report uploaded after check-in is `medical-examination` and `Clinical`, and is only read with `view-clinical-documents`;
  - every client has the reasons and the types;
  - the data migration run twice on a fresh database, keeping a client's own type.
- The older tests now expect `crew-no-show` and the five extra document types.
- Results: 811 unit, 106 database and 290 integration tests passed. No model changes are pending.

**Left for Module 3**
- The upload dialog must say that a clinical type can't be read back without the permission (M6). `DocumentTypeFacts` doesn't carry the sensitivity yet; Module 3 adds it to the document type list.

**Not done**
- The dev database doesn't have either MedicalExamination migration yet. It will be migrated only when asked.

### 11.7 Module 3: API, authorization and audit (2026-12-09)

**Built**
- **`ExaminationController`:** the endpoints of 11.3. All need `medical-requests.view` and `medical-requests.track-examination`. A missing permission is refused (403) and logged by the filter, as elsewhere. 404 when the viewer can't open the request (decision 8).
  - `POST {id}/check-in` with `{ "version", "checkedInAt"? }` and `POST {id}/progress` with `{ "version", "procedures": [{ "id", "status", "completedAt"?, "reasonCode"? }] }`, both with `Idempotency-Key`. Both answer `{ "id", "status": "InProgress", "version" }`.
  - `GET {id}/waive-reasons`: `[{ "code": "clinic-unable", "name": "Clinic unable to perform" }, ...]`, the client's active reasons in display order, whatever the request's status (like `document-types`).
- **Answers:** a replay is 200 with `Idempotent-Replayed: true`. Field errors are 400, keyed `checkedInAt` or `procedures[i].<field>`. The 409 codes: `not-scheduled` and `not-in-examination` (with the current `status`), `before-appointment`, `stale-version`, `idempotency-key-reused`, `procedure-not-on-request`.
- **Audit:**
  - Check-ins and progress updates: the status history or procedure changes, the outbox and the change history, in their transaction (Module 2).
  - **`medical-request.examination-refused`:** a check-in before the appointment day, written after the transaction, e.g. `request 1951: check-in refused, before-appointment`. If the write fails, the error is logged without the detail and the refusal still stands.
  - **`medical-request.clinical-document-refused`** (Module 1): reading a clinical document without `view-clinical-documents`, answered 404, logged against the crew member with the request and attachment ids only.
- **Document types and clinical reports (decision taken in this module):**
  - `DocumentTypeView` gains `clinical` (sent only when true), so the upload dialog can warn that a clinical document can't be read back without the permission (M6).
  - **Clinical types are offered and accepted only at the Medical Examination stage.** The Module 2 seed made them active for every client, and Step 4 and Clinic Scheduling list every active type, so they would have offered the clinic's reports too. Now Step 4's `lookups/document-types` never lists them and its upload refuses them ("This document type is not available"), and the stage upload lists and accepts them only once checked in. Step 4 and Clinic Scheduling offer exactly what they did before.

**Tests**
- Unit: the waive reasons (2) and the clinical types at each stage (3).
- Integration: `ExaminationEndpointTests` (11), with the real service over an in-memory store. Covers the check-in and its replay, the key, a future check-in time, before the appointment day with its access event, permissions, 404, a second check-in, a stale version, progress with exact status names, per-procedure field errors, an unknown procedure, progress before check-in, key reuse across the two commands, and the waive reasons.
- Integration, `RequestDetailEndpointTests` (2): a checked-in request's Overview over HTTP (the InProgress layout, its sections, the progress counts, the Next Action, the header actions and a restricted clinical row with no file name), and a clinical document refused (404, logged) without the permission and served with it.
- Database: Step 4's store neither lists nor finds a clinical type.
- Results: 817 unit, 107 database and 303 integration tests passed. No model changes are pending.

**Left for Module 4 onwards:** the frontend. The dev database still doesn't have the MedicalExamination migrations.

### 11.8 Module 4: frontend shared building blocks (2026-12-09)

**Built**
- **Types** (`types/requestDetail.ts`), matching 11.3 and Module 3:
  - The actions `check-in` and `update-progress`, ordered: Edit, Approve, Reject, Confirm Schedule, Check In, Reschedule, Update Progress, Upload Document, Escalate, Cancel.
  - The Next Action keys `examination-in-progress` (with `done`, `total`, `clinic`) and `awaiting-clinician-evaluation`.
  - The `InProgress` layout and the `examinationProgress` section (`{ procedures, done, total }`).
  - Every procedure status (`Pending`, `Scheduled`, `InProgress`, `Completed`, `Waived`, `NotRequired`), the ones a person may set, `isFinishedProcedure()`, and a procedure's `completedAt` and `waiveReason`. The schedule gains `checkedInAt` and `checkedInBy`.
  - `StageDocument` is now readable or restricted. A restricted one has only `documentType`, `stage`, `uploadedAt` and `restricted: true`; `isRestrictedDocument()` tells them apart. `DocumentStage` gains `medical-examination`, and a document type may be `clinical`.
  - The inputs and problem codes of Check In, Update Progress and the waive reasons.
- **Service:** `checkIn`, `updateProgress` (both with `Idempotency-Key`) and `waiveReasons`.
- **Shared pieces:**
  - `utils/zonedDateTime.ts`: a time on the clinic's clock, whatever the browser's zone. `toZonedInputValue` gives a `datetime-local` value, `fromZonedInputValue` gives the UTC instant the API takes, and `zonedDate` gives the clinic's date. Intl only. A time skipped by daylight saving moves forward; a repeated time takes the earlier one. Checked by hand for Asia/Manila and New York's spring gap and autumn overlap.
  - `ProgressMeter`: "2 of 6 tests complete" with a bar, as a `progressbar` whose value text is the summary.
  - `DocumentTable` rows may carry their own `icon`.
- **Restricted rows** in Documents at this Stage: a lock, the type name, "Clinical document · Medical examination", a Restricted badge and "Only medical staff can open clinical documents." No View or Download, as the API sends no id. A confirmation can only be linked to a readable document.
- **Texts:** the two actions, the two Next Actions, the stage, the restricted texts, every procedure status, and Checked In On and By.
- **Procedure tones:** Pending, Waived and Not Required neutral, Scheduled info, In Progress warning, Completed success.

**Not yet:** Check In and Update Progress still open "coming soon", and the Overview shows nothing for `examinationProgress`. Both come in Module 5.

**Checks:** `npm run lint`, `npx tsc -b` and `npm run build` pass. The frontend has no test framework.

### 11.9 Module 5: frontend sections and dialogs (2026-12-09)

**Built**
- **Check In** (`CheckInDialog`): the appointment, then "Checked in at" on the clinic's clock (`datetime-local`), filled in with now.
  - Left as filled in, it sends no time, so the server records its own "now". Changed, it records a late entry, checked before sending: not in the future and not before the appointment day.
  - The key is kept after no answer, as in the scheduling dialogs. `before-appointment` has its own message; the other conflicts reload the page.
- **Update Progress** (`UpdateProgressDialog`): one block per test with its current status and a status select.
  - The select offers Scheduled, In Progress and Completed, plus Not Required on a conditional test or Waived on any other.
  - Completed asks for the completed time (filled in with now; left as it is, the server's now; not in the future, not before check-in). Waived asks for a reason from `waive-reasons`.
  - The Fit-to-Work Evaluation is shown as "recorded with the results", not editable. There are no notes anywhere.
  - Only tests whose status, time or reason changed are sent. With nothing changed, it says so and sends nothing.
  - The API's field errors (`procedures[i].field`) are shown on the right test.
- **Examination Progress card:** `ProgressMeter` ("2 of 6 tests complete"), then each test with its status, its completed time or waive reason, and "(if required)" on conditional tests. The evaluation shows "Recorded with the results".
- **Clinic Schedule Details:** Checked In On and Checked In By, only once checked in.
- **Next Action:** the texts for `examination-in-progress` and `awaiting-clinician-evaluation`. The card repeats Check In when the viewer has it, and Update Progress only while tests are open. The header keeps Update Progress afterwards, for corrections (M13 departure, 11.6).
- **Upload Document:** choosing a clinical type shows a warning that only users allowed to view clinical documents can open it afterwards. At the Medical Examination stage the Medical Examination Report is chosen first.
- **From another tab,** Check In and Update Progress open the Overview first, since they work from its appointment and procedures. The dialog opens once the Overview has loaded.
- `TextField` takes `datetime-local` and `max`.

**Checks:** `npm run lint`, `npx tsc -b` and `npm run build` pass. The frontend has no test framework; the dialogs are tried in the browser in Module 6, which needs the dev database migrated.

### 11.10 Module 6: verification (2026-12-09)

**Automated**
- Backend, Release: 817 unit, 107 database and 303 integration tests pass. No model changes are pending.
- Frontend: `npm run lint`, `npx tsc -b` and `npm run build` pass.
- `zonedDateTime`: checked by hand for Asia/Manila, and for New York's spring gap (02:30 becomes 03:30) and autumn overlap (the earlier time).

**Developer database** (migrated with the user's approval, `--migrate`):
- Applied `20261209012047_MedicalExamination` and `20261209014751_MedicalExaminationData`.
- Per client (2): 5 waive reasons, `crew-no-show`, and the 5 clinical document types. The 12 standard types are unchanged. The append-only trigger is in place.
- No request was changed: none is checked in, and there are no procedure changes.
- The new permissions are granted to no role (M2). An administrator assigns them.

**Browser checks** (a confirmed request on or after its appointment day; one user with `track-examination`, one with `view-clinical-documents` and one without):
1. Scheduled: the Next Action card and the header offer Check In; the dialog shows the appointment and now on the clinic's clock.
2. Check In with the time unchanged, then the InProgress layout: Checked In On/By, Examination Progress "0 of N", Next Action "Examination in progress".
3. Update Progress: Completed with a time, Waived with a reason, Not Required on a conditional test, the evaluation read-only; a future time refused; nothing changed refused.
4. Every test finished: Next Action "Awaiting Clinician Evaluation", no Update Progress on the card, still in the header.
5. Upload a clinical report: the warning shows. Without `view-clinical-documents` the row is restricted (lock, no buttons); with it, View and Download work.
6. Cancel is not offered after check-in.

Status: pending, waiting for the test data to be set up.

## 12. The Results & Clearance stage

**Task:** record each test's coded result, the overall medical result and the clearance, release them, and show the Results & Clearance Overview. **Summary-level results only:** detailed values (lab numbers, findings, diagnoses) stay in the uploaded reports. As before, the clinic doesn't use ImmunoCare; authorized medical staff record what it reports.

**Status: decisions R1–R14 approved on 2026-12-09, with the recommended options.**

**Prerequisite:** the Approved, Clinic Scheduled and Medical Examination stages are built and merged (sections 9–11). The Medical Examination browser checks are still open (11.10, IM-120), as are Clinic Scheduled's (IM-112).

### 12.1 Audit of the repository (2026-12-09)

| Area | What exists | What this task needs |
|---|---|---|
| Status | `ForReview` exists, already labelled "Results & Clearance" in the browser. Transitions `InProgress → ForReview` and `ForReview → Completed` exist. Nothing sets `ForReview` yet. | No new status (R1) |
| Procedures | `Kind` (Examination, Laboratory, Imaging, Diagnostic, DrugTest, Evaluation) and `Status` with history (section 11). The Evaluation stays `Pending`. No result fields. | Per-test result code and result status |
| Permissions | `view`, `create`, `submit`, `approve`, `schedule`, `upload-documents`, `track-examination`, `view-clinical-documents`. Also `peme.view` ("View PEME results and certificates") and `peme.manage`, held by the Medical Officer and Crewing Officer roles. The PEME module isn't built. | Record and clearance-read permissions (R2, R3) |
| Document sensitivity | `Standard` or `Clinical` (M6). | A level for the clearance certificate (R3) |
| SLA | Starts at approval; **stops at `Completed`** (decision 2). Met or Breached shown only once completed. | Stops when results are released (R6) |
| Tracker | A milestone is completed once its status is reached; at `ForReview`, Results & Clearance is complete and Fit-to-Work / Final is current. | R9 |
| Overview today | `ForReview` uses the PendingApproval layout, Next Action `clearance-review` for approvers, tracker label `results-review`. | A Results & Clearance layout |
| Purposes | PEME, FIT-TO-WORK, PERIODIC, VACCINATION, DIAGNOSTIC, OTHER per client, with an optional SLA target. No validity setting. | Validity rules (R5) |
| Crew data | **No date of birth and no flag state** in the data. | Validity by age or flag can't be built yet (R5) |
| Request kinds | `MedicalService`, `FollowUp`, `AdditionalTest`, `Other`. The wizard opens only an existing draft from the address (`?draft=`); there is no prefill. | `TODO(follow-up-prefill)` (R12) |
| Field encryption | None in the repository. | `TODO(field-encryption)` (R13) |
| PDF | No PDF library (decision 6); Print is the browser's. | Print shows only what the server sent |
| Frontend | `StatusBadge`, `ActionCard`, `KeyValueCard`, `DocumentTable`, `FormDialog`, `ProgressMeter`, `EntitySummaryStrip`. **There is no `StatMetricList`**; the summary strip is `EntitySummaryStrip`. The detail components live flat in `detail/`, not in `tabs/overview/sections/`. | R14 |
| **Developer data** | 112 seeded `ForReview` and 982 `Completed` requests, none with a package, results or release record. | R11 |

### 12.2 Decisions (approved)

**R1. Status: one status with an outcome.** `ForReview` *is* "Results & Clearance"; nothing is renamed (as M1). Recording results moves `InProgress → ForReview` and stores the outcome on the request. The request leaves this stage only through the Fit-to-Work / Final task (`ForReview → Completed`, out of scope), whatever the outcome. **Cancel stays unavailable.**
- *Alternative:* two steps (`ResultsReleased → Cleared/NotCleared`). Not recommended: the mockup shows both together, and the clinic reports them together.

**R2. Who records results.**
- New permission `medical-requests.record-results` ("Record examination results and clearance"), granted to no role; Administrator has it by definition. Recommendation for administrators (not applied): the Medical Officer. *(Granted to roles on 2026-12-25: medical-request-lifecycle.md.)*
- **The approver may also record results.** Approval decides whether the examination happens; recording reports what the clinic found. A separation rule would block small clients with one medical officer. *Alternative:* forbid it for the same request, as approving one's own request is forbidden.
- `TODO(clinic-integration)`: a clinic portal or integration calls the same command.

**R3. Who sees what: three levels, left out of the API response, never only hidden.**

| Data | Any viewer (`view`) | + `view-clearance` (new) | + `view-clinical-documents` |
|---|---|---|---|
| Clinic, exam date, results released time | ✓ | ✓ | ✓ |
| Medical Result, Medical Clearance, Valid Until, the outcome chip, the outcome's Next Action and tracker label | — | ✓ | ✓ |
| Clearance certificate (View / Download) | — | ✓ | ✓ |
| Per-test results, restriction summary, clinical reports | — | — | ✓ |

- **`view-clearance`** ("View medical clearance"): new, granted to no role. Recommendation for administrators: Crewing Officer and HR. *(Granted to roles on 2026-12-25: medical-request-lifecycle.md.)*
- **Clinical results reuse `view-clinical-documents`** (its description becomes "View clinical documents and results"; the code stays). Per-test results and clinical reports are the same level of data, and one permission is simpler to administer. It includes everything `view-clearance` shows.
- **Without `view-clearance`** the Results & Clearance Details card shows the clinic and dates with "The outcome is shown to authorized users only". The frame sends no outcome, and the Next Action is a neutral "Results released".
- **Fit with Restrictions:** the restriction summary only with clinical access; with `view-clearance` only, "Restrictions apply — contact the medical officer."
- **The clearance certificate:** a new standard document type `MEDICAL_CLEARANCE_CERTIFICATE` with a new sensitivity **`Clearance`**: listed as restricted (M6) and refused (404, logged) without `view-clearance` or `view-clinical-documents`.
- *Alternative:* show the outcome to every viewer and use `view-clearance` only for the certificate. Simpler, and the brief's card is "visible to anyone who can view the request". But a verdict such as Unfit is health information, and the brief's own access levels put it behind `ViewClearance`.

**R4. Result coding.**
- **Per-test result codes** are a lookup per client and procedure kind (`ResultCodes`), seeded and **marked for review by the medical officer**. Each code suggests a result status.

| Kind | Codes (suggested status) |
|---|---|
| Examination, Imaging, Diagnostic | `normal` Normal (Cleared), `abnormal` Abnormal (Flagged) |
| Laboratory | `within-normal` Within Normal Limits (Cleared), `abnormal` Abnormal (Flagged) |
| DrugTest | `negative` Negative (Cleared), `positive` Positive (Flagged) |

- **Per-test result status:** `Cleared` or `Flagged`, chosen by the recorder (defaulting to the code's suggestion). Waived and Not Required tests keep their status and get no result.
- **The overall Medical Result** and **Medical Clearance** are fixed in code, because the rules depend on them:

| Medical Result | Allowed clearance |
|---|---|
| Fit to Work | Cleared |
| Fit with Restrictions | Conditionally Cleared, Not Cleared |
| Unfit | Not Cleared |
| Pending Further Evaluation | Pending |

- **The Fit-to-Work Evaluation's result is the overall Medical Result**: recording sets the evaluation procedure to Completed with that result, so it is never entered twice or inconsistently.
- **No free text** except the restriction summary (required for Fit with Restrictions, at most 500 characters, refused otherwise).

**R5. Validity rules.**
- `ClearanceValidityRules` per client: an optional purpose (none = the client's default), `DefaultMonths`, `MaxMonths`. Seeded per client as a default rule of **12 months, maximum 24**, **marked for review by the medical officer**. No limit is hard-coded beyond 1–60 months as a sanity range.
- **Valid Until** defaults to the released date plus the default months; editable, not before the released date, not after the released date plus the maximum. Required for Cleared and Conditionally Cleared; refused for Not Cleared and Pending.
- **Age and flag state can't be used yet**: the crew data has neither. The rule table leaves room for them (`TODO(validity-by-age-flag)`).

**R6. When the SLA stops.**
- The clock stops **when the results are recorded** (`ForReview`), not at `Completed`: decision 2 changes. The SLA card and the summary strip then show the final result ("Met – 2.5 days" or "Breached – 1.5 days over") instead of a countdown.
- **The stop time is when the results were recorded in ImmunoCare**, not the Results Released time typed in the dialog, so a late or wrong entry can't move the SLA. The released time is shown separately. *Alternative:* stop at the typed released time (closer to the clinic's event, but editable).
- Requests without a results record (the seeded `ForReview` and `Completed` ones) keep today's behaviour: running at `ForReview`, stopped at `Completed`.

**R7. Correcting results** (the backend on 2026-12-09, the screen on 2026-12-27: 12.11).
- While the request is `ForReview`, a user with `record-results` can correct any part with a **required reason** (a lookup: `entry-error`, `clinic-amended-report`, `other`; seeded, marked for review). No free-text reason, so no medical details are typed in.
- The previous values are kept in `MedicalRequestResultChanges` (append-only, as the procedure changes). Each correction writes the history, an outbox event and the change history.
- A correction doesn't move the SLA stop time.
- Not possible after `Completed`.

**R8. Outbox.** `MedicalClearanceRecorded`: requestId, clientId, medical result code, clearance code, valid until, recorded at, and whether it is a correction. **No per-test results and no restriction text.** (Since 2026-12-28, version 2: requestId, clientId, who and when only.) Consumers find the crew member through the request.

**R9. Tracker and timeline.** Keep the milestone rule (as S9 and M9). Results & Clearance is reached when the results are recorded; it shows that time and, with `view-clearance`, "Completed – Cleared". Fit-to-Work / Final is the current step.
- *Alternative:* keep Results & Clearance highlighted as current, as the mockup shows. That changes the shared milestone rule and the Step 5 tracker, which M9 decided against.

**R10. Allowed actions and Next Action in Results & Clearance.**

| | Record Results | Correct Results | Upload Document | Escalate | Reschedule, Update Progress, Cancel |
|---|---|---|---|---|---|
| InProgress, every test finished | `record-results` | — | as today | as today | as today (Cancel —) |
| ForReview with recorded results, any outcome | — | `record-results` and `view-clinical-documents` (R7, 12.11) | `upload-documents`, stage `results-clearance` | as today | — |

- **Header order:** Edit, Approve, Reject, Confirm Schedule, Check In, Reschedule, Update Progress, Record Results, Correct Results, Upload Document, Escalate, Cancel.
- **Next Action** (with `view-clearance`):
  - Cleared: `proceed-to-fit-to-work`, "Proceed to Fit-to-Work / Final".
  - Conditionally Cleared: `review-restrictions`.
  - Not Cleared: `not-cleared`.
  - Pending Further Evaluation: `further-evaluation-required`, with a link to the wizard.
  - Without `view-clearance`: `results-released`.
- **On the Medical Examination page:** "Awaiting Clinician Evaluation" gains the Record Results & Clearance button.
- A request with no procedures (M7) records only the overall result.

**R11. Older ForReview requests (the 112 seeded ones).** As S10 and M11: a `ForReview` request with **no results record** keeps today's layout, Next Action and SLA. No backfill.

**R12. Final documents and follow-ups.**
- **Required:** at least one Medical Examination Report, plus the clearance certificate when Cleared or Conditionally Cleared. They are chosen from the request's documents, or uploaded from the dialog through the existing upload endpoint.
- The chosen documents are linked to the results (`MedicalRequestResultDocuments`) and show **Final** in Documents at this Stage.
- **Pending Further Evaluation** links to the wizard with Request Kind Follow-up. The wizard can't be prefilled yet (it only opens drafts): `TODO(follow-up-prefill)`.

**R13. Restriction summary storage.** The repository has no field encryption. The column is stored plain, with `TODO(field-encryption)`, and is left out of every response, log, outbox payload and change-history summary without clinical access.

**R14. Frontend structure.** Follow the repository's layout (flat files in `detail/`, as sections 9–11) rather than the brief's `tabs/overview/sections/` folders. "Extend `StatMetricList`" becomes the SLA display in `EntitySummaryStrip` and the SLA card. The frontend has no test framework or mock services, so "(+ mocks)" is left out.

### 12.3 Contract sketch (detailed after approval)

| Endpoint | Body | 200 |
|---|---|---|
| `POST /api/medical-requests/{id}/results` | `{ "version", "procedures": [{ "id", "resultCode", "resultStatus" }], "medicalResult", "clearance", "restrictionSummary"?, "releasedAt", "validUntil"?, "documentIds": [] }` + `Idempotency-Key` | `{ "id", "status": "ForReview", "version" }` |
| `POST /api/medical-requests/{id}/results/corrections` | the same fields, changed ones only, + `"reasonCode"` + `Idempotency-Key` | as above |
| `GET /api/medical-requests/{id}/result-options` | — | the result codes per procedure, the validity rule for the request's purpose (`defaultMonths`, `maxMonths`), the allowed clearance per result |
| `GET /api/medical-requests/{id}/results/correction-options` | — | the recorded values with their version, the correction reasons, the check-in and time zone, and the result options (12.11) |

**New 409 codes:** `not-in-examination`, `tests-unfinished`, `not-for-review` (corrections), `stale-version`, `idempotency-key-reused`, `procedure-not-on-request`, `document-not-on-request`. Field errors (400): a code not valid for the procedure's kind, an inconsistent clearance, the restriction summary rule, a released time in the future or before check-in, Valid Until outside the rule, missing final documents.

**Layout `ResultsClearance`** (`ForReview` with a results record, R11), one layout for all four outcomes:
- `resultsClearanceDetails`, then `examinationResults`, `requestTimeline`, `slaTurnaround`, `stageDocuments` and `nextAction`.

**Section data:**
- `resultsClearanceDetails`: clinic (name, address, phone), examDate, releasedAt; and, with `view-clearance`, `medicalResult`, `clearance`, `validUntil`, `validityMonths`, the certificate's document id. `restrictionSummary` only with clinical access, otherwise `restrictionsApply: true` for Fit with Restrictions.
- `examinationResults`: with clinical access, `{ "procedures": [{ "id", "name", "kind", "resultCode", "resultName", "resultStatus" | "Waived" | "NotRequired" }] }`. Without it, `{ "restricted": true }` and nothing else. **Every response that includes it, or the restriction summary, is logged as a clinical read** (`medical-request.clinical-results-read`).
- `slaTurnaround`: gains `stoppedAt` and the final `elapsedDays` with Met or Breached once stopped.
- **Frame:** gains `outcome` (`{ medicalResult, clearance }`) with `view-clearance` only.

**Data:**
- `ResultCodes` (per client and kind, seeded).
- `MedicalRequestProcedures` + `ResultCode`, `ResultStatus`, `ResultRecordedAt`, `ResultRecordedBy`.
- `MedicalRequests` + `MedicalResult`, `Clearance`, `RestrictionSummary`, `ResultsReleasedAt`, `ClearanceValidUntil`, `ResultsRecordedAt`, `ResultsRecordedBy`.
- `ClearanceValidityRules` (seeded).
- `MedicalRequestResultChanges` (append-only).
- `MedicalRequestResultDocuments`.
- `CorrectionReasons` (seeded).
- `DocumentTypes`: the `Clearance` sensitivity and `MEDICAL_CLEARANCE_CERTIFICATE`.
- A reviewed idempotent script; no existing request, grant or status changed.

### 12.4 Modules (after approval)

0. These decisions and the contract. 1. Domain and application. 2. Infrastructure. 3. API, authorization and audit. 4. Frontend shared building blocks. 5. Frontend sections and the Record Results dialog. 6. Verification and docs.

### 12.5 Module 1: domain and application (2026-12-09)

**Built**
- **Domain** (`Medical/MedicalResults.cs`, `MedicalRequest`):
  - The enums `MedicalResult`, `MedicalClearance` and `ResultStatus`.
  - `ClearanceRules`, the one place the R4 matrix, the restriction summary (500 characters), the validity, the certificate and the evaluation's code are decided.
  - The client lookups `ResultCode` (per procedure kind), `ClearanceValidityRule` (by purpose, or the client default) and `ResultCorrectionReason`.
  - The history `MedicalRequestResultChange`: one snapshot per recording or correction, with the reason code, the values, the tests' results and the document ids as JSON. The links `MedicalRequestResultDocument` hold the final documents.
  - `RecordResults` needs a checked-in request whose tests are all finished. It sets each Completed test's result and completes the Fit-to-Work evaluation with the overall result as its code. It then sets the request's fields, links the final documents, adds the snapshot and moves InProgress → ForReview at the recording time.
  - `CorrectResults` works only on ForReview with results. It applies the full new values and adds a snapshot with the reason; the status and the SLA stop don't move. A test whose result didn't change keeps its recording time.
  - Each procedure gains `ResultCode`, `ResultStatus`, `ResultRecordedAt` and `ResultRecordedBy`. `DocumentSensitivity` gains `Clearance`, and `DocumentStage` gains `results-clearance`.
- **Permissions:** `medical-requests.record-results` and `medical-requests.view-clearance`. They are given to Administrator only, through `Permissions.All`, and to no other role.
- **Application** (`RequestResults.cs`):
  - `RequestResultsService.RecordAsync` checks in the usual order: key, user, permission, fields, store (FOR UPDATE), replay, status, version, unfinished tests, then the rules. The rules cover procedure and document ownership, the matrix, the summary, the release time, the validity, the result codes, and the report and certificate types.
  - `CorrectAsync` takes only what changed. The recorded values fill in the rest, and details the new outcome doesn't have are dropped. It needs an active reason and at least one change. A result carried over unchanged keeps its code even if that code has been deactivated since.
  - `OptionsAsync` gives the result codes for each Completed test (none for the evaluation or a waived or not-required test), the validity rule (purpose, then client, then 12/24 months) and the matrix.
  - The `MedicalClearanceRecorded` outbox event carries ids, codes, Valid Until and the time only (since 2026-12-28, ids and the time only). It never carries the restriction summary or a test's result.
  - The validity dates are on the clinic's clock.
- **The Overview:**
  - A new `ResultsClearance` layout, used only for ForReview with results (R11).
  - `resultsClearanceDetails` always sends the clinic, the exam date and the release time. The outcome, Valid Until, the validity months and the certificate id are sent only with view-clearance or clinical access. The restriction summary is sent only with clinical access; otherwise the section sends `restrictionsApply: true`. Without either access it sends `outcomeRestricted: true`.
  - `examinationResults` lists each test with its result code and status. Without clinical access it sends `{ "restricted": true }`.
  - A procedure's result is never serialized with the procedures.
  - `RequestOverviewView.ClinicalResultsRead`, which is never sent, marks an answer that holds clinical results, so Module 3 can log it as a clinical read.
  - Documents linked to the results are `final`. A restricted document doesn't say so. The certificate (Clearance sensitivity) is readable with either access.
- **The SLA** stops at `ResultsRecordedAt` (R6), as Met or Breached, and stays there after Completed. `slaTurnaround` gains `stoppedAt`. Requests without results answer as before.
- **Next Action and actions** (R10):
  - `awaiting-clinician-evaluation` is the turn of whoever can record results.
  - `record-results` appears once every test is finished.
  - After recording, the key follows the clearance: `proceed-to-fit-to-work`, `review-restrictions`, `not-cleared` or `further-evaluation-required`. The last one is the turn of whoever can create a request. A viewer who can't see the outcome gets `results-released`.
  - Uploads at ForReview with results go to the `results-clearance` stage.

**Not yet:** the DbContext mappings, the migrations, the seeds and the stores. All of them came in Module 2 (12.6).

**Checks:**
- The Release build passes.
- All 917 unit tests pass, 100 of them new: domain rules and every refused case, the service checks and their order, corrections, options, validity defaults, field removal for each access combination, the SLA Met, Breached and frozen, each outcome's Next Action, and validity months on the clinic's clock.
- The layout baseline is unchanged.
- The API integration tests pass, except `DatabaseStandardsTests.ReferencesBetweenClientOwnedTables_IncludeClientId`, which waited for Module 2's mappings.

### 12.6 Module 2: infrastructure (2026-12-09)

**Built**
- **EF mappings** (`ResultsClearanceConfiguration.cs`, and the request's, procedures' and attachments' configurations):
  - Every new table references its request through `(ClientId, MedicalRequestId)`.
  - A final-document link references `(ClientId, MedicalRequestId, MedicalRequestAttachmentId)`, through a new alternate key on attachments, so it can only point at the request's own attachment.
  - Links cascade from the request, so a link a correction removes is deleted. The attachment itself stays.
  - The history has a unique key per request and is append-only (a trigger in the data migration). `ProcedureResults` and `DocumentIds` are `jsonb`.
  - Validity rules allow one per purpose and one client default (partial unique indexes), with months between 1 and 60 and the default no higher than the maximum.
  - Result codes are unique per client, kind and code, and none exist for the evaluation or deliverables.
- **Database checks** (the same rules as `ClearanceRules`):
  - `CK_MedicalRequests_Results`: the results are recorded all together, only after a check-in, only at ForReview or Completed, and released no later than recorded.
  - `CK_MedicalRequests_Clearance` and `CK_MedicalRequestResultChanges_Clearance`: the matrix, the restriction summary and Valid Until.
  - `CK_MedicalRequestProcedures_Result`: a result only on a Completed procedure, with all four columns together.
  - The attachment stage check now includes `results-clearance`.
- **Migrations:**
  - `ResultsClearance` (schema).
  - `ResultsClearanceData` (idempotent; existing clients only). It adds the R4 result codes, the R7 correction reasons (`entry-error`, `clinic-amended-report`, `other`), a 12/24-month default rule per client, the `MEDICAL_CLEARANCE_CERTIFICATE` type with Clearance sensitivity, and the append-only trigger.
  - Everything seeded is marked for review. A client's own type with the same code is kept. No request, status, grant or attachment is changed, and no results are backfilled (R11).
  - The table is named `ResultCorrectionReasons`, not `CorrectionReasons` as in 12.3.
- **Start-up syncs:** clients created later get the same rows, and the certificate type through `StandardDocumentTypes`.
- **Stores:**
  - `RequestResultsStore` locks the row (FOR UPDATE) and reads the request with its procedures and links under the lock. The candidate documents are the request's included, undeleted attachments. The request, procedures, history, links and outbox go in one save, and the request's row is touched so its version moves on.
  - `RequestKeyUses` answers RecordResults for a ForReview transition and CorrectResults for a correction's snapshot.
  - `RequestDetailStore` fills `ResultsData`: the final documents and the linked certificate. Each procedure gets its result, with its code's name (none for the evaluation).
  - Both are registered in DI.
- **Fix:** Step 4 offered and accepted every type except Clinical, so it would have offered the clearance certificate. It now offers and accepts Standard types only.

**Checks:**
- The Release build passes, and the pending-model check reports no changes.
- 917 unit, 303 integration and 115 database tests pass.
- The 8 new database tests (`ResultsClearanceTests`) cover:
  - the recording and everything it saves, read back through the store;
  - a double click as one recording, with the key refused for a correction;
  - another request's document, unfinished tests and another client;
  - a correction, and the append-only history;
  - each database check;
  - the options;
  - every client's seeded rows;
  - the data migration run twice, keeping a client's own type.
- Three document-type tests were updated for the certificate (12 types).

**Not yet:** the dev database isn't migrated. It needs the user's approval, as for Medical Examination.

### 12.7 Module 3: API, authorization and audit (2026-12-09)

**Built**
- **`ResultsController`:**
  - `POST /api/medical-requests/{id}/results`
  - `POST /api/medical-requests/{id}/results/corrections`
  - `GET /api/medical-requests/{id}/result-options`

  Each needs `medical-requests.view` plus `record-results`; a missing permission is 403, logged by the filter. The POSTs take `Idempotency-Key` and answer a replay with `Idempotent-Replayed: true`.
- **Answers:**
  - 400 for field errors, with the field names in `errors`.
  - 404 for a request the caller may not see.
  - 409 with `code` for `not-in-examination`, `not-for-review` (with `status`), `tests-unfinished`, `stale-version`, `idempotency-key-reused`, `procedure-not-on-request` and `document-not-on-request`.
- **Access log:**
  - `medical-request.clinical-results-read` is written each time an Overview answer holds per-test results or the restriction summary, whatever the 30-minute view window. It is written before the answer is sent (fail closed). Its detail is `request {id}: results`, with the crew member as subject, and never a value.
  - `medical-request.results-refused` is written for a refusal by a rule (wrong status, unfinished tests): `request {id}: results refused, tests-unfinished`, or `correction refused, …`. It is written after the transaction, so a rollback can't lose it.
  - Request bodies are never logged.
- **Frame:** `outcome` (`{ medicalResult, clearance }`) is sent only with view-clearance or clinical access.
- **The clearance certificate's file** is served with either access. Without access it answers 404 and logs `clinical-document-refused` with ids only.

**Checks:**
- The Release build passes. 917 unit and 313 integration tests pass, 10 of them new:
  - `ResultsEndpointTests`: recording and replay; a missing key and field errors; tests unfinished with its log entry; a stale version, another request's document and an unknown request; 403 without the permission; correction before and after results; the options.
  - `RequestDetailEndpointTests`: what each access level gets over HTTP, a clinical read logged every time, and the certificate refused and served.
- The database is unchanged in this module.

### 12.8 Module 4: frontend shared building blocks (2026-12-09)

**Built**
- **Types** (`types/requestDetail.ts`):
  - `MedicalResult`, `MedicalClearance`, `ResultStatus` and the frame's optional `outcome`.
  - The `ResultsClearance` layout, with `resultsClearanceDetails` and `examinationResults`. `examinationResults` is either the tests or `{ restricted: true }`.
  - The `record-results` action, placed after Update Progress in the header order (R10).
  - The five new Next Action keys.
  - The `results-clearance` document stage, `final` on readable stage documents, and `stoppedAt` on the SLA (frame and card), with the frame's final `elapsedDays`.
  - The inputs, the result options and the problem codes of section 12.7.
- **Service:** `recordResults`, `correctResults` (used since 12.11) and `resultOptions`. The POSTs send `Idempotency-Key`.
- **Labels and tones** (`statusConfig.ts`): medical result, clearance and test result status. Green for fit or cleared, amber for restrictions or flagged, red for unfit or not cleared, blue for pending. The label always says which.
- **Frame:**
  - The header shows the clearance chip after the status, only when the frame sends `outcome`.
  - The tracker's Results & Clearance step shows "Completed – Cleared" above its time (R9).
  - Once the clock stopped, the summary strip's Remaining becomes Turnaround: "Met – 2.5 days" or "Breached – 1.5 days over", with the stop time (R6). Requests without results are unchanged (R11).
- **Overview:**
  - The SLA card shows Results Recorded On instead of Remaining Time once stopped. Elapsed Time is then the final turnaround.
  - Documents at this Stage marks final documents **Final**. The restricted row now says "Restricted document", since a clearance certificate can be restricted too.
  - The Next Action card has texts and tones for the new keys: red for Not Cleared, neutral for Results released.
  - Awaiting Clinician Evaluation offers Record Results & Clearance once every test is finished (R10). Until Module 5 it opens "coming soon".
  - Further evaluation required offers "Create follow-up request" to whoever can create a request. It opens an empty Create Medical Request through a callback, because the wizard has no address of its own (`TODO(follow-up-prefill)`).
  - The two new sections render nothing until Module 5.
- **Texts:** everything above, plus the two cards' texts and the success banner for Module 5.

**Checks:** `npm run lint`, `npx tsc -b` and `npm run build` pass. There is no frontend test framework (R14).

### 12.9 Module 5: frontend sections and the Record Results dialog (2026-12-09)

**Built**
- **Results & Clearance Details** (`detail/resultsCards.tsx`):
  - Every viewer sees the clinic, address, exam date and release time.
  - The medical result and clearance badges, Valid Until with its period ("12 Mar 2027 (1 year)") and the restrictions row appear only when the server sent them.
  - The restrictions row shows the summary with clinical access, or "Restrictions apply — contact the medical officer" with view-clearance only.
  - Without either access, the card says the outcome is shown to authorized users only.
  - View Clearance and Download Clearance open the linked certificate through the audited content endpoint. They appear only when the certificate is among the documents the viewer can open.
- **Medical Examination Results:**
  - Each test shows its result name and a Cleared or Flagged badge. Waived and Not Required tests show that status instead.
  - The evaluation shows "Overall result: Fit to Work".
  - Without clinical access the card shows only a lock and "Only medical staff can see the test results". The server sent nothing more.
- **Record Results & Clearance** (`detail/RecordResultsDialog.tsx`). It opens from the header or the Awaiting Clinician Evaluation card, on the Overview, as Check In does.
  - **Test results:** each Completed test that takes a result gets a result select and a Cleared/Flagged select. Choosing a code fills in its suggested status, which the recorder can change. The evaluation and Waived or Not Required tests take none.
  - **Medical result and clearance:** the clearance list follows the R4 matrix from the result options, and is filled in when only one is allowed. The restriction summary (with the counter and limit from the options) appears only for Fit with Restrictions.
  - **Results released at:** on the clinic's clock, defaulting to now, not in the future nor before the check-in. The field has no seconds, so a release in the check-in's own minute counts as the check-in itself (31 December 2026).
  - **Valid Until:** only for Cleared and Conditionally Cleared. It defaults to the release date plus the rule's default months, computed as .NET's `AddMonths` does, and follows the release date until the user changes it. It is limited to the rule's maximum.
  - **Final documents:** checkboxes for every document the viewer can open; restricted ones are counted, not listed.
    - With `upload-document`, a document can be uploaded inside the dialog and is chosen at once. The dialog then also checks for a Medical Examination Report, plus the certificate when cleared, by the type names `document-types` gives.
    - Without `upload-document` (that lookup needs it), the server alone checks the types.
    - If documents were uploaded and the dialog is closed without recording, the page reloads so they show.
  - **Errors:** each field error appears at its field, including `procedures[i].*`, mapped back to the test. `tests-unfinished` reloads the page with its own message. The key is kept after no answer, as in the other dialogs.
  - Success shows "Results recorded" and reloads the frame and the Overview, which then show the Results & Clearance layout.

**Checks:** `npm run lint`, `npx tsc -b` and `npm run build` pass. Not yet checked in a browser: the dev database isn't migrated.

### 12.10 Module 6: verification (2026-12-09)

**Automated**
- Backend, Release: 917 unit, 313 integration and 115 database tests pass. No model changes are pending.
- Frontend: `npm run lint`, `npx tsc -b` and `npm run build` pass.
- Valid Until's default checked by hand against .NET's `AddMonths`: 2026-01-31 + 1 month = 2026-02-28, 2024-02-29 + 12 = 2025-02-28, 2026-08-31 + 6 = 2027-02-28, 2026-12-09 + 12 = 2027-12-09.
- "Breached – N days over" checked by hand: 2.3 against a target of 2 reads 0.3, not 0.2999.

**Developer database** (migrated with the user's approval on 2026-12-09, `--migrate`, the API stopped):
- Applied `20261209110916_ResultsClearance` and `20261209110926_ResultsClearanceData`.
- Per client (2): 10 result codes, 3 correction reasons, a 12/24-month default validity rule, and `MEDICAL_CLEARANCE_CERTIFICATE` with Clearance sensitivity. The 12 standard and 10 clinical types are unchanged. The append-only trigger is in place.
- No request was changed: none has results, and there are no result changes or links. The 112 seeded `ForReview` requests keep their earlier layout (R11).
- The new permissions are granted to no role (R2, R3).

**Browser checks.** They need the migrated database, an InProgress request with every test finished, and three users: one with `record-results` and `view-clinical-documents`, one with `view-clearance` only, and one with neither.
1. Awaiting Clinician Evaluation: the Next Action card and the header offer Record Results & Clearance, and the header places it after Update Progress.
2. The dialog:
   - result codes per test, with the suggested status filled in;
   - the clearance follows the medical result (filled in for Fit to Work);
   - the restriction summary only for Fit with Restrictions;
   - a future release time refused;
   - Valid Until defaulted, and refused past the maximum;
   - a missing report or certificate refused;
   - an upload in the dialog is chosen at once.
3. After recording:
   - the Results & Clearance layout, with the "Results recorded" banner;
   - the header's clearance chip and "Completed – Cleared" on the tracker;
   - Turnaround "Met – N days" in the summary strip, and Results Recorded On on the SLA card;
   - the linked documents marked Final.
4. Each outcome's Next Action:
   - Cleared: Proceed to Fit-to-Work / Final.
   - Conditionally Cleared: Review restrictions.
   - Not Cleared: Not cleared, in red.
   - Pending Further Evaluation: Further evaluation required, with Create follow-up request for a user who can create one.
5. Access levels:
   - With clinical access: the test results and the restriction summary (each Overview load is logged as `clinical-results-read`).
   - With `view-clearance` only: the outcome, "Restrictions apply", the certificate's View and Download, and a lock on the test results.
   - With neither: "The outcome is shown to authorized users only", "Results released", no chip, and the certificate row restricted.
6. Print shows only what the server sent.

Status: pending, waiting for the test data (the database is migrated).

### 12.11 Correct Results: the screen (2026-12-27)

**Built**
- **Action `correct-results`** (`RequestActionPolicy.CanCorrectResults`): `ForReview` with recorded results, whatever the outcome, for a viewer who holds `record-results` and can see clinical results. The form shows every recorded value, so nobody corrects what they can't see, as for Finalize (F11). Read-only viewers, older requests without results (R11) and closed requests don't get it. No grant changed: the standard roles with `record-results` (Administrator, Medical Officer) hold both.
- **`GET .../results/correction-options`:** the recorded values with their version, the active reasons, the check-in and time zone, and the same options as recording.
  - It needs `record-results` and `view-clinical-documents` (403), and answers 409 `not-for-review` or `request-closed` with `status`.
  - Each answer is logged as `medical-request.clinical-results-read` before it is sent (fail closed), without a value.
  - A recorded result code that was deactivated since comes with its name.
- **The dialog** is `RecordResultsDialog` with `mode="correct"`; what it holds and sends is in `detail/resultsForm.ts`, with unit tests.
  - It opens with the recorded values, needs a reason from the lookup (no free text) and sends only what changed. Without a change it says so and sends nothing.
  - The release time is compared as the field shows it, so its seconds are never sent as a change. A recorded Valid Until doesn't follow a changed release date.
  - After a conflict it loads the recorded values again and keeps the user's own changes.
- **Where:** the request header, after Record Results, and Step 4 of Track Request, as a dialog. Not on the Next Action card, where finalizing stays the main step.
- Success shows "Results corrected", without a clinical detail.

The correction endpoint, its history, the outbox event and the SLA didn't change.

## 13. The Fit-to-Work / Final stage and Finalize & Release

**Task:** close a Results & Clearance request with Finalize & Release to Deployment, write the crew member's clearance, and show the final Overview. Out of scope: the Planning & Deployment screens, expiry reminders and notifications, building Reopen, the other tabs, real AI, and Crew Medical Records or Workforce Readiness screens.

**Status: decisions F1–F12 approved on 2026-12-09, with the recommended options, including both changes to existing behaviour (F2's `request-closed` for Rejected and Cancelled; F4's Final for documents uploaded during Results & Clearance). Flagged test results stay amber.** The mockup of a completed request hasn't been received (the image attached to the brief was the Create Medical Request Step 5 screen); the cards follow the brief's text, and the mockup is needed only by Module 5.

**Prerequisite:** the stages of sections 9–12 are merged, and the dev database has their migrations. Their browser checks are still open (IM-112, IM-120, IM-128).

### 13.1 Audit of the repository (2026-12-09)

| Area | What exists | What this task needs |
|---|---|---|
| Status | `Completed` ("Fit-to-Work / Final" in the browser) and `ForReview → Completed`. Nothing sets `Completed` yet. `MedicalRequest.CompletedAt` exists; the dashboard counts PEME requests by it. No `ClosedNotCleared`. | F1 |
| Outcome | Stored on the request since section 12: `MedicalResult`, `Clearance`, `ClearanceValidUntil`, `ResultsReleasedAt`. | Read at finalizing |
| Write endpoints | Drafts (create, details, service and coverage, schedule, attachments, review, submit), approve, reject, confirm-schedule, reschedule, documents, check-in, progress, results, corrections. Each already refuses a Completed request, but each with its own code (`not-pending-approval`, `not-approved`, `not-scheduled`, `documents-closed`, `not-in-examination`, `not-for-review`); draft endpoints answer only drafts. | F2: one guard and one answer |
| Escalate | Offered only while `IsOpen` (not Completed); no flow behind it. | F11 |
| Crew records | **No Crew Medical Records or Workforce Readiness module** (no services or screens). The dashboard reads demo data: `CrewMember.Readiness` (Ready, InProcess, ForAction), `AvailableForDeployment`, `MedicalCertificates` (Peme, MedicalCertificate, Vaccination, TrainingMedicalFit) and `ReadinessSnapshots`, written only by the demo seeder. | F3 |
| Required documents | `PackageRequiredDocumentTypes`: Step 4's required documents per package. R12 requires a Medical Examination Report and, when cleared, the certificate at recording. No Fit-to-Work Assessment type. | F4 |
| Time zone | `Clients.TimeZoneId` (Asia/Manila for both seeded clients); SLA due dates and validity dates already use it. | F5 |
| Receiving team | `RequestingUnits` (Step 1 "Requested By", e.g. "HR – Manning & Deployment"). No client settings table. | F6 |
| SLA | Final turnaround frozen at the results recording (R6), rounded down to 0.1 working day. | F7 |
| Audit | `ChangeHistoryInterceptor` writes `AuditLog` rows in the same save as the change (atomic success audit); refusals go to the access log after the transaction (as `results-refused`). | F2, F9 |
| Frontend | No `StatMetricList` (R14): the SLA display lives in `EntitySummaryStrip` and the SLA card. No `ChecklistGate`. `PageHeader` has no closed indicator. | Module 4 |
| **Developer data** | 982 seeded `Completed` requests with no results or finalization record. | As R11: they keep today's layout |

### 13.2 Decisions (approved)

**F1. One `Completed` status; the outcome stays where it is.** Finalizing moves `ForReview → Completed` for Cleared, Conditionally Cleared and Not Cleared; no `ClosedNotCleared` status. The outcome is already stored (section 12), so a second status would only duplicate it, and every status list, the tracker, the dashboard and the filters would need it.

| Clearance | Final status badge | Readiness (stored) | Readiness on read |
|---|---|---|---|
| Cleared | Completed – Cleared (green) | Ready for Onboarding | Expired once Valid Until has passed |
| Conditionally Cleared | Completed – Cleared with Restrictions (amber) | Ready with Restrictions | Expired once Valid Until has passed |
| Not Cleared | Closed – Not Cleared (red) | Not Ready | Not Ready (no validity) |
| Pending | — finalizing refused (`results-pending`) | — | — |

- The header's status badge stays "Fit-to-Work / Final" for every viewer. Its colour follows the outcome, but only for viewers who may see it (R3). Others get the neutral green.
- *Alternative:* `ClosedNotCleared` as its own status, as the brief offers. Not recommended, for the reasons above.

**F2. Closed requests are read-only, through one guard.**
- **Closed** means `Completed`, `Rejected` or `Cancelled`.
- Every command that changes a submitted request checks the guard first, after the request is found: approve, reject, confirm-schedule, reschedule, documents, check-in, progress, results, corrections and finalize.
- A closed request is answered **409 `request-closed`** with `status`.
- Each refusal is logged to the access log after the transaction as `medical-request.closed-change-refused`, with detail `request {id}: {command} refused, request-closed`, ids only.
- Draft endpoints are unchanged: a submitted request is not a draft (404, as today).
- **Change to existing behaviour:** a Rejected request currently answers `not-pending-approval` and so on; it will answer `request-closed`. The browser already reloads on an unknown conflict.
- **What stays on a closed request:** View, Download, Print, and reading the Overview. No actions are offered.
- **Reopen (designed, not built, `TODO(reopen)`):**
  - `POST /{id}/reopen` with `version`, a required reason code (a lookup) and `Idempotency-Key`, under a new `medical-requests.reopen` permission (Administrator only).
  - It moves `Completed → ForReview` and keeps the finalization in a history row.
  - It marks the crew clearance record superseded.
  - It writes `MedicalRequestReopened`. The SLA stays frozen.

**F3. A minimal `CrewMedicalClearances` table; the dashboard's demo data isn't touched.** There is no module to call. Finalizing writes one row per request in the same transaction:
- **Columns:** client, crew member, request (unique), purpose (the clearance type), medical result, clearance, cleared on (the results' release time), Valid Until, readiness code, recorded at and by, and a `Superseded` flag for Reopen.
- Finalizing marks the crew member's earlier current row of the same purpose superseded, so each crew member and purpose has one current row.
- **Outbox `MedicalRequestCompleted`:** requestId, clientId, crewMemberId, clearance code, Valid Until, readiness code and the finalization time. No restriction text and no test results. Since 2026-12-28 (version 2) it carries requestId, clientId, crewMemberId, who and when only.
- *Not done:* updating `CrewMember.Readiness` or adding a `MedicalCertificates` row. Those are old demo data. Since Workforce Readiness, part C, the dashboard reads the crew medical records, which finalizing files, so it reflects finalized requests.
- *Alternative:* also set `CrewMember.Readiness = Ready` and add a Peme certificate. That's quicker for the dashboard, but it writes into data no module owns.

**F4. Required final documents.**
- **New table `FinalDocumentRequirements`:** client, an optional purpose, an optional package, the document type, and `ClearedOnly` (required only for Cleared and Conditionally Cleared).
- A request needs the union of its purpose's rows and its package's rows.
- **New standard type `FIT_TO_WORK_ASSESSMENT`** ("Fit-to-Work Assessment"), sensitivity **Clearance**, like the certificate. It states fitness, not test values.
- **Seed, for every client's PEME purpose, marked for review:**
  - the Medical Clearance Certificate, cleared only;
  - the Fit-to-Work Assessment, for every outcome.
- **What counts as "Final":** a document linked to the results (R12), **or any document uploaded at the `results-clearance` stage**, since everything uploaded after the results is final-stage material.
  - **Change to existing behaviour:** Module 4's Final badge then also shows on documents uploaded during Results & Clearance.
  - *Alternative:* finalizing links the documents (a source column on `MedicalRequestResultDocuments`). Not recommended: the links would no longer match the last result snapshot.
- Missing requirements refuse finalizing: **409 `final-documents-missing`**, with the missing type codes.

**F5. Expired on read, in the client's time zone.**
- Readiness is Expired when today (`Clients.TimeZoneId`, Asia/Manila for the seeded clients) is after Valid Until. Valid Until is the last valid day.
- It is worked out by a pure resolver with the injected clock, wherever readiness is shown: the final details card, the Next Action and the outbox event's stored code (never Expired at finalizing). No jobs.
- The brief says Asia/Manila; the client's own zone is that today, and stays right for a client elsewhere.

**F6. Receiving team: a client setting.**
- New column `Clients.ReceivingTeamName` (100 characters), seeded "Planning & Deployment" and marked for review.
- *Alternative:* the Step 1 Requested By unit. Not recommended: the requester (often HR – Manning) isn't always the team that receives the crew. Per purpose later: `TODO(receiving-team-by-purpose)`.

**F7. SLA variance.**
- **Actual** = the final turnaround (R6, frozen at the results recording, rounded down to 0.1).
- **Variance** = actual − target, in working days. Both are on one decimal, so it is exact.
- **Percentage** = |variance| / target × 100, rounded half away from zero to a whole percent: "-0.4 days (13% faster)", "+0.6 days (20% slower)", "0.0 days (on target)".
- Met when actual ≤ target, otherwise Breached, as today.
- The server calculates all of it, and the fields are sent only in the final layout.

**F8. Finalize permission and who sees what.**
- New `medical-requests.finalize` ("Finalize and release requests to deployment"), granted to no role; Administrator has it. Recommendation for administrators: HR. *(Granted to roles on 2026-12-25: medical-request-lifecycle.md.)*
- The endpoint also needs `view-clearance` or clinical access: nobody finalizes an outcome they can't see.
- The final details card follows R3:
  - with `view-clearance`: the outcome, readiness and certificate;
  - without it: only "Fit-to-Work / Final" with the finalization time and team, and "The outcome is shown to authorized users only".
- The Medical Examination Summary is the Results & Clearance table: shown only with clinical access, otherwise `{ "restricted": true }`. Each read is logged as `clinical-results-read`.

**F9. Finalize command and audit.**
- `POST /{id}/finalize`, in one transaction:
  1. checks: key, user, permission, fields; then lock (FOR UPDATE); then replay, closed guard, status (`not-for-review`), version, outcome (`results-pending`), documents (`final-documents-missing`), disposition;
  2. sets `Completed`, `CompletedAt`, `FinalizedBy`, the closing note and the disposition;
  3. writes the status history, the crew clearance row, the outbox event and the `AuditLog` rows (interceptor).
- **Disposition:** required for Not Cleared, refused otherwise. It is a lookup `DispositionReasons` (`replacement-requested`, `reassigned`, `contract-withdrawn`, `other`; seeded and marked for review), so no medical details are typed.
- **Closing note:** optional, at most 500 characters, with the usual "no medical details" warning. Everyone who can open the request sees it.

**F10. Layout `FitToWorkFinal`** (Completed with a finalization record; older Completed requests keep today's layout, as R11). One layout for the three outcomes:
- `finalDetails`, `examinationSummary`, `requestTimeline`, `slaTurnaround` (with the final fields), `finalDocuments` and `nextAction`.
- `finalDocuments` reuses `stageDocuments`' data under its own type, so the browser titles it "Documents (Final Stage)" without changing the earlier card.
- **Frame for Completed with finalization:**
  - breadcrumb "My Requests / Fit-to-Work / Final";
  - a "Closed" indicator in the header;
  - the tracker: Fit-to-Work / Final reached with the finalization time, "Completed";
  - the summary strip: SLA Met or Breached, Remaining "Completed".

**F11. Allowed actions and Next Action.**

| | Finalize & Release | Upload Document | Escalate | Everything else |
|---|---|---|---|---|
| ForReview, Cleared / Conditionally / Not Cleared | `finalize` + outcome access | as today | as today | as today |
| ForReview, Pending Further Evaluation | — | as today | as today | as today |
| Completed (and Rejected, Cancelled) | — | — | — (closed; Reopen is the way back) | — |

- **Header order:** …, Record Results, **Finalize & Release**, Upload Document, Escalate, Cancel. The Results & Clearance Next Action card repeats it.
- **Final Next Action** (with outcome access):
  - `onboarding-deployment` (Cleared): "Ready for Onboarding" badge;
  - `onboarding-with-restrictions` (no restriction text without clinical access);
  - `replacement-required` (Not Cleared): "Crew not cleared — {team} to arrange a replacement". The brief's "notified" isn't claimed, since the receiving team isn't told: the outbox dispatcher tells only the requester and the responsible person;
  - `clearance-expired`: "Medical clearance expired on {date} — a new request is required", with Create new request for whoever can create. The wizard can't be prefilled yet (`TODO(follow-up-prefill)`).
- Without outcome access: `request-completed`, neutral.

**F12. Frontend structure** (as R14): flat files in `detail/`; `ChecklistGate` in `components/feedback`; the variance row in the SLA card and summary strip (there is no `StatMetricList`); the new badge values come from `statusConfig.ts`, keeping `StatusBadge` generic. Test results in the final summary show Cleared as **Passed** (the brief's final values); Flagged, Waived and Not Required are unchanged.

### 13.3 Contract sketch (detailed after approval)

| Endpoint | Body | 200 |
|---|---|---|
| `POST /api/medical-requests/{id}/finalize` | `{ "version", "closingNote"?, "dispositionCode"? }` + `Idempotency-Key` | `{ "id", "status": "Completed", "version" }` |
| `GET /api/medical-requests/{id}/finalize-options` | — | `{ "requirements": [{ "documentType": { "code", "name" }, "met", "documentId"? }], "dispositionReasons": [{ "code", "name" }], "receivingTeam", "dispositionRequired", "closingNoteMaxLength" }` |

**409 codes:** `request-closed` (every write endpoint, F2), `not-for-review`, `results-pending`, `final-documents-missing` (with `missing`), `stale-version`, `idempotency-key-reused`. **400:** disposition missing for Not Cleared or sent otherwise, an unknown disposition, a closing note over 500 characters.

**Section data:**
- `finalDetails`:
  - every viewer: `finalizedAt`, `finalizedBy`, `receivingTeam`;
  - with outcome access: `finalStatus` (`cleared` | `cleared-with-restrictions` | `not-cleared`), `clearanceType`, `clearedOn`, `validUntil`, `validityMonths`, `readiness` (`ready-for-onboarding` | `ready-with-restrictions` | `not-ready` | `expired`), `certificateDocumentId`;
  - without it: `outcomeRestricted: true`.
- `examinationSummary`: the `examinationResults` shape, or `{ "restricted": true }`.
- `slaTurnaround` in the final layout gains `actualDays`, `varianceDays`, `variancePercent` (with the existing `status` Met or Breached and `stoppedAt`).
- `finalDocuments`: `stageDocuments`' shape.
- **Frame:** `closed: true` for Completed, Rejected and Cancelled; `outcome` as in section 12.

**Data:**
- `MedicalRequests` + `FinalizedBy`, `ClosingNote` (500), `DispositionCode` (`CompletedAt` exists).
- `CrewMedicalClearances`.
- `FinalDocumentRequirements` (seeded).
- `DispositionReasons` (seeded).
- `Clients.ReceivingTeamName` (seeded).
- The `FIT_TO_WORK_ASSESSMENT` type.
- A reviewed idempotent script; no existing request, grant or status changed.

### 13.4 Modules (after approval)

0. These decisions and the contract. 1. Domain and application. 2. Infrastructure. 3. API, authorization and audit. 4. Frontend shared building blocks. 5. Frontend final sections and the Finalize dialog. 6. Full lifecycle verification, docs consolidation and the final feature report.

### 13.5 Module 1: domain and application (2026-12-09)

**Domain.**
- `Medical/Finalization.cs`:
  - `ClearanceReadiness` (stored by name; `Expired` is never stored);
  - `FinalizationRules`: what can be finalized, when a disposition is needed, the readiness per clearance, the 500-character note;
  - the entities `DispositionReason`, `FinalDocumentRequirement` (with `AppliesTo`) and `CrewMedicalClearance`;
  - the `FinalizationRecord` record.
- `MedicalRequest`:
  - new fields `FinalizedBy`, `ClosingNote` and `DispositionCode`;
  - `IsClosed(stage)` and `IsFinalized`;
  - `Finalize(record)`. It moves ForReview to Completed (one status-history row, with the key and no note), sets `CompletedAt`, and returns the crew clearance row. It refuses: no results, Pending, a missing or unexpected disposition, a long note, a missing user or key.
- `Client.ReceivingTeamName` (100 characters).

**Application.** `MedicalRequests/RequestFinalization.cs`:
- `ClosedRequests`: the `request-closed` code and the refusal detail.
- `ClearanceReadinessResolver`: Expired the day after Valid Until, on the client's clock. It also gives the browser's codes and the final status code.
- `SlaVarianceCalculator`.
- `FinalDocuments`: what counts as final, and the union of the requirement rows each type once, met by the latest final document of the type.
- `ReceivingTeams`: "Planning & Deployment" when the client has none set.
- `RequestFinalizationService`: the checks in F9's order, the options, the store and session interfaces, and `MedicalRequestCompletedEvent` (enum names, as `MedicalClearanceRecorded`).

Other application changes:
- `KeyUse.Finalize`.
- The `medical-requests.finalize` permission, granted to no role.
- Access events `closed-change-refused` and `finalize-refused`.
- `FIT_TO_WORK_ASSESSMENT` in the standard types, sensitivity Clearance. It is offered from the Medical Examination on, like the certificate.

**Closed guard (F2).** Approve, reject, confirm, reschedule, check-in, progress, record and correct now check `ClosedRequests.IsClosed` right after the key's replay.
- Each answers through its own wrong-status outcome with code `request-closed` and the status, so the API's 409 mapping needs no new case.
- Uploads answer `request-closed` for a closed status and `documents-closed` otherwise.
- A replay of the key that closed the request still answers the original result.

**Read side.**
- `RequestViewerContext.CanFinalize`.
- `RequestAction.Finalize` ("finalize"), after Record Results. It is offered on ForReview with results, an outcome other than Pending, the permission, and outcome access.
- `RequestSchedulingFacts.Clearance`.
- The Results & Clearance Next Action is the finalizer's turn.
- Final Next Action keys with `receivingTeam` / `validUntil` params; `request-completed` without outcome access.
- `RequestDetailData.Finalization` (`FinalizationData`).
- The frame's `closed` flag.

Layout `FitToWorkFinal` (Completed with a finalization record and results):
- `finalDetails` (`FinalDetailsView`, R3 field policy; no restriction summary);
- `examinationSummary` (the examinationResults data);
- `finalDocuments` (the stageDocuments data);
- variance fields on `slaTurnaround` only in this layout.

Final is now "linked, or uploaded at `results-clearance`" in both document sections.

**Tests.** 100 new unit tests, 1017 in total. They cover:
- the domain;
- the rules: readiness with the boundary and time zone, variance, documents, closed statuses;
- the service: each outcome, pending, missing documents, the disposition, the checks' order, replay, the options;
- the closed guard on every command;
- the final Overview and frame.

Four existing tests changed: closed statuses now expect `request-closed`. All 313 integration tests pass.

**Commit.** Modules 1 and 2 are committed together (approved), so `main` never has a model without its migration. Also approved: the disposition is shown only to viewers with outcome access.

### 13.6 Module 2: infrastructure (2026-12-09)

**Mapping** (`FinalizationConfiguration.cs`, with the request's and the client's new columns in their own configurations):
- `DispositionReasons`: code unique per client, the usual code check.
- `FinalDocumentRequirements`:
  - every reference includes the client (purpose, package, document type);
  - unique per client, purpose, package and type, with `NULLS NOT DISTINCT`;
  - `CK_FinalDocumentRequirements_Scope`: a purpose or a package.
- `CrewMedicalClearances`:
  - references to the request, crew member and purpose, each including the client;
  - one row per request;
  - one current row per crew member and purpose (unique filtered index `IX_CrewMedicalClearances_Current`);
  - `CK_CrewMedicalClearances_Outcome`: readiness follows the clearance, Expired is never stored, Valid Until only when cleared.
- `MedicalRequests`: `ClosingNote` (500), `DispositionCode` (40), `FinalizedBy`, and `CK_MedicalRequests_Finalization`:
  - finalized only when Completed, with results, a completion time and an outcome other than Pending;
  - the note and the disposition only with a finalization;
  - the disposition only, and always, for Not Cleared.
  - The 982 seeded Completed requests satisfy it as they are.
- `Clients.ReceivingTeamName` (100).

**Migrations.**
- `FitToWorkFinal`: schema only.
- `FitToWorkFinalData`: values fixed in SQL, each statement adds only what is missing.
  - the `FIT_TO_WORK_ASSESSMENT` type for every client (a client's own row with that code is kept);
  - the four disposition reasons;
  - the PEME requirements (the certificate cleared only, the assessment for every outcome), only for a client with no requirement rows;
  - `ReceivingTeamName` "Planning & Deployment" where none is set.
  - No request, status, grant or attachment is changed, and no request is finalized.

**Start-up syncs** for later clients:
- `StandardLookupSync` adds the disposition reasons.
- `StandardDocumentTypeSync` adds the assessment type and, for a client with no requirement rows, the PEME requirements.
- A new client's team reads as the default until it is set.

**Stores.**
- `RequestFinalizationStore`:
  - row lock (`FOR UPDATE`), as the results store;
  - documents with their stage and whether they are linked to the results;
  - active requirement rows of active types;
  - the session supersedes the crew member's current row of the purpose, then adds the new row and the outbox message, in one transaction.
- `RequestKeyUses`: a key that moved the request to Completed is `KeyUse.Finalize`.
- `RequestDetailStore` reads `FinalizationData`: the disposition reason's name (even if deactivated since) and the client's current team.
- `DependencyInjection` registers the store and the service.

**Tests.** 8 new database tests:
- finalizing writes the status, the crew row and an outbox payload of codes only, and the store reads it back;
- the replay answers the original result, and another key gets `request-closed`;
- uploads and corrections on a closed request get `request-closed`;
- a missing assessment is refused;
- Not Cleared is finalized with its disposition;
- a later finalization supersedes the earlier one;
- the database checks and the unique current row;
- the options;
- every client has the seeds;
- the data migration runs twice and keeps a client's own team and requirements.

Four existing database tests count one more standard document type.

Totals: 1017 unit, 313 integration and 123 database tests pass; `has-pending-model-changes` reports none.

**Developer database** (migrated with the user's approval on 2026-12-09, `--migrate`, the API stopped):
- Applied `20261209143807_FitToWorkFinal` and `20261209143849_FitToWorkFinalData`.
- Checked read-only afterwards:
  - both clients have the receiving team "Planning & Deployment";
  - both have the Fit-to-Work Assessment type (Clearance);
  - 8 disposition reasons (4 per client);
  - the PEME requirements per client: the certificate cleared only, the assessment for every outcome;
  - `CK_MedicalRequests_Finalization` exists.
- Unchanged: 0 crew clearances, 0 finalized requests, 982 Completed requests (they keep their page), and 0 grants of `medical-requests.finalize`.

### 13.7 Module 3: API, authorization and audit (2026-12-09)

**Built**
- **`FinalizationController`:**
  - `POST /api/medical-requests/{id}/finalize`
  - `GET /api/medical-requests/{id}/finalize-options`

  Both need `medical-requests.view` plus `medical-requests.finalize`; a missing permission is 403, logged by the filter. The service also needs view-clearance or clinical access (F8): without it the POST is 403 and the options are 404. The POST takes `Idempotency-Key` and answers a replay with `Idempotent-Replayed: true`.
- **Answers:**
  - 400 for field errors (`dispositionCode` missing for Not Cleared, sent otherwise or unknown; `closingNote` over 500), with the field names in `errors`.
  - 404 for a request the caller may not see, including another company's.
  - 409 with `code` for `request-closed` and `not-for-review` (both with `status`), `results-pending`, `final-documents-missing` (with `missing`, the type codes), `stale-version` and `idempotency-key-reused`.
- **Closed guard over HTTP (F2).** Every endpoint that changes a submitted request answers a closed request with 409 `request-closed` and `status`: approve, reject, confirm-schedule, reschedule, documents, check-in, progress, results, corrections and finalize. The shared `ClosedRequestRefusals` helper writes each refusal to the access log as `medical-request.closed-change-refused`, with the detail `request {id}: {command} refused, request-closed`. It replaces the stage's own refusal event (for example `results-refused`), so each refusal is logged once. It is written after the transaction.
- **Access log for finalizing:**
  - `medical-request.finalize-refused` for a refusal by a rule: `request {id}: finalize refused, not-for-review`, `results-pending` or `final-documents-missing`.
  - `access.denied` with `request {id}: finalize refused, no outcome access` when the finalizer can't see the outcome.
  - Field errors, a stale version and a reused key aren't logged, as for the other commands.
  - Finalizing itself is audited in its transaction (status history, crew clearance row, outbox, change history; Module 2).
  - Request bodies are never logged.
- **Clinical reads.** The `examinationSummary` section carries the same data as `examinationResults`, so an Overview answer holding per-test results is logged as `clinical-results-read` exactly as before, every time.
- **Catalog.** `medical-requests.finalize` was published in Module 1 and reaches the Administrator through the system role sync. No grants were added to other roles.

**Checks:**
- The Release build passes. 1017 unit, 331 integration (18 new) and 123 database tests pass. The integration tests need neither PostgreSQL nor User Secrets.
- `FinalizationEndpointTests` (11):
  - each outcome finalized, with replay and an outbox of codes only;
  - Pending refused and logged;
  - a missing final document, with `missing` and its log entry;
  - the disposition and closing-note field errors;
  - a missing key, a stale version, an unknown request, and a request not for review;
  - `request-closed` after finalizing, logged as a closed change;
  - 403 without the permission, logged by the filter;
  - 403 without outcome access, logged as a denial;
  - the options.
- Each stage's endpoint tests gained one test: on a Completed request every change is 409 `request-closed` and logged once as `closed-change-refused`.
- `RequestDetailEndpointTests` (3):
  - the final layout, `closed` and no actions;
  - Expired readiness for a past Valid Until, with the `clearance-expired` Next Action;
  - the SLA variance values;
  - a view-clearance-only viewer gets no per-test results and no clinical read;
  - without outcome access only the finalization, and a clinician's read of the summary logged;
  - an older Completed request keeps its layout.
- **Cross-company:** the database test now also checks that another company's finalize answers not-found and its options are null. The in-memory detail store doesn't model companies, so this is tested against the real query filter.
- The database is unchanged in this module.

### 13.8 Module 4: frontend shared building blocks (2026-12-10)

**Built**
- **`ChecklistGate`** (`components/feedback`): a list of requirements, each met or missing, with optional fix actions (shown only while missing). It passes `ready` and a `describedBy` id to the gated control, so a blocked submit button says why.
  - It reuses `StatusChecklist`: icon, colour and spoken text, never colour alone.
  - The summary line is a polite live region.
  - Every text comes from the caller. It imports nothing from features. The Finalize dialog will use it (Module 5).
- **`DeltaIndicator`** (`components/feedback`): a signed difference with its meaning, e.g. "−0.4 day (13% faster)": green with a down arrow when better, red with an up arrow when worse, grey when even. The label always says which.
- **SLA card variance (F7).** In the final layout, Actual Turnaround and Variance replace Elapsed Time (the same number). The values are the server's. The summary strip keeps its "Met – 2.5 days" / "Breached – 1.5 days over", since the frame doesn't carry the variance and the browser doesn't recalculate it.
- **`PageHeader`** has a `readOnly` indicator: a lock chip after the meta, printed, with a description read by screen readers. The detail page shows "Closed" when the frame sends `closed` (Completed, Rejected, Cancelled).
- **Badges** (`statusConfig.ts`, keeping `StatusBadge` generic, F12):
  - the final status: Completed – Cleared (green), Completed – Cleared with Restrictions (amber), Closed – Not Cleared (red);
  - readiness: Ready for Onboarding (green), Ready with Restrictions (amber), Not Ready (red), Expired (amber);
  - Passed for a cleared test in the final summary.
  - The header's status badge keeps "Fit-to-Work / Final"; for a viewer with outcome access its colour follows the final status (F1).
- **Types and service:**
  - the `finalize` action (after Record Results);
  - the frame's `closed`;
  - the five final Next Action keys with `receivingTeam` and `validUntil`;
  - the `FitToWorkFinal` layout with `finalDetails`, `examinationSummary` and `finalDocuments`;
  - the SLA variance fields;
  - `FinalizeInput`, `FinalizeOptions` and the finalize problem codes;
  - `request-closed` in each stage's problem codes;
  - `finalize()` and `finalizeOptions()`, sending `Idempotency-Key`.
- **Next Action card:**
  - texts and tones for the final keys, with the readiness badge;
  - "Create new request" for Clearance expired, to whoever can create (`TODO(follow-up-prefill)`);
  - Finalize & Release repeated after the Results & Clearance outcome keys.
  - Finalize & Release opens "coming soon" until Module 5 (`TODO(finalize-dialog)`).
- The three final sections render nothing until Module 5 (`TODO(final-sections)`).
- **Texts:** all of the above, plus the success banner for Module 5.

**Checks:** `npm run lint`, `npx tsc -b` and `npm run build` pass. Existing pages are unchanged: the new fields and sections are optional or new.

### 13.9 Module 5: frontend final sections and the Finalize dialog (2026-12-10)

Built from the brief's written description of the completed-request mockup (the image itself wasn't available in the repository).

**Built**
- **Fit-to-Work / Final Details** (`detail/finalCards.tsx`):
  - with outcome access: Final Status and Deployment Readiness badges (Expired as the server reads it), Clearance Type, Cleared On (Decided On for Not Cleared), Valid Until with its period, and the disposition for Not Cleared;
  - for every viewer: Next Step (the receiving team), Finalized On and By, and the closing note;
  - Download Clearance and View Certificate (the audited preview) when the certificate is readable;
  - without outcome access: "The outcome is shown to authorized users only".
- **Medical Examination Summary:** `ExaminationResultsCard` with `final`: its own title, and Cleared tests read **Passed** (F12). Without clinical access it shows the restricted placeholder, as before.
- **Documents (Final Stage):** `StageDocumentsCard` with a `title`. Its upload button follows the frame's actions, so a closed request has none.
- **Finalize & Release** (`detail/FinalizeDialog.tsx`):
  - a read-only summary: crew member, outcome, final status, Valid Until, released to;
  - the required final documents as a `ChecklistGate`. A missing one blocks the submit button, which is described by the gate's summary;
  - each missing document offers **Upload**: the page closes the dialog, opens Upload Document with that type chosen, and opens Finalize again afterwards (also on cancel), which reads the checklist again. This avoids stacking two dialogs;
  - the disposition reason (required) for Not Cleared only;
  - the optional closing note with the "no medical details" hint;
  - a warning that the request becomes read-only;
  - same key rules as the other dialogs. `final-documents-missing`, `results-pending` and `request-closed` reload the checklist and the page.
  - On success the banner says "Request finalized … released to {team}" and the page reloads in the final layout.
- **Frame of a finalized request (F10):**
  - breadcrumb "My Requests / Fit-to-Work / Final";
  - the Closed indicator (Module 4);
  - the tracker's Fit-to-Work / Final step says "Completed";
  - the summary strip's Remaining reads "Completed", with Met / Breached under it.
- **Server:** the frame gains `finalized` (sent only when true), because a seeded Completed request also reaches the Fit-to-Work / Final milestone in its history. Older Completed requests keep today's frame.
- **Shared pieces:**
  - `FormDialog` has `submitDisabled` and `submitDescribedBy`;
  - `ChecklistGate` can take a `summaryId` and no children, for a control rendered elsewhere;
  - the conflict messages cover the new codes.

**Checks:**
- `npm run lint`, `npx tsc -b` and `npm run build` pass.
- 1018 unit tests (one new: an older Completed request is closed but not finalized) and 331 integration tests pass. The detail endpoint test also checks `finalized`.
- Checked in the browser in Module 6 (section 13.10).

### 13.10 Module 6: full lifecycle verification and the feature report (2026-12-10)

#### Automated checks (the local equivalent of CI)

| Check | Result |
|---|---|
| `dotnet build ImmunoCare.slnx -c Release` | passes (the existing ASP0000 warning) |
| Unit, integration and database tests | 1018, 331 and 123 pass |
| `migrations has-pending-model-changes` | none |
| `migrations script --idempotent` | generated |
| `npm run lint`, `npx tsc -b`, `npm run build` | pass |
| `npm ci` | not run: the running Vite dev server locked a rolldown binary; `npm install` was used and the lockfile is unchanged |
| Container image | not run: Docker isn't installed on this machine |

#### End-to-end walkthrough in the browser (development database)

Three PEME requests were created in the wizard (Steps 1–5, four test PDFs each), submitted by the administrator and approved by Test Medical Officer. The administrator then took each one through the remaining stages:

| Request | Outcome recorded | Final status | Readiness | Crew clearance |
|---|---|---|---|---|
| 1951 | Fit to Work / Cleared | Completed – Cleared | Ready for Onboarding, then **Expired** after its Valid Until was set to two days ago | written, valid until set |
| 1952 | Unfit / Not Cleared (disposition: Replacement requested) | Closed – Not Cleared | Not Ready | written, no validity |
| 1953 | Fit with Restrictions / Conditionally Cleared | Completed – Cleared with Restrictions | Ready with Restrictions | written, valid until set |

The stages were Confirm Schedule, Check-in, Update Progress (every test finished), Record Results (with the Medical Examination Report and, when cleared, the Medical Clearance Certificate) and Finalize.

What was confirmed:
- **The submitter can't approve.** The administrator's own requests offered no Approve or Reject; Test Medical Officer's did.
- **The Finalize gate.** With the Fit-to-Work Assessment missing, Finalize & Release stayed disabled. The checklist's **Upload** button opened Upload Document with that type chosen, and Finalize reopened afterwards with the requirement met (IM-135).
- **After finalizing.** The page shows:
  - the Fit-to-Work / Final layout and the "Closed" chip;
  - no action buttons, and the breadcrumb "Fit-to-Work / Final";
  - tests as Passed or Flagged, and Actual and Variance in the SLA card;
  - the final documents marked Final, and the right Next Action for each outcome.
- **Expired.** Readiness shows Expired, and Next Action shows "Create new request".
- **Outbox.** Each request wrote all seven events, from Submitted to Completed. The payloads hold ids, codes and dates only.
- **Audit.**
  - Uploads and clinical result reads are logged with ids only; no file name appears.
  - The validation refusal ("release time before check-in") worked as designed.

#### Access check

| Viewer | What they see on a finalized request |
|---|---|
| Administrator (every permission) | the outcome, the test results, the restriction and every document; each Overview with clinical data is audited as `clinical-results-read` |
| Medical Officer (no outcome or clinical access; the same as an HR user) | the stage, dates, timeline, SLA and standard documents, with notices where the outcome and results would be. The API response itself has no outcome, clearance, validity, readiness, restriction or results, and lists clinical documents by type and date only, without an id or a file name. Only `medical-request.viewed` is audited. On an approved request: no scheduling or upload buttons. |
| Another company | not checked in the browser, so no test user was created in a second client. `FitToWorkFinalTests` shows a 404 and no options. |

Opening a restricted document directly wasn't tried in the browser, because the app keeps its token in memory. The 403 and the `clinical-document-refused` audit entry are covered by the integration tests.

#### Small issues found (not fixed)

1. The SLA variance says "−5.0 day": it should be "days" when the number isn't 1. **Fixed 2026-12-28.**
2. The Not Cleared final card labels the decision time "Cleared On". "Decided On" would fit every outcome. **Fixed 2026-12-28:** Not Cleared says "Decided On"; the cleared outcomes keep "Cleared On".
3. Record Results suggests the release time rounded down to the minute. Right after a check-in in the same minute, the server refuses it as "before the check-in" until the time is changed. A suggested time at or after the check-in would avoid this.
4. "Create Another Request" on the confirmation page goes to `/?draft=…` instead of `/medical-requests/create?draft=…`.
5. Opening `/medical-requests/create` directly shows the dashboard. Only the menu reaches the wizard.
6. A Not Cleared request is "released to Planning & Deployment" in the banner and the dialog. The product owner should confirm that wording for a crew member who isn't cleared.

#### Feature report

**Permissions.** All are created in code, and Administrator has every one. The other standard roles have none of the stage permissions below. Proposal for the dev lead and product owner (not applied):

| Permission | Proposed for |
|---|---|
| `medical-requests.submit` | Crewing Officer, Medical Officer |
| `medical-requests.schedule`, `medical-requests.upload-documents`, `medical-requests.track-examination` | Medical Officer, or a clinic coordinator role |
| `medical-requests.record-results`, `medical-requests.view-clinical-documents` | Medical Officer |
| `medical-requests.view-clearance` | Medical Officer, Crewing Officer |
| `medical-requests.finalize` | Medical Officer |

**Seeds to review** (`TODO(product-review)`, 23 places), with the medical officer where clinical:
- the clinic report and clearance document types and their sensitivity;
- the reschedule, waive, correction and disposition reasons;
- the result codes per procedure kind;
- the validity rule (12 months, at most 24);
- the final document requirements (the certificate when cleared, the assessment for every outcome);
- the receiving team ("Planning & Deployment").

**Open TODOs across the feature:**

| Area | Tags |
|---|---|
| Outbox dispatch | `crew-notifications`, `clinic-integration` (7). People are told in the app since 2026-12-28 ([outbox-dispatcher.md](outbox-dispatcher.md)) |
| Actions not built | `actions` (Edit, Escalate, Cancel and Reschedule logic), `reopen` (2) |
| Results | `validity-by-age-flag` |
| Final stage | `receiving-team-by-purpose`, `stage-document-replace` |
| Documents and storage | `pdf` (2), `av-scan` (3), `object-storage`, `orphan-sweep` (2), `retention` |
| Security | `field-encryption` (4) |
| Wizard | `follow-up-prefill` (6), `recommendations` (13), `coverage-policy` (2), `compliance-rules` (3) |
| Clinic directory | `clinic-metrics` (3), `clinic-media` (2), `clinic-map` |
| Pages not built | `my-requests`, the Approvals queue, Team Requests, `photo`; seven detail tabs are placeholders |

**Uncertainties:**
- The wording for Not Cleared (issue 6).
- Whether the Fit-to-Work Assessment should really be required for Not Cleared.
- Whether a Medical Officer should see outcomes by default.
- The dashboard's readiness reflects finalized requests since Workforce Readiness, part C. So does its Crew Needing Attention list, which replaced the demo medical cases.

**Test data left in the development database.** The walkthrough left:
- requests 1951–1953, with 20 test attachments;
- 1951's validity moved into the past;
- three crew clearance rows;
- the walkthrough's outbox messages.

They are to be removed together with the earlier drafts 1946, 1947 and 1949 once the cleanup is approved.

## 14. The Documents tab and document verification

**Status: contract approved on 2026-12-18 (Module 0); corrected in Module 1 to match the code.** Decisions D1 to D7 and the changes to existing behaviour are in medical-request-document-verification.md. This section replaces the Documents tab's response in medical-request-documents-tab.md, section 3.1.

### 14.1 Layout

One layout, `default`, for every status. Sections in order:

| Region | Section type | Content |
|---|---|---|
| main | `requiredDocumentsChecklist` | One row per requirement in the request's snapshot: met, type name, level |
| main | `uploadedDocuments` | Current documents grouped by stage (superseded ones only with `history=true`), with the badge from D2 and per-row actions |
| main | `documentVerification` | One row per current reviewable (request-creation) document: review status, reviewed by, at |
| main | `missingPendingDocuments` | Missing, To Be Confirmed, Pending Review and Rejected rows with their remark and resolving action |
| main | `complianceNotes` | Generated notes: key and parameters (D6) |
| side | `workflowTimeline` | The Overview's timeline, unchanged |
| side | `nextAction` | The Overview's Next Action, unchanged |

Each section is built on its own; a section that fails to build is sent as `{ "type": "...", "error": true }` and the others still render.

### 14.2 `GET /api/medical-requests/{id}/documents[?history=true]`

```json
{
  "layout": "default",
  "allowedActions": ["upload"],
  "sections": [
    { "type": "requiredDocumentsChecklist", "data": {
      "purpose": "PEME (Pre-Employment Medical Examination)",
      "requirements": [
        { "id": 81, "documentTypeId": 12, "documentType": "Valid ID / Passport", "level": "Required", "applicability": "Applies", "met": true, "version": 7, "allowedActions": [] },
        { "id": 84, "documentTypeId": 15, "documentType": "Vaccination / Immunization Record", "level": "Conditional",
          "applicability": "ToBeConfirmed", "conditionNote": "flag-state", "met": false, "version": 7, "allowedActions": ["set-applicability", "upload"] }
      ] } },
    { "type": "uploadedDocuments", "data": { "history": false, "supersededCount": 0, "documents": [
      { "id": 4211, "fileName": "passport.pdf", "documentType": "Valid ID / Passport", "contentType": "application/pdf", "sizeBytes": 182044,
        "stage": "request-creation", "uploadedBy": "A. Reyes", "uploadedAt": "2026-12-14T02:10:00Z",
        "documentStatus": "Current", "verification": "PendingReview", "badge": "pending-review", "final": false,
        "replacesId": null, "version": 3051, "allowedActions": ["view", "download", "verify", "reject", "replace"] }
    ] } },
    { "type": "documentVerification", "data": { "rows": [
      { "attachmentId": 4211, "documentType": "Valid ID / Passport", "fileName": "passport.pdf", "status": "PendingReview", "reviewedBy": null, "reviewedAt": null, "backfilled": false }
    ] } },
    { "type": "missingPendingDocuments", "data": { "rows": [
      { "kind": "Missing", "requirementId": 85, "documentTypeId": 11, "documentType": "Request Form (PEME)", "remark": { "key": "required" }, "resolve": "upload" },
      { "kind": "ToBeConfirmed", "requirementId": 84, "documentTypeId": 15, "documentType": "Vaccination / Immunization Record", "remark": { "key": "condition", "params": { "condition": "flag-state" } }, "resolve": "set-applicability" },
      { "kind": "PendingReview", "attachmentId": 4211, "documentTypeId": 12, "documentType": "Valid ID / Passport", "remark": null, "resolve": "review" },
      { "kind": "Rejected", "attachmentId": 4199, "documentTypeId": 13, "documentType": "Crew Information Sheet", "remark": { "key": "rejected", "params": { "reason": "Illegible", "text": "" } }, "resolve": "replace" }
    ] } },
    { "type": "complianceNotes", "data": { "notes": [ { "key": "missing", "params": { "count": 1, "names": "Request Form (PEME)" } } ] } },
    { "type": "workflowTimeline", "data": { "timeline": [] } },
    { "type": "nextAction", "data": { "key": "approval-required", "params": {}, "yourTurn": false } }
  ]
}
```

- **Clinical rows (D7):** left out of every table for a viewer without `view-clinical-documents` (clearance documents by `ClinicalAccess`); requirement rows keep `met` without file names. Readable clinical rows in a response write `medical-request.clinical-documents-listed` on every answer, whatever the view window: `request 1949: attachments 33, 34` (ids in order, never names). If that entry can't be written, nothing is served.
- **Per-row `allowedActions`:**
  - documents: `view`, `download`, `verify`, `reject`, `replace`;
  - requirements: `set-applicability`, `upload`;
  - tab: `upload`.

  Each action appears only when the status, the permission, the own-upload rule (D3) and the document's state all allow it.
- **`version`:** a number: the attachment's concurrency token (sent back on verify, reject and replace) or the requirement's (sent back on applicability).
- **Absent fields:** `conditionNote` and `override` only on Conditional rows and when set; `requirementId` or `attachmentId` on missing/pending rows, whichever applies; `data` is absent on a section with `error: true`.
- **Audit:** as the other tabs (`request {id}: documents`, decision 7).

### 14.3 Actions

All need decision 8 visibility (otherwise 404; a clinical document the viewer can't read is also 404). All but the requirement upload take `Idempotency-Key` (a UUID): the same command on the same target answers the first result again with `Idempotent-Replayed: true`, and a key used for anything else on the request is 409 `idempotency-key-reused`. All are refused on a closed request (409 `request-closed`, with `status`) and after check-in (409 `review-closed`, with `status`). Field problems are 400 field errors. The change and its review row are written in one transaction; the audit entry is written after it.

| Endpoint | Permission | Body | Refusals |
|---|---|---|---|
| `POST .../medical-requests/{id}/documents/{attachmentId}/verify` | `verify-documents` | `{ "version": 3051, "note": "…" }` (note optional, ≤ 500) | 403 `own-upload`; 409 `not-pending-review`, `superseded`, `stale-version` |
| `POST .../medical-requests/{id}/documents/{attachmentId}/reject` | `verify-documents` | `{ "version": 3051, "reasonCode": "illegible", "text": null }` (text required for `other`, ≤ 500) | 400 on `reasonCode` (missing or not active) or `text`; 403 and 409 as verify |
| `POST .../medical-requests/{id}/documents/{attachmentId}/replace` | `upload-documents` | multipart: `file`, `version`; Step 4's file rules (size, kind, duplicates, file count, `TODO(av-scan)`) | 409 `not-replaceable` (Verified or not reviewed), `superseded`, `stale-version`; 400 file errors as Step 4 |
| `POST .../medical-requests/{id}/requirements/{requirementId}/applicability` | `verify-documents` | `{ "version": 7, "applies": true, "reason": "…" }` (reason required, ≤ 500) | 400 on `applies` or `reason`; 409 `not-conditional`, `stale-version` |
| `POST .../medical-requests/{id}/requirements/documents` | `upload-documents` | multipart: `file`, `documentTypeId` (a type in the request's snapshot) | 400 `not-requirement` on `documentTypeId`, or Step 4's file errors |
| `GET .../medical-requests/rejection-reasons` | `verify-documents` | | |

- **Success:** `{ "id", "state", "version" }`: the document (the new one, for a replace) and its verification status, or the requirement and its applicability.
- **The frame's stage upload is unchanged:** `POST /{id}/documents` keeps its stages and its `documents-closed` answer at Pending Approval; the requirement upload is its own endpoint (D3, change 4).

- **Rejection reasons:** a per-client lookup with `illegible`, `expired`, `wrong-document`, `incomplete` and `other`.
- **Audit:** written after the change, ids and codes only, never file names, notes, rejection texts or reasons. Against the crew member:

  | Action | Event | Detail |
  |---|---|---|
  | Verify | `medical-request.document-verified` | `request 1949, attachment 31` |
  | Reject | `medical-request.document-rejected` | `request 1949, attachment 31, reason illegible` |
  | Replace | `medical-request.document-replaced` | `request 1949, attachment 31 replaced by 52` |
  | Applicability | `medical-request.requirement-applicability-set` | `request 1949, requirement 84, applies` (or `does-not-apply`) |
  | Requirement upload | `medical-request.document-uploaded` | `request 1949, attachment 53, stage request-creation` |

  A clinical or clearance document adds `, clinical`. A replay isn't logged again. `own-upload` is logged as `access.denied`, a closed request as `medical-request.closed-change-refused`, and a missing permission by the filter, as everywhere.

### 14.4 Models

- **Requirement level:** Required, Optional, Conditional (`PackageRequiredDocumentTypes.Level`, default Required).
- **Condition rule:** `{ all: [{ input, op, values }], note }` with inputs `purpose`, `package`, `service`, `priority`, `flagState`, `vesselType`, `crewAge`. It evaluates to Applies, DoesNotApply or Unknown ("To Be Confirmed").
- **Snapshot:** `MedicalRequestDocumentRequirements` (request, type, level, condition, evaluation, override applies/reason/by/at, version, backfilled), written at submission.
- **Verification:** on the attachment: `VerificationStatus` (PendingReview, Verified, Rejected), `ReviewedBy`, `ReviewedAt`, `ReviewNote` (the verify note or the rejection text), `RejectionReasonCode`, `ReplacesAttachmentId`, `VerificationBackfilled`.
- **Met:** a current, not-deleted, not-Rejected document of the type.

### 14.5 Approve (D4)

`POST /{id}/approve` also answers 409 `documents-not-verified`, with `missing: [{ "documentType": "Request Form (PEME)", "state": "missing" }]`, where `state` is `missing`, `pending-review` or `rejected`. This happens while a Required, or Conditional-that-applies, requirement has no Verified current document. To Be Confirmed doesn't block. It is checked under the row lock after the version (a stale version is answered first); rejecting is never blocked. The Approve dialog lists the `missing` documents with their state and offers the Documents tab.

## 15. The Process Tracking tab (medical-request-process-tracking.md)

The decisions (D1 to D9) and the changes to existing behaviour (C1 to C5) are in medical-request-process-tracking.md. This section is the contract.

### 15.1 Process definition and snapshot

- **`ProcessDefinitions`:** client, purpose (null = the client's default), version, active, `NeedsBusinessReview`.
- **`ProcessDefinitionSteps`:** order, key, name, responsible role (a display label), target working days (`numeric(4,1)`, 0 to 30, in halves), description and "starts when" text.
- The six keys are fixed, in order: `created`, `approved`, `clinic-scheduled`, `medical-examination`, `results-clearance`, `fit-to-work`. They are the milestones of section 4.
- The step targets after approval add up to no more than the purpose's SLA target.
- **`MedicalRequestProcessSnapshots`:** one row per submitted request, written at submission (or by the backfill, `Backfilled = true`), with the steps as `jsonb`.
- **Seed:** PEME and the client default, both flagged for business review (D1).

### 15.2 Target dates

Each target is the end of a working day on the client's clock. The start day doesn't count, and a half-day sum rounds up.
- `created` and `approved`: from the date of draft creation (or the submission, when older or seeded data has it earlier), plus ceil(the targets of steps 1..n) working days.
- `clinic-scheduled` to `fit-to-work`: from the date of approval (for older data the submission, as the SLA does), plus ceil(the targets of steps 3..n) working days. These are empty before approval.

### 15.3 `GET /api/medical-requests/{id}/process-tracking`

There is one layout, `default`, for every status. `workflowProgress` and `processTrackingDetails` go in the main column; `currentStepDetails` and `keyMilestones` go in the side column. A section that fails is `{ "type": "…", "error": true }`, and the rest still render.

```json
{
  "layout": "default",
  "sections": [
    { "type": "workflowProgress", "data": {
        "completed": 2, "total": 6, "percent": 33,
        "steps": [ { "key": "created", "name": "Request Created", "state": "completed" },
                   { "key": "approved", "name": "Approval", "state": "completed" },
                   { "key": "clinic-scheduled", "name": "Clinic Scheduling", "state": "current" } ] } },
    { "type": "processTrackingDetails", "data": { "rows": [
        { "kind": "step", "key": "created", "number": 1, "name": "Request Created", "status": "Completed",
          "owner": { "kind": "person", "person": "Maria Lopez", "role": "HR – Planning & Deployment" },
          "at": "2026-12-07T10:31:39Z",
          "remark": { "key": "events.created", "params": { "services": "PEME" } } },
        { "kind": "step", "key": "clinic-scheduled", "number": 3, "name": "Clinic Scheduling", "status": "InProgress",
          "owner": { "kind": "responsible", "person": null, "role": "Clinic / Medical Provider" },
          "at": "2026-12-08T02:15:00Z",
          "remark": { "key": "waiting.clinic-scheduled", "params": {} } },
        { "kind": "step", "key": "medical-examination", "number": 4, "name": "Medical Examination", "status": "Pending",
          "owner": { "kind": "responsible", "person": null, "role": "Clinic / Medical Provider" }, "at": null,
          "remark": { "text": "The crew member attends the clinic for the examination and tests." } } ] } },
    { "type": "currentStepDetails", "data": {
        "step": { "key": "clinic-scheduled", "name": "Clinic Scheduling", "status": "InProgress" },
        "scheduledDate": null, "clinic": null, "owner": "Clinic / Medical Provider",
        "next": { "name": "Medical Examination", "startsWhen": "At the scheduled clinic visit" },
        "closed": null } },
    { "type": "keyMilestones", "data": { "rows": [
        { "key": "created", "name": "Request Created", "targetDate": "2026-12-08", "status": "Completed", "timing": "on-time" },
        { "key": "clinic-scheduled", "name": "Clinic Scheduling", "targetDate": "2026-12-09", "status": "DueToday", "timing": null },
        { "key": "fit-to-work", "name": "Fit-to-Work / Final", "targetDate": "2026-12-14", "status": "Pending", "timing": null } ] } }
  ]
}
```

Field notes:
- **Step `status`:** `Completed`, `InProgress`, `Pending`, `Skipped` or `Cancelled`. **Tracker `state`:** `completed`, `current`, `upcoming` or `stopped`.
- **`owner.kind`:** `person` (a completed row's user), `responsible` (the snapshot's responsible role), `system` (a change made without a user) or `unknown` (completed before the status history existed, or by a user who is gone).
- **`owner.person`:** set only when `kind` is `person` (D4). `role` is then the person's current role names, or for step 1 the requesting unit.
- **`kind`** of a row: `step`. Sub-events (reschedules, escalations) come later as `subEvent` (D6).
- **`remark`:** either `{ key, params }` (a key under `medicalRequests.detail.processTracking`, safe parameters only) or `{ text }` (the step's description from the snapshot). Never a history note or a clinical field.
- **`currentStepDetails`:**
  - `scheduledDate` (`{ date, time }`) and `clinic` (a name) are set when the step has them: from Clinic Scheduled onward, the confirmed appointment.
  - `next` is null on the last step.
  - `closed` is set instead of `step` and `next` when the request is closed: `{ "kind": "completed", "at": "…" }`, or `{ "kind": "ended", "reason": { key, params } }`.
- **Milestone `status`:** `Completed`, `Pending`, `DueToday`, `Overdue`, `Skipped` or `Cancelled`. `timing` is `on-time` or `late` on Completed milestones with a known time and target, otherwise null.
- **`targetDate`:** null before it is known. The client shows "Set at approval" for a request pending approval.
- **Errors:** as section 3.5. A tab not in `visibleTabs` answers 404.
- **Audit:** decision 7 (one entry per page load).

### 15.4 Step status mapping

See D3 in medical-request-process-tracking.md for the full table. In short:
- The steps before the request's current milestone are Completed; that milestone's step is In Progress; the later ones are Pending.
- Completed: all six are Completed.
- Rejected: the Approval step is Cancelled, and 3–6 are Skipped.
- Cancelled: the step in progress is Cancelled, and the later ones are Skipped.
- Not Cleared: all six are Completed, with step 6's remark gated by `view-clearance`.

### 15.5 Text keys (`medicalRequests.detail.processTracking.*`)

| Key | English | Parameters |
|---|---|---|
| `events.created` | {services} request submitted | services |
| `events.created-plain` | Request submitted (no services on the request) | |
| `events.approved` | Request approved for scheduling | |
| `events.clinic-scheduled` | Appointment confirmed at {clinic} on {date} | clinic, date |
| `events.clinic-scheduled-plain` | Appointment confirmed (no clinic or date known) | |
| `events.medical-examination` | Crew member checked in at {clinic} | clinic |
| `events.medical-examination-plain` | Crew member checked in (no clinic known) | |
| `events.results-clearance` | Results recorded | |
| `events.fit-to-work` | Request finalized and released | |
| `events.fit-to-work-outcome` | Closed – {outcome} (only with `view-clearance`) | outcome: `cleared`, `conditionally-cleared`, `not-cleared` |
| `events.rejected` | Request rejected by the approver | |
| `events.cancelled` | Request cancelled: {reason} | reason (the cancel reason's name) |
| `events.cancelled-plain` | Request cancelled (cancelled before cancel reasons existed) | |
| `waiting.approved` | Waiting for approval by {approverRoles} | approverRoles |
| `waiting.clinic-scheduled` | Waiting for the clinic to confirm the appointment | |
| `waiting.medical-examination` | Appointment on {date} at {clinic}; with a time, "Appointment on {date}, {time}, at {clinic}" (i18next context `time`) | date, clinic, time (`HH:mm` on the clinic's clock, or empty) |
| `waiting.medical-examination-plain` | Waiting for the clinic visit (no appointment known) | |
| `waiting.results-clearance` | Waiting for the clinic's results | |
| `waiting.fit-to-work` | Waiting for the clearance review and release | |

### 15.6 Not added

- `GET /{id}/process-report.pdf`: the server-side PDF stays postponed (decision 6). Download Process Report (PDF) prints the tab (D7); `TODO(pdf)` marks the places to change.
- Section types or text keys the client doesn't know are left out, not shown raw.

## 16. The SLA & Performance tab (built 2026-12-19; medical-request-sla-tab.md)

The decisions (S1 to S13) and the changes to existing behaviour (C1 to C7) are in medical-request-sla-tab.md. This section is the contract.

### 16.1 One SLA calculator

`SlaCalculator` (decision 2) is the only SLA calculation: the strip, the Overview, Request Details, the lists and this tab use its result through `RequestDetailBuilder.Sla` (or the list's same facts). The clock starts at approval (the submission for older data), is due at the end of the target's last working day after the approval day, and stops when the results are recorded (R6). Statuses and thresholds are unchanged: At Risk at max(1 day, 20% of the target) left or less. **Late only from the next working day after the due day** (2026-12-21, open question 6 of medical-request-sla-tab.md): a stop on the days off right after the due day is Met, and an open request in them is At Risk with 0.0 days left.

### 16.2 Step durations, variance, projection and risk

- **Duration** of step n: working time (weekends and holidays excluded, the client's clock) from milestone n − 1 first reached to milestone n first reached; step 1 from the earlier of draft creation and submission to the submission. In progress: so far. Not reached: none. Shown to one decimal, rounded down.
- **Variance:** duration − the step's snapshot target (negative = faster). **Timeliness:** On Time or Late as Process Tracking's milestone timing; In Progress; Not Started.
- **Projection** (to the SLA's stop, the end of Results & Clearance): `left = max(0, expected(current) − so far) + Σ expected(later steps up to results-clearance)`, `expected` = the company median for the purpose and step with at least N completed samples, else the snapshot target; projected stop = now + left working days. **Projected delay** = working time from the due time to the projected stop, if positive.
- **Risk of Delay:** High when Breached or projected delay > 0; Medium when At Risk or slack < X; Low otherwise. Open requests with a running SLA only.
- **Settings** (`ClientSlaSettings`, flagged for business review): X = 1 working day, N = 10, minimum sample = 5.

### 16.3 Company figures

- `MedicalRequestSlaOutcomes` (one row per ended request) and `MedicalRequestStepDurations` (one row per completed request and step), written in the same transaction as Finalize & Release, Reject and Cancel; backfilled at start-up with the same calculation (idempotent: only missing rows).
- Rates and averages use Completed requests only; months and year to date by the end time on the client's clock.
- Below the minimum sample, an average or rate is `null` with `"notEnoughData": true`; counts are always sent.
- Aggregates only, of the session's client: never a request, crew member or link.

### 16.4 `GET /api/medical-requests/{id}/sla`

One layout, `default`. Main column: `slaSummary`, `slaProgress`, `stepPerformance`, `slaInsights`. Side column: `slaCountdown`, `slaRequestPerformance`, and with `medical-requests.view-sla-analytics` only, `slaTrend`, `performanceMetricsYtd`, `relatedPerformance` (otherwise absent from `sections`). A section that fails is `{ "type": "…", "error": true }`.

```json
{
  "layout": "default",
  "sections": [
    { "type": "slaSummary", "data": {
        "status": "OnTrack", "targetWorkingDays": 5, "startedAt": "2026-12-07T03:05:00Z",
        "dueDate": "2026-12-14", "elapsedDays": 1.4, "remaining": { "days": 3.6, "overdue": false },
        "stoppedAt": null } },
    { "type": "slaProgress", "data": {
        "elapsedDays": 1.4, "targetWorkingDays": 5, "percent": 28,
        "steps": [ { "key": "created", "name": "Request Created", "state": "completed", "durationDays": 0.4, "targetDays": 0.5 },
                   { "key": "clinic-scheduled", "name": "Clinic Scheduling", "state": "current", "durationDays": 0.6, "targetDays": 1 },
                   { "key": "medical-examination", "name": "Medical Examination", "state": "upcoming", "durationDays": null, "targetDays": 1 } ] } },
    { "type": "slaCountdown", "data": { "kind": "running", "days": 3.6, "dueDate": "2026-12-14", "status": "OnTrack" } },
    { "type": "slaRequestPerformance", "data": {
        "status": "OnTrack", "projectedDelayDays": null, "projectedCompletion": "2026-12-10",
        "risk": "Low", "usesCompanyHistory": false } },
    { "type": "stepPerformance", "data": { "rows": [
        { "number": 2, "key": "approved", "name": "Approval", "targetDays": 1, "actualDays": 1.3, "varianceDays": 0.3,
          "timeliness": "OnTime", "status": "Completed", "inProgress": false, "notRecorded": false } ] } },
    { "type": "slaInsights", "data": { "items": [
        { "key": "on-track", "tone": "success", "params": { "days": "3.6" } },
        { "key": "step-slower", "tone": "warning", "params": { "step": "Approval", "days": "0.3" } } ] } },
    { "type": "slaTrend", "data": { "purpose": "PEME", "months": [
        { "month": "2026-07", "completed": 12, "compliancePercent": 92, "notEnoughData": false },
        { "month": "2026-12", "completed": 3, "compliancePercent": null, "notEnoughData": true } ] } },
    { "type": "performanceMetricsYtd", "data": {
        "purpose": "PEME", "year": 2026, "totalRequests": 140, "compliancePercent": 91, "averageCycleDays": 3.8,
        "onTime": 127, "delayed": 13, "delayedPercent": 9, "notEnoughData": false } },
    { "type": "relatedPerformance", "data": {
        "clinic": { "name": "HealthFirst Medical Center", "averageDays": 1.2, "sample": 34, "notEnoughData": false },
        "approval": { "averageDays": 0.8, "sample": 140, "notEnoughData": false },
        "overallCycle": { "purpose": "PEME", "averageDays": 4.6, "sample": 140, "notEnoughData": false } } }
  ]
}
```

Field notes:
- **`slaSummary` / `slaCountdown`** are `SlaCalculator`'s result: the same status, due date, elapsed and remaining as the strip and the Overview. `slaCountdown.kind` is `running`, `overdue`, `closed` (with `status` Met or Breached and `days` = elapsed), `not-started` or `not-applicable`.
- **`slaProgress.steps[].state`** is Process Tracking's tracker state; `durationDays` is set for completed steps and the current one (so far).
- **`stepPerformance.rows[]`:** `timeliness` is `OnTime`, `Late`, `InProgress`, `NotStarted` or null (ended step, unknown time); `status` is Process Tracking's step status; `actualDays` and `varianceDays` are null when unknown; `notRecorded` is true when the step was reached but a time predates the status history.
- **`slaRequestPerformance`:** `projectedDelayDays`, `projectedCompletion` and `risk` are null for requests not open with a running SLA.
- **`slaInsights.items[]`:** keys under `medicalRequests.detail.sla.insights.*`, parameters are numbers, dates and step names only.
- **Section B** values are aggregates only. `relatedPerformance.clinic` is null when the request has no clinic.
- **Audit:** decision 7 (one entry per page load, detail `request {id}: sla`). A tab not in `visibleTabs` answers 404.

### 16.5 Not added

- `GET /{id}/sla-report.pdf`: the server-side PDF stays postponed (decision 6). Download SLA Report (PDF) prints the tab; `TODO(pdf)`.
- SLA breach notifications and escalation: `TODO(sla-alerts)`.

## 17. The Cost & Coverage tab (approved 2026-12-21; medical-request-cost-tab.md)

The decisions (C1 to C12), the audit and the open questions are in [medical-request-cost-tab.md](medical-request-cost-tab.md). This section is the contract.

### 17.1 Money rules

- **Storage:** `numeric(18,2)` with a `Currency` column (`PHP` by default). C# uses `decimal` only; never `double` or `float` for money.
- **API:** amounts are decimal strings with two decimals plus a currency, `{ "amount": "8200.00", "currency": "PHP" }`; percentages are strings with one decimal (`"87.5"`). The frontend formats them (`en-PH`, ₱) and never calculates.
- **Rounding:** to the centavo, half away from zero, once per cost row. Totals are sums of rows.
- **Split (`CostSplitCalculator`):**
  - per row, in table order: `wanted = round(price × share / 100)`;
  - `company = min(wanted, limitLeft)`, then `limitLeft -= company`;
  - `crew = price − company`.
  - `share` is 100 for CompanyCovered, `CompanySharePercent` for PartiallyCovered and 0 for SelfPay.
- **Coverage Status:**
  - Not Covered: SelfPay.
  - Exceeds Limit: the limit cut the company amount.
  - Otherwise Covered (CompanyCovered) or Partially Covered (PartiallyCovered).
- **Remaining Limit:** the limit per request minus the company total, never below 0. It is null when the policy has no limit.

### 17.2 Models

| Table | Holds |
|---|---|
| `ClinicPriceListItems` | Per clinic: item code and name, kind (`Bundle`, `Inclusion`), package, inclusion, price, currency, effective from and to (client calendar), version. Versions of an item never overlap |
| `ClinicPriceListItemInclusions` | Which package inclusions a bundle covers |
| `CoveragePolicies` (extended) | Plus `Name`, `Version`, `LimitPerRequest` (nullable), `Currency` |
| `MedicalRequestCostEstimates` | Append-only snapshots: sequence, reason (`Submitted`, `Approved`, `ClinicChanged`, `Backfilled`), who and when, clinic, package, policy id, name, version and limit, coverage type and share, totals, `Incomplete`, `FrozenAt`, `IsCurrent` |
| `MedicalRequestCostEstimateItems` | The snapshot's rows: order, item code and name, kind, conditional, provider, price, company, crew, price-list item and version |
| `ClientCostBenchmarks` | Per client and purpose: min, max, currency |

**Snapshot timing:**
- **Submit:** taken.
- **Approve:** re-priced, then frozen.
- **Reschedule to another clinic:** a new snapshot with the new clinic's prices; coverage stays as approved.

Each is written in that action's own transaction.

**Seed (for business review):**
- the demo client's PEME policy "Company Medical (PEME)": Company Covered, ₱10,000.00 per request;
- PEME prices at HealthFirst (₱7,800.00 in total) and MetroHealth (₱8,600.00), with none at WellCare, which doesn't offer PEME;
- the PEME benchmark: ₱7,500.00 – ₱9,000.00.

### 17.3 `GET /api/medical-requests/{id}/cost-coverage`

- **Access:** `medical-requests.view` (the controller's attribute), then ViewCost, then the usual request access (decision 8, client filter).
  - ViewCost is checked by the service, not by `[RequirePermission]`: the attribute would answer 403, and this tab answers 404 (built 2026-12-22, Module 3).
- **404** for a Draft, for a request the viewer can't open, and for a viewer without ViewCost (the tab isn't in `visibleTabs`).
  - Without ViewCost, nothing about the request is read, not even whether it exists.
- **Audit:** one view per page load (decision 7), detail `request {id}: cost-coverage`.
  - **Every answer is also logged as `medical-request.cost-viewed`** (Q-M3-1, approved 2026-12-22), whatever the view window, before it is sent (fail closed): crew member as subject, detail `request {id}: cost`, never an amount. Labelled "Viewed request costs" on the Audit page.
  - **Denials are logged independently:** a viewer without ViewCost gets an `access.denied` entry like any 403, with the route and the permission and no request id: `GET api/medical-requests/{id:int}/cost-coverage: needs medical-requests.view-cost`.
  - A request that is a draft, another client's, or unknown answers 404 and isn't logged, as on the other tabs.

```json
{
  "layout": "default",
  "basis": "estimated",
  "currency": "PHP",
  "sections": [
    { "type": "costOverview", "data": {
        "estimated": { "amount": "7800.00", "currency": "PHP" },
        "actual": null, "actualAsOf": null,
        "company": { "amount": "6240.00", "currency": "PHP" }, "companyPercent": "80.0",
        "crew": { "amount": "1560.00", "currency": "PHP" }, "crewPercent": "20.0",
        "basis": "estimated" } },
    { "type": "coverageDetails", "data": {
        "coverageType": "PartiallyCovered", "companySharePercent": 80, "changedFromPolicy": true,
        "policy": { "name": "Company Medical (PEME)", "version": 1 },
        "limitPerRequest": { "amount": "10000.00", "currency": "PHP" },
        "remainingLimit": { "amount": "3760.00", "currency": "PHP" },
        "status": "PartiallyCovered" } },
    { "type": "costBreakdown", "data": {
        "basis": "estimated", "incomplete": false,
        "rows": [
          { "item": "PEME Examination (Basic)", "provider": "HealthFirst Medical Center", "conditional": false,
            "estimated": { "amount": "6500.00", "currency": "PHP" }, "actual": null,
            "company": { "amount": "5200.00", "currency": "PHP" }, "crew": { "amount": "1300.00", "currency": "PHP" } },
          { "item": "Drug & Alcohol Test", "provider": "HealthFirst Medical Center", "conditional": true,
            "estimated": { "amount": "800.00", "currency": "PHP" }, "actual": null,
            "company": { "amount": "640.00", "currency": "PHP" }, "crew": { "amount": "160.00", "currency": "PHP" } } ],
        "total": { "estimated": { "amount": "7800.00", "currency": "PHP" }, "actual": null,
                   "company": { "amount": "6240.00", "currency": "PHP" }, "crew": { "amount": "1560.00", "currency": "PHP" } } } },
    { "type": "costDistribution", "data": {
        "basis": "estimated", "total": { "amount": "7800.00", "currency": "PHP" },
        "slices": [ { "item": "PEME Examination (Basic)", "amount": { "amount": "6500.00", "currency": "PHP" }, "percent": "83.3" } ] } },
    { "type": "costSettlementTracker", "data": { "steps": [
        { "id": "estimated", "state": "completed", "at": "2026-12-15T02:05:00Z" },
        { "id": "coverage-confirmed", "state": "completed", "at": "2026-12-15T06:30:00Z" },
        { "id": "final-cost", "state": "upcoming", "at": null },
        { "id": "settlement", "state": "upcoming", "at": null, "status": null } ] } },
    { "type": "costInsights", "data": { "items": [
        { "key": "covered-partial", "tone": "info", "params": { "percent": "80.0", "amount": "1560.00" } },
        { "key": "within-benchmark", "tone": "success", "params": { "min": "7500.00", "max": "9000.00" } } ] } }
  ]
}
```

(The example's breakdown shows two of its four rows.)

- **Distribution:** zero-cost rows are left out. With more than four priced rows, the first three are sent and then one slice `{ "item": "", "other": true, ... }` with the rest added up on the server (Q-M4-1).
- **Part A:** `actual`, `actualAsOf` and the last two tracker steps' details are null. One failing section is sent as `{ "type": "...", "error": true }`.
- **With no snapshot:** sections are sent without `data` (`{ "type": "costOverview" }`), and the tab shows empty states. An error section has no `data` either, but carries `"error": true`.

### 17.4 Part B endpoints (design only; built when approved)

Each carries the request `version` in the body and an `Idempotency-Key` header, as Approve does.

| Endpoint | Permission | What |
|---|---|---|
| `PUT /api/medical-requests/{id}/actual-costs` | ManageCost | Lines matched to estimate items, extra items with a reason, an invoice document id. From ForReview onward; not on closed requests |
| `POST /api/medical-requests/{id}/cost-corrections` | ManageCost | Corrected lines and a required reason; history keeps before and after |
| `PUT /api/medical-requests/{id}/settlement` | ConfirmSettlement | Status (Pending, Invoiced, Paid, Disputed, Waived), invoice number and date, paid date, payment reference. Allowed after Finalize. No bank or card details |

### 17.5 Not added

- **A server-side Cost Report PDF:** Download Cost Report (PDF) prints the tab, `TODO(pdf)`.
- **Out of scope for now:**
  - the per-crew yearly limit, `TODO(cost-yearly-limit)`;
  - finance integration, crew share collection, clinic invoicing, and price-list and policy admin screens.

## 18. The Audit Trail tab (approved 2026-12-23; medical-request-audit-communication.md)

The decisions (A1 to A7), the repository audit and the open questions are in [medical-request-audit-communication.md](medical-request-audit-communication.md). This section is the contract.

- **The page** stays at `/medical-requests/{id}/audit-trail` (Q1).
- **Access:**
  - `medical-requests.view`, then **ViewAuditTrail** (`medical-requests.view-audit-trail`), then the usual request access (decision 8, client filter).
  - Like Cost, the permission is checked by the service, so a missing permission answers **404** and the tab isn't in `visibleTabs`. It is still logged as `access.denied`.
- Drafts answer 404.

### 18.1 Endpoints

| Endpoint | Permission | What |
|---|---|---|
| `GET /api/medical-requests/{id}/audit?category=&from=&to=&q=&page=&pageSize=` | ViewAuditTrail | The journal for this request, rendered for the viewer. `category` is one of the A2 categories. `from` and `to` are dates on the client's calendar. `pageSize` is 25 by default, at most 100. Newest first |
| `GET /api/medical-requests/{id}/versions` | ViewAuditTrail | Every version, newest first |
| `GET /api/medical-requests/{id}/access-log?page=` | **ViewAccessLog** (`medical-requests.view-access-log`) | Grouped per user, per day and per action; 10 groups per page |
| `GET /api/audit/integrity` | ViewAuditTrail | The client's latest integrity check, and the number of records newer than it |
| `POST /api/audit/integrity/verify` | **VerifyAuditIntegrity** (`audit.verify-integrity`) | Runs a check now; answers with the stored result. One check at a time per client (409 `check-running`) |
| `GET /api/medical-requests/{id}/audit-report.pdf` | not built | `TODO(pdf)`: the footer prints the tab (A7) |

**Audit of the audit:**
- the audit list writes `access.audit-viewed` to the request's journal once per visit: the first read by this user in 30 minutes, decided by the server (the window the other tabs' views use), never by a flag the browser could leave out (Module 3);
- the access log writes `access.access-log-viewed` the same way; versions are part of the tab and are logged, not journalled again;
- a check is stored in `AuditIntegrityChecks` and written to `AccessLogs` with its outcome. It covers the whole client, so it isn't a request journal row.

All are also written to `AccessLogs` as `audit.viewed`, on every read and before the answer (fail closed), as the Audit page's reads are today.

**Answers:**
- `400` for an unknown `category`, one this viewer can't filter by (Cost without ViewCost, Access without ViewAccessLog, Communication before Part B), or `from` after `to`.
- `404` for a missing ViewAuditTrail (or ViewAccessLog on the access log), logged as `access.denied` with the route and the missing permission, never the request id.
- The two integrity endpoints aren't about a request: without their permission they answer `403`, as other permission checks do.

### 18.2 `GET .../audit`

```json
{
  "items": [
    {
      "id": 5012,
      "occurredAt": "2026-12-09T03:14:00Z",
      "category": "Results",
      "actionCode": "results.recorded",
      "labelKey": "results.recorded",
      "detailKey": "results.recorded.generic",
      "params": {},
      "performedBy": { "kind": "User", "name": "Ana Reyes", "roles": ["Clinic Coordinator"] },
      "channel": "WebPortal",
      "onBehalfOf": null,
      "backfilled": false
    }
  ],
  "page": 1, "pageSize": 25, "total": 41,
  "categories": ["Request", "Approval", "Scheduling", "Examination", "Results", "Documents", "Communication", "Access", "System"]
}
```

- **`categories`** lists only what this viewer may filter by:
  - Cost needs ViewCost;
  - Access needs ViewAccessLog;
  - Communication is listed from Part B on.
- **`params`** holds display values that are safe for this viewer only: names of clinics, document types and fields, reason labels, dates and counts. It is `{}` with a `.generic` key for Clinical rows the viewer can't read.
- **Financial rows are absent** without ViewCost, and **Access rows** without ViewAccessLog; `total` counts only what is returned.
- **`performedBy.kind`** is `User` or `System`; `roles` are the roles at the time of the action.
- **`onBehalfOf`** is `{ "kind": "ClinicContact" | "CrewMember", "name": "…", "source": "Email" | "Phone" | "InPerson" }` (Part B).

### 18.3 `GET .../versions`

```json
{ "items": [ { "version": "1.2", "changeKey": "rescheduled", "fields": ["clinic", "appointment"], "by": { "name": "…", "roles": ["…"] }, "at": "…", "backfilled": false } ] }
```

### 18.4 `GET .../access-log`

```json
{
  "items": [ { "date": "2026-12-23", "user": { "name": "…", "roles": ["…"] }, "action": "View", "count": 3, "lastAt": "…" } ],
  "page": 1, "total": 14,
  "recordedFrom": "2026-12-23"
}
```

- `action` is one of `View`, `Download`, `Create`, `Edit`, `Approve` or `Update`, mapped from the event codes.
- `recordedFrom` is the date the journal started for this client (A1.2).

### 18.5 `GET /api/audit/integrity`

```json
{ "enabled": true, "latest": { "outcome": "Verified", "checkedAt": "…", "recordsChecked": 18342, "headSeq": 18342, "failedSeq": null, "failureKind": null }, "newerRecords": 12 }
```

- `latest` is null before the first check.
- `failureKind` is `Changed`, `Missing` or `OutOfOrder`.

### 18.6 Models

| Table | Holds |
|---|---|
| `MedicalRequestEvents` | The journal (A1): client, request, chain sequence, time, code, category, sensitivity, safe parameters, `SearchText`, actor and roles, channel, on behalf of, source, backfilled, previous hash, hash. Append-only |
| `MedicalRequestVersions` | Request, major, minor, change key, field keys, actor, time, journal event. Append-only |
| `AuditIntegrityChecks` | Client, started and finished, outcome, records checked, head sequence and hash, failed sequence and kind, run by. Append-only |

### 18.7 Not added

- A server-side audit report PDF (`TODO(pdf)`).
- A scheduled integrity check (`TODO(audit-schedule)`).
- Audit retention and archiving.
- Masking clinical values in the existing change history (Q14, a separate story).

## 19. The Notes & Communication tab (approved 2026-12-23; medical-request-audit-communication.md)

The decisions (B1 to B10) are in [medical-request-audit-communication.md](medical-request-audit-communication.md).

- **The page** stays at `/medical-requests/{id}/notes` (Q1). Its label becomes "Notes & Communication".
- **Access:** `medical-requests.view`, then **ViewCommunication**, then request access. Without ViewCommunication every endpoint answers 404 and the tab isn't in `visibleTabs`; with it, a missing write permission answers 403. Both are logged as `access.denied`. Drafts answer 404.
- **Closed requests** (Completed, Rejected, Cancelled) answer 409 `request-closed` to the commands B8 refuses.
- **Writes** carry the thread's or the item's `version` (409 `stale` when it is out of date) and an `Idempotency-Key` header, as the other commands do.

### 19.1 Endpoints

| Endpoint | Permission | What |
|---|---|---|
| `GET /api/medical-requests/{id}/threads?audience=` | ViewCommunication | Threads the viewer can see, with unread counts per audience. Also returns `clinicalKeywords` and the System Notifications count |
| `POST /api/medical-requests/{id}/threads` | PostMessage | Subject, audience, sensitivity, participants (user ids, clinic contact ids, crew), first message |
| `PATCH /api/threads/{threadId}` | PostMessage | Rename, close or reopen, raise the sensitivity. The creator or Administrator only |
| `GET /api/threads/{threadId}/messages?before=&after=&pageSize=` | ViewCommunication | Newest page first. `before` loads older messages; `after` is the poll (B7). `after` is an addition to the task's contract |
| `POST /api/threads/{threadId}/messages` | PostMessage; RecordExternalMessage for recorded messages | `{ body, attachmentIds, recorded?: { contactKind, contactId, source, receivedAt } }` |
| `PATCH /api/messages/{messageId}` | PostMessage | Edit within 15 minutes (B4); `{ body, version }` |
| `POST /api/messages/{messageId}/retract` | PostMessage; for one's own answer to a clarification, RespondClarification is enough | The author or recorder; `{ version }` |
| `POST /api/threads/{threadId}/read` | ViewCommunication | `{ lastMessageId }` |
| `GET /api/medical-requests/{id}/note-items?kind=` | ViewCommunication | Notes, actions and decisions, with counts per kind |
| `POST /api/medical-requests/{id}/note-items` | ManageNoteItems | `{ kind, text, sourceMessageId?, assigneeUserId?, dueDate? }` |
| `PATCH /api/note-items/{itemId}` | ManageNoteItems | Text, assignee, due date, done or not done; `{ …, version }` |
| `POST /api/medical-requests/{id}/updates/crew` | SendExternalUpdate | `{ body }`: posts to the Crew thread and queues `CrewUpdateRequested` |
| `POST /api/medical-requests/{id}/notify-approver` | SendExternalUpdate | `{ body }`: posts to the Approver thread, notifies in-app, and queues `ApproverNotified` |
| `POST /api/medical-requests/{id}/broadcast` | SendExternalUpdate | `{ body }`: posts to the Internal Team thread, notifies its participants, and queues `TeamBroadcast` |
| `GET /api/medical-requests/{id}/mentionable-users?q=&threadId=&sensitivity=` | PostMessage | Eligible users for the `@` picker (B5): on the thread, or in a new thread of that sensitivity. An addition to the task's contract |
| `GET /api/medical-requests/{id}/contacts` | PostMessage or RecordExternalMessage | The clinic's active contacts and the crew member, with `contactId`, for a Clinic or Crew thread or a recorded message. Added at Module 9 |
| `POST /api/medical-requests/{id}/message-files` | PostMessage | Multipart `file` and `documentTypeId`: a file at stage `communication`, attachable by its uploader only. Added at Module 8 |
| `GET /api/medical-requests/{id}/message-files/document-types` | PostMessage | The active document types the viewer may upload. Added at Module 8 |
| `GET /api/messages/{messageId}/attachments/{attachmentId}/content?disposition=` | ViewCommunication | A message's file, through its message only; access-logged. Added at Module 8 |
| `GET /api/medical-requests/{id}/system-notifications` | ViewCommunication | B9's journal rows, rendered as in the Audit Trail. Added at Module 8 |
| `GET /api/me/notifications?requestId=` | ViewCommunication | The current user's mentions and notifications for the request, newest first |
| `POST /api/me/notifications/{notificationId}/read` | ViewCommunication | An addition to the task's contract |
| `GET /api/medical-requests/{id}/communication-log.pdf` | not built | `TODO(pdf)`: the footer prints the tab (B10) |

### 19.2 Messages in responses

```json
{
  "id": 731, "version": 2,
  "author": { "kind": "ClinicContact", "name": "Maria Santos", "detail": "Clinic Coordinator", "contactId": 31 },
  "recordedBy": { "kind": "User", "name": "Ana Reyes", "detail": "HR Officer", "userId": 7 },
  "source": "Email", "receivedAt": "…", "postedAt": "…", "editedAt": null,
  "retracted": false,
  "body": { "blocks": [ { "type": "paragraph", "spans": [ { "type": "text", "text": "Results are " }, { "type": "bold", "children": [ { "type": "text", "text": "ready" } ] } ] } ] },
  "attachments": [ { "id": 52, "fileName": "…", "contentType": "application/pdf", "sizeBytes": 20480, "documentType": "…" } ],
  "looksClinical": false,
  "delivery": null,
  "mine": false, "editable": false
}
```

- **`body.blocks`:** `paragraph` and `list` blocks (a list's `items` are arrays of spans). Spans are `text`, `bold` and `italic` (with `children`), `link` (`text` and `href`: https, http or mailto only) and `mention` (`text` and `userId`). It is never HTML (B2).
- **People** (`author`, `recordedBy`, participants) are `{ kind, name, detail, userId?, contactId? }`. `kind` is `User`, `ClinicContact`, `CrewMember` or `System`.
- **`mine`** says the viewer posted or recorded it: they may retract it while it isn't retracted. **`editable`** adds the 15-minute window (B4). These replace the planned `canRetract` and `canEdit`.
- **A retracted message** comes with `"retracted": true` and **no body or attachments**.
- **`delivery`** is `"Queued"` for an outgoing update (`"Sent"` or `"Failed"` only with Module 10).
- **Attachments** download through `GET /api/messages/{messageId}/attachments/{attachmentId}/content`, which checks the thread's visibility and is audited. The documents endpoint leaves message files out.

### 19.3 Visibility rules

- **Clinical threads** without `view-clinical-documents` are **absent** everywhere: lists, counts, messages, notifications, note items sourced from them, and the System Notifications.
- **Note items whose source message is in a hidden thread** are absent.
- **Retracted bodies** are never returned.
- **Never logged anywhere:** message bodies and note text. That covers logs, the journal (only ids and codes), outbox payloads, exceptions, and the change history (masked).

### 19.4 Journal events (Communication category)

`communication.thread-created`, `.thread-updated`, `.thread-read`, `.message-posted`, `.message-recorded`, `.message-edited`, `.message-retracted`, `.note-item-created`, `.note-item-updated` (completing an action is an update), `.crew-update-sent`, `.approver-notified`, `.team-broadcast`.

- **Parameters:** ids, audience, source, contact kind, item kind, and counts (attachments, mentions). **Never text.**
- **Sensitivity** is the thread's.

### 19.5 Outbox events (payload version 1, ids only)

| Type | Payload |
|---|---|
| `CrewUpdateRequested` | clientId, requestId, threadId, messageId, crewMemberId |
| `ApproverNotified` | clientId, requestId, threadId, messageId, userIds |
| `TeamBroadcast` | clientId, requestId, threadId, messageId, userIds |

### 19.6 Not added

- A clinic portal or crew app; they will call the same commands with their own channel (A1.1).
- SMS.
- Real-time sockets: the poll is used instead (B7).
- The email sender (Module 10, Q11).
- A server PDF.
- The header's notification bell.

## 20. The Audit Trail and Notes & Communication tabs: how they work (built 2026-12-23)

Sections 18 and 19 are the contracts. This section explains the parts behind them. The decisions, module notes and tests are in [medical-request-audit-communication.md](medical-request-audit-communication.md).

### 20.1 The tabs

| Tab | Route | Shown with | Frontend |
|---|---|---|---|
| Audit Trail | `/medical-requests/{id}/audit-trail` | ViewAuditTrail | `detail/tabs/audit/` |
| Notes & Communication | `/medical-requests/{id}/notes` | ViewCommunication | `detail/tabs/communication/`, shared pieces in `src/components/communication/` |

- **Audit Trail:** the journal (filters by category, dates and text; 25 a page), Version History, the Access Log (ViewAccessLog only) and System Integrity (AuditVerifyIntegrity to run a check).
- **Notes & Communication:** conversations by audience on the left, the open thread and composer in the middle, notes, mentions and the outgoing updates on the right; one column on small screens.
- **Footer:** "Download Audit Trail (PDF)" and "Download Communication Log (PDF)" open the print dialog for what is on screen (`TODO(pdf)` for a server PDF).
- **Permissions:** the eight new permissions (three audit, five communication) were at first granted to **no role**; Administrator holds them through `Permissions.All`. Since IM-232 (2026-12-25) six of them are granted to roles: medical-request-audit-communication.md, section 17.

### 20.2 The journal: one row per thing that happened

`MedicalRequestEvents` holds one row per action, per client, in the same transaction as the action. Each row has a code, a category, the thread's or document's sensitivity, safe parameters (ids, codes, counts, names of clinics and document types; never free text), the actor and their roles at the time, the channel, and who a recorded message came from.

| Category | Codes (`{category}.{code}`) |
|---|---|
| Request | `request.submitted`, `.edited`, `.cancelled`, `.finalized` |
| Approval | `approval.approved`, `.rejected` |
| Scheduling | `schedule.confirmed`, `.rescheduled` |
| Examination | `examination.checked-in`, `.progress` |
| Results | `results.recorded`, `.corrected` |
| Documents | `document.uploaded`, `.verified`, `.rejected`, `.replaced`, `.applicability-set` |
| Cost | `cost.estimated` |
| Communication | `communication.thread-created`, `.thread-updated`, `.thread-read`, `.message-posted`, `.message-recorded`, `.message-edited`, `.message-retracted`, `.note-item-created`, `.note-item-updated`, `.crew-update-sent`, `.approver-notified`, `.team-broadcast` |
| Access | `access.request-viewed`, `.document-viewed`, `.document-downloaded`, `.clinical-documents-listed`, `.results-read`, `.cost-viewed`, `.audit-viewed`, `.access-log-viewed`, `.refused` |

- **Texts live in the frontend** (`i18n/audit.en.ts`, `auditText.ts`): the server sends a label key, a detail key and parameters. A clinical row the viewer may not read arrives as `{code}.generic` with no parameters.
- **History from before the journal** was backfilled from the existing tables and is labelled "From earlier history".

### 20.3 Versions

`MedicalRequestVersions` gives the request's data a version: **v1.0 at submission, +0.1 for each detail edit, schedule confirmation or reschedule** (v1.9 is followed by v1.10). Status changes and results are not versions; they are in the journal.

### 20.4 The hash chain and the integrity check

- Each journal row stores `Hash = SHA-256(the row's fields, length-prefixed, ‖ PrevHash)` and a gap-free `ChainSeq` per client.
- **Verify now** walks the client's chain in batches, recomputes every hash, and reports the first changed, missing or out-of-order row. Each check is stored in `AuditIntegrityChecks`, and its head hash is written to the application log, so rewriting the whole chain inside the database is still detectable against the logs.
- The UI says **tamper-evident**, never tamper-proof.

### 20.5 Append-only protection and the operator script

- `MedicalRequestEvents`, `MedicalRequestVersions` and `AuditIntegrityChecks` have a `PreventLogChange` trigger (no UPDATE or DELETE, owner included), and `--migrate` revokes UPDATE, DELETE and TRUNCATE from the runtime role. `CommunicationMessageRevisions` has the same trigger.
- **For operators:** [`docs/operations/sql/audit-append-only.sql`](../operations/sql/audit-append-only.sql) re-creates a dropped trigger, re-enables a disabled one, and revokes the rights. It changes no data, grants nothing and is safe to run again. Run it as the migration account:

  ```
  psql "host=... dbname=immunocare user=immunocare_migrator" -v runtime_role=immunocare_runtime -f docs/operations/sql/audit-append-only.sql
  ```

### 20.6 The communication model

- **Threads** belong to a request and have an audience (Internal Team, Clinic, Crew, Approver), a sensitivity (Standard, or Clinical, which can be raised but never lowered) and a status (Open, Closed).
- **Participants** are users, or clinic contacts and the crew member, who have no login.
- **Messages** are written by a user, or **recorded** by a user on behalf of a contact (Email, Phone or In person, with when it was received). Their own author may edit them for 15 minutes (earlier bodies are kept in `CommunicationMessageRevisions`) and retract them at any time; a retracted message keeps its author and time, never its text or files.
- **Files** are request attachments in the `communication` stage: left out of the other tabs, read only through their message (`/api/messages/{id}/attachments/{fileId}/content`, audited), clinical document types only in Clinical threads, and refused when the same file is already on the request.
- **Notes** are key notes, actions (assignee, due date, done) and decisions, made directly or from a message.
- **Unread** counts come from each user's last read message per thread. **Notifications** (mentions, approver notices, broadcasts) are in-app; the header bell is not built.
- **Refresh:** the open thread is polled every 30 seconds while it is open and the browser tab is visible, and on returning to the window.

### 20.7 Sanitizing

- Messages are written in a small format: `**bold**`, `*italic*`, `- ` lists, `[text](url)` links and `@[Name](user:id)` mentions.
- **The server parses it into a tree** (paragraphs, lists, and spans of text, bold, italic, link and mention), never HTML. Only `https`, `http` and `mailto` links are kept; anything else stays text. A mention of someone who may not read the thread stays text.
- **The browser renders the tree with React elements** (`RichTextView`): no `dangerouslySetInnerHTML`, links checked again and opened with `noopener noreferrer`. `<script>`, event attributes and `javascript:` links typed into a message are shown as text (checked in the browser, 2026-12-23).

### 20.8 Visibility

The rules are in section 19.3. In short: a Clinical thread, and everything from it, is absent without `view-clinical-documents`; reads answer 404 without ViewCommunication and 403 when a write permission is missing; another client's request is not found; cost stays behind ViewCost; and message text and note text are never written to logs, the journal, outbox payloads or the change history.

### 20.9 Outgoing messages

Send Update to Crew, Notify Approver and Broadcast to Team post in their thread and write an outbox event whose payload holds ids only (section 19.5). A crew message shows **Queued**, and the other two **Notified in the app** (since 2026-12-28): no email sender exists (Module 10, the email sender, was not built), and SMS is out of scope.

