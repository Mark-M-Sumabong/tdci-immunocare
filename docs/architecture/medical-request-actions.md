# Medical requests: request actions

**Part 2 (sections 8 to 13), 2026-12-24:** Edit, Reschedule, Escalate, Cancel and Reopen with an approval engine. Module 0 (audit, decisions and contract) **approved 2026-12-24** with every recommendation (Q1 to Q8 yes). Modules A1 (domain and application), A2 (tables, seed, endpoints, migration) and A3 (frontend foundation) built 2026-12-24 (section 14): Part A is complete. Parts B (Edit), C (Reschedule) and D (Escalate) followed the same day. Part E (Cancel and Reopen: E1 backend, E2 pages) and F1 (the header bell) too. The final verification, with a walk in the browser by one user per role, is in section 15. Part 1 (sections 1 to 7) is the earlier, simpler Cancel and Edit, built 2026-12-10 to 2026-12-14; Part 2 replaces parts of it, listed in section 9.

---

## Part 1: Cancel, Edit and Escalate (2026-12-10)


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
| Escalate | Defined nowhere beyond "offered while open". There were no notifications to deliver it when this was written. | X1 |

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

*Removed on 2026-12-24 (Part 2, X-2): editing goes through the Edit change request. Kept here as Part 1's record.*

*Added in Module 5:* what the Edit dialog starts from, since the page doesn't carry the unit, the deployment or the remarks.

- **200:** `{ "id", "version", "crewMemberId", "priority", "targetCompletionDate", "requestingUnitId", "deploymentId", "remarks" }`.
- **Needs:** `medical-requests.create` as well as `view`.
- **Refusals:** as the edit's: 403 for anyone but the creator (logged as `access.denied`), 404, and 409 `wrong-status` or `request-closed` with the status. A closed request isn't logged as a refused change, because a read changes nothing.

### `PUT /api/medical-requests/{id}/details`

*Removed on 2026-12-24 (Part 2, X-2): editing goes through the Edit change request. Kept here as Part 1's record.*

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

---

## Part 2: Edit, Reschedule, Escalate, Cancel and Reopen with approvals (2026-12-24)

## 8. Audit of the repository (2026-12-24)

**Prerequisites:** all present.
- The status model, status history, the closed-request guard (`ClosedRequests`, 409 `request-closed`) and `allowedActions` (`RequestActionPolicy.Allowed`).
- The process definition and the SLA calculator (`SlaCalculator`, `SlaProjectionCalculator`). The Process Tracking sub-flow hook is the row `kind`: only `step` is returned today, and `subEvent` is designed (process-tracking D6).
- Clinic availability, slots and the submission slot lock (an advisory lock per slot, then a booking count against `CapacityPerSlot`).
- Attachments, the outbox (no dispatcher), in-app notifications (Communication), request versions, the journal and its categories, and the communication threads.
- The cost estimate (Cost Part A). Cost Part B is not built.
- Shared components. The spec's `FileDropzone` is `components/files/FileDropZone.tsx` and `DataTableCard` is `components/data/DataTable.tsx`.
- `AGENTS.md` does not exist (as noted in earlier features); the docs in `docs/architecture` are followed.

| Area | What exists | What Part 2 needs |
|---|---|---|
| Cancel | Part 1, C1–C6: Pending Approval, Approved or Scheduled, by the creator (`create`) or any approver. **Applies at once**, no approval. `CancelReasons` lookup. Writes the status history, the SLA outcome (`Cancelled`) and `MedicalRequestCancelled`. No version | A Cancellation change request with two approval levels and a clinic acknowledgement (decisions 13 to 15) |
| Edit | Part 1, E1–E5: **Pending Approval only, by the creator.** Priority, target date, requesting unit, deployment, remarks. `MedicalRequestDetailEdits` rows; `MedicalRequestEdited` | The edit matrix after approval, with material changes approved (decisions 5 and 6) |
| Reschedule | Detail doc S5: **Scheduled** with a confirmed schedule, `medical-requests.schedule` (held by no role except Administrator). Any clinic (a new clinic needs a new reference). Applies at once. Limit 3 (`Scheduling:MaxReschedules`). `MedicalRequestScheduleChanges` holds the before and after | A Reschedule change request with approval (decisions 7 to 9) |
| Escalate | Hidden (Part 1, X1: "until notifications exist") | In-app notifications now exist; escalations as decided in 10 to 12 |
| Request approval | `RequestDecisionService`: one level, any holder of `medical-requests.approve`, four-eyes against the submitter. No policies or levels | Decision 2 |
| Reopen | Nothing. Cancelled and Rejected have no way out; `IsClosed` carries `TODO(reopen)` | Decision 16 |
| Roles | Administrator, Medical Officer, Crewing Officer, Viewer. **No HR Manager, Manning Manager, Team Lead or Operations Head.** "Clinic Coordinator" is only a clinic contact's title | Decision 1, roles |
| Manager of a user | Not modelled: `User` has no reports-to | Decision 1, approver kinds |
| Working calendar | `WorkingCalendar`: Monday to Friday minus the client's holidays, on the client's clock (Asia/Manila in the seed). **Whole days only, no working hours** | Due times in working hours (decision 1) |
| Slot holds | None: a booking is a request row that holds a slot | Decision 8 |
| Cost | Estimates are append-only snapshots without a status. **No clinic cancellation policy** in the price list. Part B not built | Decisions 6, 14 and 15 |
| Target Completion | Stored, **entered in the wizard** (Step 1), editable by Part 1's Edit | Decision 5 |
| Notifications | `InAppNotification` (Mention, ApproverNotified, Broadcast), read only per request and behind ViewCommunication | New kinds (decision 1); the queue endpoint is the approver's inbox |
| PDFs | Decision 6 of the detail doc: no server PDF; Download buttons open the print dialog (`TODO(pdf)`) | Decision 17 |
| Idempotency | No generic table: each key is stored on its history row and found by `RequestKeyUses` | Change requests and decisions store their own keys |

## 9. Changes to existing behaviour (each needs your approval)

| # | Change | Why |
|---|---|---|
| X-1 | **Cancel of an Approved or Scheduled request** stops applying at once: it becomes a Cancellation change request (two levels plus the clinic acknowledgement). **Pending Approval** keeps Part 1's immediate cancel by the creator or an approver | The spec's approval chain; a request nobody has approved yet needs nobody's approval to withdraw |
| X-2 | **Edit** moves from the dialog to the Edit page, is offered after approval too (the matrix), and **no longer edits Target Completion** (shown read-only, from the server). Part 1's `PUT .../details` stays for the minor path until Part B switches the page over, then the dialog is removed | Decision 5 |
| X-3 | **Reschedule** moves from the dialog (`medical-requests.schedule`, applies at once) to a change request with approval, from **Approved** as well as Scheduled. `POST .../reschedule` was kept until Part C shipped, then removed with its dialog (Module C2) | Decisions 7 and 8; one way to change a schedule |
| X-4 | **A reschedule to another clinic** sends a Scheduled request back to **Approved** (awaiting confirmation from the new clinic), a new transition Scheduled → Approved | Decision 8 |
| X-5 | **Escalate** comes back into `allowedActions` (reverses Part 1, X1) | In-app notifications exist now |
| X-6 | **Cancel during the examination**: a new transition InProgress → Cancelled, only through an approved Cancellation with the "charges may apply" note | Decision 13 |
| X-7 | **Who can open a request** (decision 8 of the detail doc) adds: a user named on a step of an approval on that request (by role or by name), and a recipient or CC of an escalation on it. Read access only, plus their own step's buttons | Otherwise an HR Manager without `approve` couldn't open what they must approve |
| X-8 | **Process Tracking** returns `subEvent` rows (D6) for change requests and escalations | The spec |
| X-9 | **The header buttons** Edit, Reschedule, Escalate and Cancel open the action pages instead of dialogs, each when its part ships | The spec |
| X-10 | **The cancellation reasons** gain `medical-reason-generic` (the existing codes stay) | Decision 13 |

Nothing else changes: the wizard, approve and reject, confirm schedule, check-in, results, finalize and every tab stay as they are, apart from the new Process Tracking rows and new Audit Trail rows.

## 10. Decisions to approve

### Foundation

**1. The approval engine.**

*Models:*
- **`ApprovalPolicies`:** client, action type (`Edit`, `Reschedule`, `Cancellation`, `Reopen`; `RequestApproval` is reserved for decision 2), name, an optional **condition code**, an order, active, and `NeedsBusinessReview`.
  - Conditions are codes the server evaluates against the change, not expressions: `material-change` (Edit), `request-approved` (the request has passed approval), `always`.
  - **Resolution:** the first active policy, by order, whose condition holds. **No policy means the action is refused** (`no-approval-policy`), except Edit's minor path, which needs none. Failing closed keeps an unconfigured client from cancelling without approval.
- **`ApprovalPolicySteps`:** policy, level (1, 2, …), approver kind (`Role`, `User`, `RequesterManager`), the role code or user id, mode (`AnyOne`: any one person who fits), kind (`Approve` or `Acknowledge`), and the due time in **working hours**.
- **`ApprovalInstances`:** client, request, change request, policy, **a copy of the steps taken at submission** (so a later policy change doesn't move a running approval), status (`Pending`, `Approved`, `Rejected`, `Withdrawn`), current level, started and finished.
- **`ApprovalStepDecisions`** (append-only): instance, level, decision (`Approved`, `Rejected`, `Acknowledged`, `Commented`), reason code and note (500, rejection only), who, when, the idempotency key. An acknowledgement on the clinic's behalf also stores the source (Email, Phone, In person) and optionally the clinic contact, as recorded messages do.

*Rules (pure services):*
- Levels run in order; a step **activates** when the previous one is decided (level 1 at submission).
- **A rejection at any level ends the instance**, and the change request is Rejected.
- **No self-approval:** the change request's submitter can't decide any of its steps (403 `own-change-request`), as the request's own approval already refuses its submitter.
- **Due and overdue:** due = activation + the step's working hours on the client's calendar. **Overdue is worked out on read** (no jobs).
- **Working hours:** the calendar has whole days only. It gains a fixed working day of **08:00 to 17:00 client time (9 hours)**, marked for review, and `AddWorkingHours`. So "24 working hours" is 2 days and 6 hours of office time.
- `RequesterManager` exists in the model, but **no seed uses it**: users have no manager yet. A policy that names it is refused when resolved (`approver-not-found`).

*Roles:*
- New **system roles** (synced at start like the existing four; no existing role changes): **HR Manager** (`HR-MANAGER`), **Manning Manager** (`MANNING-MANAGER`), **Team Lead** (`TEAM-LEAD`), **Operations Head** (`OPERATIONS-HEAD`) and **Clinic Coordinator (internal)** (`CLINIC-COORDINATOR`): the internal user who speaks for the clinic and records its acknowledgement.
- Each holds only `dashboard.view` and `medical-requests.view`. **Nobody is given these roles**; an administrator assigns them in Users & Roles.
- Approving a step needs the step's role (or to be the named user) and the request's View permission (`medical-requests.view`) plus X-7's access.

*Seed policies* (per client, added when missing and never overwritten, all **`NeedsBusinessReview`**):

| Action | Condition | Steps |
|---|---|---|
| Edit | `material-change` | L1 HR Manager, Approve, 16 working hours |
| Reschedule | `always` | L1 HR Manager, Approve, 8 working hours |
| Cancellation | `request-approved` | L1 HR Manager, Approve, 8 h; L2 Manning Manager, Approve, 8 h; L3 Clinic Coordinator, **Acknowledge**, 8 h |
| Reopen | `always` | L1 HR Manager, Approve, 16 working hours |

**2. The existing request approval: leave it as it is.** Recommended.
- An adapter is pure risk now: approve and reject sit on the submission's readiness rules, the SLA start, the cost freeze and the Approvals queue, and the engine is unproven.
- The engine reserves `RequestApproval` so the move can be its own story once the engine has run Edit, Reschedule and Cancel, and an admin screen exists for policies.
- **Tests that prove nothing changed:** the existing approve and reject unit and integration tests run unchanged; A2 adds a regression test that approve and reject create no approval instance or change request, and that their responses and the Approvals queue are byte-for-byte what they were.

**3. Change requests.**
- **`ChangeRequests`:** client, request, kind (`Edit`, `Reschedule`, `Escalation`, `Cancellation`, `Reopen`), status, a **typed payload** (JSON with a payload version; one record type per kind, validated on the server), **the values before** (written when applied), reason code and text (500), the approval instance, submitted, applied, withdrawn (at and by), the idempotency keys and `Version` (concurrency).
- **Statuses:** `Draft` → `PendingApproval` → `Applied`; or `Rejected`, or `Withdrawn`.
  - **Approved and Applied are one step:** the final approval applies the change in the same transaction. If it can't be applied (the slot is gone, the request moved on), **the approval is refused with 409** and nothing is saved; the approver can reject it or the requester withdraw it. So no change request is ever "approved but not applied". `Submitted` is not a stored state: submitting creates the instance at once.
  - **Escalations:** `Draft` → `Open` → `InReview` (acknowledged) → `Resolved`, or `Withdrawn`, or `Closed` (the request closed while it was open).
- **Attachments:** a new stage `change-request`, with a link table to the change request; the usual upload rules.
- **What can be open at once:**
  - **One of Edit, Reschedule or Cancellation** in `PendingApproval` per request. They conflict: an approved reschedule could fall under a pending cancellation, and an edit's approver would review a request that is about to change. Enforced by a **partial unique index**, so two submits racing can't both succeed (409 `change-pending`).
  - **One open escalation** per request, alongside any of them: escalating doesn't change the request. Escalating further moves the same escalation up a level.
  - **Drafts don't block:** each user keeps at most one draft per kind per request. Submitting is what checks.
  - **Reopen** applies only to a cancelled request, so it never meets the others.
- **The request's normal workflow continues** while a change request is pending (approve, confirm, check-in). The final approval rechecks everything.
- **Idempotency:** the change request and the decision rows store their keys, with a new `KeyUse` branch each.

**4. The approvals queue (backend only).** `GET /api/approvals/mine?status=pending`
- The steps that are active now and that this user may decide: their role, or named, and not their own change request. Across requests and actions.
- Each item: instance, level, kind (Approve or Acknowledge), change request id and kind, request id and number, crew name, the **reason code** (never the text), submitted by and at, due at, overdue.
- Nothing clinical and no amounts. `status=decided` lists the user's last 50 decisions.

### Edit (Part B)

**5. What can be edited.**

| Field | Pending Approval | Approved | Clinic Scheduled | In Progress and later, closed |
|---|---|---|---|---|
| Priority | minor | minor | minor | — |
| Requesting unit | minor | minor | minor | — |
| Linked vessel (deployment) | minor | minor | minor, refused if the appointment would fall after the new joining date | — |
| Remarks | minor | minor | minor | — |
| Coverage (type and company share) | minor | **material** | **material** | — |
| Purpose, request type, crew member | — | — | — | — |
| Target Completion | read-only, from the server | read-only | read-only | — |
| Clinic and appointment | read-only, "Reschedule" link | read-only, "Reschedule" link | read-only, "Reschedule" link | — |
| Services, package, documents | — (documents through the Documents tab) | — | — | — |

- **Minor** applies at once (version, audit). **Material** creates an Edit change request.
- **In Pending Approval everything applies at once**: the request's own approver reviews it as it stands, and approval hasn't happened yet.
- **Purpose, request type and crew member stay uneditable** (cancel and create a new request), against the whiteboard guess. They decide the services, package, required documents and readiness that submission checked; changing them on a live request is a re-submission, not an edit.
- **"Request justification"** is the change request's reason (500), not a request field: required when there is a material change.
- **Target Completion** is never entered on the Edit page. It shows the stored target while Pending Approval and the SLA due date once approved, both from the server. No editable field feeds it, so the preview returns it unchanged. *The wizard still asks for it: changing that is outside this feature.*

**6. The effect of an approved material change: the status stays, and the change applies.**
- The HR Manager's approval is the re-approval. Going back to Pending Approval would drop the schedule and slot, and restart the SLA, for what is in practice a cost-split correction.
- **Coverage and cost:** applying it writes a new cost estimate snapshot, reason **`CoverageChanged`**: the frozen prices, re-split with the new coverage (`CostSplitCalculator`). The version uses the reserved key `coverage-changed`. The preview shows the new split, with amounts only for ViewCost.

### Reschedule (Part C)

**7. Rules.**
- **Statuses:** Approved and Clinic Scheduled, until check-in (as today, a missed appointment can still be moved).
- **Minimum notice:** the new date is at least **1 working day after today** (the client's calendar). Marked for review.
- **Clinic:** the same clinic by default; a **"Change clinic"** toggle allows another one, refreshes the estimate in the preview, and is handled as in decision 8.
- **Reasons:** the existing `RescheduleReasons` lookup (crew-unavailable, clinic-request, vessel-schedule-change, crew-no-show, other).
- **Limit:** the existing hard limit of **3** stays. From the 2nd reschedule the impact check warns and suggests an escalation.
- **Permission:** RequestReschedule, and the requester can open the request.

**8. The new slot while approval is pending: no hold; it is rechecked at approval.**
- A hold would have to count in every slot check: submission, confirm schedule and the wizard's availability. Those must not change.
- With 4 places per slot by default, losing one during an 8-hour approval is rare; when it happens, the approval answers 409 `slot-taken` and the requester withdraws and picks another.
- **Applying on approval**, in one transaction:
  1. take the slot lock and count the bookings;
  2. update the appointment with the existing `Reschedule` domain method, which records the before and after in `MedicalRequestScheduleChanges` and counts the reschedule;
  3. the old slot is freed because the request no longer holds it;
  4. the change request is Applied, with the outbox event `MedicalRequestRescheduled` (as today).
- **Same clinic:** the request stays Clinic Scheduled with its reference; the clinic is told through the outbox.
- **Another clinic:** the request goes back to **Approved** (X-4), the confirmation is cleared, the estimate is re-priced (existing `ClinicChanged` snapshot), and Next Action becomes "Confirm the schedule".
- **Two reschedules for the last place:** both may be pending; whichever is approved first wins, the second approval gets 409. The slot lock makes this exact.

**9. The impact check (server).** Each item is `{ key, outcome: pass | warn | fail, messageKey, params }`:

| Key | Fail | Warn |
|---|---|---|
| `notice` | Less than 1 working day away | — |
| `slot-available` | The slot is full, closed or past | — |
| `joining-date` | After the deployment's joining date | Within 2 working days of it |
| `sla-impact` | — | The new projected completion is after the SLA due date |
| `reschedule-count` | The limit is reached | The 2nd reschedule or later: "consider escalating" |
| `clinic-change` | — | Another clinic: re-confirmation and a new estimate are needed |

Submitting with any `fail` is refused (400 with the failed keys).

### Escalate (Part D)

**10. The escalation matrix** (`EscalationLevels`, per client, seeded and **marked for review**):

| Level | Primary recipient | CC | Response time |
|---|---|---|---|
| 1 | Team Lead | — | 8 working hours |
| 2 | HR Manager | Team Lead | 8 working hours |
| 3 | Operations Head | HR Manager | 4 working hours |

- **Reasons** (`EscalationReasons` lookup): `sla-delay-risk`, `clinic-unresponsive`, `document-issue`, `other`. **Priority:** Normal, High, Critical.
- The requester chooses the starting level (Level 1 by default).

**11. The flow.**
- Submit → the primary recipient (anyone holding the level's role) **acknowledges** → adds notes → **resolves** with a summary (500), or **escalates further** to the next level (new recipients and deadline). The requester can **withdraw** until it is resolved.
- **Overdue** = not acknowledged (or not resolved after acknowledgement) by the response deadline, worked out on read.
- **Only the current level's recipients** acknowledge, add notes, resolve or escalate further; CCs are notified and can read.
- **The requester is never a recipient** (X-14, 2026-12-25), even when they hold the level's role: they may only withdraw it. They aren't listed among the recipients either, in the preview or on the page.
- The request's status doesn't change. The header shows an **"Escalated (L2)"** badge while one is open. If the request closes, the open escalation becomes `Closed` in the same transaction.
- **Separate from the approval engine, reusing its pieces.** An escalation's lifecycle (acknowledge, notes, resolve, move up) isn't approve or reject; forcing it into the engine would bend both. It reuses the engine's **recipient resolution** (role or user) and **due-time calculation**. Its events are an append-only `EscalationEvents` table.

**12. SLA and risk** (preview and page):
- Original target (the SLA due date) against the **projected completion** from `SlaProjectionCalculator`, the delay in working days and as a % of the SLA target.
- **"Risk if not resolved"** as rule keys: `sla-breach` (projected after due), `deployment-delay` (projected after the joining date: "deployment delay for {vessel}"), `clinic-slot-lost` (the appointment is within 2 working days and not yet confirmed).

### Cancel and Reopen (Part E)

**13. Cancellation rules.**
- **Type:** Cancel Entire Request. Partial cancellation is a design hook only (a `scope` in the payload, always `entire`).
- **Reasons:** the existing `CancelReasons` (`deployment-changed`, `crew-unavailable`, `duplicate-request`, `no-longer-required`, `other`) plus **`medical-reason-generic`**, whose dialog says "Do not enter medical details". A note is required with `other` and `medical-reason-generic`.
- **Effective date:** today or later, and not after the appointment. It is recorded and shown; the cancellation applies at the final step regardless (no scheduled jobs).
- **Statuses:**
  - Pending Approval: Part 1's immediate cancel (X-1).
  - Approved and Clinic Scheduled: the Cancellation change request.
  - In Progress (examination started): allowed, with a **required note** and a "charges may apply" acknowledgement.
  - For Review and later: not allowed (results exist).

**14. The impact analysis (server).** Five items, with the same shape as decision 9:
- `clinic-schedule`: the slot to be released ({clinic}, {date}, {time}), or none.
- `examination`: not started (pass), or in progress (warn: charges may apply).
- `cost`: the clinic's cancellation charges. **The price list has no cancellation policy**, so this is always "Not available" (warn). Amounts are shown only with ViewCost, and there are none today.
- `sla`: "Closed as cancelled, left out of compliance."
- `resources`: "The slot becomes available to other requests."

**15. Applying the cancellation**, at the final step (the clinic's acknowledgement), in one transaction:
- the existing `Cancel` domain path: status → Cancelled with status history, `CancelledAt/By/ReasonCode`, the SLA outcome `Cancelled` (left out of compliance, as today), and the outbox event `MedicalRequestCancelled` (payload unchanged);
- the slot is released (the request stops holding it);
- **cost:** estimates have no status, and Part 1's rule already stops the Cost tab's steps for Cancelled. Nothing is written: no cancellation policy and no Part B, so no charge line;
- an open escalation becomes `Closed`; other drafts on the request are left (they can't be submitted on a closed request);
- the outbox carries the clinic and crew notices (ids only); the closed-request guard applies from then on.

**16. Reopen: create a new request copied from the cancelled one.** Recommended over going back to Pending Approval.
- **Who and when:** ReopenRequest, within **30 days** of the cancellation (marked for review), with its own approval (L1 HR Manager).
- **On approval:** a new **Draft** is created for the requester with the crew member, request type, purpose, deployment, priority, requesting unit, coverage, services and remarks copied, and **no clinic, appointment or documents**. The two requests are linked both ways ("Reopened as …" / "Reopened from …"). The requester completes the schedule and documents and submits it through the normal flow.
- **Why not back to Pending Approval:** that would reverse a recorded cancellation, a one-row SLA outcome, the slot release and the outbox notices. A copy keeps the cancelled request's history true, and the new request gets its own SLA clock and number.
- Documents aren't copied: files belong to one request and the duplicate check works per request. Copying them is a follow-up if needed.

**17. The Cancellation Summary PDF:** per the detail doc's decision 6, the button opens the print dialog with the after-submit page (`TODO(pdf)`). No server PDF and no `summary.pdf` endpoint.

### Permissions

| Code | Name | Granted to |
|---|---|---|
| `medical-requests.edit` | Edit Request (after approval, and material changes) | Medical Officer, Crewing Officer (since 2026-12-25) |
| `medical-requests.request-reschedule` | Request a Reschedule | Medical Officer, Crewing Officer (since 2026-12-24) |
| `medical-requests.escalate` | Escalate Request | Medical Officer, Crewing Officer (since 2026-12-24) |
| `medical-requests.resolve-escalation` | Resolve Escalation (also needs to be a recipient) | Team Lead, HR Manager, Operations Head (since 2026-12-24) |
| `medical-requests.cancel` | Cancel Request (after approval) | Medical Officer, Crewing Officer (since 2026-12-24) |
| `medical-requests.reopen` | Reopen Request | Medical Officer, Crewing Officer (since 2026-12-24) |
| `medical-requests.withdraw-change-request` | Withdraw someone else's change request (your own you can always withdraw) | no role, on purpose |

- Approving or acknowledging a step needs no permission of its own: the step's role (or name), plus `medical-requests.view`.
- **Part 1's paths keep their rules:** Edit in Pending Approval (the creator with `create`) and Cancel in Pending Approval (the creator or an approver).
- The new roles (decision 1) hold `dashboard.view` and `medical-requests.view` only.

## 11. Contract

All endpoints are under `/api`, need `medical-requests.view`, resolve the client from the token, check the request is visible (X-7), and log refusals independently. Every command takes `version` (the change request's or the request's) and an `Idempotency-Key`, and answers the usual 400, 403, 404, 409 (`code`).

**The engine**
- `POST approvals/{instanceId}/steps/{level}/approve` `{ version, note? }`
- `POST approvals/{instanceId}/steps/{level}/reject` `{ version, reasonCode, note }`
- `POST approvals/{instanceId}/steps/{level}/acknowledge` `{ version, source, contactId?, note? }`
- `GET approvals/mine?status=pending|decided`

**Change requests**
- `POST medical-requests/{id}/change-requests` `{ kind, payload, reasonCode, reasonText, submit: bool, requestVersion }`
- `PATCH change-requests/{crId}` (a draft) `{ version, payload, reasonCode, reasonText }`
- `POST change-requests/{crId}/submit` `{ version, requestVersion }`
- `POST change-requests/{crId}/withdraw` `{ version }`
- `GET medical-requests/{id}/change-requests?kind=&status=`
- `GET change-requests/{crId}`: the payload, before values, approval progress (steps with approver label, role, status including Overdue, decided at and by, due at), attachments and the viewer's allowed actions.

**Previews** (server-calculated, nothing saved; `POST` because they carry a payload):
- `medical-requests/{id}/edit/preview`: per field: before, after, `minor` or `material`, refused with a reason; Target Completion; the coverage split and estimate (amounts with ViewCost only); whether approval is needed.
- `medical-requests/{id}/reschedule/preview`: the decision 9 checks and the estimate if the clinic changes.
- `medical-requests/{id}/escalate/preview`: recipients, CCs and deadline per level; decision 12's figures and risks.
- `medical-requests/{id}/cancel/preview`: decision 14's items and the approval steps that will run.

**Escalations:** `POST escalations/{crId}/acknowledge`, `/notes` `{ text }`, `/resolve` `{ summary }`, `/escalate-further` `{ note? }` (withdraw is the change request's `withdraw`).

**Reopen:** `POST medical-requests/{id}/reopen` `{ reasonCode, reasonText, version }` creates and submits a Reopen change request.

**PDF:** none (decision 17).

**`allowedActions`** gains `reopen`, and its rules become:
- `edit`: per decision 5's columns (Part 1's rule in Pending Approval; `medical-requests.edit` from Approved), with no Edit, Reschedule or Cancellation pending;
- `reschedule`: Approved or Scheduled before check-in, `request-reschedule`, under the limit, nothing conflicting pending;
- `escalate`: any open status, `escalate`, no open escalation;
- `cancel`: Part 1's rule in Pending Approval; `medical-requests.cancel` in Approved, Scheduled and In Progress, nothing conflicting pending;
- `reopen`: Cancelled within 30 days, `reopen`.

**Audit:** a new journal category **Actions**:
- codes `change-request.submitted`, `.withdrawn`, `.step-approved`, `.step-rejected`, `.step-acknowledged`, `.applied`, `escalation.opened`, `.acknowledged`, `.note-added`, `.escalated-further`, `.resolved`, `.withdrawn`, `.closed`, and `request.reopened`;
- parameters are ids, kind, level, reason code, source and outcome only, never text;
- the change itself also appears under its own category as today (`schedule.rescheduled`, `request.edited`, `request.cancelled`).

**Process Tracking `subEvent` rows:** `{ kind: "subEvent", parentKey, key, name, status, owner, at, remark }`, e.g. "Reschedule Request (In Process)" under the step that was active.

**Notifications:** new in-app kinds `ApprovalRequested` (the active step's approvers), `ApprovalDecided` (the requester), `EscalationRaised` (recipients and CCs) and `EscalationUpdated`. The header bell shows them (Module F1); `approvals/mine` is the working inbox.

**Outbox** (ids and codes only): the existing `MedicalRequestRescheduled`, `MedicalRequestCancelled` and `MedicalRequestEdited`, plus `ChangeRequestSubmitted` and `EscalationOpened` for the clinic or crew only where a policy says so (none in the seed).

**Versions:** an applied edit → `edited`, or `coverage-changed` for coverage; an applied reschedule → `rescheduled` (as today). Cancellation and Reopen change no request data, so they make no version (status changes aren't versions, A3 of the audit doc).

## 12. Modules (after approval)

As the spec: **A1, A2, A3** (stop), **B1, B2** (stop), **C1, C2** (stop), **D1, D2** (stop), **E1, E2**, then verification.

## 13. Open questions (with my recommendation)

| # | Question | Recommendation | Why |
|---|---|---|---|
| Q1 | Approve the changes X-1 to X-10? | **Yes** | Each one is what the spec asks for or is needed to deliver it, and Pending Approval keeps Part 1's behaviour |
| Q2 | New system roles (HR Manager, Manning Manager, Team Lead, Operations Head, Clinic Coordinator (internal)), assigned to nobody? | **Yes** | The policies need someone to route to, and no existing role gets a grant |
| Q3 | Keep purpose, request type and crew member uneditable after submission? | **Yes** | They re-derive the services, package, documents and readiness; that is a new submission |
| Q4 | No slot hold while a reschedule waits (decision 8)? | **Yes** | A hold would change every existing slot count; a 409 at approval is rare and safe |
| Q5 | Another clinic sends a Scheduled request back to Approved (X-4)? | **Yes** | The new clinic must confirm, and Confirm Schedule already does exactly that |
| Q6 | Reopen creates a copy, not a revived request (decision 16)? | **Yes** | It keeps the cancellation's history, SLA outcome and notices true |
| Q7 | A working day of 08:00 to 17:00 client time for due times? | **Yes, marked for review** | Due times in working hours need a day length; 9 hours matches office hours in the Philippines |
| Q8 | Leave the request approval off the engine for now (decision 2)? | **Yes** | It is the riskiest flow to move and gains nothing visible yet |

## 14. Built so far

### Module A1: domain and application (2026-12-24)

Pure code with unit tests. Nothing is stored or served yet; A2 adds the tables, the migration, the stores and the endpoints.

- **Domain** (`ImmunoCare.Domain/Approvals/`).
  - `Approvals.cs`: `ApprovalPolicy` and its steps, `ApprovalInstance`, which copies the steps when it starts, and the append-only `ApprovalStepDecision`.
  - `ChangeRequest.cs`: the change request, its two state machines and `ChangeRequestConflicts`, which allows one Edit, Reschedule or Cancellation pending, one open escalation and one Reopen. Drafts never block.
- **Engine** (`ImmunoCare.Application/Approvals/ApprovalEngine.cs`).
  - `WorkingHours`: 08:00 to 17:00 on the client's working days.
  - Conditions: `always`, `material-change`, `request-approved`. An unknown code never holds.
  - Policy resolution: the first active policy, by order, whose condition holds.
  - `CannotStart`: a policy with no steps or repeated levels gives `no-approval-policy`; an approver it can't route to, including RequesterManager, gives `approver-not-found`.
  - The decision check runs in this order: finished, not active, own change request, not an approver, wrong kind.
  - Step states, with due and overdue worked out when read.
- **Commands** (`ChangeRequests.cs`, `ChangeRequestService`).
  - Create (as a draft, or submitted at once), update a draft, submit, withdraw, and decide (approve, reject, acknowledge).
  - Each kind plugs in through `IChangeRequestKindHandler`, which checks the payload and applies the change. Parts B to E register the handlers; none are registered yet.
  - The final approval applies the change in the same transaction. If the handler reports a conflict, the approval is refused with 409 and nothing is saved.
  - Every command needs an Idempotency-Key and the version.
  - The journal rows are in the Actions category. They carry ids, the kind, the level and the reason code, never the reason's text or a note.
  - In-app notifications go to the current step's approvers, never to the requester; the requester is told of the outcome.
- **Queue and sub-events** (`ApprovalQueue.cs`).
  - `ApprovalQueue.Pending`: the active steps the user fits, never their own, most urgent first.
  - `ChangeRequestSubEvents`: the Process Tracking `subEvent` rows, with a new optional `parentKey`, the one change to the API description.
- **Existing code touched.**
  - `RequestEventCategory.Actions` and six journal codes.
  - Two notification kinds, plus `InAppNotification.ChangeRequestId`, which stays unmapped until A2's migration.
  - The seven permissions, granted to no role.
  - `ProcessTrackingRowView.ParentKey`, left out of responses when null.
  - The audit filter now lists Actions; its label comes in A3.
- **Tests**: 82 new unit tests. Counts are unit 1,702, integration 518 and database 209, all passing.

### Module A2: tables, seed, endpoints, migration (2026-12-24)

- **Tables** (migration `RequestActionApprovals`):
  - `ApprovalPolicies`, `ApprovalPolicySteps`, `ApprovalInstances`, `ApprovalStepDecisions`, `ChangeRequests`, `ChangeRequestAttachments` and `ChangeReasons`.
  - `InAppNotifications.ChangeRequestId` is now mapped, and the attachment stage check gains `change-request`.
  - Every reference includes `ClientId`.
- **An approval's steps** are stored as JSON, copied at submission. Two arrays, `ApproverRoleCodes` and `ApproverUserIds` (GIN indexes), say who the approval names. The database answers "approvals that name this person" from them, for X-7 and the queue, without reading the JSON.
- **Decision 3's rules in the database:**
  - Partial unique indexes allow one pending Edit, Reschedule or Cancellation per request, one open escalation, one pending Reopen, and one draft per person, kind and request.
  - Check constraints tie together who and when, the draft status and the approval link.
  - Decisions are append-only through the `PreventLogChange` trigger.
- **Concurrency:**
  - Every change request command locks its request's row (`FOR UPDATE`) before reading what it changes. Commands on one request therefore run one at a time, in one lock order, and each sees the one before it. The indexes are the backstop.
  - A retry with the same key waits on an advisory lock, then replays.
- **Seed** (start-up syncs, never the migration; added when missing and never overwritten; marked for review):
  - The five roles, each holding `dashboard.view` and `medical-requests.view` and assigned to nobody.
  - Decision 1's four policies.
  - Three reason lists in one `ChangeReasons` table, by `Set`:
    - edit: `deployment-changed`, `priority-changed`, `coverage-correction`, `data-entry-error`, `other`;
    - escalation: decision 11's list;
    - rejection: `insufficient-justification`, `information-missing`, `schedule-conflict`, `not-in-policy`, `other`.

    Reschedule and Cancel keep their own tables. `medical-reason-generic` (X-10) waits for Part E, so that the existing Cancel dialog doesn't change before then.
- **Endpoints** (`ChangeRequestsController`, `ApprovalsController`; all need `medical-requests.view`):
  - change requests: list, get, create, update a draft, submit and withdraw;
  - `GET change-reasons/{set}`;
  - `GET approvals/mine`;
  - approve, reject and acknowledge.

  A missing permission and every 403 are logged as `access.denied` with the route and the reason, and a closed request's refusal as F2. These go to the access log, outside the command's transaction.
- **Live but inert (until B1):** no kind had a handler in A2, so creating a change request answers 400 (`kind`) until Parts B to E register theirs.
- **X-7** (who can open a request) is applied in:
  - `RequestDetailStore.FindAsync`, so the detail page and its tabs are readable, each tab still behind its own permission;
  - the change request reads and commands.

  The other commands' stores keep decision 8's rule, so a named approver can read but can't act beyond their own step.
- **X-8:** the Process Tracking store returns the submitted change requests. Each row sits under the step in progress when it was submitted (`ParentStepKey`); without one, or when that step isn't shown, it goes under the step the request stopped at, else at the end (section 15).
- **Kept unchanged:**
  - The Communication tab's notification list shows only its own three kinds. Approval notices are for the queue and the future bell.
  - Approve and reject create no approval and no change request (database test).
- **Idempotency:** `RequestKeyUses` gains `KeyUse.ChangeRequest`, so a key used for a change request or a decision can't be reused by another command on the request.
- **The idempotent script** (`dotnet ef migrations script Communication RequestActionApprovals --idempotent`) was generated and reviewed:
  - it creates the seven tables, their indexes and the trigger;
  - it adds the notification column and its foreign key, replaces the stage check and adds the history row;
  - it changes no existing data and has no GRANT.
- **Tests:**
  - 12 endpoint tests: three levels to applied; a rejection; self-approval; the wrong person, level and kind; a stale version; a conflicting change; drafts and withdraw; replay; the queue; X-7 and `allowedActions`; another client's ids; permissions; the reason lists.
  - 8 database tests: the seed and a second sync; three levels with the journal, notices and the Process Tracking fact; a rejection and self-approval; two submits racing; the indexes and the append-only trigger; X-7 and another client; decision 2's regression; down and up again through the idempotent script twice.
  - Counts: unit 1,702, integration 530, database 217.
- **Found and fixed while testing:** EF folds indexes on the same columns into one, so the first migration kept only the Reopen index. The indexes are now named, and the race and index tests prove each one.

### Module A3: frontend foundation (2026-12-24)

- **Routes:** `/medical-requests/{id}/edit`, `/reschedule`, `/escalate` and `/cancel` (`routes/appRoute.ts`, kind `request-action`), matched before the tabs and keeping `?from=approvals`. The page is its own lazy chunk.
- **Header buttons (X-9):** `detail/actions/actionPages.ts` says what each button opens. Edit, Reschedule and Cancel keep their working dialogs; changing one word there moves each to its page when its part ships. Escalate already points at its page, but the API doesn't offer it before Part D. The "coming soon" dialog is gone.
- **`ActionPageLayout`:** the header with the current action highlighted, the crew summary, the workflow tracker, two columns with the right rail, Back to Request and the unsaved-changes warning. The first three are the detail page's own, moved unchanged to `detail/RequestFrameParts.tsx`. The header shows only the four page actions.
- **Unsaved changes** (`routes/leaveGuard.ts`, `useUnsavedChanges`): a dialog for buttons, breadcrumbs, the menu, Back and Forward, and the browser's own question on closing or reloading. Without unsaved changes nothing is asked, so other pages behave as before.
- **`RequestActionPage`:** shows the open change request of the page's kind, else the last finished one, with its banner, approval and files. The place of the form shows a note until its part ships, or "Not available" when the API doesn't offer the action. A draft opens nothing yet: the forms will load it.
- **`ApprovalProgress`:** the steps with approver, status (Overdue once late), who decided and when. The buttons follow the server's `canDecide`: Approve and Reject, or Acknowledge and Reject. All three use `ReasonDialog`, which now takes its problem texts as an option; document review keeps its own.
- **`ImpactChecklist`:** problems, warnings, then passes. A rule the screen has no text for still shows how it came out. The previews of Parts B to E add their texts under `medicalRequests.actions.impact.checks`, and the response shape `{ key, status, params }` is a proposal until B1.
- **`ChangeRequestStatusBanner`** with Withdraw, and **`RelatedDocumentsCard`** with the usual upload rules. The card is read-only until a part adds the upload and content endpoints at the `change-request` stage.
- **Rail:** the Request Timeline with the change under the milestone that was in progress when it was submitted, and the Next Action card.
- **Texts owed from A1 and A2:** the Audit Trail's Actions category and its six events (kind and level only), and the Process Tracking sub-event rows (indented, not numbered).
- **Tests:** 18 new frontend tests, 151 in all; type check, lint and build pass. The new pages were checked in a browser with made-up data: a rejection, a withdraw conflict, the unsaved-changes warning including Back, and desktop and phone widths. **Developer database:** migrated with the user's approval on 2026-12-24 (`--migrate`, the API stopped): `RequestActionApprovals`. Checked the same day against the real API: every tab of four requests (pending, approved, completed, cancelled), the Edit and Cancel dialogs, the Audit Trail's new filter, Process Tracking, and the four action pages, with no errors or failed requests. Not covered: the Reschedule dialog (none of the requests opened offered it; its code is unchanged) and a real approval (no kind has a handler before Part B). The audit category reads "Change Requests", since the filter's first choice is already "All Actions".

### Module B1: Edit, backend (2026-12-24)

- **Rules** (`ImmunoCare.Application/Approvals/RequestEdits.cs`): `EditMatrix` is decision 5's table, one cell per field and status. `EditRules.Evaluate` compares the asked-for values with the request and returns what changes, the problems by field, and whether any change is material. The preview, the submission and the final approval all use it.
- **One way in:** `POST .../change-requests` with kind `Edit`. The payload holds only the fields to change.
  - No material change: applied on submitting, with no approval, no approval notices and no Actions journal rows. The change request is kept, as `Applied`, and isn't a Process Tracking row.
  - A material change: the whole edit waits, its minor fields too, then is applied by the final approval.
- **Preview:** `POST medical-requests/{id}/edit/preview`. It saves nothing and needs the same access as the edit. It returns every field with its rule, before and after values and problem, the Target Completion, the coverage and, with ViewCost only, the estimate split again.
- **Who:** while Pending Approval, the creator with `medical-requests.create` (as Part 1). Once approved, `medical-requests.edit`. From In Progress on: 409 `wrong-status`; closed: 409 `request-closed`.
- **Applying** (`RequestEditStore`): only the changed fields are touched, and the rules run again. An edit that no longer fits answers the approver 409 `cannot-apply`; they can reject it, or the requester can withdraw it.
  - It writes the `MedicalRequestDetailEdits` row, from which the version (`edited`, or `coverage-changed`) and the `request.edited` journal row follow, and the `MedicalRequestEdited` outbox row, all in one transaction.
  - A coverage change adds a `CoverageChanged` estimate: the same prices, split again. It is frozen only when the estimate before it was.
  - The version's actor is whoever applied it: the final approver for a material edit. The change request names the requester.
- **Changed in A2's engine:**
  - `requestVersion` is now required when submitting any change request (400 when missing).
  - A request the caller can't see answers 404 before the permission is checked.
  - Handlers now decide access and status themselves, check asynchronously, and can say that no approval is needed.
  - `ChangeRequestView.changes` gives approvers the before and after values with names.
- **Migration `EditChangeRequests`:** replaces two check constraints on `ChangeRequests`; no data changes. The idempotent script was generated and reviewed.
  - `CK_ChangeRequests_Approval` lets an applied Edit have no approval.
  - `CK_ChangeRequests_Draft` lets a draft that was never submitted be withdrawn. A2's constraint required a submission date, so it would have refused that.
- **Left for B2:** `allowedActions` doesn't offer `edit` after approval yet. It must change together with the page; until then the button would open Part 1's dialog, which refuses approved requests.
- **Tests:** every matrix cell, the payload, the rules and the preview (unit); the minor and material paths, refusals, permissions, ViewCost, stale versions, replay and drafts (endpoint); the rows written, the frozen prices, refusals that write nothing, and the migration down and up (database). Counts: unit 1,768, integration 545, database 221, frontend 151.

### Module B2: the Edit page (2026-12-24)

- **API additions:**
  - `allowedActions` offers `edit` per decision 5: the creator while Pending Approval, and `medical-requests.edit` in Approved and Clinic Scheduled. It isn't offered while an Edit, Reschedule or Cancellation waits for approval.
  - The page frame has an optional `pendingChange` (the kind that waits, left out without one). The request page shows it as a callout with a link, because nothing else led an approver to the change.
  - `GET medical-requests/{id}/edit/options`: the units and the crew member's deployments, with the same access as the edit. The wizard's lists need `medical-requests.create`, which an editor may not hold.
- **The page** (`detail/actions/edit/`):
  - The editable fields come from the preview's rules, and material ones read "(needs approval)". Read-only fields are grouped with their reason, with a Reschedule link when that action is offered.
  - Target Completion is read-only. Once approved, the service target's due date shows beside it.
  - The preview runs again when typing pauses: approval needed or not, coverage, the estimate's split (ViewCost only) and the server's own field problems.
  - The justification is required for a material change and for the reason Other.
- **Footer:** Reset Changes, Save as Draft and Update Request. Update Request checks with the server again and shows the before and after values. A retry after no answer keeps its Idempotency-Key and doesn't save the draft again.
- **Drafts:** the author's draft opens in the form and can be discarded. When the request changes meanwhile, the form loads the new values and keeps what was typed.
- **After submitting:** the banner, the requested changes with their reason, the approval progress and the Next Action. An edit applied at once reads "applied", not "approved and applied", and isn't on the timeline.
- **Updated Documents:** the Documents tab's own dialog for Attach and Replace. Files are saved at once and don't wait for the approval.
- **Change Log:** the Audit Trail's version list, only for holders of ViewAuditTrail.
- **Removed (X-2):** Part 1's Edit dialog with its texts and client code. `GET` and `PUT .../details` were removed from the API with Module C1.
- **Tests:** counts are unit 1,777, integration 546, database 221 and frontend 162; type check, lint and build pass. In a browser, the form, preview, checks and confirmation ran against the real API for a pending and an approved request. Drafts, withdrawing and a retry after no answer were checked with made-up answers. With the user’s approval, two edits were then submitted to the real API: a priority change on IMC-REQ-2026-001934, applied at once as v1.1, and a coverage change on IMC-REQ-2026-001929, approved by a second user with the HR Manager role and applied. The Cost tab then showed the new split, the change log v1.1 and the Audit Trail the approval. The Cost tab’s note on changed coverage no longer says it happened at creation, since an edit can change it too. Not yet checked in a browser: an upload from this page. The API and database tests cover the approval.

### Module C1: Reschedule, backend (2026-12-24)

- **Two small changes first:** Part 1's unused `GET` and `PUT .../details` are gone (X-2), and the version list, Access Log and Process Tracking show the role a person held at the time, from the journal, not the one they hold now.
- **One way in:** `POST .../change-requests` with kind `Reschedule` and payload `{ clinicId?, appointmentDate, appointmentStartTime }`. It needs `medical-requests.request-reschedule`, from Approved or a confirmed Clinic Scheduled. It always waits for approval. A note is required with the reason `other`.
- **The impact check** (`ImmunoCare.Application/Approvals/RequestReschedules.cs`): decision 9's six checks, always all of them, as `{ key, status: pass | warn | fail, params }`. The browser has the texts, so there is no `messageKey`.
  - The submission runs the same check as the preview. A failed one answers 400 with its key in the field `impact`. An unknown clinic, one that isn't offered, or one without the services is an error on `clinicId` instead.
  - `notice` uses `Scheduling:MinRescheduleNoticeWorkingDays`, 1 by default, marked for review.
  - `sla-impact` counts from the new appointment: the steps after the examination, each with the company's median or its target (as the SLA tab's projection), against the due date.
- **Preview:** `POST medical-requests/{id}/reschedule/preview`. It saves nothing. The estimate before and after is given only for another clinic and with ViewCost.
- **Options:** `GET medical-requests/{id}/reschedule/options?clinicId=&month=`: the calendar, clinics and reasons of `schedule/options`, for Approved requests too and without `medical-requests.schedule`, with the first date the notice allows.
- **Applying** (`MedicalRequest.MoveAppointment`), in the final approval's transaction: the slot lock, the bookings counted again, then the move, the schedule history, the outbox row and the version.
  - A slot that is full, closed or past answers the approver 409 `slot-taken`; anything else that no longer fits answers `cannot-apply`. Nothing is saved, and the change can be rejected or withdrawn.
  - The notice isn't checked again: it protects the clinic from late requests, and by then the approver has decided.
  - Another clinic (X-4): the confirmation and its procedures are cleared, a Clinic Scheduled request returns to Approved, and the estimate is priced again. That way back isn't an approval: the timeline, Process Tracking, the Overview's approver and the journal keep the real one.
- **Migration `RescheduleChangeRequests`:** `CK_MedicalRequests_ScheduleConfirmation` no longer ties the reschedule count to a confirmation; no data changes. The idempotent script was generated and reviewed.
- **Left for C2:** `allowedActions.reschedule`, and the removal of `POST .../reschedule` and its dialog (X-3). Until then that command can still move an appointment at once, even while a change waits; the approval then checks everything again.
- **Tests:** every check at its limits, the payload and the domain move (unit); submitting, approving, the preview, the options, refusals and who sees amounts (endpoint); the slot freed and taken, another clinic and its new confirmation, two approvals racing for the last place, a check-in while a change waits, and the migration down and up (database). Counts: unit 1,802, integration 553, database 225, frontend 162. Release build, type check, lint and frontend build pass. Not checked in a browser: there is no page before C2.

### Module C2: the Reschedule page (2026-12-24)

- **The page** (`detail/actions/reschedule/`): Current Schedule (Original), Clinic Availability, Reschedule Details, Impact & Validation and Related Documents, with Notify Crew, Save as Draft and Submit Reschedule Request in the footer. The rules are pure functions in `rescheduleForm.ts`; the server decides everything that matters.
- **Clinic Availability:** the calendar and times of `reschedule/options`. It loads again every minute while the page is visible, on return to the window, and with Check Clinic Availability. A chosen time that someone else takes is marked, and the impact check runs again. A reload that gets no answer keeps the last calendar.
- **Change clinic** is closed by default. Another clinic clears the chosen time and shows the new estimate to holders of ViewCost.
- **Submitting:** the form is checked, the server previews once more, and the Reschedule Confirmation shows the question, the warnings and that the time isn't held. A retry after no answer keeps its Idempotency-Key.
- **After submitting:** the requested changes, that the current appointment still stands, the approval progress and the Next Action.
- **Notify Crew** uses the Communication tab's crew update (`POST .../updates/crew`) with its rules, so it needs no new endpoint. The message can be edited. It announces a new appointment only once the change is applied, and never has the reason.
- **`allowedActions.reschedule`:** Approved, or Clinic Scheduled with a confirmed appointment and before check-in; `medical-requests.request-reschedule`; an appointment to move; no change pending; under the limit.
- **Confirm Schedule waits too:** while a reschedule waits for approval, it isn't offered and answers 409 `reschedule-pending`, checked under the request's row lock. An edit that waits doesn't stop it.
- **Escalating** is suggested in words from the second reschedule. The link comes with Part D.
- **Removed (X-3):** `POST .../reschedule`, its dialog, texts and client code. `schedule-options` now serves only Confirm Schedule. Keys the old command used stay recognised.
- **New endpoint:** `GET change-reasons/reschedule`, so an approver sees the reason's name.
- **Not built:** files attached to the change request itself. Related Documents are the request's own documents, saved at once.
- **Tests:** unit 1,792, integration 552, database 225, frontend 178; Release build, type check, lint and frontend build pass. The counts of unit and integration tests went down with the removed command. In a browser, the calendar, live impact check, confirmation, another clinic's estimate, and desktop and phone widths ran against the real API. Submitting, a retry after no answer, a time taken meanwhile, a draft and a lost connection were checked with made-up answers. With the user's approval, a reschedule of IMC-REQ-2026-001929 to Dec 29 was then submitted for real and approved by a second user with the HR Manager role. The appointment moved, and the Overview, the timeline, Process Tracking and the Next Action agreed. The Audit Trail has the submission, the approval and the move with its old and new date, the change log has v1.2, the page counts 1 of 3, and Notify Crew suggests the new date and time. Not yet done in a browser: Confirm Schedule while a reschedule waits, and a real crew message; the endpoint and database tests cover them.

### Module D1: Escalate, backend (2026-12-24)

- **One way in:** `POST .../change-requests` with kind `Escalation` and payload `{ level?, priority? }`, 1 and Normal when left out. It needs `medical-requests.escalate`, on any open request. A reason and a summary (the change request's `reasonText`, 500) are always required to submit. It has no approval and changes nothing on the request: no status, no version.
- **Tables:** `EscalationLevels`, the matrix, seeded for a client that has none and marked for review; and `EscalationEvents`, append-only. Opening and moving up copy the level's recipients, CCs and deadline into the event, so a later change to the matrix doesn't move an open escalation.
- **Commands** (`api/escalations/{changeRequestId}`): `acknowledge`, `notes`, `resolve`, `escalate-further`. Each needs `medical-requests.resolve-escalation` and to be a recipient of the current level; anyone else who can open it gets 403 `not-recipient`, which is logged. Withdrawing is the change request's own command.
  - Notes and resolving don't need an acknowledgement first.
  - Escalating further goes to the next active level, with a new deadline from now, and waits for a new acknowledgement. At the top it answers `top-level`.
  - A level nobody but the requester holds answers `no-recipients`: nothing is saved.
- **Overdue** is worked out on read: past the deadline and not resolved. Acknowledging doesn't stop the clock.
- **Closing:** cancelling, rejecting or finalizing the request closes its open escalation in the same transaction (`OpenEscalations`). Part E's cancellation must call it too.
- **Preview:** `POST medical-requests/{id}/escalate/preview`: every level's people and deadline from now, and the impact. It saves nothing.
- **Impact** (decision 12): the due date against the projected completion, the delay in working days and as a share of the target, and the risks `sla-breach`, `deployment-delay` and `clinic-slot-lost`. The projection is the SLA tab's, but never before the appointment allows. The SLA tab itself doesn't look at the appointment, so the two can differ.
- **Who is told:** `EscalationRaised` to the level's recipients and CCs; `EscalationUpdated` to the requester on every step, and to the recipients and CCs when it is resolved, withdrawn or closed. Never the person who acted. An `EscalationOpened` outbox message only where the level has `SendsOutboxEvent`; none has in the seed.
- **Who may open the request (X-7):** also the recipients and CCs of its escalations, at any level it has had.
- **Journal:** `escalation.opened`, `.acknowledged`, `.note-added`, `.escalated-further`, `.resolved`, `.withdrawn` and `.closed`, projected from the events, with ids, the level and the reason's code. Notes, summaries and every change request's reason text show as "(changed)" in the change history.
- **For the page:** `allowedActions.escalate`, `escalationLevel` on the request for the "Escalated (L2)" badge, and an `escalation` section on the change request.
- **Migration `EscalationChangeRequests`:** the two tables and the append-only trigger. The events' ids start after the last one in the journal, so a rollback and a new start lose no journal rows. The idempotent script was generated and reviewed.
- **Permissions:** granted to no role at first. Approved after Module D2: `escalate` for Medical Officer and Crewing Officer (the roles that create requests), `resolve-escalation` for Team Lead, HR Manager and Operations Head. They are in `SystemRoles.cs`: a standard role's permissions are set in the code for every client and restored at every API start, so an administrator can't grant one in the app or in the database. People who are signed in get them at their next sign-in.
- **Tests:** the matrix, deadlines, overdue at its boundary, the payload and the impact (unit); the way through the levels, who may act, withdrawing, an escalation beside an open reschedule, the preview and the outbox (endpoint); the journal, notices, Process Tracking row, who may open the request, closing on rejection, cancellation and finalization, two recipients racing, and the migration down and up (database). Counts: unit 1,837, integration 563, database 232, frontend 179. Release build, type check, lint and frontend build pass. Not checked in a browser: there is no page before D2.

### Module D2: the Escalate page (2026-12-24)

- **The page** (`detail/actions/escalate/`): Escalation Details, Escalation Workflow & Approval, SLA & Risk Impact, Escalation Recipients & Notification and Attachments (Optional), with Save as Draft and Submit Escalation in the footer. The rules are pure functions in `escalationForm.ts`; levels, people, deadlines and the impact come from the server's preview.
- **Level:** a level nobody else holds can't be chosen and says so. The form starts at the lowest level that reaches someone, which is Level 1 unless nobody holds it.
- **Submitting:** the form is checked, the server previews once more, and a confirmation names the level, the priority, the CCs and the deadline. A retry after no answer keeps its Idempotency-Key.
- **After submitting:** the same page is read by the author, the recipients and the CCs: who was notified or has acknowledged, the details, every update with its note, the workflow, and the impact while it is open. Withdraw Escalation is in the footer.
- **Recipients** get Acknowledge, Add Note, Resolve and Escalate Further beside the people and the deadline. The server's `allowedActions` decides which. Overdue shows in the banner, beside the deadline and in the Next Action.
- **The workflow** goes back from Review & Action to Escalation when it moves up a level, until the new recipient acknowledges. A withdrawn or closed escalation ends as stopped.
- **A finished escalation stays on the page** with its resolution, which is shown nowhere else in words. Escalate Again opens a new form, for whoever may escalate. After a withdrawal the form opens at once.
- **On the request:** the header badge "Escalated (L2)" on every page of the request, and a callout on the request page that opens the escalation.
- **From Reschedule:** where the impact check suggests escalating (from the second reschedule), a button opens this page.
- **Attachments** are the request's own documents, saved at once, as on the Reschedule page.
- **Also changed:** a discarded draft no longer hides the last finished change on an action page (all kinds). Withdrawing and acknowledging share one dialog, `ConfirmCommandDialog`.
- **Not built: the header bell.** Notices are saved for recipients and CCs, but the bell in `TopBar.tsx` is a placeholder with a fixed number, and `GET me/notifications` answers for one request at a time. Until it is built, a recipient learns of an escalation only by opening the request.
- **Tests:** the form's rules, the impact's and risks' texts, the people's states, the workflow at every status and the Next Action. Counts: frontend 190; the backend didn't change. Type check, lint and frontend build pass. In a browser, the form ran against the real API as an administrator. The rest was checked with made-up answers: a draft, submitting, a lost answer and its retry, an overdue escalation, a stale version, acknowledging, a note, escalating further, resolving, escalating again and withdrawing, at desktop and phone widths. With the user's approval, IMC-REQ-2026-001929 was then escalated for real to Level 2, and a second user with the HR Manager role acknowledged it, added a note and resolved it. The page, the badge, the timeline and Process Tracking agreed. That run showed dialogs opening in the top-left corner of the action pages, since fixed (`actions.css`). Not yet done for real: escalating further and a CC (nobody on dev is a Team Lead or an Operations Head), and reading the escalation in the Audit Trail; the endpoint and database tests cover them.

### Module E1: Cancel & Reopen, backend (2026-12-24)

- **Cancellation** (`CancellationChangeRequests.cs`): `POST .../change-requests` with kind `Cancellation` and payload `{ scope: "entire", effectiveDate, chargesAcknowledged }`. It needs `medical-requests.cancel`, in Approved, Clinic Scheduled and In Progress. The policy's levels and the clinic's acknowledgement come from the seed; the request and its slot stay as they are until the last step.
- **Dates:** the effective date is today up to the appointment, or only today once the appointment has passed. It is recorded only: the cancellation applies at the last step.
- **In Progress:** a note and `chargesAcknowledged` are required. If the crew member is checked in while a cancellation without them waits, the last step answers `cannot-apply`, and it is asked for again. `MedicalRequest` allows In Progress → Cancelled only for an approved cancellation.
- **Preview** (`POST .../cancel/preview`): the five impact lines, the dates, whether charges may apply, and each approval step with whether someone else can decide it. The cost line is always "not available": no amount exists, so none is hidden or shown.
- **Applying** shares Part 1's writes (`RequestCancellations.ApplyAsync`): status history, SLA outcome without a result, the unchanged outbox message and the open escalation closed. The estimate is left as it is.
- **Reasons:** `medical-reason-generic` ("Medical reason") joins the cancel reasons. It needs a note, in Part 1's dialog too. `GET change-reasons/cancellation` and `/reopen` serve both lists; the four reopen reasons are proposals, marked for review.
- **Reopen** (`ReopenChangeRequests.cs`): `POST medical-requests/{id}/reopen`, or the kind `Reopen` without a payload. It needs `medical-requests.reopen` and `medical-requests.create`, because the copy is the requester's own draft. The limit (`Reopen:WithinDays`, 30 calendar days) is checked when it is asked for, not at the approval. 409 `reopen-expired` or `already-reopened` otherwise. A request cancelled before cancellations were recorded has no date, so it can't be reopened.
- **The copy** keeps the target date, or gets the day of the approval when that date has passed. It belongs to the requester; the change history shows the approver as who added it.
- **Links:** the request detail has `reopenedFrom` and `reopenedAs`, each with `canOpen`. `allowedActions` has `reopen`. The page uses them since E2.
- **Left for E2, done there:** the `cancel` action and `POST .../cancel` switched to Pending Approval only, together with the page.
- **Permissions:** the reschedule permission went to the Medical Officer and the Crewing Officer (approved). The cancel and reopen permissions followed in E2.
- **Migration** `RequestReopen`: `MedicalRequests.ReopenedFromId`, unique, so a request has one copy. Down also removes the reopen reasons, which older code can't read. The reasons come from the start-up sync.
- **Tests:** the statuses, the impact in each, the dates, the note rules and the copy (unit); the preview, the refusals, the approval, a rejection at Level 2, a check-in while it waits, the closed-request guard, and reopening within and after the limit (endpoint); the released slot, SLA outcome, outbox, journal and escalation, the copy with its owner and links, and the migration down and up (database). Counts: unit 1,859, integration 575, database 239, frontend 190. Release build, type check, lint and frontend build pass. Not checked in a browser: there is no page before E2.

### Module E2: the Cancel page and Reopen (2026-12-24)

- **Cancel page** (`actions/cancel/`): from Approved on, Cancel Request opens `/medical-requests/{id}/cancel` with the details, the five impact lines, the approval steps and the request's files. A confirmation comes before submitting. In Pending Approval, Cancel stays Part 1's immediate dialog.
- **The approval can no longer be bypassed:** `POST .../cancel` answers only in Pending Approval, and 409 `wrong-status` after that. `MedicalRequest.CanCancel` holds the rule; later stages need an approved cancellation. The `cancel` action follows the same split.
- **Permissions:** `medical-requests.cancel` and `medical-requests.reopen` went to the Medical Officer and the Crewing Officer (approved).
- **Impact after submitting:** the change request view has an optional `impact`. While it waits, it is worked out now, so approvers see today's facts; once applied, from the status before and the finish date. It is left out after a rejection or withdrawal.
- **A cancelled request** keeps its Cancel page, linked from the Overview's Cancellation Details: the summary, Next Action "Request Cancellation Completed", and the footer with Back, Reopen Request (when allowed), Download Cancellation Summary (PDF) and Print. One cancelled at once has no change request, so it shows Part 1's record without impact or approval steps.
- **Reopen** is a dialog, on the request page and the Cancel page. Its approval shows on the Cancel page, and `pendingChange` is `Reopen` while it waits, so an approver is led there. Afterwards both requests link to each other.
- **PDF:** the button opens the print dialog (decision 17, `TODO(pdf)`).
- **For business review:** the 30 days to reopen and the four reopen reasons.
- **Left for F1, done there:** the header bell. Until then approvers learned of a cancellation only by opening the request.
- **Tests:** unit 1,861, integration 575, database 239, frontend 195. Release build, type check, lint and frontend build pass. In a browser, as a Medical Officer, against the real API: the form and its preview on an approved request, a request waiting for approval, and one cancelled earlier. Submitting, waiting, applied and reopened were checked with made-up answers; the real path is covered by the endpoint and database tests. No request was cancelled or reopened in the development database.

### Module F1: the header bell (2026-12-24)

- **The bell** (`features/notifications/`) replaces the placeholder with its fixed "12". It shows the unread count and a panel of notices, newest first, 20 at a time. Opening one marks it read and leads to what it is about: the action's page, the request once nothing is left there, or the Notes & Communication tab. "Mark all as read" marks what the panel's newest notice and older ones cover, so one that arrives meanwhile stays unread.
- **When it looks:** at once, every minute while the page is on screen, when the user comes back to it, and when the panel opens. There is no push.
- **Endpoints:** `GET me/notifications/inbox?before=` answers `{ unread, items, nextBefore }`; `POST me/notifications/inbox/read` takes `{ ids }` (at most 100) or `{ upTo }` and answers `{ unread }`. Both need `medical-requests.view`. The Communication tab's `GET me/notifications?requestId=` and its read command are unchanged; both share the same read state.
- **Why its own read command:** the tab's needs `medical-requests.view-communication`, which the approver roles (HR Manager, Team Lead and others) don't have.
- **What a notice holds:** its kind, the request's number, the change's kind and its status **now**, and who wrote a message. Never a reason, a thread's subject, a message or the crew member's name, so reading the bell isn't logged.
- **`awaitsYou`** uses the queue's rule: "needs your decision" shows only while the active step is the user's. After that the same notice says it no longer needs them.
- **Left out, of the list and the count:** notices about a request the user can no longer open (the request page's rule), about messages without the communication permission, and about Clinical threads without clinical access.
- **Marking read** is one bulk update of the user's own rows. It is personal state: not in the journal or the change history.
- **No migration.** The unread index existed since the communication module.
- **Not built:** email or push notices, or deleting notices. The Messages button next to the bell, a placeholder, was removed in the final verification.
- **Tests:** unit 1,861, integration 583, database 241, frontend 208. Release build, type check, lint and frontend build pass. In a browser: the real API's two notices for a Medical Officer; every kind of notice, older pages, opening, marking, a failing API and phone width with made-up answers.

## 15. Final verification (2026-12-24)

### One request through everything

`RequestActionsJourneyTests` takes **one request** through the whole feature on PostgreSQL, with a user per role. The other tests cover each step's own rules; this one shows they work together.

| Check | Covered by |
|---|---|
| A minor edit applies at once; a material one waits for the HR Manager, then writes a new estimate | Journey |
| A reschedule frees the old slot and takes the new one; a second request can't have the same last place | Journey, and `RequestRescheduleTests` with two approvals at the same moment |
| Escalate at Level 2, acknowledge, Level 3, resolve | Journey |
| An escalation goes overdue | `RequestEscalationEndpointTests` |
| Cancel: Level 1, Level 2, the clinic's acknowledgement; slot released, no SLA result, read-only | Journey |
| Reopen within the limit, and refused after it | Journey; `RequestCancellationTests` |
| `approvals/mine` and the bell show each step to its approver only | Journey |
| Journal, Process Tracking rows, versions and outcome notices | Journey: the exact list of each |
| Written text stays out of the journal and the outbox | Journey |
| Cost amounts hidden without ViewCost, clinical threads without clinical access | Endpoint tests of each part |
| Another company finds nothing | Journey |

### The walk in the browser

On the development database, 2026-12-24 and 25, with a real user per role: one scheduled request, already edited, rescheduled and escalated during its modules, was cancelled and reopened.

- **Cancel:** submitted by the requester, approved by the HR Manager and the Manning Manager, acknowledged by the Clinic Coordinator. The request closed, its SLA Not Applicable. Due times skipped the holiday and the weekend.
- **The bell:** each approver was told only when their step came up, and the notice led to the page; the requester got the outcomes.
- **Reopen:** approved by the HR Manager. The new draft has the details, services, package, coverage and remarks; the clinic, appointment and documents are empty.
- **Audit Trail:** every step with its person, role and time, and only the reason's name: no justification, note or acknowledgement text.

Booking the released slot again was not tried there; the database tests cover it.

It found four things, all fixed (no schema change):

| Found | Now |
|---|---|
| An approver's note and how the clinic confirmed were saved but shown nowhere, though the dialog says everyone sees the note | Under the step in Approval Progress (`ApprovalStepView.Note`, `Source`) |
| Several updates of one escalation read the same on the bell | Only the latest is listed and counted; reading it marks the older ones read |
| Process Tracking listed a Reopen Request after the last step | Under the step the request stopped at |
| A reopened draft's form didn't say where it came from | "Reopened from IMC-REQ-…" above the step (`MedicalRequestDraftView.ReopenedFromNumber`) |

### Open question: two document types

Previous Medical Record and Vaccination Record are "Standard" documents, so an approver without clinical access can open them. Recommended before go-live: class both as clinical. Submitters and verifiers would then need clinical access to work with them, so the medical officer should decide. Not changed.

### CI's checks, run locally

Backend and frontend, as in `ci.yml`: vulnerable packages, Release build, every suite, model changes against migrations, the idempotent script, generated API types, lint, tests, build. The container image is built by CI only (no Docker on the development machine).

### Schema

Five migrations: `RequestActionApprovals`, `EditChangeRequests`, `RescheduleChangeRequests`, `EscalationChangeRequests`, `RequestReopen`. Endpoints are in section 11, permissions in section 10.

### For business review

All of it is seeded per client, added when missing and never overwritten.

| What | Value now |
|---|---|
| Material edit | HR Manager, 16 working hours |
| Reschedule | HR Manager, 8 working hours |
| Cancellation after approval | HR Manager, Manning Manager, then the Clinic Coordinator's acknowledgement; 8 working hours each |
| Reopen | HR Manager, 16 working hours |
| Escalation levels | Team Lead 8 h; HR Manager 8 h (CC Team Lead); Operations Head 4 h (CC HR Manager) |
| Working day for due times | 08:00 to 17:00, client time |
| Reschedule notice and limit | 1 working day; 3 reschedules |
| Time to reopen | 30 days |
| Edit reasons | Deployment changed, Priority changed, Coverage correction, Data entry error, Other |
| Escalation reasons | Risk of SLA delay, Clinic unresponsive, Document issue, Other |
| Rejection reasons | Insufficient justification, Information missing, Conflicts with the schedule, Not allowed by policy, Other |
| Reopen reasons | Cancelled in error, Deployment reinstated, Crew member available again, Other |
| Cancel reasons | Part 1's list plus Medical reason, without details |

### Open TODOs

- Admin screens for approval policies and escalation levels.
- Files on a change request (`TODO(change-request-files)`).
- Cancelling single procedures, and clinic cancellation charges.
- A server-made Cancellation Summary (`TODO(pdf)`).
- The clinic portal and crew app; email and SMS sending.
- Moving the request's own approval onto the engine (decision 2).

### Results

Unit 1,862, integration 583, database 242, frontend 208: all pass, as do the checks above.

## 16. The approvals page for changes (2026-12-25)

**Status:** design approved 2026-12-25 with every recommendation. G1 (backend) and G2 (the page) built the same day; the browser check was done the same day.

Approvers reach a change request only through the bell. This page lists what waits for them.

### What is there

- `GET /api/approvals/mine?status=pending|decided` works and is tested, but no screen calls it.
- The **Approvals** menu item needs `medical-requests.approve`. The HR Manager, Manning Manager, Clinic Coordinator, Team Lead and Operations Head don't have it, so the people who decide changes have no Approvals page at all.
- **Escalations aren't in `approvals/mine`.** The Team Lead and the Operations Head receive only escalations; without them their page would always be empty.
- The answer has the reason's code but not its name, and `decided` has no crew name.
- The answer names crew members, but reading it isn't in the access log. The two request lists are.

### Decisions

- **P1. One Approvals menu item, two views.** "New requests" is today's page at its address; "Changes" is at `/medical-requests/approvals/changes`. Each view is offered only to those who may use it.
- **P2. Who sees it.** New requests: `medical-requests.approve`, as now. Changes: `medical-requests.view`, as the endpoint already asks. No role gets a new permission. Of the standard roles with `view`, only the Crewing Officer never has anything to decide; they see an empty page with an explanation. Someone without `approve` opens Changes directly.
- **P3. What Changes lists.** Approval steps and open escalations waiting for the user, in one list, the earliest due first and overdue ones marked. Never the user's own.
- **P4. Columns.** Request and crew member, what is asked (kind, level, "Approve", "Acknowledge" or "Resolve"), the reason's name, who submitted it and when, due. No written text, clinical details or amounts.
- **P5. No deciding from the list**, as on New requests (A5). A row opens the change's page, and Back to Approvals returns to Changes.
- **P6. Waiting and Decided.** Decided shows the user's last 50 decisions on approvals. An escalation's history stays on its own page.
- **P7. No filters, search or paging yet.** A person's list is short, and the endpoint returns all of it.
- **P8. Reading the list is written to the access log**, with the crew members as subjects, like the other lists.

### Changes to what exists

| Id | Change |
|---|---|
| X-11 | The Approvals menu item also shows for `medical-requests.view` |
| X-12 | `approvals/mine` also returns open escalations assigned to the user; items gain the reason's name, and decided ones the crew name |
| X-13 | Reading `approvals/mine` is written to the access log |

No migration, new permission or dependency.

### Modules

- **G1, backend:** X-12 and X-13, with unit, endpoint and database tests.
- **G2, frontend:** the two views, the menu and the address, the way back, tests, and a browser check.

### Built: G1, the backend (2026-12-25)

- **One list, sorted by the server** (P3). `pending` holds approval steps and escalations together. An escalation has no approval, so its `instanceId` and `instanceVersion` are null.
- **`ask` replaces `stepKind`:** `Approve`, `Acknowledge` or `Resolve`. An open escalation asks to be acknowledged, an acknowledged one to be resolved. No screen used `stepKind`.
- **Who sees an escalation:** whoever has it now. Not its requester, its CCs, or a level it has moved on from. Acting on one also needs `medical-requests.resolve-escalation`, so without it none is listed.
- **`reasonName`** is found even for a deactivated reason; a reason that is gone shows its code. The written text is never sent.
- **`decided`** items gain `crewName`.
- **The access log** (X-13): `medical-requests.listed`, with the crew members as subjects and a detail such as "changes, pending: 3 items". If it can't be written, the list isn't returned, as with the other lists.
- **Tests:** 1,862 unit, 585 integration, 242 database and 208 frontend pass. No model changes, so no migration.

### Built: G2, the page (2026-12-25)

- **Changes** at `/medical-requests/approvals/changes`: `ApprovalChangesPage`, with "Waiting for you" (counted) and "Your decisions" (`?show=decided`).
- **The two views** are tabs on both pages, shown only to those who can approve new requests. Others get Changes from the menu item, and from the queue's own address too.
- **The way back:** rows open with `?from=changes`. The breadcrumb and Back to Approvals lead to Changes as it was left.
- **Where a row leads:** a waiting change to its action page. A decided cancellation or reopening to its page; a decided edit or reschedule to the request, since its page is an empty form again.
- **X-11:** the menu item needs `medical-requests.view`. The request details page and the queue's rows are unchanged.
- **Tests:** 213 frontend tests pass, with the typecheck, lint and build.
- **Crew names** are written "Family, Given", as in the other request lists. G1 had them the other way round.
- **Seen in the browser** as an HR Manager, who has no approve permission: the menu item, the queue's address showing Changes, the empty waiting list, two past decisions, opening a decided cancellation and returning by the breadcrumb, and the phone layout.
- **Seen as a Medical Officer** (who can approve new requests): both views side by side, and their own escalation left out of their list.
- **Seen with a real item:** with the user's approval, IMC-REQ-2026-001934 was escalated to Level 2. The HR Manager's list counted and showed it, it opened on the escalation's page, and the breadcrumb led back.
- **Not seen in the browser:** an approval step in the waiting list, and an overdue item. The endpoint and database tests cover the data; both use the same columns.
- **Found:** the requester of an escalation who also held the level's role was listed as a recipient and could acknowledge or resolve it.

### X-14: nobody acts on their own escalation (approved 2026-12-25)

- `EscalationAssignment.IsRecipient` now takes the requester and never fits them. The commands, the page's buttons and the Changes list all use it; the commands answer the existing 403 `not-recipient`.
- The recipients' names leave the requester out. The CCs are as before, since they only read.
- No migration, new permission or frontend change. An open escalation follows the new rule at once.
- **Seen in the browser** with the test escalation of IMC-REQ-2026-001934: its author, who also holds the HR Manager role, was offered only Withdraw and wasn't listed as a recipient. It was then withdrawn.

# Part 3: Approvals queue and Request Clarification (2026-12-28)

**Status:** Module 0 approved on 2026-12-28 with every recommendation in section 21 (the grants are asked again before they are made). Part A is built: A1, the rules (section 22), and A2, queries, endpoints and audit (section 23). The grants of Part A were approved and added on 2026-12-28. Part B, the queue's screen, is built (section 24). Parts C and D, Request Clarification, follow.

**The specification received ends inside Module B1.** Module 0, Part A and the start of B1 are complete. The rest of B1 and Parts C and D (their modules and "Done" lists) are missing. The feature spec and decisions 1 to 11 cover those parts well enough to decide the contract now.

## 17. Audit of the repository (2026-12-28)

### Prerequisites

| Needed | State |
|---|---|
| Approval engine, change requests, `approvals/mine`, `ApprovalProgress` | In `main` |
| Tracking hub: scopes, assignee, tiles, table, preview panel, dashboard rules | In `main` |
| Document verification and required documents | In `main` |
| Communication threads, in-app notifications, outbox | In `main` |
| SLA calculator, process definition, `CrewMedicalClearances` | In `main` |
| Outbox dispatcher | Merged into `main` on 2026-12-28, before Module A1 (question 7) |

Nothing in the list is missing. The dispatcher was merged first because it adds a migration and a rule that every outbox event type must be listed.

### Where the specification and the code differ

| # | The specification assumes | The code | Consequence |
|---|---|---|---|
| F1 | A new request's approval is a step of the approval engine | It is not. Decision 2 kept it on `POST /api/medical-requests/{id}/approve` and `/reject`. The engine runs Edit, Reschedule, Cancellation and Reopen. A new request has no instance or step id | Decision A |
| F2 | The approver is found by the step's role | New requests: anyone with `medical-requests.approve`, never the submitter. Changes: the step's role | Both rules stay |
| F3 | The approval step has a due time | New requests have none stored. The process snapshot gives the Approval step a target (1 working day by default), which With Issues already uses for "approval overdue" | Decision 7 uses that target |
| F4 | The request's overall SLA runs during a clarification | **It hasn't started.** The clock starts at approval | Decision 7 |
| F5 | Priorities Urgent, High, Normal, Low | Standard, Urgent, Critical | Decision 2 |
| F6 | A free page address | `/medical-requests/approvals` is a page in use (New requests), with Changes beside it | X-15 |
| F7 | Approve only needs a decision | Approving is refused until every needed document is verified (`documents-not-verified`) | It is a checklist item, and "Suggested: Approve" can never contradict it |
| F8 | Crew have an employment status | Only active or not. `AvailableForDeployment` means "medically ready and free", which a crew member waiting for a medical often isn't | Decision 3 doesn't use it |
| F9 | Crew have a clearance history | Clearances exist only for requests finalized in this system | "No earlier record" is a normal answer |
| F10 | A Deployment Officer | No such role or field | Decision 8 |
| F11 | The requester can revise anything | While Pending Approval the creator can edit priority, unit, vessel, remarks and coverage, and documents can be uploaded or replaced by those with the permission. **Clinic, appointment, services and purpose can't be changed** | Open question 4 |
| F12 | A rejection has a reason list | New requests take a written reason. Changes use a list | Kept as they are |
| F13 | — | Time left has two measures: requests count working days of 24 hours, change steps count office hours (08:00 to 17:00) | Each keeps its own. The queue shows a due time and time left for both |

## 18. Changes to existing behaviour (each needs approval)

| Id | Change | Why |
|---|---|---|
| X-15 | `/medical-requests/approvals` shows the new queue to those with the new `view-approvals-queue`. **Everyone else keeps today's pages there.** `/approvals/changes` stays as it is | The new screen has this address. Without the fallback, five roles would lose their Approvals page until grants are approved |
| X-16 | Approve and reject answer 409 `clarification-open` while a clarification waits for its answer. Requests without one behave as now | A paused approval must not be decided behind the requester's back. The approver can withdraw the question first |
| X-17 | The 409 for a request that is already decided also carries who decided it and when | "Already decided by {name}" |
| X-18 | The time a clarification was open doesn't count towards the approval's target. This moves "approval overdue" in With Issues | Decision 7 |
| X-19 | Threads get a kind, `General` (all of today's) or `Clarification` | Decision 8 |
| X-20 | Someone a clarification is sent to can open that request, **read only** | Decision 8. Otherwise a clinic coordinator could almost never be asked |

## 19. Decisions to approve

### A. Keep new requests off the approval engine

**The queue joins two sources and copies neither:** requests waiting for approval, and active change steps. Each keeps its own endpoint, rules and audit.
- Moving new requests onto the engine would need a policy per company, instances for every waiting request, and approvers by role instead of by permission. Decision 2 set that aside until there is a policy screen, which is out of scope here.
- An item is identified by `itemKey`: `request-{id}` or `instance-{id}`. The browser treats it as opaque.
- The contract therefore uses the request id where the specification has `{instanceId}/steps/{stepId}`.

### 1. Who sees what

- **Pending Approval / For My Approval:** what the user can decide now: new requests (`medical-requests.approve`, not their own) and change steps that `approvals/mine` gives them. Escalations waiting for them are under Escalated.
- **Approved, Rejected, Escalated, All:** the hub's **Accessible** scope, through `RequestScopeFilter`: own, team, assigned, named, or everything with view-all or approve. A row can always be opened by whoever sees it, and nothing outside the scope is listed or counted.
- **Approved** and **Rejected** go by the decision on the new request, whatever happened later. **Escalated** means an escalation is open. **All** is every submitted request in the scope.
- The date range filters on submission in Pending, Escalated and All, and on the decision in Approved and Rejected.
- **Department** is the requesting unit.

### 2. Priority

**Keep the one existing list: Critical, Urgent, Standard.** No migration and no mapping; the mockup's High, Normal and Low aren't added. Two names for one value would confuse, and nobody has defined what High means. The Urgent Requests tile counts Urgent and Critical.

**Order:** Critical, Urgent, Standard; then the earliest due; then the id.

### 3. Approval Summary and suggestion

For new requests only. A change step shows its own page's impact instead.

| Item | Source | Pass | Warning | Fail |
|---|---|---|---|---|
| Request information | The request | Purpose, unit, services and vessel are set | Any is missing | — |
| Clinic | Clinic record | Active, accredited, offers every service | None chosen (older requests) | Inactive, not accredited, or a service isn't offered |
| Crew | Crew record and deployment | Active, and the deployment (if any) is planned or on board | The deployment ended or was cancelled | Inactive |
| Other open requests | Requests for the same crew member and purpose (medical-request-draft.md, 14.24) | None is open | One is open; shows its number and the requester's reason | — |
| Medical due | Latest clearance for the same purpose | It ends within 60 days or before joining, has ended, or none is recorded | It is valid for longer: the medical may not be due. For Periodic: none is recorded | — |
| Coverage | The request | Set, e.g. "Company Covered (100%)" | Not set, or differs from the company's policy | — |
| Appointment | Slot rules | In the future, offered, within capacity (its own booking counted) | The slot is no longer offered or is overbooked | The time has passed |
| Documents | Verification rules | Every needed one is verified | Any waits for review | Any is missing or rejected |

- **Medical due** applies to PEME, Fit-to-Work and Periodic; elsewhere it is "not applicable". It shows dates only, and **needs view-clearance**: a date until which someone is cleared is an outcome. Without the permission the item is left out and doesn't affect the suggestion.
- Percentages of coverage are shown; amounts never are.

| Result | Suggested | Risk |
|---|---|---|
| Everything passes | Approve | Low |
| Any warning, no failure | Review | Medium |
| Any failure | Review | High |
| Crew inactive, or the clinic can't be used | Reject | High |

It is labelled "Suggested", lists its reasons, and **never decides, preselects or preconfirms anything**. All thresholds are marked for business review.

### 4. Bulk actions

- **New requests only**, at most **25**. Change steps are decided on their own page, where their effect is shown.
- **Approve:** the server works out the checklist again for each item and skips any that doesn't pass in full. **Reject:** one written reason, applied to each.
- **Each item is its own decision** through the existing decision service: own transaction, version check, history, outbox message and audit entry. One failure doesn't undo the others.
- **Results per item:** decided; skipped (`checklist-not-passed`, `not-approver`, `own-request`, `clarification-open`); or failed (`already-decided` with the name, `stale-version`, `not-found`).
- **One more audit entry** for the action, with the counts and no reason text.
- **Retry:** each item's key is derived from the action's `Idempotency-Key` and the request, so a repeat decides nothing twice.
- Clarify and escalate are one at a time.
- **First decision wins:** the existing row lock already guarantees it.

### 5. Clarification

- **For new requests only.** Edit, Reschedule, Cancellation and Reopen are not affected: their approvers can reject with a reason and the requester can submit again. The tables leave room to add them later.
- **The request stays Pending Approval.** "Clarification Requested" and "Revised" are sub-statuses worked out from its latest clarification.

```
Draft ──send──▶ Open ──respond──▶ Answered ──decision or a new round──▶ Closed
  │              ├──withdraw (approver)──▶ Withdrawn
  └─discard      └──request cancelled──▶ Closed
```

- **One open clarification per request**, enforced by a partial unique index. One draft per approver and request.
- **Who asks:** anyone who could approve the request now.
- **Who answers:** the requester or any recipient, with the new permission. **The first submitted response answers it;** others can still write in the thread. Only the creator can revise the request, as today.
- **Response deadline:** 1 working day (9 office hours), from configuration. Overdue is worked out on read; nothing happens by itself.
- **Three rounds.** After the third the server refuses another (`clarification-limit`), and the screen suggests escalating.
- After an answer the request returns to **every** eligible approver, not only the one who asked.
- Cancelling and editing stay possible while a clarification is open. Cancelling closes it.
- **What changed:** the fields edited between sending and answering, from the stored before-values, and the documents added or replaced. Clinical documents follow their usual visibility.

### 6. Tabs on the clarification screen

| Tab | Contents |
|---|---|
| For My Approval | As Pending Approval in the queue |
| Request Clarification | Open ones and my drafts that I asked for or that were sent to me |
| Pending Response | **Every** open one in my scope, overdue first with a badge |
| Revised Requests | Answered, waiting for a decision |
| Approved, Rejected | As in the queue |

The specification defines Pending Response as "deadline not passed" and also puts overdue ones there. The second is used, so none disappears when it is late.

### 7. SLA effect

- **The approval's due time pauses** from sending to the answer or withdrawal, and moves by the working time in between.
- **The request's overall SLA is not affected, because it starts at approval.** The dialog says so: "The request's SLA starts when it is approved. The target completion date ({date}, {n} working days) does not move."
- SLA & Performance and Process Tracking show "Clarification requested" and "answered" as sub-events with the paused time. **Stored SLA results aren't recalculated.**

### 8. The conversation

- One **thread per round**: audience Approver, kind Clarification, sensitivity Standard, linked to the clarification. Messages, files, read marks and the clinical-words notice are the existing ones.
- The first message has the 500-character limit; replies have the usual one.
- **Send To:**
  - **Requester:** the submitter, checked.
  - **Deployment Officer:** a person with the **Crewing Officer** role, the closest existing one. The responsible person is preselected when they have it.
  - **Clinic Coordinator:** a person with that role.
  - **Others:** active users who can open the request and read its communication.
- **X-20:** being sent a clarification lets the person open that request to read it, as being named on an approval does. It gives no actions and no clinical details, costs or outcomes. Every opening is logged.
- **Notifications:** in the app, in the same transaction: `ClarificationRequested`, `ClarificationAnswered`, `ClarificationWithdrawn`. The outbox events carry ids only and are listed in the dispatcher as already told.
- **Update to the crew member:** the existing flow and permission. It stays queued, since crew can't be reached yet.

### 9. Templates

A reason list with one template each, filled in by the server: incomplete information, coverage unclear, clinic preference, deployment date unclear, missing or invalid document, other.
- Placeholders: coverage type, clinic name, joining date, target completion, names of missing documents, request number.
- Nothing clinical, no amounts, no crew name. "Incomplete or unclear medical information" asks the person to update the request and **not** to write medical details in the message.
- A template replaces an empty message; otherwise the user is asked first.

### 10. Dashboard figures

All days are on the company's calendar. Counts are kept for one minute per user, as in the hub.

| Figure | Definition | Compared with |
|---|---|---|
| Pending Approval | What the user can decide now | The start of today, new requests only |
| Approved Today | New requests approved today, in scope | The previous working day |
| Escalated | Open escalations in scope | The start of today |
| Avg. Approval Time | Submission to approval in working days, without paused time, for approvals of the last 7 days; with the number counted | The 7 days before |
| Urgent Requests | Pending Approval with Urgent or Critical | None: old priorities aren't kept for this |
| Team SLA Status | On Track ÷ open requests whose clock runs. Scope: my team; without one, everything with view-all; otherwise the tile is left out | None: it would have to be recalculated for the past |
| Open Clarifications | Open now, in scope | — |
| Avg. Response Time | Office hours from sending to the answer, last 30 days | — |
| Response SLA Compliance | Answered in time ÷ those whose deadline passed or that were answered, last 30 days | — |

A figure without data shows "—", never 0. A comparison that can't be made is left out, not estimated.

### 11. Permissions

| Code | Allows | Grants (the first two approved 2026-12-28; the third is asked in Part C) |
|---|---|---|
| `medical-requests.view-approvals-queue` | The new queue | Medical Officer, HR Manager, Manning Manager, Team Lead, Operations Head, Clinic Coordinator |
| `medical-requests.bulk-approve` | Bulk approve and reject; also needs `approve` | Medical Officer |
| `medical-requests.respond-clarification` | Answering, as the requester or a recipient | Medical Officer, Crewing Officer, HR Manager, Clinic Coordinator |

The Administrator role holds every permission automatically. Deciding and asking reuse the existing rules.

## 20. Contract

All answers are limited to the session's company. Another company's or an out-of-scope request is `404`. Lists are written to the access log with the crew shown, never the search text. Commands take an `Idempotency-Key`.

| Endpoint | Notes |
|---|---|
| `GET /api/approvals/queue?tab=pending\|approved\|rejected\|escalated\|all&q=&department=&serviceType=&priority=&clinicId=&from=&to=&sort=priority\|due\|submitted&page=&pageSize=` | `{ items, counts, total, page }` |
| `GET /api/approvals/dashboard?from=&to=` | Decision 10. A figure's own window (today, 7 days) isn't changed by the range |
| `GET /api/medical-requests/{id}/approval/summary` | Checklist, suggestion, risk, reasons. Needs to be able to approve it |
| `GET /api/medical-requests/{id}/approval` | The preview's Approval Flow and Approval Info: due, approvers' role, past decisions, clarifications |
| `POST /api/approvals/bulk` | `{ action: "approve"\|"reject", items: [{ requestId, version }], reason? }` → `{ results: [{ requestId, outcome, code?, decidedBy? }], counts }`; always 200 when the action itself is valid |
| `GET /api/approvals/clarifications?tab=clarification\|pending-response\|revised&…filters` | |
| `GET /api/approvals/clarifications/dashboard` | |
| `GET /api/medical-requests/{id}/clarifications` | The request's rounds, with what changed for answered ones |
| `GET /api/medical-requests/{id}/clarifications/options` | Reasons, people for Send To, deadline, target completion, rounds left, crew update allowed |
| `GET /api/medical-requests/{id}/clarifications/template?reason=` | `{ text }` |
| `PUT /api/medical-requests/{id}/clarifications/draft` | Saves the caller's draft; `DELETE` discards it |
| `POST /api/medical-requests/{id}/clarifications` | `{ version, reasonCode, message, recipientUserIds, attachmentIds, crewUpdate }` → 201 |
| `POST /api/medical-requests/{id}/clarifications/{clarificationId}/respond` | `{ version, message?, attachmentIds }`. It needs a message or a revision made since it was sent |
| `POST /api/medical-requests/{id}/clarifications/{clarificationId}/withdraw` | `{ version }` |

**A queue item:** `itemKey`, `kind` (`NewRequest`, `Edit`, `Reschedule`, `Cancellation`, `Reopen`), request id, number and version, crew name and code, purpose, clinic, appointment date, target date, priority, `approvalStatus` (`Pending`, `ClarificationRequested`, `Revised`, `Approved`, `Rejected`), `escalated`, `dueAt`, `overdue`, `timeLeft`, `progressPercent`, `allowedActions`. No outcome, cost or written text.

**Codes:** `clarification-open`, `clarification-limit`, `clarification-not-open`, `already-decided`, `own-request`, `not-pending-approval`, `stale-version`, `no-recipients`, `recipient-not-allowed`, `too-many-items`.

**Tables (one migration in Part C, with a reviewed idempotent script):** `RequestClarifications`, `RequestClarificationRecipients`, `CommunicationThreads.Kind`, and a `Clarification` set in the existing reason lists. Part A needs indexes only, chosen from measured query plans.

**Audit events:** `clarification.requested`, `.answered`, `.withdrawn`, `.closed`, and `approvals.bulk-decided`. None holds message or reason text.

## 21. Open questions (with my recommendation)

| # | Question | Recommendation | Why |
|---|---|---|---|
| 1 | Keep new requests off the approval engine (decision A)? | **Yes** | The queue looks the same to users, and approve and reject don't change |
| 2 | Keep Critical, Urgent, Standard? | **Yes** | One list everywhere, no migration, no undefined "High" |
| 3 | Approve X-15 to X-20? | **Yes, all** | Each is needed by the specification, and none changes a request without a clarification |
| 4 | "Clinic preference needed" can't be answered by revising: the clinic is locked until approval. Unlock it? | **No, not now** | The requester answers in the thread, and the clinic is moved with Reschedule after approval. Unlocking it would reopen slot booking before approval |
| 5 | Is a Crewing Officer the "Deployment Officer"? | **Yes** | The closest existing role; a new one would need its own grants |
| 6 | Approve the grants in decision 11? | **Yes, at the end of Part A for the first two, and in Part C for the third** | The tests come first, and today's pages stay until then |
| 7 | Merge the outbox dispatcher into `main` before Part A? | **Yes** | The development database already has its migration |
| 8 | Remove the Changes page once the queue lists changes? | **Not yet** | It also holds "Your decisions", which the queue doesn't. Decide after Part B |

## 22. Built: Module A1, the rules (2026-12-28)

Domain and Application code only: no endpoint, table, permission or grant. Nothing in the app calls it yet, so nothing a user sees has changed.

| File in `Application/Approvals` | What it holds |
|---|---|
| `ApprovalTiming.cs` | Time left, overdue and the share used, with paused time (decision 7) |
| `ApprovalWorklist.cs` | The tabs, filters and sorts; new requests and change steps in one list; a row's status and allowed actions; the store's interface and the service |
| `ApprovalSummary.cs` | The seven checks, the suggested decision and the risk (decision 3) |
| `BulkDecisions.cs` | Bulk approve and reject over `IRequestDecisions` (decision 4) |
| `ApprovalsDashboard.cs` | The figures of decision 10, except the three about clarifications (Part C) |

**Changes to existing code**, none of which changes a result: `WorkingHours.Between` is added beside `Add`; an item of `ApprovalQueue` also carries its step's allowance, which `approvals/mine` doesn't send; four parsing helpers of the tracking list can be used by the queue.

### Decided while building

- **"Overdue" is the same word everywhere.** A new request is overdue in the queue exactly when With Issues says "approval overdue"; a test holds the two together.
- **Time is sent as working minutes with the length of a working day** (1,440 for a new request, 540 for a change step), so the browser can write "4h left" or "2 days left" without knowing the calendar.
- **A clarification asked after the due time doesn't undo the delay.** The request stays overdue, by the time counted before and after the pause.
- **A paused request sorts after the others of its priority**: it waits for someone else.
- **The Pending tile and the Pending tab use one calculation**, so they can't disagree. The other tabs' counts come from the store.
- **Approved and Rejected sort by the newest decision**, All by the newest submission. Older requests without a recorded decision show the status their stage tells.
- **The summary is only for someone who could decide the request now**; anyone else gets a refusal rather than a suggestion they can't use.
- **Rejecting is suggested only for what no change can mend**: an inactive crew member, or a clinic that is inactive, not accredited or doesn't offer the services.
- **A bad bulk action decides nothing** (no reason, more than 25, a repeated request). After that each item stands alone.
- **A bulk item cancelled meanwhile** answers `request-closed`, not `already-decided`: nobody decided it.
- **The version is compared before the checklist is used**, so an approval never rests on the checklist of another version.

### Checks

- Release build without errors. 2,127 unit, 735 API and 280 database tests pass, 85 of the unit tests new: `ApprovalTimingTests`, `ApprovalWorklistTests`, `ApprovalSummaryTests`, `BulkDecisionTests` and `ApprovalsDashboardTests`. No existing test was changed.
- The bulk tests run over the real decision service, so its own rules (own request, version, documents, first decision) are what they test.
- Not covered until A2: the queries, two approvers at the same moment on a real database, and audit entries.

### Open question

| Question | Recommendation | Why |
|---|---|---|
| A request without a vessel gets a warning, so it can never be approved in bulk. Is that wanted? | **Yes, keep it** | It is what was approved, it can still be approved singly, and loosening it later is one line. A2 counts how many requests it affects |

## 23. Built: Module A2, queries, endpoints and audit (2026-12-28)

The queue's API, for the screen of Part B. Nothing a user sees has changed yet. This completes Part A.

| What | Where |
|---|---|
| Queries of the tabs, counts, rows, filter choices, summary and tiles | `Infrastructure/Approvals/ApprovalWorklistStores.cs` |
| Endpoints | `Api/Controllers/ApprovalsQueueController.cs` |
| Permissions `medical-requests.view-approvals-queue` and `medical-requests.bulk-approve` | `Permissions.cs`; seven grants in `SystemRoles.cs` (decision 11), approved 2026-12-28 after the tests passed |
| Audit event `approvals.bulk-decided` | `IAccessLog.cs`, with its text on the Audit page |
| Migration `20261228023841_ApprovalsQueue`: one index | Script `docs/operations/sql/approvals-queue.sql` |

| Endpoint | Needs, besides `medical-requests.view` | Access log |
|---|---|---|
| `GET approvals/queue` | view-approvals-queue | The crew members shown, before anything is sent; never the search text |
| `GET approvals/queue/filters` | view-approvals-queue | Nothing: it names nobody |
| `GET approvals/dashboard` | view-approvals-queue | Nothing |
| `GET medical-requests/{id}/approval/summary` | approve | A view, once per 30 minutes; a refused own request as `access.denied` |
| `GET medical-requests/{id}/approval` | none: anyone who can open the request | A view, once per 30 minutes |
| `POST approvals/bulk` | approve and bulk-approve | Each decision by itself, each refusal, and one entry with the counts |

**Changed in existing code:** a refused approve or reject on an already decided request also carries `decidedBy` and `decidedAt` (X-17). The code and status are the same. The hub's text search moved into a method the queue shares.

### Decided while building

- **The scope is the hub's own** (`RequestScopeReads`), so the queue can't show a request that Team Requests would refuse.
- **`approvals/queue/filters` is added to the contract**: the choices come from the requests the user can open.
- **`GET {id}/approval` holds the Approval Info only.** The steps of a change already come from `approvals/{instanceId}`, and clarifications follow in Part C.
- **The dashboard takes no `from` and `to`**: each figure has its own window (decision 10).
- **Only the tiles are cached**, for a minute per user. The list and its counts are always fresh, so Part B should take the Pending tile's number from the queue's counts.
- **A date range leaves out requests without a recorded decision** in Approved and Rejected: they have no date to compare.
- **An item that breaks unexpectedly fails alone** (`unexpected`), and the items before it are still reported. A bulk action runs to its end even when the browser goes away.
- **The first decision is read under the same row lock** as the decision it refuses.

### Index, chosen by measurement

60,000 requests, 56,000 of them approved, everything in the user's scope; median in milliseconds:

| Query | No index | By date | **By request** (added) | No index again |
|---|---|---|---|---|
| Pending, with counts | 312 | 119 | **108** | 219 |
| Approved | 722 | 311 | **285** | 781 |
| Rejected | 596 | 222 | **192** | 710 |
| Escalated | 247 | 148 | **138** | 250 |
| All | 244 | 144 | **135** | 337 |
| Approved, one week | 373 | 261 | **120** | 274 |
| All, searching a number | 1,160 | 1,058 | **959** | 1,319 |
| Tiles, not cached | 161 | 104 | **106** | 158 |

The plans also showed two slow queries, both rewritten before this measurement: the rows of a page read every decision of the company, and the Approved tab looked up its order one request at a time. Searching stays the slowest: like the hub, it looks inside names and numbers, which no plain index helps.

### Checks

- Release build without errors. 2,129 unit, 758 API, 294 database and 301 frontend tests pass; 39 are new. Without a database the new database tests are skipped, as in a run without PostgreSQL.
- On a real database: every tab and filter for five kinds of viewer, with counts; another company sees nothing; a mixed bulk approval; four approvers at the same moment make one decision; the summary for a passing, a warning and a failing request.
- The endpoint tests of approve and reject pass unchanged. Three test files of A1 follow its new constructors and interface members, and the bulk tests gained one.
- Not checked: the screens (Part B), and the development database, which needs the migration.

### Open question: requests without a vessel

Section 22 asked to keep the rule that a request without a vessel can't be approved in bulk. The count: in the demo data, **all 316 requests pending approval have neither a vessel nor a clinic**, so bulk approval would skip every one. That is generated data; the development database wasn't read.

| Question | Recommendation | Why |
|---|---|---|
| Keep the rule? | **Yes, until real requests are counted** | The demo data was made without vessels, so it says nothing about real use. If crewing often requests before a vessel is known, a missing vessel alone should stop blocking bulk approval |

## 24. Built: Module B1, the Approvals queue screen (2026-12-28)

`/medical-requests/approvals` now opens the queue for holders of `medical-requests.view-approvals-queue` (X-15). Everyone else keeps the earlier pages. This completes Part B.

| What | Where, under `frontend/src/features/medical-requests/` |
|---|---|
| Page, tiles, tabs, filters, table, preview, summary, insight, action bar | `approvals/queue/` |
| Approve, reject and results dialogs for several requests | `ApproveDialog`, `RejectDialog`, `BulkResultDialog` |
| Services and mocks | `approvals/services/` |
| Texts | `i18n/approvalsQueue.en.ts`, as `medicalRequests.approvals.queue.*` |

**Changed in existing code**

| Change | Why |
|---|---|
| `GET approvals/dashboard` takes `fresh=true` | The tiles are kept for a minute, so they would be wrong right after the user's own decision |
| The approve and reject dialog says "Already decided by {name}" (X-17), also on the request's page | The API sends the name since A2 |
| `ProgressBarCell` can show a text instead of the percentage, and a passed limit | "4h left", "Overdue by 2h" |
| `StatusChecklist` has a warning state | The checklist's Warning |
| The Documents tab's table and the hub's row selection are now shared components | The queue uses the same ones; their pages behave as before |

### Decided while building

- **The selected rows come before the previewed request.** The bar under the table acts on the selection; the preview has its own buttons for its request.
- **One request uses the existing decision dialog**, which can approve despite a warning. Two or more go through the bulk endpoint, which skips a request whose checklist doesn't pass in full.
- **A change step shows Review Change** and opens its own page, as its effect must be read first (decision 4).
- **Dates start at Any time**, so an old request that still waits is never hidden.
- **The order is a drop-down**, because the server's orders have one direction each.
- **Documents are read when their tab is opened**, and their count appears then: listing clinical documents is logged.
- **The summary and the insight load only for someone who can decide the request now**, as the endpoint requires.
- **Team SLA Status can't be clicked**: the queue has no filter for it.
- **The tabs' counts follow the filters**, so the Pending tile uses its tab's count only when no filter is set.
- **With only a preview open, the bar under the table is hidden**: the preview has the buttons for its request.
- **A change opens on Approval Info**, where its steps are. The Approval Flow is the request's own.

### Checks

- 2,129 unit, 758 API, 294 database and 321 frontend tests pass; 20 frontend tests are new, and one database test also covers `fresh`. Type check, lint and build pass.
- In the browser with made-up data, on a wide screen and at phone width: tiles, tabs, the table, the preview's three tabs for a new request and a change, approving three requests with two skipped, rejecting one, the required reason for rejecting several, and "Already decided by".
- With the development database, as Test HR Manager and Test Medical Officer, without deciding anything: the tiles agree with the tabs (332 waiting for the Medical Officer, none for the HR Manager), every tile opens its list, filters, orders, search and pages work, the summary and insight match the request, documents load on demand, and the selection stops at 25. One bug was found and fixed: the Approval Flow left out the steps that hadn't started.
- Not checked: a real decision from this screen.

### Open questions

| Question | Recommendation | Why |
|---|---|---|
| Where does the user see their earlier decisions on changes? | **Keep the Changes view beside the queue** | The queue's tabs cover new requests and waiting change steps; only Changes lists past change decisions |
| Should the HR Manager approve new requests? | **Decide with the business before Part C** | Today only the Medical Officer and the Administrator can, so an HR Manager's Pending tab holds change steps only. It would be a new grant |
| Should the earlier Approvals page go? | **Keep it until real users have used the queue** | Someone with approve but not view-approvals-queue still needs it |

## 25. Built: Module C1, the clarification rules (2026-12-28)

The Domain and Application parts of decisions 5 to 10. There are no tables, endpoints, grants or screens yet, so nobody can use it, and what users see today is the same.

| File, under `backend/src/` | What it holds |
|---|---|
| `Domain/Approvals/RequestClarification.cs` | The record, its recipients and its states |
| `Application/Approvals/Clarifications.cs` | Limits, who may ask and be asked, reasons and texts, paused time, sub-events, what changed, outbox events |
| `Application/Approvals/ClarificationCommands.cs` | Save and discard a draft, send, respond, withdraw |
| `Application/Approvals/ClarificationQueries.cs` | The three tabs, the figures, a request's rounds, the dialog's choices and the suggested text |

**Changed in existing code (approved in section 18).** Each has no effect until Module C2 supplies clarifications.

| Change | Item |
|---|---|
| Approve and reject answer 409 `clarification-open` while one waits; bulk skips the request | X-16 |
| "Approval overdue" in With Issues leaves the paused time out | X-18 |
| A recipient can open the request, read only | X-20 |
| Process Tracking gets a sub-event for asked, answered and withdrawn; the Approval row of SLA & Performance gets `pausedDays` | Decision 7 |
| Four audit events, three notification kinds and three outbox events | Decision 8 |

### Decided while building

- **A withdrawn question uses no round.** It got no answer.
- **Anyone who could decide the request may withdraw its question**, so it never waits for an approver who is away.
- **`clarification-open` comes before the version check.** It is the more useful answer to an approver with an old page.
- **Whoever asks must read communication as well as approve**: the question is a conversation.
- **At least one chosen person must be able to answer.** Others may be included to know about it.
- **The requester can answer without being chosen**, and then joins the conversation.
- **An answer may be a message, a revision, or both.** A revision is an edit of the details or a new document since the question was sent. New requests don't use the approval engine, so there is no change request to link: the round shows the difference instead.
- **What changed shows the first value before and the last one after.** A value put back is no change. Clinical documents are left out for people without clinical access.
- **Suggested texts name only missing or rejected Standard documents.** The name of a clinical one can say what is examined.
- **The crew update is a fixed text** that says nothing of the question.
- **A clarification overdue without an answer counts as late in Response SLA Compliance**, also when it is withdrawn after its due time. One withdrawn earlier doesn't count.

### Checks

- 2,246 unit tests pass, 117 of them new: every state with every step, who may ask, answer and withdraw, the three rounds and the escalation suggestion, the pause and the resuming, the texts against the clinical words, the tabs and the figures.
- The 761 API, 294 database and 322 frontend tests pass, with none of them changed for this module. Release build, type check, lint and frontend build pass.
- Not checked: anything against a real database. The stores come with Module C2.

### For Module C2

- **Database:** map the entities; one open clarification per request and one draft per approver and request (unique indexes); `CommunicationThreads.Kind`, with "the request's approver thread" (`ThreadForAsync`) never finding a clarification's; leave the draft's text out of the change history.
- **Reasons:** a Clarification set beside the other reason lists, seeded from `ClarificationReasons.Standard`.
- **Existing stores:** `ClarificationOpenAsync` under the decision's lock; close the answered one on a decision and any on a cancellation, with `ClarificationRules.Close`; fill `Paused`, `Clarification`, `Clarifications` and `ClarifiedRequestIds`.
- **X-20:** apply `OnlyThroughClarification` to every read of clinical documents, costs and outcomes, not only the request's page.
- **Settings:** response time and rounds from configuration.
- **Frontend texts** for the notifications, audit events and sub-events, before the first row can appear.
- **Permission:** add `medical-requests.respond-clarification` to the catalogue, then its grants (below).

### Open questions

| Question | Recommendation | Why |
|---|---|---|
| Who gets `medical-requests.respond-clarification`? | **Medical Officer, Crewing Officer, HR Manager and Clinic Coordinator**, as decision 11 planned | They submit requests or are the ones asked. The permission alone gives nothing: the user must also be the requester or a recipient. The Administrator has every permission |
| Are the reasons and suggested texts right? | **Use them, and let the business review them before go-live** | They are short, hold nothing clinical, and are only suggestions the approver can change |
| Is one working day to answer, and three rounds, right? | **Yes, to start** | Both become settings in C2, so changing them needs no new code |

## 26. Built: Module C2, the clarifications' data and endpoints (2026-12-28)

Clarifications now work through the API. Their screens are Module D1 (section 27).

| Part | Where |
|---|---|
| Migration `20261228054233_Clarifications`: `RequestClarifications`, `RequestClarificationRecipients`, `CommunicationThreads.Kind` | Script `docs/operations/sql/clarifications.sql` |
| Tables, unique indexes and check constraints | `Infrastructure/Persistence/Configurations/ClarificationConfiguration.cs` |
| Commands and reads on PostgreSQL | `Infrastructure/Approvals/ClarificationStores.cs` |
| The ten endpoints of section 20 | `Api/Controllers/ClarificationsController.cs` |
| Six reasons for each company | `StandardApprovals.Reasons`, added when the API starts |
| Response time and rounds | `Clarifications:ResponseWorkingHours` and `Clarifications:MaxRounds` ([configuration.md](../operations/configuration.md)) |

**Grants (approved 2026-12-28):** `medical-requests.respond-clarification` for Medical Officer, Crewing Officer, HR Manager and Clinic Coordinator. The API adds them to existing companies when it starts. The migration adds none.

**Now in effect in existing code:** X-16 (approve, reject and bulk), X-18 (With Issues), X-19 (thread kind), X-20 (a recipient's read-only access), the sub-events of Process Tracking, the pause in the queue, the tiles and the Approval row, and closing with a decision or a cancellation.

**Frontend texts only:** the three notices in the bell, the four audit events, the sub-events, and the message when approving a request with an open clarification.

### Decided while building

- **Someone who was only asked sees the request in few places.** They can open it, get its notice and find it in the clarification tabs. It isn't in their Approvals queue, tracking lists, dashboards or filters, and they can't be assigned through it or link it.
- **They see nothing clinical, no outcome, no cost, and no audit trail or access log**, whatever permissions they hold. The remarks field is left out of what changed, because it is free text.
- **They may add files for their answer** while the question waits for them. Ordinary messages stay refused.
- **The lists need `view` and `view-communication`, not the queue's permission.** The people who are asked don't approve.
- **A cancellation that ends an unanswered question tells its people** that it needs no answer any more, with the same notice as a withdrawal.
- **A draft's text is masked in the change history**, as message texts are.
- **Rolling the migration back** deletes the clarifications, their notices and the reason list, which the version before doesn't know. The conversations stay, as ordinary ones.

### Fixed while testing

The due time was on the office's clock, which PostgreSQL refuses to store. No question could be sent. It is now stored in UTC.

### Checks

- 2,247 unit, 784 API, 304 database and 323 frontend tests pass. New: 23 API and 10 database tests. Release build, type check, lint and frontend build pass.
- The database tests cover the whole path from question to approval, drafts, a revision as the answer, the limit of three rounds, two people at once, X-20, another company, overdue, withdrawal, cancellation, and that no text reaches the audit, journal or outbox.
- The script ran on an empty test database: up, up again, down and up.
- Two existing migration tests now leave the clarification notices out of their counts, as they did for the other kinds a rollback removes. The HR Manager's expected permissions have the new one.
- The development database was migrated on 2026-12-28. The Approvals queue and a request opened normally afterwards.

### For Module D1

- The Approval row of SLA & Performance sends `pausedDays`, which no screen shows yet.
- The threads list sends each thread's `kind`, for a label on clarifications.

### Open questions

| Question | Recommendation | Why |
|---|---|---|
| May someone who was only asked read the request's other Standard conversations? | **Yes, keep it** | They already need permission to read communication, and the answer is often there. Clinical conversations stay hidden |

## 27. Built: Module D1, the clarification screens (2026-12-28)

An approver can ask for clarification from the queue or from the clarifications page. The people asked see a banner on the request and answer with a reply, a revision or both. The request then shows under Revised Requests, with what changed.

| Part | Where (`frontend/src/features/medical-requests/`) |
|---|---|
| Page `/medical-requests/approvals/clarifications`: tiles, tabs, filters, table, figures, recommendation, details | `approvals/clarifications/ClarificationsPage.tsx` and the files beside it |
| Send Clarification Request | `approvals/clarifications/SendClarificationDialog.tsx`, `RecipientPicker.tsx` |
| Answer and withdraw | `approvals/clarifications/RespondToClarificationDialog.tsx`, `WithdrawClarificationDialog.tsx` |
| Banner on the request page, and the question beside the Edit form | `detail/ClarificationBanner.tsx`, `detail/RequestClarification.tsx` |
| Services and mocks | `approvals/services/clarifications.ts`, `clarificationTemplates.ts`, `clarificationsMocks.ts` |
| Texts | `i18n/clarifications.en.ts` |

**One addition to the API:** a draft now returns its files with their names (`draft.files`, instead of `draft.attachmentIds`), so the dialog can show them. Only the draft's writer gets it.

### Decided while building

- **The page is open to everyone with `view` and `view-communication`.** The people who are asked may not have the queue. They see only the three clarification lists.
- **For My Approval, Approved and Rejected open the queue on that list,** with the same filters. The queue has the decisions, so they aren't built twice. Their counts come from a queue query that returns no rows, so nobody is logged as shown.
- **The form is only in the dialog.** Screen 2 also drew its buttons in the page's footer. There the footer has Back to Approvals, and the details panel has the buttons for the clarification shown.
- **Request Clarification shows only to someone who can approve and read communication.** It is on for one new request with no open question. The dialog says when the three rounds are used and leads to Escalate.
- **"AI Assist" is "Insert suggested text".** It asks first when something else is typed.
- **The recommendation comes from the approval checklist:** one line for each check that didn't pass. It names no result and no cost.
- **Submit Response is off beside the Edit form while changes aren't saved.** Otherwise the answer would go without them.
- **When a message may hold a medical detail,** the confirmation says so and advises retracting it.

### Changed in existing screens

- The queue's Request Clarification button works. It was switched off.
- Approvals has a third view, Clarifications.
- The Approval row of SLA & Performance shows the days paused for a clarification.
- Clarification conversations have a label in Notes & Communication.
- A dialog's buttons wrap when they don't fit. On a phone, Cancel was pushed off the screen.
- The composer's file handling moved to `useMessageFiles` and `useMessageFileViewer`, so the dialogs share it. It works as before.

### Checks

- 2,247 unit, 784 API, 304 database and 343 frontend tests pass (20 new, all frontend). Release build, type check, lint and frontend build pass.
- In the browser with made-up data, wide and phone: a question sent from the queue, a draft saved and continued, the suggested text with its confirmation, an answer, the revised list with what changed, and the banner.
- In the browser on the development API, read only: the clarifications page as the Test HR Manager, a waiting request's page, and the Send dialog as the Test Medical Officer with the real reasons, people and suggested text. It was cancelled, so nothing was sent or saved.
- Not checked then: a real question from sending to approval through the screens, and an uploaded file. Section 28 has both. The question beside the Edit form on the Edit page itself is still unchecked in a browser.

### Open questions

| Question | Recommendation | Why |
|---|---|---|
| Who approves the six reasons and their suggested texts? | **HR and the medical officer, before go-live** | They are my wording, and requesters will read them |

## 28. Final verification of the queue and clarifications (2026-12-28)

This completes the Approvals queue and Request Clarification.

### The rules in short

| Topic | Rule |
|---|---|
| Queue | Pending holds only what the user can decide: new requests for those with approve, and change steps routed to them. The other tabs hold what they can open. The scope is the hub's own, and the company always comes from the session |
| Own requests | Nobody decides, or asks about, their own request |
| Bulk | At most 25. Approval skips every request whose checklist doesn't pass in full, with the reason. Rejection needs a reason, which each request gets. Each request is its own decision, with its own history, audit entry and event |
| Two approvers | The first decision wins. The second sees "Already decided by {name}" |
| Asking | One open question for each request and at most three rounds; after that, Escalate is suggested. A withdrawn question uses no round |
| While it is open | The request can't be approved or rejected, singly or in bulk |
| Answering | The requester, or a person it was sent to, with a message, a revision or both. The request then shows under Revised Requests |
| Time | The approval's time stops from the question to the answer. The request's SLA takes no notice of questions; for a new request it starts at approval |
| Privacy | Queue rows, previews and suggestions hold no results and no costs. Someone who can open the request only because they were asked sees nothing clinical, no outcome, no cost and no audit trail. Audit, journal and outbox hold no message text |

### The checks CI runs, run locally

| Check | Result |
|---|---|
| Restore; vulnerable NuGet packages; `npm audit` | None found |
| Release build | No errors. A full rebuild gives 14 warnings, in code that was there before; an incremental build hides them |
| Pending model changes; idempotent migration script | None pending; the script is generated |
| Unit, API and database tests | 2,252, 784 and 304 pass, with the changes below |
| Generated API types | Current |
| Lint, frontend tests, frontend build | Pass; 346 tests, 3 of them for the fix below |

Not run locally: the container image build (Docker isn't installed here) and `npm ci` (it would have removed the packages under the running development server). CI runs both.

### One real clarification

In the browser with the development database, on test request IMC-REQ-2026-001905, by two test accounts:

| Step | Seen |
|---|---|
| The Test Medical Officer asks from the queue: "Deployment date unclear", the suggested text, an uploaded PDF, to the Test Crewing Officer | Request Clarification and Pending Response go from 0 to 1. Due in one business day. The banner says the request can't be decided |
| The Test Crewing Officer | The notice in the bell opens the request. The banner has Reply. The question and its file are in the dialog |
| The answer, a message | Both counts go back to 0 and Revised Requests to 1. "The request wasn't changed. The answer is in the conversation" |
| The Test Medical Officer approves | For My Approval goes from 332 to 331, Approved from 1,600 to 1,601. The SLA starts |
| The request's tabs | Audit Trail has the question, the answer, the approval and the closing, without their text. Process Tracking has both sub-events and the paused time. Notes & Communication has the labelled conversation |

The request's requester is a former user, so nobody could be chosen as Requester, and the officer could only read the request. The crew update was left off.

### Covered by automated tests only

These weren't done by hand, because they change more requests than the one approved, or need another account.

| Scenario | Tests |
|---|---|
| Bulk approval with skipped requests; bulk rejection with a reason | `ApprovalsQueueDecisionTests.BulkApprove_…`, `BulkReject_…`; `BulkDecisionTests` |
| Two approvers at once; asking and approving at once | `TwoApproversAtOnce_MakeOneDecision`; `AskingAndApproving_AtOnce_LetsExactlyOneThrough` |
| The HR Manager's change steps | `AChangeStep_IsInItsApproversQueue_AndNobodyElses` |
| The requester revises and answers; the difference shown | `ARevision_IsAnAnswerWithoutWords_…`; `WhatChanged_…`; `clarifications.test.ts` |
| Overdue; the round limit and the escalation suggestion | `TheTabsAndFigures_FollowAQuestion_…`; `AfterThreeRounds_…` |
| The pause, and the SLA that keeps running | `AnOpenClarification_StopsTheClock`; `TheRequestsSla_TakesNoNoticeOfClarifications` |
| The crew update | `TheCrewUpdate_NeedsItsPermission_…` |
| Nothing clinical and no costs for someone only asked | `SomeoneOnlyAsked_…` |
| Another company | `AnotherCompany_SeesNothing`; `TheDatabase_RefusesASecondOpenQuestion_AndAnotherCompanysRecipient` |

### To repeat the manual check

1. As an approver, open Team Requests, Approvals, preview a request submitted by someone else, and choose Request Clarification.
2. Choose a reason, insert the suggested text, attach a file, choose a person who can answer, and send.
3. Check the Clarifications page and the banner. Approve must be refused.
4. As the person asked, open the notice, reply, and submit.
5. As the approver, open Revised Requests and decide. Check Audit Trail, Process Tracking, SLA & Performance and Notes & Communication.

### For the business to review before go-live

The seven checks, the suggestion and risk rules, and the priority order (sections 19 and 22); one business day to answer; three rounds; the six reasons and their texts; the bulk limit of 25 and the vessel rule.

### Still to do

- Clarifications for edits, reschedules, cancellations and reopenings. They cover new requests only.
- The clinic portal, the crew app, email and SMS. Notices are in the app only.
- Reports & Analytics, and screens to manage approval policies.

### Fixed: Notes & Communication for someone who can only read (approved 2026-12-28)

Someone who can open a request but not act on it (through their team, view-all, or a question sent to them) saw New Thread, Add, Send Update to Crew and the other write buttons. The tab checked their permissions, not their access to this request. The server refused these actions, so nothing leaked. For someone who may record external messages, opening the tab also asked for the contact list, which was refused with 403 and logged as a refused access.

- `GET medical-requests/{id}` sends `readOnly: true` for these viewers, and leaves it out for everyone else. The recorded answers of the detail page differ in that field only.
- `communicationPermissions` leaves them reading only, on the request page and in the tracking flow. The contact list isn't asked for.
- Edit and Retract on a message appear only when the server would accept them: each message says so with `editable` and `retractable`.
- Checked in the browser on request IMC-REQ-2026-001905: the Test Crewing Officer has no write button and causes no refusal; the Test Medical Officer has everything as before.

Two texts changed as well. An answered clarification shows "Clarification Answered" instead of "Revised", which was wrong when the request wasn't changed. A pause too short for a tenth of a day reads "less than 0.1 days" instead of "0.0 days".

### Added: taking back an answer (approved 2026-12-28)

Whoever answers a clarification can retract their own answer, even when they can only read the request. The answer may hold a medical detail, and the app tells them to retract it then.

- It needs `respond-clarification`, their own message, and a clarification's conversation. Their other messages, other people's messages and editing stay refused.
- The answer still counts: the request stays answered. The text and files are hidden from everyone, and the original is kept for audit, as with any retracted message.
- No permission was added or granted.
- Checked in the browser as the Test Crewing Officer: only their own answer has a menu, and it holds only Retract. The dialog was cancelled, so the answer is still there. Retracting itself is tested against a real database (`SomeoneOnlyAsked_…`).
