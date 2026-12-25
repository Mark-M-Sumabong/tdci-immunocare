# Medical Request: the Audit Trail and Notes & Communication tabs

**Status:** Module 0 approved 2026-12-23 with the recommended answers to Q1–Q15 and changes E1–E8 (Q14 and Q15 become separate follow-up stories; Module 10 is not built). Module 1 (domain and application) built 2026-12-23 (section 7). Module 2 (infrastructure) built 2026-12-23 (section 8). Module 3 (API) built 2026-12-23 (section 9). Module 4 (frontend building blocks) built 2026-12-23 (section 10). Module 5 (the Audit Trail tab) built 2026-12-23 (section 11); browser check passed. Module 6 (communication: domain and application) built 2026-12-23 (section 12). Module 7 (communication: infrastructure) built 2026-12-23 (section 13). Module 8 (communication: API) built 2026-12-23 (section 14). Module 9 (the Notes & Communication tab) built 2026-12-23 (section 15); browser check run on the dev request. Module 11 (verification and docs) run 2026-12-23 (section 16). The contract summary is in sections 18 and 19 of [medical-request-detail.md](medical-request-detail.md).

- **Part A (Modules 1–5), the Audit Trail:** a request-scoped activity journal, request versions, tamper evidence and the tab.
- **Part B (Modules 6–11), Notes & Communication:** threads, messages, notes, actions and decisions, mentions and queued outgoing updates.

Part B starts only after Part A is finished and reviewed.

## 1. Audit of the repository (2026-12-23)

### 1.1 The task's prerequisites

All are merged. These stand-ins were approved for the earlier tabs and are reused:

| Prerequisite in the task | In the repository |
|---|---|
| (tab, status) layout config, `TabSectionsRenderer` | One server-side section list per tab, rendered by the tab itself (SLA, Cost) |
| `DataTableCard` with row actions | `components/data/DataTable` (row actions, footer row) |
| `ReasonDialog`, `FormDialog` | `components/FormDialog.tsx` and the feature's reason dialogs (Cancel, Reschedule) |
| Per-tab PDF button | `FOOTER_PDF_BUTTONS` in `detail/footerPdf.ts`: it prints the tab (`TODO(pdf)`, decision 6) |
| Attachments, upload rules, sensitivity | `MedicalRequestAttachment`, `AttachmentRules`, `DocumentType.Sensitivity` (Standard, Clinical, Clearance), `DocumentStage` |
| Outbox | `OutboxMessages`, written in the command's transaction. **No dispatcher** (`TODO(notifications)`) |
| Success audit, denial audit, view audit once per page load | `AuditLogs` (row changes, same transaction), `AccessLogs` (independent, fail closed), decision 7 |
| ViewClinicalDocuments, ViewClinicalResults | Both are `medical-requests.view-clinical-documents` (R2: one permission for clinical documents and results). The outcome alone is `medical-requests.view-clearance` |
| ViewCost | `medical-requests.view-cost` |
| `shared/components` | `frontend/src/components/` (the project's folder for shared pieces) |
| AGENTS.md | Not in the repository; `docs/architecture/*` as before |

### 1.2 What the audit found (this shapes Part A)

1. **No request-scoped event record exists.** A request's history is spread over several tables:
   - `MedicalRequestStatusHistory`: every status change, with the actor and a free-text note.
   - `MedicalRequestDetailEdits`, `ScheduleChanges`, `ProcedureChanges`, `ResultChanges`, `DocumentReviews` and `CostEstimates`.
   - `AuditLogs` holds one row per changed database row; `AccessLogs` holds views, downloads and refusals.
2. **`AccessLogs` has no request id.** The request appears only in the free-text `Detail` ("request 1949: cost", "request 1949, attachment 31", "draft 1924"), which is cut to 300 characters. Parsing it is not reliable enough for an audit screen.
3. **No channel is recorded anywhere.** There is one OIDC client, `immunocare-spa`.
4. **`AuditLogs` holds clinical values in plain text:**
   - result, clearance, restriction summary and per-test results;
   - review notes, closing notes and status notes.

   Only `PasswordHash`, `OriginalFileName` and `StorageKey` are masked. The existing Audit page shows these values to `audit.view` holders. **That is a pre-existing gap, outside this task** (see Q14). It is the reason the Audit Trail is **not** built on `AuditLogs`.
5. **Pre-existing: one outbox payload carries clinical values.** `MedicalClearanceRecorded` includes `MedicalResult` and `Clearance`, which breaks "ids only". It is listed for a fix (Q15), not changed here.
6. **The logs are already append-only.** `DatabaseMigrator.AppendOnlyTables` revokes UPDATE and DELETE on `AuditLogs` and `AccessLogs` from the runtime role during `--migrate` (Module 13a).
7. **No message, thread, note or notification entity exists**, and there is **no clinic contact entity**: `Clinic` has only a phone, an email and an address.
8. **The tabs already exist as placeholders,** with the ids `notes` and `audit-trail`:
   - in `RequestDetailTabs`, `REQUEST_TABS` and the labels;
   - Audit Trail is shown only with `audit.view`; Notes is shown to everyone.
9. **No command changes coverage after submission.** The request's data changes only through:
   - Edit details: Priority, TargetCompletionDate, RequestingUnit, Deployment, Remarks;
   - Confirm schedule: appointment, schedule reference, confirmation document;
   - Reschedule: clinic, appointment, schedule reference.

## 2. Part A decisions

### A1: Event sources: a new request activity journal

**`MedicalRequestEvents`**, one row per thing that happened to a request, written by the command itself.

| Column | Holds |
|---|---|
| `Id`, `ClientId`, `MedicalRequestId` | |
| `ChainSeq` | 1, 2, 3, … per client (A4) |
| `OccurredAt` | |
| `ActionCode`, `Category`, `Sensitivity` | A2 |
| `Parameters` (`jsonb`) | **Safe values only:** ids, codes, dates, counts, field keys, document type ids, clinic ids. Never free text, names, file names, results or notes |
| `ActorUserId` | null = System |
| `ActorRoles` | The actor's role names at that moment, so "Performed By" doesn't change when roles change later |
| `Channel` | A1.1 |
| `OnBehalfOfKind` and `OnBehalfOfId` | Clinic contact or crew member, for recorded messages (Part B) |
| `Source` | Email, Phone, InPerson, for recorded messages (Part B) |
| `Backfilled` | Rebuilt from history (A1.2) |
| `PrevHash`, `Hash` | A4 |

**How it is written:**
- **Commands** call `IRequestJournal.Append(...)` inside their own transaction: success is recorded atomically, as the task requires. Every store in section 1.2 gets one call per action. **Their responses and their other writes don't change.**
- **Access events for a request** (view, download, clinical documents listed, results read, cost viewed, audit trail viewed, refusals):
  - `IAccessLog` gets an optional `MedicalRequestId`;
  - when it is set, `AccessLogWriter` also writes the journal row, in the same independent write, and still fails closed;
  - the `AccessLogs` row is unchanged, so the Audit page doesn't change.
- **`MedicalRequestEvents` is excluded from `ChangeHistoryInterceptor`.** It is a log itself, as `AuditLogs` is.

**Why a new table, and not a view over the existing tables:**
- a view can't hold a hash chain;
- `AccessLogs` has no reliable request id;
- `AuditLogs` holds clinical text.

One journal gives the Audit Trail a single ordered, filterable, verifiable source.

#### A1.1 Channel

- It comes from the **calling client**, never from a request header:
  - a signed-in user's token carries its OIDC client id, and `immunocare-spa` maps to **WebPortal**;
  - no user (start-up tasks, backfills, command line) maps to **System**.
- Values: `WebPortal`, `System`, and later `ClinicPortal`, `MobileApp`, `Api` (one OIDC client each). An unknown client id maps to `Api`.
- A recorded message keeps the channel of the internal user who recorded it (`WebPortal`). The "Recorded on behalf of {contact} via {source}" text comes from `OnBehalfOf…` and `Source`.

#### A1.2 Backfill (Module 2, in batches, idempotent)

**Rebuilt from the existing tables:**
- status history, detail edits, schedule changes, procedure changes, result changes (outcome code only), document reviews, stage uploads (attachments) and cost estimates;
- `Channel` = WebPortal when an actor exists, else System;
- `Backfilled` = true;
- `ActorRoles` = the actor's current roles, flagged as such in the UI ("Role at time of backfill").

**Access events before the journal are not backfilled:**
- their request id is only in free text;
- they remain on the Audit page.

The Access Log rail starts on the migration date, and says so ("Access recorded from 23 Dec 2026").

### A2: The event list

**Sensitivity:**
- **Standard:** shown to every viewer of the tab.
- **Clinical:** the generic text unless the viewer can see the outcome (`view-clearance` or `view-clinical-documents`, as the Results card decides, R3). Even then, per-test results and restriction text are **never** in the journal; they stay on their own tabs.
- **Financial:** the row is **absent** without ViewCost. It isn't counted, can't be found by search, and isn't in the PDF.

**How the text is built:**
- The server renders each row to `{ labelKey, detailKey, params }` for the viewer.
- Clinical rows for a viewer without access get the `.generic` detail key and **no parameters at all**.
- The browser only fills in the template (`medicalRequests.detail.audit.events.{code}.*`).

| Code | Category | Sensitivity | Detail (full) | Generic / note |
|---|---|---|---|---|
| `request.submitted` | Request | Standard | "Submitted as {number}" | |
| `request.edited` | Request | Standard | "Changed {fields}" (field labels) | Values are not shown; the version history has the change |
| `request.cancelled` | Request | Standard | "Cancelled: {reason}" (reason code label) | The note is not shown |
| `request.finalized` | Request | Clinical | "Finalized: {clearance}, {readiness}" | "Request finalized" |
| `approval.approved` | Approval | Standard | "Approved" | The note is not shown |
| `approval.rejected` | Approval | Standard | "Rejected (reason recorded)" | The free-text reason is not shown (Q3) |
| `schedule.confirmed` | Scheduling | Standard | "Confirmed at {clinic} on {date} {time}" | |
| `schedule.rescheduled` | Scheduling | Standard | "Moved from {clinic, date} to {clinic, date}: {reason}" | |
| `examination.checked-in` | Examination | Standard | "Checked in at {clinic}" | |
| `examination.progress` | Examination | Standard | "{done} of {total} procedures done" | "{waived} waived" adds the reason codes only with clinical access |
| `results.recorded` | Results | Clinical | "Results recorded: {clearance}" | "Results recorded" |
| `results.corrected` | Results | Clinical | "Results corrected: {reason}" | "Results corrected" |
| `document.uploaded` | Documents | Standard, or Clinical by document type | "{documentType} uploaded ({stage})" | "Clinical document uploaded" |
| `document.verified` / `.rejected` / `.replaced` | Documents | as the document | "{documentType} verified" / "rejected: {reason}" / "replaced" | "Clinical document …" |
| `document.applicability-set` | Documents | Standard | "{requirement} marked as {applies / does not apply}" | |
| `cost.estimated` | Cost | Financial | "Estimate {reason}: {total}" | Absent without ViewCost |
| `communication.*` | Communication | as the thread | Part B (B3) | Never the message body |
| `access.request-viewed` | Access | Standard | "Viewed {part}" | |
| `access.document-viewed` / `-downloaded` | Access | as the document | "Viewed / downloaded {documentType}" | "Viewed a clinical document" |
| `access.clinical-documents-listed` / `access.results-read` | Access | Clinical | "Clinical documents listed" / "Results viewed" | same text |
| `access.cost-viewed` | Access | Financial | "Viewed costs" | Absent without ViewCost |
| `access.audit-viewed` / `access.access-log-viewed` | Access | Standard | "Viewed the audit trail / access log" | |
| `access.refused` | Access | Standard | "{action} refused: {code}" | |
| `system.*` | System | Standard | Automated actions (backfills; future reminders) | |

**Icons:** one per category, from `lucide-react`, which is already a dependency.

### A3: Request versions

**`MedicalRequestVersions`** (append-only):
- request, `Major`, `Minor`, the change code, the changed field keys, actor, time, and the journal event id.

**Rule:**

| When | Version | Changes / Updates |
|---|---|---|
| Submit | **v1.0** | "Initial request submitted" |
| Edit details | +0.1 | "Updated {fields}" |
| Confirm schedule | +0.1 | "Schedule confirmed" (appointment, reference, document) |
| Reschedule | +0.1 | "Rescheduled" (clinic and/or appointment) |
| A coverage change (none exists today) | +0.1 | Wired when such a command exists |

- **The minor number keeps counting** (v1.9 → v1.10). There is no major bump: nothing in the product is a "new major version".
- **Status changes are not versions.** They are in the status history and the journal; counting them would make every request v1.6 by the end for no information.
- **Results are not versions.** They are examination outcomes, have their own correction history, and are clinical.
- **Backfill:** v1.0 at submission, then the detail edits, schedule confirmations and reschedules in time order, `Backfilled` = true.

### A4: Tamper evidence: a hash chain (recommended)

- **Chain:** per client, ordered by `ChainSeq`.
  - `Hash = SHA-256(canonical(row without Hash) ‖ PrevHash)`. `canonical` is a fixed field order with UTC ticks and a sorted-key JSON of `Parameters`.
  - The first row's `PrevHash` is 32 zero bytes.
- **On write:**
  1. inside the command's transaction, take `pg_advisory_xact_lock(<journal key>, clientId)`;
  2. read the client's last `(ChainSeq, Hash)`;
  3. insert.

  The lock is released at commit or rollback. A unique `(ClientId, ChainSeq)` index is the backstop. Writes for one client are serialized from the journal insert to the commit, which is milliseconds at this scale (noted for Module 1's load check).
- **Verification service:**
  - walks the client's chain in batches of 1,000, and recomputes each hash;
  - checks that `ChainSeq` has no gaps (a **deleted** record), that each `PrevHash` matches the previous `Hash` (a **reordered** or deleted record), and that each own hash matches (a **changed** record);
  - stops at the first failure, naming its sequence number and kind.
- **`AuditIntegrityChecks`** (append-only) stores:
  - client, started and finished, outcome (`Verified` or `Failed`), records checked;
  - the head sequence and hash, the first failed sequence and kind;
  - who ran it (a user, or System).
- **The head hash is also written to the application log at each check.** It then exists outside the database, so a rewrite of the whole chain by a database owner becomes detectable by comparing it with the logs.
- **What "tamper-evident" means here:** changes by anyone who can't rewrite the whole chain are detected. A database owner who recomputes every hash is caught only through the logged head hashes. The doc says so; the UI says "tamper-evident", never "tamper-proof".
- **Append-only at the database level:**
  - the journal, versions and integrity tables are added to `DatabaseMigrator.AppendOnlyTables`, the reviewed mechanism `AuditLogs` and `AccessLogs` already use (Q2);
  - the same `REVOKE` statements are also shipped as `docs/operations/sql/audit-append-only.sql` for operators to review and run by hand.
- **The integrity panel:**

| State | Text |
|---|---|
| Never checked | "Integrity not verified yet." With VerifyAuditIntegrity, a "Verify now" button |
| Last check passed, no newer records | "Audit trail verified: complete and tamper-evident · checked {time}" |
| Last check passed, newer records since | The same, plus "{n} newer records not yet checked" |
| Last check failed | Warning: "Integrity check failed at record #{seq} ({changed / missing / out of order}) · checked {time}" |

  **No "verified" text is ever shown without a stored passing check.**

- **When checks run:** on demand only (VerifyAuditIntegrity). A scheduled daily check is out of scope (`TODO(audit-schedule)`); it would be one line in the start-up task runner's sibling, a timed background service.

### A5: Permissions

| Permission | Code | Grants |
|---|---|---|
| **ViewAuditTrail** | `medical-requests.view-audit-trail` | The tab, the event list, versions, the integrity result |
| **ViewAccessLog** | `medical-requests.view-access-log` | The Access Log rail, **and the Access-category rows in the main table** |
| **VerifyAuditIntegrity** | `audit.verify-integrity` | Running a check |

- **Added the catalog way,** at first granted to **no** role. Administrator holds them through `Permissions.All`. Since 2026-12-25 some roles hold ViewAuditTrail (section 17).
- **The tab needs ViewAuditTrail, replacing today's `audit.view`** (change E1).
  - Without it, `audit-trail` is not in `visibleTabs`, and every audit endpoint answers 404.
  - Without ViewAccessLog, the access endpoint answers 404, the rail is not sent, and Access rows are absent from the main table, since who viewed a medical request is itself sensitive.
- **Opening the tab** writes `access.audit-viewed`, once per page load. Opening the access log writes `access.access-log-viewed`. A check covers the whole client, not one request, so it isn't a journal row: it is stored in `AuditIntegrityChecks` (who, when, outcome) and logged in `AccessLogs` as `audit.viewed` with its outcome (corrected in Module 1).
- **These entries stay in the Access Log** (Q5). Who read the audit of a medical request is exactly what an access review asks.

### A6: Performance

- **Indexes:**
  - `(ClientId, MedicalRequestId, OccurredAt DESC)`;
  - `(ClientId, MedicalRequestId, Category, OccurredAt DESC)`;
  - unique `(ClientId, ChainSeq)`.
- **Paging:** 25 per page by default, at most 100, ordered newest first with the id as a tie-breaker.
- **Default date range: the request's whole life.** One request has tens to a few hundred events, so a 30- or 90-day default would hide its own beginning. From and To are optional.
- **Search (`q`, case-insensitive, on the server):**
  - matches the English action label;
  - matches a **`SearchText`** column built at write time from the Standard, safe parameters (document type name, clinic name, reason label, field labels, request number);
  - clinical parameters are never in `SearchText`, so a search can't reveal a hidden value. Financial rows are excluded without ViewCost before searching;
  - the server keeps the English action labels for this (English is the only language). A test checks that every code has a label on the server and a key in the browser.
- **Access Log rail:** grouped per user, per day and per action, with a count. 10 groups first, "Show all" pages through the rest.

### A7: The PDF

Decision 6, D7, S10 and C11 stand: **no server PDF.** "Download Audit Trail (PDF)" prints the tab with its current filters (`TODO(pdf)`). The tab exists only with ViewAuditTrail, and the printout shows only what the screen shows. The page load is already audited.

## 3. Part B decisions

### B1: Model (decision 7)

| Table | Holds |
|---|---|
| `CommunicationThreads` | Request, subject (200), audience (`InternalTeam`, `Clinic`, `Crew`, `Approver`), sensitivity (`Standard`, `Clinical`), status (`Open`, `Closed`), created by and when, closed by and when, `Version` (concurrency) |
| `CommunicationParticipants` | Thread, and either an internal **user** or an external contact (`ClinicContact` or `CrewMember`, no login), added by and when |
| `CommunicationMessages` | Thread, body (source text, 4,000), author: a **user**, or an external contact **recorded by** a user, `Source` (`Portal`, `Email`, `Phone`, `InPerson`, `System`), `ReceivedAt` for recorded messages, `EditedAt`, `RetractedAt` and by, `LooksClinical`, `OutboxMessageId` (for an outgoing update), `Version` |
| `CommunicationMessageRevisions` | The previous body of each edit, by and when (append-only) |
| `CommunicationMessageAttachments` | Message ↔ `MedicalRequestAttachment` (stage `communication`) |
| `CommunicationMentions` | Message, mentioned user |
| `CommunicationNoteItems` | Request, kind (`KeyNote`, `Action`, `Decision`), text (1,000), optional source message, and for actions: assignee, due date, done at and by. Plus created by and when, `Version` |
| `CommunicationReads` | Per user per thread: last read message id. Unread = newer messages not by that user |
| `InAppNotifications` | User, kind (`Mention`, `ApproverNotified`, `Broadcast`), request, thread, message, created at, read at |
| `ClinicContacts` (new, Module 7) | Clinic, name, title (e.g. "Clinic Coordinator"), email, phone, active. Seeded for the demo clinics. Crew contacts are `CrewMembers` |

- **The message body never goes into `AuditLogs`.** The interceptor's masked list gets `Body` (messages and revisions) and `Text` (note items), shown as "(changed)", as passwords are.
- **Bodies are never in logs, the journal, outbox payloads or exception messages.**

### B2: Text format and safety (decision 8)

- **Format:** `**bold**`, `*italic*`, lines starting with `- ` (a bulleted list), `[text](https://…)`, and `@[Name](user:42)` (a mention). Nothing else; any other character is plain text.
- **The server parses the body into a small tree, and the browser builds React elements from that tree:**
  - the tree has paragraphs and lists made of text, bold, italic, link and mention spans;
  - **no HTML is ever produced, stored or rendered**, and `dangerouslySetInnerHTML` is not used;
  - a `<script>` in a message is shown as the text `<script>`.
- **Links:** only `https:`, `http:` and `mailto:` are kept. Any other scheme becomes plain text. The browser renders links with `target="_blank" rel="noopener noreferrer"`.
- **Mentions:** the server resolves each `user:{id}`. Ids that aren't eligible (B5) become plain text.
- **Limits:**
  - 4,000 characters of source text per message, and 1,000 per note item;
  - 5 attachments per message, with the existing upload rules (types, size, scanning) at the new stage `communication`.
- **Storage:** the source text is stored and parsed again on every read. The parser is pure and tested, and an edit works on the source.

### B3: Clinical content (decision 9)

- **A `Clinical` thread is visible only with `view-clinical-documents`.** Without it, the thread is **absent**: not in the lists, the counts, the notifications or the communication log. Its journal events are Clinical (generic text).
- **The warning:**
  - in a Standard thread, a body that matches the clinical keyword list gets `LooksClinical` = true;
  - the composer shows a non-blocking notice: "This looks like clinical information. Consider posting it in a Clinical thread";
  - the keyword list comes from the server in the threads response, so one list serves both. Examples: "result", "positive", "negative", "unfit", "diagnosis", "blood", "x-ray", "hepatitis", "HIV", "drug test";
  - sending is never blocked.
- **Crew threads can be Clinical** (Q9). The crew member is the subject of that data. Forbidding it would push clinical talk into Standard threads that every viewer can read, which is worse.
- **The audience and the sensitivity are set when a thread is created.** Sensitivity can only be raised (Standard → Clinical), never lowered, because lowering would expose history.

### B4: Editing and retracting (decision 10)

- **Edit:**
  - by the author only (or, for a recorded message, by its recorder);
  - within **15 minutes** of posting;
  - the previous body goes to the revisions table, and the message shows "edited".
  - A stale `version` answers 409.
- **Retract:**
  - by the author or recorder, at any time;
  - the message shows "Message retracted", and the API no longer returns its body or attachments;
  - the content stays in the database for audit.
- **No hard delete.** Every edit and retraction is journaled, without the body.

### B5: Mentions and notifications

- **Who can be mentioned:** active internal users of the client who can open the request (decision 8) **and** hold ViewCommunication. In a Clinical thread they also need `view-clinical-documents`. Anyone else is plain text, and nobody is notified.
- **The `@` picker** uses `GET .../medical-requests/{id}/mentionable-users?q=`. It returns names and roles only, for users who are eligible on that thread.
- **A mention** creates an `InAppNotification` in the same transaction as the message.
- **The header's notification bell is not wired here.** It is a placeholder (P1-9) and stays unchanged (change list: none). The tab's Mentions panel reads `GET .../me/notifications?requestId=`.

### B6: Outgoing updates and delivery (decision 11)

| Action | Posts to | Notifies | Outbox type (payload, ids only) |
|---|---|---|---|
| **Send Update to Crew** | The request's Crew thread (created on first use) | none in-app | `CrewUpdateRequested` {clientId, requestId, threadId, messageId, crewMemberId} |
| **Notify Approver** | The Approver thread | The request's approvers in-app (users who can approve this request) | `ApproverNotified` {clientId, requestId, threadId, messageId, userIds} |
| **Broadcast to Team** | The Internal Team thread | Every internal participant of that thread, in-app | `TeamBroadcast` {clientId, requestId, threadId, messageId, userIds} |

- **Delivery status** comes from the outbox row:
  - **Queued** while `ProcessedAt` is null;
  - **Sent** and **Failed** exist only if Module 10 is built.
- **Module 10 (email sender): recommended not now** (Q11). It needs a production provider, which depends on the cloud choice, which is still open. A folder-writing development sender alone would show "Sent" for mail that never leaves the machine.

### B7: Refreshing (decision 12)

**Recommended, needs your approval (Q12):**
- poll the open thread every **30 seconds**, **only while the thread is open and the browser tab is visible**;
- also refresh on focus, using `useRefreshOnReturn`, and after sending.

The poll asks for new messages only (`after={lastMessageId}`), so most polls return an empty list. Without approval: focus and after sending only.

### B8: Permissions and closed requests (decision 13)

| Permission | Code | Grants |
|---|---|---|
| **ViewCommunication** | `medical-requests.view-communication` | The tab, threads, messages, note items, mentions |
| **PostMessage** | `medical-requests.post-message` | New threads, posting, editing and retracting your own messages |
| **RecordExternalMessage** | `medical-requests.record-external-message` | Recording a clinic or crew message on their behalf |
| **ManageNoteItems** | `medical-requests.manage-note-items` | Creating, editing and completing notes, actions and decisions |
| **SendExternalUpdate** | `medical-requests.send-external-update` | Send Update to Crew, Notify Approver, Broadcast to Team |

- All were at first granted to **no** role (Administrator through `Permissions.All`). The grants since 2026-12-25 are in section 17.
- **Without ViewCommunication,** `notes` is not in `visibleTabs` (change E2), and every endpoint answers 404.
- **On closed requests** (Completed, Rejected, Cancelled; Q13):
  - **Allowed:** posting in **Internal Team** threads; recording external messages, which documents what was received; note items, such as follow-up actions after closing; marking as read.
  - **Refused** with 409 `request-closed`, logged as today: new non-internal threads, posting to Clinic, Crew and Approver threads, and all three outgoing actions.
- **Drafts:** the tab answers 404, as Process Tracking, SLA and Cost do.

### B9: System Notifications

- They are built on read from the journal: **Standard events of the Request, Approval, Scheduling, Examination and Documents categories**, through the same renderer as A2. Clinical events appear with their generic text.
- They are read-only, not stored as messages, and have no unread count.

### B10: The communication log PDF

Decision 6 and C11 stand: "Download Communication Log (PDF)" prints the tab, `TODO(pdf)`.
- The printout shows the selected thread and the notes panel, which are what the viewer can see.
- A full log of every visible thread is the server PDF's job, when it is approved.

## 4. Changes to existing behaviour (need approval)

1. **E1:** The Audit Trail tab needs the new ViewAuditTrail **instead of `audit.view`**. Holders of `audit.view` keep the Audit page but no longer see the tab placeholder, until they are granted ViewAuditTrail.
2. **E2:** The Notes tab (Notes & Communication) is shown only with ViewCommunication. Today's "coming soon" placeholder disappears for everyone except Administrator.
3. **E3:** Every request command also appends a journal row in its own transaction, under a short per-client lock. Their responses don't change. A failure writing the row rolls the action back, as the SLA and estimate writes do.
4. **E4:** Edit details, Confirm schedule and Reschedule also write a version row (in the same transaction).
5. **E5:** `IAccessLog` entries gain an optional request id. Request-scoped access events also write a journal row. The `AccessLogs` rows and the Audit page don't change.
6. **E6:** The change history masks message bodies and note text, as it masks password hashes.
7. **E7:** A new `ClinicContacts` table, seeded for the demo clinics only (Module 7).
8. **E8:** Three new tables join the append-only list applied by `--migrate`, as the existing log tables do.

No other tab changes, for any status.

## 5. Open questions, with recommendations

| # | Question | Recommendation | Why |
|---|---|---|---|
| Q1 | The page addresses: the spec's `/audit` and `/communication`, or the existing tab ids? | **Keep `audit-trail` and `notes`** for the pages; use the spec's API paths (`.../audit`, `.../threads`, …) | The ids are already in the server, client, labels and routes doc (the precedent is C/Q1). The API paths are new resources and don't collide |
| Q2 | Append-only: applied by `--migrate`, or only an operator script? | **Both: `--migrate` applies it (the existing mechanism), and the same SQL ships as a reviewed script** | `AuditLogs` and `AccessLogs` already work this way, so operators already expect it. A separate manual step is easy to forget, and then the tamper-evidence claim is weaker |
| Q3 | Show free-text notes and reasons (reject reason, status notes) in Details? | **No: show that a reason was recorded, plus reason codes where they exist** | Free text can contain clinical details, and there's no safe way to filter it. The text stays on its own tab |
| Q4 | Build the hash chain now? | **Yes** (A4) | It is about 200 lines plus tests, the panel needs it to say anything true, and adding it later means backfilling a chain over live data anyway |
| Q5 | Hide audit-trail and access-log views from the Access Log? | **No: show them** | Who read the audit of a medical request is what an access review asks. Grouping per user per day keeps it to one line |
| Q6 | Default date range? | **The request's whole life** | Tens to hundreds of events per request; a shorter default hides the request's own start |
| Q7 | Versions: status changes too? | **No:** data changes only (A3) | Status is already in history; counting it adds no information |
| Q8 | Backfill access events from `AccessLogs`? | **No; the rail starts on the migration date and says so** | The request id is only in free text; a partial guess on an audit screen is worse than a clear start date |
| Q9 | Can Crew threads be Clinical? | **Yes** | The crew member is the data's subject; forbidding it moves clinical talk into Standard threads |
| Q10 | Edit window? | **15 minutes** | Long enough to fix a typo, short enough that people have rarely acted on the text yet |
| Q11 | Build Module 10 (email)? | **Not now** | No production provider until the cloud is chosen; a dev-only sender would make "Sent" mean nothing |
| Q12 | The 30-second poll while a thread is open? | **Yes,** only while open and visible, new messages only | Conversations feel stale without it, and the cost is one small query per open thread per 30 s |
| Q13 | Closed requests? | **Internal posts, recorded external messages and note items allowed; external posts and outgoing actions refused** (B8) | Follow-up after closing is real work, but nothing should go out to a clinic or crew member about a closed request |
| Q14 | `AuditLogs` stores clinical values in plain text, shown on the Audit page (pre-existing) | **A separate follow-up story:** mask the clinical columns in the change history (as passwords are), and decide who reads the old rows. Not in this task | It predates this task and changes the existing Audit page. It should be decided on its own, but not forgotten |
| Q15 | The `MedicalClearanceRecorded` outbox payload carries the result and clearance (pre-existing) | **A separate follow-up: ids only,** with a new `PayloadVersion` | It breaks the outbox rule. Nothing reads it yet (there is no dispatcher), so fixing it now is free |

## 6. Modules

| Module | What |
|---|---|
| 0 | This design and the contract (sections 18 and 19 of the detail doc) |
| **Part A** | |
| 1 | Domain and Application: the event catalog and safe renderer, channel resolution, the journal writer, the version service, the hash chain and verifier, the queries |
| 2 | Infrastructure: the journal, versions and integrity tables, the indexes, the backfill, live journal writes for every command (a save interceptor, section 8), the append-only script; migration plus idempotent reviewed script |
| 3 | API: the audit endpoints, the three permissions, audit of the audit |
| 4 | Frontend building blocks: `FilterBar`, `PaginatedTable`, `IntegrityStatusCard`, channel badges |
| 5 | Frontend Audit Trail tab. **Stop for review** |
| **Part B** | |
| 6 | Domain and Application: the models, commands, parser, mentions, keyword check, queries |
| 7 | Infrastructure: the tables, the `communication` stage, `ClinicContacts`, the masked columns; migration plus script |
| 8 | API: the endpoints, the five permissions, the closed-request rules |
| 9 | Frontend Notes & Communication tab |
| 10 | Optional: email delivery (only if approved; recommended not now) |
| 11 | Verification and docs |

## 7. Module 1: what was built (2026-12-23)

**Domain** (`Domain/Auditing/RequestJournal.cs`, `EventChain.cs`):
- `MedicalRequestEvent`, `MedicalRequestVersion` and `AuditIntegrityCheck`, with the enums `RequestEventCategory`, `EventSensitivity`, `EventChannel`, `ExternalContactKind`, `MessageSource` and `IntegrityFailureKind`.
- **`EventChain`:**
  - `HashOf` hashes length-prefixed fields, then the previous hash;
  - `Link` sets the sequence number, the previous hash and the hash;
  - times are cut to microseconds and the parameters are put into canonical JSON, so a row read back from PostgreSQL (`timestamptz`, `jsonb`) still matches its hash.
- **`ChainVerifier`** walks the rows and reports `Missing`, `OutOfOrder` or `Changed`. **One addition to A4:** an anchor, the head of the last passing check. It catches rows deleted from the end of the chain, and a chain rebuilt from scratch, neither of which a walk alone can see.

**Application** (`Application/Auditing/RequestEvents.cs`, `RequestAuditTrail.cs`):
- **`RequestEventCatalog`:** 27 codes, each with a category, a sensitivity, an English label for search, an access-rail action and a reason list.
- **`RequestEventRenderer`**, the only place that decides what a viewer sees:
  - `IsVisible` decides the Financial and Access rows;
  - `CanRead` lets the outcome be read with view-clearance for results, finalize and clearance documents, and needs view-clinical-documents for the rest;
  - `Render` returns the text keys and display values, and drops the internal ids;
  - `SearchText` holds the label plus the Standard display values only.
- **`RequestEventDraft`** is the write-side record. Its parameters accept only strings, whole numbers, booleans, dates, times, enums and lists of those; anything else, such as a decimal or an object, throws.
- **`EventChannels.Resolve`:** System without a user, WebPortal for the SPA's client, Api for any other client.
- **`RequestVersions`** applies the version rule (v1.0, then +0.1).
- **`AccessLogGrouping`** groups per user, per day on the client's calendar and per action.
- **`AuditListQuery.From`** turns the filters into the store query: calendar days to UTC, paging limited to 1–100, search lower-cased and cut to 100 characters, and an unknown category answers 400.
- **`RequestAuditTrailService`:**
  - the five reads of the contract;
  - each checks the permission first, without reading anything, then the request access (decision 8) and the tab's visibility.
- **Interfaces built in Module 2:** `IRequestJournal`, `IRequestAuditStore`, `IAuditIntegrityStore`, `IAuditIntegrityVerifier`.
- **`AccessEntry`** gets an optional `Journal` draft (E5).

**Permissions:** `medical-requests.view-audit-trail`, `medical-requests.view-access-log` and `audit.verify-integrity`, added the catalog way and granted to no role.

**Tab visibility (E1):**
- the viewer's flag `CanViewAudit` (`audit.view`) became `CanViewAuditTrail`;
- the viewer construction moved to `RequestDetailService.ViewerFor`, so the Audit Trail checks access exactly as the other tabs do;
- `CanViewAccessLog` was added.

**Tests:** 105 new unit tests (1,498 in total).
- **Rendering:** every code against full-clinical, outcome-only and plain viewers, with and without ViewCost and ViewAccessLog. That covers generic text, absent rows, internal ids never sent, name lookups, waive reasons and unknown codes.
- **Search text** and **draft safety**.
- **Channels**, **versions**, **access grouping** and **query rules**.
- **The integrity view:** never "verified" without a stored check.
- **The chain:** untouched and empty chains, a changed row and a changed parameter, a deleted row, reordered rows (with and without recomputed hashes), rows deleted from the end, a rebuilt chain, and the database round trip.
- **Regression:** the existing tab tests are unchanged apart from the E1 test. `AnApprover_…_AndSeesTheAuditTab_OnlyWithViewAuditTrail` now checks that `audit.view` alone doesn't show the tab and ViewAuditTrail does. All 480 integration tests pass.

**Not in Module 1, by design:**
- the stores' journal calls and the version writes in Edit, Confirm Schedule and Reschedule (they need the tables: Module 2);
- the endpoints and service registration (Module 3).

## 8. Module 2: what was built (2026-12-23)

**One change from the plan: journal writes come from the history rows, not from calls in each store.**
- The plan said "the journal calls in every store". Instead, `RequestJournalInterceptor` (a save interceptor) projects the history rows each save adds onto journal rows. The history rows are status changes, detail edits, schedule changes, procedure changes, result changes, document reviews, uploads and cost estimates.
- `JournalProjection` does the projecting, with the same SQL and mapping the backfill uses. So a change reads the same whether it was recorded live or backfilled.
- **Why:** no existing store or command was edited, so the other tabs can't change. And one mapping means live and backfilled rows can't drift apart.
- **Atomic (E3):** the interceptor runs after the save, inside the save's transaction. Every command store saves in a transaction, so if the journal write fails, the command rolls back. A save without a transaction (only the startup cost backfill) is recorded in a transaction of its own; if that fails, the error is logged and the journal backfill adds it at the next start.
- **No duplicates:** each projected row carries a `SourceKey` (`status:123`, `edit:45`, `procedure:{first id}` and so on), unique per client. The chain writer skips keys it already holds, under the chain lock.
- Part B's events, which have no history row, go through `IRequestJournal.Append` and are written with the next save.

**The chain writer** (`JournalWriting.cs`):
- `JournalChain.AppendAsync` takes `pg_advisory_xact_lock(JRNL, clientId)`, reads the head, links and inserts.
- `JournalRows` fills in each row's category and sensitivity from the catalog, the actor's roles at that moment, and the search text (with names looked up).

**Versions** (`RequestVersionSync`):
- run per request under `pg_advisory_xact_lock(RVER, requestId)`;
- adds a version for each submission, edit, schedule confirmation and reschedule that has none yet, in time order;
- live saves and the backfill both call it.

**Channel:**
- `RequestContext` now implements `ICurrentChannel`;
- the API sets it from the token's `client_id` (the SPA is WebPortal, other clients are Api);
- without a user it is System; a user with no channel set counts as Api.

**Access entries (E5):** `AccessLogWriter` writes the AccessLogs row and, when the entry carries a journal draft, the journal row, in one transaction on its own connection.

**The backfill:**
- `IRequestJournalBackfill` runs as a startup task, after the cost backfill.
- Per client, it works in batches of up to 500 missing rows per history kind, each batch in one transaction and oldest first. Then it adds versions for requests whose version-making history has none.
- Backfilled rows get a channel from the actor: System without one, WebPortal otherwise.
- A second run adds nothing.
- Only history that produces an event is selected, so a row that never maps to an event can't stall the loop. For example, the ForReview status is described by its results row.

**Stores:**
- `RequestAuditStore`: list, versions, access-log rows, the date live recording started, lookups, names and roles. Search is an `ILIKE` on `SearchText`, with `%`, `_` and `\` escaped.
- `AuditIntegrityStore`.
- `AuditIntegrityVerifier`:
  - a session try-lock per client, so a second check at the same time gets null (409);
  - walks the chain in batches of 1,000, anchored on the last passing check;
  - stores the result;
  - writes the head hash to the application log.
- These are registered now; Module 3 adds the endpoints.

**Schema** (migration `RequestJournal`, additive only):
- **`MedicalRequestEvents`:** the columns of section 2.
- **Indexes:**
  - unique `(ClientId, ChainSeq)`;
  - unique filtered `(ClientId, SourceKey)`;
  - the list's `(ClientId, MedicalRequestId, OccurredAt DESC, Id DESC)`;
  - the category list's index.
- **`MedicalRequestVersions`:** unique on `(ClientId, MedicalRequestId, Major, Minor)` and on `(…, SourceKey)`.
- **`AuditIntegrityChecks`:** a check constraint ties a failure to its record number and kind.
- **No foreign keys and long keys,** like the other log tables, so entries outlive what they mention.
- **Append-only (E8, Q2):**
  - the migration adds a `PreventLogChange` trigger to each of the three tables;
  - `--migrate` takes UPDATE and DELETE away from the runtime role;
  - [`docs/operations/sql/audit-append-only.sql`](../operations/sql/audit-append-only.sql) does both for an operator: it re-creates a dropped trigger, re-enables a disabled one, and revokes UPDATE, DELETE and TRUNCATE. It changes no data, grants nothing, and is safe to run again.

**The idempotent script** (`dotnet ef migrations script DataProtectionKeys RequestJournal --idempotent`) was generated and reviewed. It creates the three tables, their indexes and triggers, and the history row. It changes no existing data and has no GRANT. The full idempotent script ran twice on a fresh database without errors, and so did the operator script; the second operator run changed nothing.

**Tests:**
- **Database (6 new, 199 in total):**
  - a full lifecycle is journalled live, by its user, with roles, the Api channel, a source key and a hash. Uploads to the draft are left out. The cost snapshots have their rows. Versions run 1.0 to 1.3, and the backfill adds nothing for it;
  - an access entry with a draft writes its journal row; one without a draft leaves the journal alone;
  - the migration goes down and up again on a populated database, through the idempotent script twice. The backfill then rebuilds every row and every v1.0, a second run adds nothing, and the chain verifies;
  - a row changed behind the trigger fails the check at that record as Changed, and the check passes again once the row is restored;
  - a second check while one runs is refused;
  - all three tables refuse UPDATE, DELETE and TRUNCATE to the runtime role, and UPDATE and DELETE even to the owner.
- **Integration:** the log-table standards and the startup task order now include the new tables and the backfill. All 480 pass.
- **Unit:** all 1,498 pass.

## 9. Module 3: what was built (2026-12-23)

**Endpoints** (`Api/Controllers/AuditTrailController.cs`), as in section 18.1 of the detail doc:
- `AuditTrailController` (under `medical-requests.view`):
  - `GET /api/medical-requests/{id}/audit` (category, from, to, q, page, pageSize);
  - `GET .../versions`;
  - `GET .../access-log?page=`.
- `AuditIntegrityController`:
  - `GET /api/audit/integrity` (ViewAuditTrail);
  - `POST /api/audit/integrity/verify` (VerifyAuditIntegrity). It answers `409` with code `check-running`, as `application/problem+json`, while another check runs.
- The controllers hold no rules: the service decides every gate and the rows; the controllers log and answer.

**Gates:**
- A missing ViewAuditTrail, or ViewAccessLog on the access log, answers `404`, as for the Cost tab.
- The refusal is logged as `access.denied` with the route and the missing permission, but not the request id. `AuditOutcome` now carries the missing permission, so the log names the right one.
- Another client's request, a draft and an unknown id all answer `404`, and nothing is logged as viewed.
- The integrity endpoints aren't about a request, so their permission attribute answers `403`.

**Filters:** the query now also refuses `from` after `to`, and a category the answer doesn't list for this viewer (Cost without ViewCost, Access without ViewAccessLog, Communication before Part B). Both answer `400` instead of an empty list that looks like "nothing happened".

**The audit of the audit:**
- Every read writes `audit.viewed` to `AccessLogs` before the answer (fail closed: if the log write fails, nothing is served). The detail is `request {id}: audit trail`, `versions` or `access log`, or `integrity: latest check`, or `integrity check: {outcome}, {n} records` (with `at record {seq} ({kind})` for a failure).
- **One change from the contract's "once per page load":** the server can't see a page load, and a flag sent by the browser could be left out. So `access.audit-viewed` and `access.access-log-viewed` are journalled on the first read by this user in 30 minutes (`RequestAuditTrailService.ViewJournalWindow`, the window the other tabs' views use). `IRequestAuditTrail.ViewEventAsync` decides this through `IRequestAuditStore.ViewLoggedSinceAsync`.
- Versions are logged on every read, not journalled.

**Registration:** `IRequestAuditTrail` is registered with the stores of Module 2. The OpenAPI description and `schema.d.ts` were regenerated: additions only.

**Tests:**
- **Integration (18 new, 498 in total).**
  - **Per viewer:** generic clinical rows, with Cost and Access rows absent and not counted for a plain auditor; every row readable with clinical access, ViewCost and ViewAccessLog; ViewClearance reads the outcome rows.
  - **The response:** names instead of ids, the roles at the time, and the channel.
  - **Filters:** category, Manila calendar days, search (a clinical value never matches), paging and the page-size limit, and the five `400` cases.
  - **Gates:**
    - `404` with a logged refusal that has no id, on all three tab endpoints, and the tab hidden in `visibleTabs`;
    - `403` without `medical-requests.view`;
    - cross-client, draft and unknown ids.
  - **The audit of the audit:** every read is logged, only the first of a visit is journalled, and nothing is served if the log fails.
  - **Versions and access log:** versions newest first with their fields and author; the access log gate, groups and `recordedFrom`, with the cost row not counted without ViewCost.
  - **Integrity:** never verified without a check; a failed check shown; verify passing, failing and running, each logged.
- **Database (1 new, 200 in total):** the real store's category, search, date and paging, with `%` and `_` searched literally; another client reads nothing; the visit lookup.
- **Unit (1 new, 1,499 in total):** the new `400` rules.
- **Frontend:** `tsc`, lint and the 79 tests pass with the new types.

## 10. Module 4: what was built (2026-12-23)

Shared pieces under `frontend/src/components` and `frontend/src/hooks`. None imports from `features/` or from i18n: every text comes in as a prop, so the tab (Module 5) supplies the `medicalRequests.detail.audit.*` keys. All are native controls or buttons, so they work from the keyboard. Each component's decisions sit in a small pure helper with unit tests, because the project tests logic, not rendering, and adds no testing library.

| Piece | What it does |
|---|---|
| `data/FilterBar.tsx` | A category select (with "All"), a date range of two native date inputs that limit each other, and a search applied after a 300 ms pause in typing or at once with Enter. A "Clear filters" button appears when a filter is set. Every change goes back to page 1. It is controlled: the caller keeps the value |
| `data/filterQuery.ts` + `hooks/useFilterQuery.ts` | The filters in the address (`?category=&from=&to=&q=&page=`), so a filtered view can be deep-linked. Changes replace the history entry and keep other parameters and the hash; Back re-reads them. A stale or hand-edited link is cleaned up: a bad day, page, end before start or unknown category is dropped. Before the allowed categories are known, any name-shaped category is kept and the server refuses one the viewer can't use |
| `data/PaginatedTable.tsx` + `pagination.ts` | Server paging over the existing `DataTable` (cards on narrow screens) and `Pager`: "Showing x–y of n" and "Page x of y". It neither sorts nor filters |
| `data/IconLabel.tsx` | The icon and label cell (with an optional second line, e.g. a role); the icon is hidden from screen readers |
| `feedback/IntegrityStatusCard.tsx` + `integrityStatus.ts` | The four states of section 2 (A4): verified with its time and newer records, failed at a named record and kind, not verified yet, and not enabled. "Verify now" appears with the permission, with a busy state and an error line. **"Verified" needs a stored check whose outcome is exactly `Verified`;** anything else, including an outcome this screen doesn't know, is "not verified" |
| `feedback/ChannelBadge.tsx` + `channelBadges.ts` | Web Portal, System, API, and later Clinic Portal and Mobile App, each with a colour and an icon. An unknown channel is shown plainly. An optional line under the badge carries Part B's "Recorded on behalf of … via …" |

**Changes to existing pieces:**
- **`StatusBadge`** gained an optional `icon` in place of the dot. Without it, it renders exactly as before.
- **`DataTableCard` doesn't exist in this repository** (the spec's prerequisites named it). `PaginatedTable` is built on `DataTable` and `Pager`, and the tab puts it in a `Panel`, as the other tabs do.

**Checks:** type check, lint and build pass. The frontend tests are 94, 15 of them new (paging, the address codec, the integrity state, the channel looks). Nothing in the existing tabs uses the new pieces yet.

## 11. Module 5: what was built (2026-12-23)

The Audit Trail tab at `/medical-requests/{id}/audit-trail`, under `frontend/src/features/medical-requests/detail/tabs/audit/`.

| Piece | What it does |
|---|---|
| `AuditTrailTab.tsx` | The layout registry (`default`: the event list in the main column; Version History, Access Log and integrity in the side column). Each section loads on its own, so one failing leaves the others on screen |
| `sections/AuditTrailTableSection.tsx` | Title, subtitle, `FilterBar` and `PaginatedTable`: Date & Time, Action / Activity (category icon and label; "From earlier history" for backfilled rows), Details, Performed By (name and roles at the time, or "System"), Channel / Source (`ChannelBadge`, with "Recorded on behalf of …" for Part B) |
| `sections/VersionHistorySection.tsx` | Version, Changes / Updates, By, Date & Time, newest first, as a compact table for the narrow column |
| `sections/AccessLogSection.tsx` | Only with ViewAccessLog (from the session; the API checks again). One line per user, day and action; five lines, then "Show all" pages through the rest, 10 a page. "Recorded since {date}" |
| `sections/IntegritySection.tsx` | `IntegrityStatusCard` with the stored check; "Verify now" with VerifyAuditIntegrity. A 409 `check-running` says another check is running |
| `services/` | `auditTrailService`, `versionsService`, `accessLogService`, `integrityService`, gathered in `AuditServices` so the page can take mocks; `auditMocks.ts` holds a request that went through the whole lifecycle |
| `auditText.ts` | Fills `events.{code}.label / detail / generic`. **A `.generic` detail key always shows the generic text, whatever parameters came with it.** Dates, times, field names, clearances, stages and amounts are formatted here; a shorter form is used when an optional value is absent, and an unknown code shows "Other activity" rather than a raw key |
| `useAuditTrail.ts` | The list's filters live in the address; another page or filter keeps the rows on screen, dimmed. A filter the server refuses (400) is dropped from the address and the list loads again, with a note |
| `i18n/audit.en.ts` | Every text, under `medicalRequests.detail.audit.*` |

**How it loads:**
- **When:** the tab's hooks run inside the tab, so they run only while it is open, and the filters are read from the address each time it opens.
- **Refresh:** each read is access-logged, so there is no polling and no reload on returning to the window. A reload after an action raises a key, and the list, versions and access log load again.
- **The footer:** "Download Audit Trail (PDF)" prints the tab (`TODO(pdf)`). Filters, paging and buttons aren't printed.

**Changes to existing code:**
- `RequestDetailPage.tsx`: the `audit-trail` branch, an `auditServices` prop, and the refresh key in `reload`. The other tabs' branches are unchanged.
- `footerPdf.ts`: the `audit-trail` entry.
- `i18n/detail.en.ts`: `audit: auditTabEn`.
- `services/http.ts`: an optional `base` on a request, for `/api/audit/integrity`. It defaults to `/api/medical-requests`, so every existing call is unchanged.
- `auth/permissions.ts`: `medical-requests.view-access-log` and `audit.verify-integrity`, so the tab can decide what to show.

**Checks:** type check, lint and build pass. The frontend tests are 106, 12 of them new (the event texts, including that a `.generic` key never shows parameters).

## 12. Module 6: what was built (2026-12-23)

The communication model, its commands and its queries. Nothing is reachable yet: the services are registered, stored and exposed in Modules 7 and 8.

| Piece | What it does |
|---|---|
| `Domain/Communication/Communication.cs` | The B1 model: threads, participants, messages, revisions, attachments, mentions, note items, reads and in-app notifications. A thread's sensitivity can only be raised; a message is editable by its author (or recorder) for 15 minutes, keeping each earlier text as a revision; a retracted message keeps its body in the database. Only an action note item can be marked done |
| `Application/Communication/MessageText.cs` | The B2 format, parsed on the server to a tree of paragraphs, lists and spans (text, bold, italic, link, mention), never HTML. Nesting stops at two levels; an unclosed marker is text; only `https`, `http` and `mailto` links are kept; a mention of someone who may not be mentioned stays plain text |
| `CommunicationRules.cs` | Who sees a thread (a Clinical thread needs view-clinical-documents and is otherwise absent), closed-request rules (B8), unread counts, mention eligibility, the clinical keyword warning, the error codes, and the three ids-only outbox events |
| `CommunicationCommands.cs` | Create and update a thread; post, record (on behalf of a clinic contact or crew member), edit and retract a message; mark read; create (also from a message), update and complete a note item; Send Update to Crew, Notify Approver, Broadcast. Each checks permission, sensitivity and status, writes a journal row without any text, and writes an outbox event where B6 says so |
| `CommunicationQueries.cs` | Threads with unread counts per audience, messages 30 a page (up to 100), note items by kind with counts, the user's mentions, and System Notifications rendered from the journal (B9) |

**Decisions made in this module:**
- **A note item carries the sensitivity of the thread it came from.** Without it, a key note copied from a Clinical thread would show to readers without clinical access.
- **Administrator access** (closing or reopening a thread someone else started, raising its sensitivity) is the thread's creator or `users.manage`.
- **Idempotency keys** on new threads, messages and note items. A repeat returns the first result as `Replayed`.
- **A read is journalled once per 30 minutes** per user and thread. Without the limit every poll would add a row. The row carries the thread id as an internal parameter that is never sent to the screen.
- **Outgoing actions start their thread** ("Updates to crew", "Approver updates") when the request has none. Broadcast and Notify Approver with nobody to send to return 409 `no-recipients`.
- **A recorded message** must name a contact that fits the thread (a clinic contact in a Clinic thread, a crew member in a Crew thread), a source of Email, Phone or In person, and a received time no later than five minutes from now.
- **Starting a Clinical thread** needs view-clinical-documents.

**Changes to existing code (E2, approved at Module 0):**
- `RequestViewerContext` gains `CanViewCommunication`; the `notes` tab needs it. Users without the permission no longer see the tab; it was a placeholder until now.
- `Permissions.cs`: the five new permissions, granted to no role.
- `RequestEvents.cs`: twelve `communication.*` codes and their parameters, plus the internal `threadId`. The Communication category stays out of the Audit Trail until Module 8.

**Checks:** backend unit tests 1,613 (114 new), integration 498 and database 200 pass. The tab tests now expect `notes` only with the permission, and every other tab is unchanged.

## 13. Module 7: what was built (2026-12-23)

The communication tables, their stores and the services' registration. There are no endpoints yet (Module 8).

**Schema** (migration `Communication`, additive except for one check constraint):
- **Ten new tables:** `ClinicContacts` (E7) and the nine of B1.
- **Every reference includes `ClientId`,** so the database refuses a link to another client's row. That covers the request, thread, message, user and clinic, and a message file's `(client, request, attachment)`, so the file must belong to the thread's request.
- **A contact participant's id has no foreign key.** It points at `ClinicContacts` or `CrewMembers` according to its kind, and the store checks it.
- **Indexes:**
  - threads by request and creation time;
  - messages by thread and id (paging and polling) and by thread and creation time;
  - note items by request, kind and time;
  - reads unique per user and thread;
  - notifications by user and request, plus a filtered index of a user's unread ones;
  - unique filtered idempotency keys on threads, messages and note items;
  - one participant row per person per thread;
  - a file on one message only.
- **Check constraints:**
  - a closed thread has its time and closer;
  - a participant is exactly a user or a contact;
  - a recorded message has a contact, a received time and a source of Email, Phone or In person, and a posted message has none of them;
  - retraction and done states have both time and user;
  - only actions have an assignee, a due date or a done state;
  - text is never blank.
- **`CommunicationMessageRevisions` is append-only:** the `PreventLogChange` trigger, as for the document reviews.
- **The one change to an existing table:** the `MedicalRequestAttachments` stage check now allows `communication`. `DocumentStage.All` (the document stages every tab uses) is unchanged; the new `DocumentStage.Stored` is what the column may hold.
- **The outbox has no foreign key from messages,** so a future clean-up of delivered outbox rows can't be blocked.

**The idempotent script** (`dotnet ef migrations script RequestJournal Communication --idempotent`) was generated and reviewed. It creates the ten tables, their indexes and the trigger, replaces the stage check, and adds the history row. It changes no existing data and has no GRANT; the runtime account's rights come from `--migrate`'s grant step, as for every table.

**Stores** (`Infrastructure/Communication/CommunicationStores.cs`):
- `CommunicationStore` / `CommunicationSession`: one transaction per command. A row a command changes is read `FOR UPDATE`, so two edits of one message queue and the second sees the first's version. An idempotency key takes a transaction lock first, so a retry racing the first attempt finds its row instead of hitting the unique index. Marking read locks per user and thread.
- **Mentions** use the same rule as opening the request: `medical-requests.view`, and either its creator or an approver once it's submitted (since IM-232 also whoever is named on its approvals or escalations: section 17). Then view-communication, then clinical access for a Clinical thread.
- **Approver recipients** are active users with approve and view.
- **Allowed contacts** are an active contact of the request's clinic, or the request's own crew member.
- **Usable files** are this request's `communication`-stage files that are not deleted and are on no message.
- `CommunicationReadStore`: threads with their last activity, participants with names (a contact's title, a crew member's position), unread rows after each user's marker, message pages (`before`, `after`, `hasOlder`), recorded contacts' names, files, and delivery state from the outbox. System Notifications are the journal's Request, Approval, Scheduling, Examination and Documents rows, at most 500.
- The journal and outbox have no client filter, so the stores name `ClientId` explicitly.

**Masking (E6):** the change history shows `Body`, `Text` and `Subject` as "(changed)". `Subject` was added beyond E6: a Clinical thread's subject is free text too.

**Demo data (E7):** the demo clinic seeder adds two contacts to HealthFirst and one each to WellCare and MetroHealth, all fictional with `.example` addresses. A contact dropped from the list is made inactive, never deleted.

**Tests:**
- **Database:** 6 new, 206 in total.
  - A conversation on the runtime account: mentions only for eligible users, unread counts, one read row per visit, edit with a revision, a stale edit refused, retract, a note item from a message (refused once it's retracted), a Broadcast queued with an ids-only outbox row and a notification.
  - The body appears nowhere in the change history, journal or outbox, and every command has its journal row.
  - A retried key stores once.
  - A recorded phone message shows its contact and recorder; another clinic's contact and a draft-stage file are refused.
  - A Clinical thread is absent without clinical access.
  - Revisions refuse UPDATE and DELETE even to the owner.
  - The migration goes down and up again on a populated database through the idempotent script, twice, with existing data unchanged.
- **Existing test change:** Module 2's migration test now expects every migration to be re-applied, not exactly one, because `Communication` comes after `RequestJournal`.
- **Unit and integration:** unchanged, 1,613 and 498, all passing. The database standards tests (ClientId in every reference, filters, PascalCase, audit fields) cover the new tables.

## 14. Module 8: what was built (2026-12-23)

The Notes & Communication endpoints, the message files, and the Communication category in the Audit Trail.

**Endpoints** (`Api/Controllers/CommunicationController.cs`; no business logic, every rule in the services):
- Threads: `GET`/`POST /api/medical-requests/{id}/threads`, `PATCH /api/threads/{threadId}` (subject, sensitivity, close and reopen).
- Messages: `GET`/`POST /api/threads/{threadId}/messages`, `POST /api/threads/{threadId}/read`, `PATCH /api/messages/{messageId}`, `POST /api/messages/{messageId}/retract`.
- Note items: `GET`/`POST /api/medical-requests/{id}/note-items`, `PATCH /api/note-items/{itemId}`.
- Outgoing updates: `POST /api/medical-requests/{id}/updates/crew`, `/notify-approver`, `/broadcast`. Each writes an ids-only outbox row and shows "Queued".
- Mentions and notifications: `GET /api/medical-requests/{id}/mentionable-users?q=&threadId=&sensitivity=`, `GET /api/me/notifications?requestId=`, `POST /api/me/notifications/{id}/read`.
- **Beyond §19 of the contract:**
  - `GET /api/medical-requests/{id}/system-notifications`;
  - `POST /api/medical-requests/{id}/message-files` (multipart, with a document type), and `GET .../message-files/document-types`;
  - `GET /api/messages/{messageId}/attachments/{attachmentId}/content`.
- **Status codes:**
  - Without view-communication, the answer is 404, so the tab's existence isn't revealed. Without a write permission, it is 403.
  - Both are logged as `access.denied` with the route and the permission, never the request id.
  - A closed request answers 409 `request-closed`, logged with the request and the command.
  - A stale version answers 409 `stale`.
  - Every create takes an `Idempotency-Key`. A replay answers with `Idempotent-Replayed: true`.

**Message files:**
- Uploaded per request, at stage `communication`, never "included in request". The upload checks, scanner, storage keys and file-name cleaning are the documents tab's own. At most 200 per request.
- The document type must be active and readable by the uploader, so a user without clinical access can't upload a clinical type.
- **Only their uploader can attach them.** A clinical type goes only in a Clinical thread.
- Read only through the message that carries them. An unattached file, a hidden thread or a retracted message answers 404. A clinical file is refused without clinical access. Each read is in the access log (request, message and attachment; never the file name with the crew member).
- The duplicate check spans every stage, because of the existing unique index on a request's active files.

**Changes to existing code (approved at Module 7):**
- Every existing attachment read and count leaves out `communication`-stage files:
  - `AttachmentStore`: the draft count, the active set, the user's own files;
  - `DocumentReviewStore`: the documents, one attachment, the active set on upload;
  - `RequestDetailStore`: the included attachments and one of them;
  - `RequestFinalizationStore` and `RequestResultsStore` documents, `StageDocumentStore` counts and active set, `SubmissionStore` included ids;
  - the journal projection's upload rows.
  
  The other tabs' answers are unchanged.
- **The Audit Trail shows the Communication category** (planned since Module 0). Recorded messages show "on behalf of" the contact's or crew member's name, with the source.

**A fix found while testing:** Notify Approver notified approvers who can't view communication. Recipients of outgoing updates now go through the same eligibility rule as mentions: view-communication, and clinical access for a Clinical thread.

**Not built here:**
- **No access-log row for document reads.** The existing document-content endpoint doesn't write `access.document-viewed` to the journal (a gap since E5). Noted, not changed.
- **Unattached message files are kept.** They are never served; cleaning them up is a follow-up.

**Tests:**
- **Unit:** 7 new, 1,620 in total.
- **Integration:** 20 new, 517 in total (`CommunicationEndpointTests`, on an in-memory world). They cover:
  - every command, and idempotent replay;
  - recorded messages; mentions and the picker;
  - a clinical thread being absent;
  - outgoing updates queued with an ids-only outbox;
  - note items; the XSS tree; the length and file limits; message files;
  - the closed-request rules with their log details;
  - stale versions; another client's request; the 404s without the permission;
  - the Audit Trail's twelve codes with "on behalf of".
- **Database:** 3 new, 209 in total. They cover:
  - a message file kept out of the Documents tab, the included documents and the journal, attachable by its uploader only, and served through its message until it is retracted;
  - a clinical file only in a Clinical thread, absent without clinical access;
  - notifications marked read by their user once; the picker's search with a literal `%`; contact names.
- **Existing tests changed:** the Audit Trail's category list and its unit test now include Communication, and the `category=Communication` bad-request case is gone.
- **OpenAPI:** regenerated; the frontend type check, lint and 106 tests pass.

## 15. Module 9: what was built (2026-12-23)

**The tab** (`frontend/src/features/medical-requests/detail/tabs/communication/`), shown for `notes`:

- `NotesCommunicationTab.tsx` and `communicationTab.css`: three columns (conversations, the open thread, notes and side panels); two columns under 1200 px, one under 760 px.
- `threads/`: `AudienceFilters` (All, the four audiences with unread counts, System Notifications), `RecentThreads`, `NewThreadDialog` (subject, audience, sensitivity, the clinic contacts or crew member, team members, first message; one idempotency key per dialog).
- `messages/`: `ThreadView` (opens at the newest message, follows new ones unless the reader scrolled up, loads older pages at the top or with a button), `MessageItem` (source badge "via Phone" with "Recorded by …", edited, retracted, Queued, the clinical flag; menu: Mark as key note / action / decision, Edit within 15 minutes, Retract), `AttachmentChip`, `Composer`, `RecordExternalToggle`, `ThreadDetailsMenu` (details, rename, close or reopen, make Clinical).
- `notes/`: `NotesActionsDecisionsPanel` (filter by kind with counts, open actions first by due date, Overdue, done in place, link back to the message) and `NoteItemDialog`.
- `side/`: `MentionsPanel`, `CommunicationOptions` (Send Update to Crew, Notify Approver, Broadcast to Team; disabled on a closed request) and `SystemNotifications` (the audit rows with the Audit Trail's texts).
- `services/`: one file per area (threads, messages, note items, notifications, outgoing updates, people, message files) behind `CommunicationServices`, so tests and demos can swap them. There is no communication-log service: the footer prints (`TODO(pdf)`).
- `useCommunication.ts`: the state. Threads, notes and mentions load together; System Notifications load when first shown. The open thread is polled every 30 seconds while it is open and the browser tab is visible, only `after` its newest message; coming back to the window refreshes (`useRefreshOnReturn`); sending refreshes at once. A message being sent shows straight away and is removed if sending fails, and the text and files go back into the box with the reason. A thread is marked read once per newest message.
- `conversation.ts`: the rules without a screen (filtering, merging pages and polls, unread counts after a read, who a message can be recorded from, note order, overdue, received-at), tested in `conversation.test.ts`.

**Shared pieces** (`frontend/src/components/communication/`): `RichTextComposer`, `RichTextView`, `UnreadBadge` and `richText.ts`. The spec names `shared/components`; this repository keeps shared components in `src/components`, so they are there, with no feature imports. `documentSource` writes a parsed body back in the small format, so editing a message or saving a note keeps its formatting.

**Behaviour worth knowing:**

- **The clinical keyword notice** shows under the composer in a Standard thread when the text matches the server's keyword list. It does not block sending.
- **Recording** is offered in Clinic and Crew threads to holders of RecordExternalMessage: the contact, Email / Phone / In person, and when it was received (not in the future). Mentions are off while recording.
- **Files** are uploaded as they are chosen, with a document type (clinical types only in a Clinical thread), at most 5 a message, and are viewed or downloaded through their message's endpoint with the existing document preview.
- **Closed requests (B8):** a notice; only Internal Team threads take posts; recorded messages and notes are still allowed; the outgoing options are disabled.
- **The 403 text** is the tab's own: the shared one names another feature.
- **The assignee picker** offers the viewer first as "(me)": the people search leaves the viewer out, which is right for mentions but not for actions.

**Existing code changed:**

- `RequestDetailPage.tsx`: the `notes` tab renders the new tab (it showed "coming soon"); a `communicationServices` prop like the other tabs'.
- `footerPdf.ts`: a `notes` entry, "Download Communication Log (PDF)", printing.
- `useDocumentViewer.tsx`: its service parameter is widened to `Pick<RequestDetailService, 'documentContent'>` (type only), so message files reuse the preview.
- `auth/permissions.ts`: the six permissions the tab checks.
- `i18n/detail.en.ts` registers `communication.en.ts`; `i18n/audit.en.ts` and `auditText.ts` gained texts for the 12 communication events and their values (audience, kind, changes, source, file and mention counts). Without them the Audit Trail showed "Other activity".
- Backend: `PersonView` gained `ContactId`, and `GET /medical-requests/{id}/contacts` lists the clinic's contacts and the crew member to writers (PostMessage or RecordExternalMessage). Without it the tab could not record a reply or start a Clinic or Crew thread. One integration test covers it.

**Tests:** frontend 133 (conversation rules, the communication audit texts, `documentSource`); type check, lint and build pass. Backend: the contacts endpoint test; full runs from Module 8 otherwise unchanged.

**Browser check (dev request IMC-REQ-2026-001929, Administrator):** an Internal Team thread and a reply (bold, the clinical notice, the server's clinical flag); a decision marked from the message; an action added, assigned, past due (Overdue), then done; a Crew thread with a reply recorded from the crew member by phone ("via Phone", "Recorded by …"); Send Update to Crew shown as Queued; the Audit Trail lists each step in words without message text; System Notifications list the request's steps; one column on a phone-width screen; Documents and Overview unchanged. Two bugs were found and fixed during the check: ticking an action done sent only `done` (the update replaces the text, assignee and due date, so all three are now always sent, and the type requires them), and the note dialog's title read "Add a action".

**Not checked in the browser:** the Clinic thread (the dev clinic has no active contacts), mentions (no other user holds the communication permissions: they are granted to no role), file attachments, and a user without clinical access. The API tests cover these.

## 16. Module 11: verification (2026-12-23)

**CI checks, run locally:**
- Backend: no vulnerable packages; Release build clean; unit 1,620, integration 518, database 209 pass; no model change without a migration.
- Frontend: `npm audit` clean; regenerated API types identical to the committed ones; lint clean; 133 tests; build passes. (The bundle-size warning predates this task.)

**Manual check in the browser (dev request IMC-REQ-2026-001929, Administrator):**

| Check | Result |
|---|---|
| Internal message, with formatting | Passed (Module 9) |
| Recorded reply via Email with an attachment | Passed in the Crew thread and, after the demo clinic seed was run on the dev database, in a **Clinic** thread: the contact Jose Bautista was offered and ticked, the reply shows as his, "via Email", "Recorded by …", the Appointment Confirmation opens through its message's endpoint, and the Audit Trail reads "Recorded a message received in the Clinic thread (Email)", "Recorded on behalf of Jose Bautista via Email" |
| The duplicate-file rule | A file identical to one already on the request is refused ("This file is already attached.") |
| Decision from a message; action assigned and completed | Passed (Module 9) |
| Send Update to Crew | Shown as Queued |
| Clinical thread | Created; lock and Clinical badge; no clinical-keyword flag inside it; only non-clinical document types offered in Standard threads |
| Script and link injection | `<script>`, `<img onerror>` and a `javascript:` link shown as text; the https link kept with `noopener noreferrer`; nothing ran |
| Edit within the window; after it; retract | Edit saved and marked "(edited)", links kept; after 15 minutes the server refuses (409, "Messages can only be edited for 15 minutes after posting.") and Edit is gone from the menu; retract shows "Message retracted" |
| Audit Trail | Every step listed under Communication in words, without message text; the category filter and text search work; the access log shows views, creations, edits and reviews; Verify now: "complete and tamper-evident" |

**Fixed during the check:**
- `ARecordedMessage_NamesTheContact_TheRecorder_AndTheSource` expected the author without `ContactId` (added in Module 9).
- A 400's own messages are shown (the upload chip read "One or more validation errors occurred.").
- After a refused late edit, the message reloads and the edit box closes.

**Not checked by hand, and why (each is covered by the API or database tests):**
- **Mention the HR Manager; a non-clinical user can't see a Clinical thread; the access log hidden without ViewAccessLog:** at the time no other role held the permissions. Checked since: section 17.
- **Integrity failing after a deliberate change in the dev database:** not done, to leave the dev data alone; the database tests change, delete and reorder rows and see each one caught.
- **Versions after an edit or reschedule:** not changed on the dev request; covered by the version tests.
- **Another company's request:** covered by the endpoint tests (404).
- **Print of each tab:** the print dialog can't be driven from the browser pane; the print styles were reviewed.

## 17. Grants to roles (IM-232, approved 2026-12-25)

| Permission | Roles, besides Administrator |
|---|---|
| ViewCommunication, PostMessage | Medical Officer, Crewing Officer, HR Manager, Manning Manager, Team Lead, Operations Head, Clinic Coordinator |
| ManageNoteItems | Medical Officer, Crewing Officer, HR Manager |
| RecordExternalMessage | Medical Officer, Crewing Officer, Clinic Coordinator |
| SendExternalUpdate | Medical Officer, Crewing Officer |
| ViewAuditTrail | Medical Officer, HR Manager |
| ViewAccessLog, VerifyAuditIntegrity | none, on purpose: who looked at a medical request is itself sensitive |

- **Where:** `SystemRoles.cs`. `SystemRoleSync` applies them to every client when the API starts. No migration. Viewer gets none.
- **What stays the same:** who can open a request (decision 8, widened by X-7). Costs and clinical details stay hidden in the audit trail without their own permissions, and Clinical threads still need `view-clinical-documents`.
- **Mentions follow X-7 too:** `MentionCandidatesAsync` used the older rule (creator or approver of requests). It now also counts people named on an approval or escalation of the request, by name or role, and CCs. The picker, notifications and action assignees all use it. A person named in an older message as plain text may now show as a mention there; they aren't notified again.
- **Tests:** the grants (unit), the seeded permissions, and who can be mentioned before and after an escalation and a cancellation (database).

**Browser check (dev, 2026-12-25), nothing posted:**

| User | Result |
|---|---|
| Test Medical Officer | IMC-REQ-2026-001934: both tabs, all communication buttons; the picker offers only the HR Manager (named by an escalation); no access log or integrity run. IMC-REQ-2026-001929: its Clinical thread isn't listed, and Clinical isn't offered for a new thread |
| Test HR Manager | IMC-REQ-2026-001934: both tabs, New Thread and Add; no crew update or approver notice; no access log or integrity run. IMC-REQ-2026-001929: its Clinical thread isn't listed |

**Found and fixed:** the tab showed "Broadcast to Team" to anyone with PostMessage, but the server needs SendExternalUpdate, as in B8. The five approver roles saw a button that answers 403. The Communication Options panel now shows only with SendExternalUpdate.

**Still open: 13 permissions only Administrator holds.** `submit`, `schedule`, `upload-documents`, `track-examination`, `view-clinical-documents`, `record-results`, `view-clearance`, `finalize`, `verify-documents`, `view-sla-analytics`, `view-cost`, `edit` and `withdraw-change-request`. The notes say administrators assign them, but no screen or endpoint edits a role's permissions. They need their own proposal before go-live; the medical officer should confirm the clinical ones.
