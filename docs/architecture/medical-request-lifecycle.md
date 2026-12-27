# Medical request lifecycle: overview

This page explains how a medical request moves from a draft to a final clearance. It covers who may act at each step, what each user sees and what the system records along the way.
The decisions behind each part, the full API contracts and the verification records are in two longer documents:

- [Create Medical Request (drafts and submission)](medical-request-draft.md): the data model, Steps 1–5 and submission.
- [Request Full Details](medical-request-detail.md): the detail page and every stage after submission. Sections 9 to 13 cover one stage each.

When this page and those documents disagree, the code wins. Please fix whichever document is wrong.

## 1. Statuses

```
                        submit                approve               confirm schedule
  Draft ───────────────────────► PendingApproval ───────► Approved ───────────────────► Scheduled ◄──┐
                                       │                                                   │       │ reschedule
                                       │ reject                                            │       └─┘
                                       ▼                                                   │ check in
                                    Rejected (closed)                                      ▼
                                                                                       InProgress  (update progress)
                                                                                           │
                                                                                           │ record results
                                                                                           ▼
                                                                                       ForReview   (correct results)
                                                                                           │
                                                                                           │ finalize (Cleared, Conditionally
                                                                                           │ Cleared or Not Cleared)
                                                                                           ▼
                                                                                       Completed (closed)

  Cancelled (closed): Cancel, from PendingApproval, Approved or Scheduled (medical-request-actions.md).
  Edit Request changes five details while PendingApproval and keeps the status.
```

| Status | Screen name | Set by | Notes |
|---|---|---|---|
| `Draft` | Draft | the wizard | Not counted on the dashboard. |
| `PendingApproval` | Pending Approval | Submit (Step 5) | Submitters can't approve their own request. The creator can edit five details here (Edit Request); the status stays. |
| `Approved` | Approved | Approve | The SLA clock starts here. |
| `Rejected` | Rejected | Reject | Closed. The clinic slot is released. |
| `Scheduled` | Clinic Scheduled | Confirm Schedule; Reschedule keeps it | The number of reschedules is capped. |
| `InProgress` | Medical Examination | Check-in | Update Progress records each procedure. |
| `ForReview` | Results & Clearance | Record Results | Results can be corrected here (Correct Results). A request whose outcome is Pending Further Evaluation can't be finalized. |
| `Completed` | Fit-to-Work / Final | Finalize | Closed. The SLA clock stops. One status covers all three outcomes; the outcome is stored with the results (decision F1). |
| `Cancelled` | Cancelled | Cancel | Closed. Allowed from Pending Approval, Approved or Scheduled, by the creator (with `create`) or an approver, with a reason. The clinic slot is released. Requests cancelled before this feature have no cancellation record. |

**Closed requests are read-only (F2).** A request is closed when its status is Completed, Rejected or Cancelled (`MedicalRequest.IsClosed`).
- Every write endpoint refuses a closed request with 409 `request-closed`.
- The access log records the refusal as `medical-request.closed-change-refused`.
- The page shows a "Closed" chip and no action buttons.

**Expired is not a status (F5).** A finalized clearance shows Expired once its Valid Until date has passed in the client's time zone. The page works this out each time it loads; nothing is stored or scheduled.

## 2. Permissions

Each step's endpoints check one permission. The page shows a button only when the server lists the action as allowed for this user.

| Permission | What it allows | Administrator | Medical Officer | Crewing Officer | Viewer |
|---|---|:-:|:-:|:-:|:-:|
| `medical-requests.view` | open the module and a request's detail page | ✓ | ✓ | ✓ | |
| `medical-requests.create` | the wizard: drafts, lookups, attachments; editing and cancelling one's own request | ✓ | ✓ | ✓ | |
| `medical-requests.submit` | submit a ready draft | ✓ | ✓ | ✓ | |
| `medical-requests.approve` | approve or reject; cancel any request they can open | ✓ | ✓ | | |
| `medical-requests.schedule` | confirm the schedule (asking to reschedule is `request-reschedule`) | ✓ | ✓ | ✓ | |
| `medical-requests.upload-documents` | upload documents after approval | ✓ | ✓ | ✓ | |
| `medical-requests.track-examination` | check-in, update progress | ✓ | ✓ | ✓ | |
| `medical-requests.record-results` | record and correct results | ✓ | ✓ | | |
| `medical-requests.view-clinical-documents` | read clinical documents, per-test results and restriction details | ✓ | ✓ | | |
| `medical-requests.view-clearance` | see the outcome, the clearance, its validity and the certificate | ✓ | ✓ | ✓ | |
| `medical-requests.finalize` | finalize and release; also needs outcome access (view-clearance or view-clinical-documents) | ✓ | ✓ | ✓ | |

Administrator holds every permission by definition. The other standard roles are in `SystemRoles.cs`. The approver and escalation roles aren't in this table.

**The 22 grants of 2026-12-25.** Until then only Administrator could submit, verify documents (so nobody else could approve either), schedule, record or release. The other five of the 13 permissions:

| Permission | Roles, besides Administrator |
|---|---|
| `verify-documents` | Medical Officer |
| `edit` (after approval) | Medical Officer, Crewing Officer |
| `view-cost` | Crewing Officer (chooses the clinic), HR Manager (approves the changes) |
| `view-sla-analytics` | Medical Officer, HR Manager, Operations Head |
| `withdraw-change-request` | none, on purpose: an approver can reject one |

- **Finalize** isn't with HR, as F8 suggested: the HR Manager acts only on requests that name them (others they may only read, since 2026-12-26). The Medical Officer may record results and finalize the same request (as R2 allows the approver to record), so a company with one medical officer isn't blocked.
- **`view-clearance`** isn't with HR, as R3 suggested: everything the HR Manager approves comes before the results.
- **The Clinic Coordinator doesn't record check-ins yet:** they open only requests that name them.
- **To confirm by the medical officer before go-live:** `record-results`, `view-clinical-documents`, `view-clearance` and `finalize`.
- **How they are applied:** `SystemRoles.cs`, at every start of the API. No screen edits a role's permissions; an administrator can only give users roles.
- **Browser check on dev, 2026-12-25 and 26 (IMC-REQ-2026-001935), passed from creation to release without an Administrator:** the Crewing Officer created, submitted, confirmed the schedule, checked in, recorded progress and finalized; the Medical Officer verified the documents, approved and recorded the results. The Crewing Officer saw the clearance but neither the test results nor the examination report. That test Medical Officer also holds HR Manager and the dev-only Document Reviewer role, so only `SystemRolesTests` shows that Medical Officer alone may verify.
- **Found in that check:** the check-in dialog still said the request can't be cancelled afterwards, which X-6 changed (fixed 2026-12-26). Recorded results could be corrected only through the API; Correct Results was added on 2026-12-27 ([medical-request-detail.md](medical-request-detail.md), 12.11).

**Who can open a request (decision 8).** Every request is scoped to the user's company. Within it:
- a user who can **approve** (`medical-requests.approve`: Administrator and Medical Officer) can open **any submitted request**;
- everyone else, including the Crewing Officer, can open and act on **the requests they created**, those that name them on an approval or escalation, and those they are the responsible person of;
- with `view-team` or `view-all`, they can also **read** their team's or all submitted requests, without acting on them ([medical-request-tracking.md](medical-request-tracking.md), decisions 1 and 10, with the roles that hold these);
- a draft opens only for the user who created it.

Any other request answers 404, never 403, so its existence isn't revealed. This includes a request from another company.

## 3. Data sensitivity

There are three levels. The server applies them: restricted data is left out of the response, not hidden by the browser.

| Level | What it covers | Who sees it | Others see |
|---|---|---|---|
| **Standard** | request details, the schedule, procedures and their status, standard documents | anyone who can open the request | — |
| **Outcome** (Clearance) | the overall medical result, the clearance, Valid Until, the readiness and the clearance certificate | `view-clearance` or `view-clinical-documents` | the stage and dates, without the outcome |
| **Clinical** | clinical documents (clinic reports), per-test results and values, restriction details | `view-clinical-documents` | the document type and date only, with a "restricted" row |

Document types carry their level (`DocumentSensitivity`: Standard, Clinical or Clearance).

What gets audited:
- every page load: `medical-request.viewed`. A tab endpoint (Overview, Request Details, Documents) writes one only if this user has none for the request in the last 30 minutes;
- every page of the My Requests list: `medical-requests.listed`, with the crew members shown and never the search text;
- every overview that returned clinical data: `medical-request.clinical-results-read`;
- every attempt to read a clinical document without access: `medical-request.clinical-document-refused`;
- every document opened or downloaded: `attachment-viewed` or `attachment-downloaded`.

Each stage's refusals have their own events: `submit-refused`, `schedule-refused`, `examination-refused`, `results-refused`, `finalize-refused`, `closed-change-refused`, and `access.denied` for missing permissions.

Logs and outbox payloads carry ids, codes and dates only. File names, result values and restriction text never appear in them.

## 4. Outbox events

Each command writes its outbox message in the same transaction as the change. The [outbox dispatcher](outbox-dispatcher.md) then tells the right people in the app; its section 2 lists who, for these and the Communication tab's messages. Clinics (`TODO(clinic-integration)`) and crew members (`TODO(crew-notifications)`) are not reached yet.

| Event | Written by | Payload (ids, codes, dates) |
|---|---|---|
| `MedicalRequestSubmitted` | Submit | request, client, clinic, crew, submitter, time, attachment ids |
| `MedicalRequestApproved` | Approve | request, client, crew, approver, time |
| `MedicalRequestRejected` | Reject | request, client, crew, rejecter, time |
| `MedicalRequestScheduled` | Confirm Schedule | request, client, crew, clinic, appointment date, start time, time zone, confirmer, time |
| `MedicalRequestRescheduled` | Reschedule | the old and new clinic, date and time, plus who and when, and the approved change request's id |
| `MedicalRequestCheckedIn` | Check-in | request, client, crew, clinic, time, who |
| `MedicalRequestProgressUpdated` | Update Progress | request, client, crew, each procedure's kind, status and reason code, who, time (never a test's name) |
| `MedicalClearanceRecorded` | Record Results, Correct Results | request, client, who, time (never the outcome, nor whether it is a correction) |
| `MedicalRequestCompleted` | Finalize | request, client, crew, who, time (never the outcome) |
| `MedicalRequestCancelled` | Cancel | request, client, crew, the status it left, reason code, who, time, the approved change request's id (never the note) |
| `MedicalRequestEdited` | Edit Request | request, client, crew, the changed fields' names, who, time, the approved change request's id (never the values) |

Finalize also writes the crew member's current clearance to `CrewMedicalClearances` (F3): one current row per crew member and purpose. The previous row is marked superseded in the same transaction.

## 5. The detail page's Overview, by stage

`GET /api/medical-requests/{id}/overview` answers a **layout** and its six **sections**, shown three across in two rows. The server decides both, so the browser only renders what it gets.

| Layout | Used for | Sections |
|---|---|---|
| `PendingApproval` | Pending Approval, and any status without its own layout | creation details, initiation summary, timeline, information at creation, initial documents, next action |
| `Approved` | Approved | approval details, requested schedule, timeline, SLA, stage documents, next action |
| `Rejected` | Rejected | the first five of PendingApproval, then rejection details |
| `Cancelled` | Cancelled with a cancellation record | the first five of PendingApproval, then cancellation details |
| `Scheduled` | Scheduled with a confirmation | clinic schedule, scheduled procedures, timeline, SLA, stage documents, next action |
| `InProgress` | InProgress with a check-in | clinic schedule, examination progress, timeline, SLA, stage documents, next action |
| `ResultsClearance` | ForReview with results | results & clearance, examination results, timeline, SLA, stage documents, next action |
| `FitToWorkFinal` | Completed with a finalization | final details, examination summary, timeline, SLA (actual and variance), final documents, next action |

A request without its stage's record keeps the PendingApproval layout. Examples are an older Completed request with no finalization, or a Scheduled request with no confirmation. This keeps data created before a stage existed readable.

### The Request Details tab

`GET /api/medical-requests/{id}/request-details` (medical-request-details-tab.md) has one layout for every status:
- **five panels:** request profile, crew and employment, medical requirement, scheduling preference with the remarks, and the documents attached at submission with a submission summary;
- **the Overview's own timeline and Next Action.**

It carries Standard data only: required components are names, never their status, and a clinical document the viewer can't read keeps only its type and date. Download Summary (PDF) prints this tab through the browser.

### The Documents tab

`GET /api/medical-requests/{id}/documents` (medical-request-documents-tab.md) lists every included document of the request, at every stage, in stage order then upload order, with a summary. It is metadata only: a clinical or clearance document the viewer can't read keeps only its type, stage and upload time, and opening a file goes through the audited content endpoint. Upload Document opens the existing dialog when the frame allows it.

### How to add a stage layout

Backend (`backend/src/ImmunoCare.Application/MedicalRequests/`):

1. In `OverviewSections.cs`:
   - add any new section types to `OverviewSectionTypes`, including its `All` list;
   - add the layout name and its six sections to `OverviewLayouts.Sections`;
   - map the status to the layout in `OverviewLayouts.For`, and require the stage's own record so older data keeps the old layout.
2. Add a builder for each new section to the `OverviewBuilder.Section` switch. Apply the sensitivity levels here, by leaving out what the viewer may not see.
   - If the section needs documents or procedures, update `NeedsDocuments` or `NeedsProcedures`.
   - If it returns clinical data, extend the `clinicalRead` check so the read is audited.
3. In `RequestDetailRules.cs`:
   - add the stage's Next Action keys to `NextActionResolver`;
   - add its buttons to `RequestActionPolicy.Allowed`.
4. Add tests:
   - the unit tests for the builder and the policy;
   - an endpoint test in `RequestDetailEndpointTests` for the layout, each access level and an older request without the stage's record.

Frontend (`frontend/src/features/medical-requests/`):

5. In `types/requestDetail.ts`:
   - add the layout to `OverviewLayout`;
   - add each section to the `OverviewSection` union;
   - add any new action or next-action keys.
6. Render each new section type in the `OverviewTab.tsx` switch. Put stage-specific cards in their own file in `detail/` (as `finalCards.tsx` does), and badge values in `statusConfig.ts`.
7. Add the texts to `i18n/detail.en.ts`.
8. Document the stage as a new section of [medical-request-detail.md](medical-request-detail.md), and update the tables on this page.

## 6. Open work

The feature's open TODOs are listed in the final report of Fit-to-Work / Final (IM-136):
- notifying crew members (`TODO(crew-notifications)`);
- clinic integration;
- Escalate, hidden until notifications exist (medical-request-actions.md, X1);
- `TODO(reopen)`;
- PDF generation (a server-side summary PDF; the Request Details tab prints to PDF through the browser);
- field encryption, antivirus scanning and retention;
- the remaining tabs (Process Tracking, SLA & Performance, Cost & Coverage, Notes & Communication, Audit Trail);
- on the Documents tab: Download all (Q6) and the release checklist (Q8);
- crew master data (nationality, department, employment type, contract duration), hidden on the Request Details tab until a source exists (Q1).
