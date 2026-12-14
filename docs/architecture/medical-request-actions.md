# Medical requests: Cancel, Edit and Escalate

**Status:** Module 0 approved on 2026-12-10 with the recommended answers (Escalate hidden until notifications exist). Modules 1 (domain and migrations), 2 (services and stores), 3 (API) and 4 (Cancel dialog and the cancelled Overview) built on 2026-12-10, and 5 (Edit dialog) on 2026-12-11 (section 6). Module 6 (verification, section 7) on 2026-12-14. The developer database got both migrations with `--migrate` on 2026-12-14, with the user’s approval; the browser check is next. E5 changed in Module 1: edits get their own table, not a status history note.

The detail page's header offers **Edit Request**, **Escalate** and **Cancel Request**, but each opens a "coming soon" dialog (`TODO(actions)`). This feature gives Cancel and Edit their flows, and decides what happens to Escalate.

## 1. Audit of the repository (2026-12-10)

| Area | What exists | What this feature adds |
|---|---|---|
| Who sees the buttons | `RequestActionPolicy.Allowed` (detail doc, decision 3). **Edit:** Pending Approval, the creator with `medical-requests.create`. **Escalate:** any open stage, the creator or an approver. **Cancel:** where the transitions allow it (Pending Approval, Approved, Scheduled), the creator or an approver. | Nothing new for Edit and Cancel: the buttons already match. Escalate per X1. |
| Transitions | `PendingApproval`, `Approved` and `Scheduled` → `Cancelled` exist (also `Draft` → `Cancelled`). No `InProgress` → `Cancelled`. | `MedicalRequest.Cancel(...)`, the first code to use them |
| Cancelled as a status | It is closed and read-only (F2). It releases its clinic slot (`HoldsSlot`). Its SLA is `NotApplicable`. It has a callout key (`cancelled`), a Next Action (`request-cancelled`) and a tracker state (`stopped`). It is in My Requests' Closed tab. | Nothing: once a request is cancelled, every screen already handles it |
| Reasons | Reschedule and Waive use per-client reason lookups (`RescheduleReason`, `WaiveReason`) seeded by `StandardLookups` and kept in step by `StandardLookupSync`. Reject takes free text. | `CancelReason` on the same pattern (C3) |
| Commands | Approve and Reject (`RequestDecisionService`): version check, `Idempotency-Key`, status history entry, outbox event, refusals logged. | Cancel and Edit follow the same shape |
| Editing after submission | The Step 1 form and `MedicalRequestDraftValidator` edit drafts only. The detail doc says Edit means changing a request while it is pending approval. | A details edit for Pending Approval requests (E1–E5) |
| Change history | `ChangeHistoryScope` already records field changes on audited entities. | Edits are recorded by it, with no new table |
| Escalate | Defined nowhere beyond "offered while open". There are no notifications to deliver it (`TODO(notifications)`). | X1 |

## 2. Decisions to approve

### Cancel

**C1. Stages:** Pending Approval, Approved and Scheduled, as the transitions already allow. After check-in (In Progress and later), the examination has happened and the request must run to its end. Draft discard is not in this feature (see section 5).

**C2. Who:** the creator (with `medical-requests.create`) or anyone with `medical-requests.approve`, as decision 3 already shows the button. No new permission. There's no four-eyes rule: cancelling doesn't approve anything.

**C3. A reason is required:**
- **Code:** from a new per-client `CancelReasons` lookup. The seeded codes are `crew-unavailable` (resigned, sick, reassigned), `deployment-changed`, `duplicate-request`, `no-longer-required` and `other`, **marked for review**, as the reschedule reasons are.
- **Note:** optional, up to 500 characters, with the same warning not to include medical details. It is required with `other`.
- Reasons make the Closed tab and later reports readable, and a code can be counted where free text can't.

**C4. What cancelling does, in one transaction:**
- **Status:** → `Cancelled`, with a status history entry holding who, when, the reason code, the note and the idempotency key.
- **Clinic slot:** released (already true for `Cancelled`).
- **SLA:** stops.
- **Read-only:** the request becomes closed (F2).
- **Lists:** it leaves the Approvals queue and moves to My Requests' Closed tab.
- **Outbox:** `MedicalRequestCancelled` with ids and the reason code; never the note.

**C5. A scheduled request:** the dialog warns that the clinic has already confirmed the appointment and must be told, because the app can't tell it yet (`TODO(clinic-integration)`). The cancellation itself doesn't wait for the clinic.

**C6. The cancelled Overview** shows who cancelled it, when, the reason and the note, using the existing `cancelled` callout. The note is visible to everyone who can open the request. That is why the dialog warns against medical details, as Reject's reason does.

### Edit

**E1. When:** only while Pending Approval, as decision 3 shows the button. After approval, the schedule changes through Reschedule, and anything else means cancelling and creating a new request. Once a request is approved, it has been approved as it stands.

**E2. Who:** the creator, with `medical-requests.create`. An approver who wants changes rejects the request with a reason, which keeps the record clear about who asked for what.

**E3. What can change:** the Step 1 fields that don't decide the rest of the request:
- **priority;**
- **target completion date;**
- **requesting unit;**
- **vessel deployment;**
- **remarks.**

**Not editable:**
- the crew member, request type and purpose, which drive the services, package, required documents and readiness;
- services, coverage, clinic and schedule, and documents.

Changing those means cancelling and creating a new request. The Edit dialog says so and links to Create Request.

**E4. Validation:** the Step 1 rules (`MedicalRequestDraftValidator`): the target not in the past, an active unit, a deployment belonging to the crew member, and remarks length. Nothing else is re-checked, because nothing that readiness depends on can change.

**E5. What editing does:**
- **Status:** the request stays Pending Approval. Its submission number, submission time, waiting time and queue position by age stay; a priority change re-sorts it.
- **Records:** the values before and after are in the change history. A `MedicalRequestDetailEdits` row (append-only) records which fields changed, who, when and the idempotency key. *Changed in Module 1:* the status history isn't used, because a Pending Approval → Pending Approval entry would be read as a second submission (`OverviewSections` takes the last entry per status) and by the key lookup.
- **Outbox:** `MedicalRequestEdited` with ids and the changed field names, never values.
- **An approver with the old version open** gets a 409 conflict on Approve or Reject, and the page reloads. Nobody approves a version they haven't seen; this is the existing version check.
- **Nothing changed:** an edit that changes nothing is accepted and records nothing.

### Escalate

**X1. Hide Escalate until notifications exist.** Escalating means getting someone's attention, and nothing can deliver that yet.
- Built without notifications, it would be a flag nobody is told about.
- The only visible effect could be sorting the Approvals queue, and Critical priority already does that.
- **Recommendation:** remove `escalate` from `allowedActions` now (a one-line policy change and its tests), and design it with the notifications feature.
- **Alternative:** keep a flag with a reason, an "Escalated" badge, and escalated requests first in the queue. It would cost about two more modules for little effect today.

## 3. Contract

### `GET /api/medical-requests/{id}/cancel-reasons`

- **Needs:** `medical-requests.view`. It answers 404 when the request can't be found or opened, as `waive-reasons` does. Whether the viewer may cancel is checked by the cancel command itself.
- **Answer:** the active reasons, in order.

```json
[{ "code": "crew-unavailable", "name": "Crew member unavailable", "requiresNote": false }]
```

### `POST /api/medical-requests/{id}/cancel`

```json
{ "version": 12, "reasonCode": "duplicate-request", "note": "Raised twice by mistake." }
```

- **Header:** `Idempotency-Key`.
- **200:** `{ "id", "status": "Cancelled", "version" }`.
- **Refusals:**
  - **400:** field errors (`reasonCode`, `note`);
  - **403:** not the creator and not an approver, logged as `access.denied`;
  - **404:** not found or another company's request;
  - **409:** a stale version, a reused key, or `wrong-status` (In Progress or later, or already closed), with `code`.

### `GET /api/medical-requests/{id}/details`

*Added in Module 5:* what the Edit dialog starts from, since the page doesn't carry the unit, the deployment or the remarks.

- **200:** `{ "id", "version", "crewMemberId", "priority", "targetCompletionDate", "requestingUnitId", "deploymentId", "remarks" }`.
- **Needs:** `medical-requests.create` as well as `view`.
- **Refusals:** as the edit's: 403 for anyone but the creator (logged as `access.denied`), 404, and 409 `wrong-status` or `request-closed` with the status. A closed request isn't logged as a refused change, because a read changes nothing.

### `PUT /api/medical-requests/{id}/details`

```json
{ "version": 12, "priority": "Urgent", "targetCompletionDate": "2026-12-28", "requestingUnitId": 4, "deploymentId": 77, "remarks": "…" }
```

- **Header:** `Idempotency-Key`.
- **200:** `{ "id", "status": "PendingApproval", "version", "changedFields" }`. `changedFields` is empty when nothing changed (then nothing is saved and the version stays); a replay answers the same fields. *Added in Module 3.*
- **Needs:** `medical-requests.create` as well as `view` (the filter refuses and logs without it).
- **Refusals:**
  - **400:** field errors with the Step 1 keys;
  - **403:** not the creator;
  - **404:** as Cancel;
  - **409:** a stale version, a reused key, or `wrong-status` (no longer Pending Approval).

### Audit and events

- **Commands:** each is recorded through the status history and the change history, as Approve and Reject are. Refusals are logged as `access.denied` or `closed-change-refused`, as today.
- **Outbox:**
  - `MedicalRequestCancelled`: requestId, clientId, crewMemberId, fromStatus, reasonCode, cancelledBy, cancelledAt;
  - `MedicalRequestEdited`: requestId, clientId, crewMemberId, changedFields, editedBy, editedAt.

## 4. Modules (after approval)

| # | Module |
|---|---|
| 1 | Domain: `MedicalRequest.Cancel` and `EditDetails`, `CancelReason` and its seed, the migration; unit tests |
| 2 | Application and Infrastructure: the cancel and edit services and stores, the reasons lookup, slot release, the outbox events; database tests |
| 3 | API: the three endpoints, refusals and their logging; endpoint tests. The Escalate policy change (X1) |
| 4 | Frontend: the Cancel dialog (reasons, note, the scheduled warning, the busy and conflict states) and the cancelled Overview's who, when and why |
| 5 | Frontend: the Edit dialog (the five fields, prefilled; the "cancel and create a new one" note) |
| 6 | Verification on the dev database, the lifecycle doc and the README, and the browser checklist |

## 5. Open questions (with my recommendation)

- **Escalate (X1):** hide it until notifications exist. A flag nobody is told about adds a button without an effect.
- **Discarding drafts** (`Draft` → `Cancelled`): a separate small follow-up, as a "Discard draft" action in the wizard and My Requests. The user has 9 drafts piling up, so it's worth doing soon, but it has a different audience (the drafter alone) and no reason code.
- **Should cancelling a scheduled request need the approver**, rather than the creator? No: whoever raised a request can withdraw it until the examination starts. The reason, the history and the outbox event make it fully traceable.
- **Should an edit restart the approval clock?** No: the waiting time measures how long the request has been waiting for a decision, and an edit doesn't make it newer. Restarting it would let edits push a request down the queue.

## 6. Built so far

### Module 1: domain and migrations (2026-12-10)

- **`MedicalRequest.Cancel(RequestCancellation)` (C1–C4):**
  - Pending Approval, Approved or Scheduled → Cancelled (`CanCancel`). A draft, In Progress and later, and closed requests are refused.
  - Sets `CancelledAt`, `CancelledBy` and `CancelReasonCode`. The history entry holds the note and the idempotency key.
  - Checks the reason code's format, the note for `other`, and the note's length (500).
  - The slot and the closed state follow from the status (`HoldsSlot`, `IsClosed`).
- **`MedicalRequest.EditDetails(RequestDetailsEdit, clientToday)` (E1–E5):**
  - Only while Pending Approval and only by the creator; otherwise `InvalidOperationException`.
  - Sets priority, target date, requesting unit, deployment and remarks, with the Step 1 rules (target not in the past, remarks length).
  - Returns the changed fields' names. It adds one `MedicalRequestDetailEdit` row when something changed, and nothing otherwise.
  - The stage, numbers, submission and status history are untouched.
- **`CancelReason`:** a client lookup like `RescheduleReason`, with `other` needing a note.
  - The five codes are in `StandardLookups.CancelReasons` (marked for review).
  - `StandardLookupSync` adds them for new clients.
- **Migrations:**
  - `RequestActions` adds the three nullable columns, `CK_MedicalRequests_Cancellation` (who, when and why together, only on a Cancelled request), `CancelReasons` and `MedicalRequestDetailEdits`. The edits table has a unique key per client and request, and a field-list check.
  - `RequestActionsData` adds the reasons for existing clients and the edits table's append-only trigger (`PreventLogChange`).
  - No existing row is changed.
- **Tests:** 19 domain unit tests (1082 unit tests pass). The integration and database suites pass with the migrations applied (345 and 137). There are no pending model changes, and the idempotent script builds.

### Module 2: services and stores (2026-12-10)

- **`RequestActionService`** (Application, `RequestActions.cs`) follows the decision service's order:
  1. the `Idempotency-Key`, the user, then the fields (before any lock): the reason code, the note for `other` and its length (500); for an edit, the Step 1 messages (priority, a target not before the client's today, the unit, the deployment id, remarks length);
  2. the row lock, with decision 8's visibility (the creator, or an approver for any submitted request); otherwise 404;
  3. a replay: the same key answers the same result (`Cancel` → Cancelled, `EditDetails` → Pending Approval); a key used for anything else is `idempotency-key-reused`;
  4. who may: cancel is the creator with `create`, or an approver (C2); edit is the creator with `create` only (E2). A refusal carries the access log's detail ("request {id}: cancel refused, not allowed");
  5. the status: a closed request is `request-closed`; any other stage outside C1 or E1 is `wrong-status`, with the current status;
  6. the version (`stale-version`);
  7. the reason is active, or the unit is active and the deployment is the crew member's and Planned or Onboard (the Step 1 messages);
  8. the change, its outbox message, and the change history, in one transaction.
- **Edits that change nothing** answer 200 with the same version and an empty `changedFields`; no row, no outbox message.
- **`RequestActionStore`** (Infrastructure) locks the row with `FOR UPDATE` and reads it tracked. `CancelReasonsAsync` lists the active reasons by sort order; `requiresNote` is true for `other` only.
- **Key lookup:** `KeyUse.Cancel` (a Cancelled history entry) and `KeyUse.EditDetails` (a `MedicalRequestDetailEdits` row) were added to `RequestKeyUses`, so every command's replay check knows the new keys.
- **Outbox payloads** carry ids, codes and field names only: never the note, the remarks or the values.
- **Result type** is `RequestActionResult` (`ActionResult` clashed with ASP.NET's).
- **Tests:**
  - 31 service unit tests (fake store): order of checks, permissions, replay, conflicts, payloads.
  - 8 database tests: a cancel's columns, history, outbox and the slot it releases; replay and the closed refusal; an approver's cancel and a stranger's 404; the cancellation check constraint; an edit's row, its append-only trigger and replay; an edit with no change; the deployment, approver and status refusals; the reasons for both clients; the data migration run twice for a client from before.
  - All suites pass: 1113 unit, 345 integration, 145 database. No pending model changes.

### Module 3: API (2026-12-10)

- **`RequestActionsController`:**
  - `GET {id}/cancel-reasons` (`view`): the active reasons, or 404 when the viewer can't open the request;
  - `POST {id}/cancel` (`view`; the service checks the creator with `create`, or an approver);
  - `PUT {id}/details` (`view` and `create`).
  - Answers as Approve and Reject: `Idempotent-Replayed: true` on a replay; 400 with field errors (and `code: idempotency-key` for a missing key); 403; 404; 409 with `code` (`wrong-status` or `request-closed` with the current `status`, `stale-version`, `idempotency-key-reused`).
  - Refusals are logged on their own: `access.denied` with "request {id}: cancel refused, not allowed" (or edit), and `closed-change-refused` with "request {id}: cancel refused, request-closed". A logging failure doesn't turn the refusal into a 500.
- **The edit answer carries `changedFields`** (the open question's recommendation). A replay reads them back from the edit row.
- **X1:** `RequestActionPolicy.Allowed` no longer offers Escalate at any stage; `RequestAction.Escalate` stays in the enum for later. Cancel is offered exactly where `MedicalRequest.CanCancel` allows it (it used the transitions table before; the stages are the same).
- **Tests:**
  - 13 endpoint tests: reasons and their 404; cancel by the creator and by an approver; replay with the header; 400s; 401; 403 logged with the detail; 404s; 409s (stale, reused key, In Progress, closed with the log entries); edit with `changedFields` and its replay; the filter's 403 for an approver without `create`; another creator's 403; an approved request's 409.
  - 2 policy tests: Escalate never offered; Cancel offered exactly at `CanCancel`. The expected action lists in the existing detail tests no longer contain `escalate`.
  - All suites pass: 1115 unit, 358 integration, 145 database. No pending model changes.

### Module 4: the Cancel dialog and the cancelled Overview (2026-12-10)

- **Overview (C6), backend:**
  - `RequestDetailData.Cancellation` (`CancellationData`: when, who, reason code and name) is read only for a request cancelled with Cancel. The reason's name is kept even if the reason was deactivated since; its code is shown if the reason is gone.
  - A new `Cancelled` layout, as Rejected's: the request as it was raised, then a `cancellationDetails` card in the Next Action card's place: Cancelled On, Cancelled By, Cancelled From (the status), Reason and Note. The canceller's name is added to the Overview's user lookup.
  - A request cancelled before this feature (no record, such as the seeded ones) keeps today's cards, as the other layouts do without their record. The Overview regression baseline is unchanged.
- **Cancel dialog** (`detail/CancelDialog.tsx`), opened by the header's Cancel button:
  - loads the reasons when it opens (with a retry if they fail); the reason is required; the note is optional, and required (and labelled so) for a reason with `requiresNote`; 500 characters with the counter and the warning against medical details;
  - a Scheduled request shows the clinic warning (C5);
  - one Idempotency-Key per attempt, reused after no answer;
  - the submit button reads "Cancel request" and the close button reads "Keep request", so the two "cancels" aren't confused;
  - conflicts reload the page and keep the dialog open with a message: already closed, examination started (`wrong-status`), or changed by someone else;
  - success closes it, reloads the page and shows "Request cancelled"; the page is then read-only (the existing closed indicator).
- **Edit** still opens "coming soon" until Module 5.
- **Checks:** 2 Overview unit tests (the Cancelled layout and card, and the layout kept without a record) and the database test now reads the record back through the detail store. All suites pass: 1117 unit, 358 integration, 145 database. The frontend type check, lint and build pass. There is no frontend test framework, so the dialog waits for the browser check.

### Module 5: the Edit dialog (2026-12-11)

- **Backend:** `GET .../details` (section 3), refused exactly as the edit is, through `RequestActionService.EditableDetailsAsync` and an untracked store read.
- **Edit dialog** (`detail/EditDialog.tsx`), opened by the header's Edit button:
  - loads the details, then the requesting units and the crew member's assignments (Step 1's lookups), with a retry;
  - the five fields with Step 1's labels, rules and messages: priority, target date (today or later), requesting unit, assignment (or none), remarks (500);
  - a unit or assignment that can't be chosen any more (inactive, finished, or no longer the crew member's) starts empty with a hint, because the API re-checks both on every edit;
  - a callout says what can't be changed and offers **Create a new request**;
  - one Idempotency-Key per attempt, reused after no answer. Field errors from the API land on their fields;
  - conflicts reload the page and keep the dialog open: closed, decided (`wrong-status`), or changed (a stale version, which also loads the details again so the next attempt starts from what is saved). Refusals on opening (403, 404, 409) show their message and disable Save;
  - success closes it, reloads the page and shows **Request updated** with the changed fields, or **Nothing changed** when the values were the same.
- **Checks:** 2 unit tests (the read, and its refusals), 2 endpoint tests (the answer with priority as text; 403 from the service and the filter, 404, 409 closed, and what is logged), and the database test now sends the read back unchanged, which saves nothing. All suites pass: 1119 unit, 360 integration, 145 database; no model change. The frontend type check, lint and build pass; the dialog waits for the browser check.

## 7. Verification (Module 6, 2026-12-14)

### Developer database

- **Migrated** with the user’s approval on 2026-12-14 (`--migrate`, the API stopped): `RequestActions` and `RequestActionsData`.
- **Checked with read-only queries:**
  - both clients have the five reasons (`crew-unavailable`, `deployment-changed`, `duplicate-request`, `no-longer-required`, `other`);
  - the edits table is empty, and its append-only trigger and the cancellation check constraint exist;
  - no request has a cancellation record, so the cancelled Overview applies only to new cancellations.
- **Nothing was cancelled or edited** in this module: that needs a signed-in user, so it is part of the browser checklist.

### What the dev data predicts (client 1)

| User | Create | Approve | Edit offered on | Cancel offered on |
|---|:-:|:-:|---|---|
| 21, the administrator | ✓ | ✓ | their own 17 Pending Approval requests | everything below |
| 22, Test Medical Officer | ✓ | ✓ | none (they created none) | everything below |

- **Cancel is offered on** 333 Pending Approval, 1 Approved and 298 Scheduled requests.
- **Requests from the demo seed** (316 Pending Approval and 298 Scheduled) record no creator. Only approvers can cancel them, and nobody can edit them, which matches the command rules (C2, E2).
- **The "no longer available" hint for units** can't be seen on the dev data, because all 4 units are active. The assignment hint needs a finished deployment.

### Automated checks

- **Backend:** the Release build has no warnings. 1119 unit, 360 integration and 145 database tests pass, and there are no pending model changes.
- **Frontend:** the type check, lint and production build pass.
- **Running API:** the dev API was restarted on the migrated database with this code.

### Audit

- **Change history:** both new tables are audited entities. The Audit screen now labels them "Medical request edit" and "Cancel reason". A cancellation or an edit shows as a change to the "Medical request" with the values before and after.
- **Refusals:** they reuse `access.denied` and `medical-request.closed-change-refused`, which are already labelled. No new access events.
- **Outbox:** `MedicalRequestCancelled` and `MedicalRequestEdited` carry ids, codes and field names only. They are in the lifecycle doc’s event table.

### Browser checklist

Run it once at http://localhost:5174, signed in as the administrator (user 21) unless noted. It cancels IMC-REQ-2026-001911 and edits IMC-REQ-2026-001910 for real; neither can be undone.

1. **The header:**
   - Open IMC-REQ-2026-001910 (yours, Pending Approval). The header shows Edit and Cancel, and no Escalate.
   - Open a seeded Pending Approval request from Approvals. It shows Approve, Reject and Cancel, but no Edit.
2. **Edit, prefilled:**
   - Edit on IMC-REQ-2026-001910 shows Priority Standard, Target 2026-12-28, the requesting unit, "No assignment" and the remarks.
   - The "Some details can’t be changed" note is there with **Create a new request**.
3. **Edit, the rules:**
   - Clear the unit and save: "Choose who is requesting."
   - Choose a past date: the date picker doesn't allow it. A date typed by hand is refused with the past-date message.
4. **Edit, saved:**
   - Set Priority Urgent, add a remark, and save. The banner reads "Request updated – Changed: Priority, Remarks".
   - The Overview's Priority shows Urgent.
   - Open Edit again and save with no change: "Nothing changed".
5. **Cancel, the rules:**
   - On IMC-REQ-2026-001911, Cancel with no reason: "Choose why the request is cancelled."
   - Choose Other: the note becomes required.
   - The buttons read "Keep request" and "Cancel request".
6. **Cancel, done:**
   - Cancel IMC-REQ-2026-001911 with "Other" and a short note.
   - The banner reads "Request cancelled". The page shows the Closed chip and no buttons.
   - The Overview shows Cancellation Details: today, you, Cancelled From Pending Approval, Other, and the note.
   - My Requests shows it in the Closed tab.
7. **The clinic warning:**
   - Open IMC-REQ-2026-001274 (Scheduled) and click Cancel. "The clinic has confirmed this appointment" shows.
   - Click **Keep request**, so nothing changes.
8. **The other user:** signed in as Test Medical Officer, open IMC-REQ-2026-001910. It shows Approve, Reject and Cancel, but no Edit (E2).
9. **Audit:** in Settings → Audit:
   - the change history shows "Medical request" changes for IMC-REQ-2026-001910 (priority and remarks) and IMC-REQ-2026-001911 (the cancellation);
   - "Medical request edit" shows as Added.


### Browser check result (2026-12-14)

Run in the desktop app's browser pane. Every step passed, with two notes:

- **Step 3, past date:** only the picker's limit was checked (it starts at today). A past date typed by hand wasn't tried in the browser; the unit and endpoint tests cover it.
- **SLA "Due" on closed requests:** a cancelled or rejected request shows SLA Status "Not Applicable" with "Remaining: Due Dec 14, 2026". The due date is counted from the submission time because the request was never approved. This was already the case for rejected requests before this feature. **Fixed the same day:** the SLA calculation now gives a closed request no due date, so the detail page, the Overview card and the SLA tab show none.

The database matched the screen afterwards: request 1924 is Urgent with one edit row; request 1927 is Cancelled with reason "other" by user 21; there is one MedicalRequestEdited and one MedicalRequestCancelled outbox message; no payload contains the note or remark text; and the "Nothing changed" save wrote no row.
