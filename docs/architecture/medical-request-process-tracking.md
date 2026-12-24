# Medical Request: the Process Tracking tab and the process definition

**Status:** Module 0 approved on 2026-12-18 (D1 to D9, C1 to C5). Modules 1 to 6 are built; the dev database was migrated on 2026-12-19 (the default and PEME definitions for both clients, snapshots for all 1,934 submitted requests). The browser check (section 6) passed on 2026-12-19, signed in as the administrator, on requests in all eight statuses; it led to three fixes: the details table fits its column, "Request submitted" when a request has no services, and the first two targets start from the earlier of draft creation and submission.

The tab at `/medical-requests/{id}/process-tracking`, on the Request Full Details page (medical-request-detail.md). Before this feature it showed the "coming soon" panel (C5). The contract is in medical-request-detail.md, section 15.

**The Overview, Request Details and Documents tabs don't change, for any status.** Every change to something that already exists is listed in section 3 and needs approval.

## 1. Audit of the repository (2026-12-18)

### 1.1 The task's prerequisites, and what stands in for each

| Prerequisite in the task | In the repository | What this feature uses |
|---|---|---|
| (tab, status) layout config with regions and fallbacks | Only the Overview has per-status layouts (`OverviewLayouts`); the Documents tab has one server-side section list (`DocumentsTabLayout.Default`) | The same as the Documents tab: one `ProcessTrackingSectionTypes.Default` for every status |
| `TabSectionsRenderer` | Missing | `ProcessTrackingTab.tsx` renders its own sections, as Overview, Request Details and Documents do |
| Status model and status history | `MedicalRequestStage` and `MedicalRequestStatusHistory` (append-only; who, when, from, to, an optional free-text note) | Read as is |
| Milestone config | `RequestMilestones` (six keys, section 4 of medical-request-detail.md), shared with Step 5 and the page header | Reused unchanged: the six steps are these six milestones |
| SLA calculator, working calendar | `SlaCalculator` (decision 2) and `WorkingCalendar` (Monday to Friday minus `ClientHolidays`, Asia/Manila, **whole working days only, no working hours**) | Reused; see D2 |
| Confirmed appointment | `MedicalRequest.AppointmentDate`, `ClinicId`, `ScheduleConfirmedAt` | Read as is |
| `HorizontalWorkflowTracker` | Exists (chevrons; states completed, current, upcoming, stopped) | Gets a `numbered` variant (change C3) |
| `DataTableCard` | Missing | `components/data/DataTable.tsx` inside the page's card markup |
| `KeyValueCard` | Exists | Current Step Details |
| Progress bar | `ProgressMeter` exists (`role="progressbar"`, value attributes, text) | Reused; the task's `ProgressSummaryBar` isn't needed |
| "Next" box | `InfoCallout` exists (tinted box, `role="note"`, title, icon) | Reused; the task's `HighlightBox` isn't needed |
| Status badges | `StatusBadge` takes any label, a tone and a prefix icon | No change: the labels and tones go in a feature config, as `statusConfig.ts` does for the other stages |
| "Closed – Not Cleared" | **Not a status.** Not Cleared is `Completed` plus clearance `NotCleared` (decision F1, section 13); seeing it needs `view-clearance` | D3 |
| A rejection's reason | Free text only, in the status history note; no code | D5: never shown on this tab |
| A cancellation's reason | `CancelReasonCode` (a lookup) plus an optional note | D5: the reason's name only |
| Server-side PDF | None; postponed (decision 6). Download Summary prints the Request Details tab (Q7) | D7 |
| AGENTS.md, Level 3 evaluator, module availability check | Not in the repository | `[RequirePermission(medical-requests.view)]` plus decision 8 visibility, as every request endpoint |
| Role catalog | Roles per client: Administrator, Medical Officer, Crewing Officer, Viewer (+ the dev-only Document Reviewer) | D4 |

### 1.2 What the data gives

- **Times:** draft creation (`CreatedAt`), submission (`RequestedAt`), and each status change in the history (`ChangedAt`, `ChangedBy`). Requests from before the history have no times for their past steps (as on the Overview).
- **People:** `ChangedBy` is a user id; the user's name and current roles can be read. A change's audit journal row holds the person's roles at the time, and the tab shows those; the roles they hold now are used only for a change without a journal row.
- **The SLA** (decision 2) starts at approval and runs `SlaTargetWorkingDays` (per purpose, default 5) to the recording of the results (R6) or Completed.

## 2. Decisions (each with my recommendation)

### D1: the process definition and the snapshot

**Model (per client and purpose, versioned):**
- `ProcessDefinitions`: client, purpose (**null = the client's default**, used for any purpose without its own), version, active, `NeedsBusinessReview`.
- `ProcessDefinitionSteps`: order, key, display name, responsible role (a label, D4), target in working days (`numeric(4,1)`, 0 to 30, in halves), description, "starts when" text.

**What is configurable:** names, owners, targets and texts. **Not the steps themselves:** the six keys are fixed and in a fixed order (`created`, `approved`, `clinic-scheduled`, `medical-examination`, `results-clearance`, `fit-to-work`), because the status mapping (D3) and the header's milestones are in code. Adding a step would need a status for it. A definition with other keys is refused by its validator.

**Texts live in the definition** (English, business-editable data, like the other lookups). i18n covers the tab's own labels and the event summaries (D5).

**Seed** (every client; PEME's own definition plus the client default with the same values, both `NeedsBusinessReview = true`):

| # | Key | Name | Responsible role | Target | Starts when | Description |
|---|---|---|---|---|---|---|
| 1 | `created` | Request Created | HR – Planning & Deployment | 0.5 | When the request is drafted | HR prepares and submits the request with the crew member's details and documents. |
| 2 | `approved` | Approval | Medical Officer | 1 | After the request is submitted | An approver reviews the request and its documents and approves it for scheduling. |
| 3 | `clinic-scheduled` | Clinic Scheduling | Clinic / Medical Provider | 1 | After approval | The clinic confirms the appointment date, time and facility. |
| 4 | `medical-examination` | Medical Examination | Clinic / Medical Provider | 1 | At the scheduled clinic visit | The crew member attends the clinic for the examination and tests. |
| 5 | `results-clearance` | Results & Clearance | Clinic / Medical Officer | 1 | After the examination, when the clinic sends the results | The clinic records the results and the medical officer reviews the clearance. |
| 6 | `fit-to-work` | Fit-to-Work / Final | HR – Planning & Deployment | 0.5 | After the results are reviewed | HR finalizes the request and releases the fit-to-work result. |

**Snapshot.** A new table, `MedicalRequestProcessSnapshots`, holds one row per submitted request: the definition id and version, the steps as `jsonb`, and `Backfilled`. Submission writes it in the same transaction (change C1). Later changes to a definition don't move an old request's targets.
- **Why a table, not a column on `MedicalRequests`:** the request row carries the concurrency token every action checks and is in the change history. A separate row leaves both alone, and is the same pattern as the document requirements snapshot.
- **Why `jsonb` for the steps:** they are always read whole and never queried one by one.
- **Backfill:** every submitted request gets a snapshot of its purpose's (or the default) definition, `Backfilled = true` (change C2). Drafts get none until they are submitted.

### D2: target dates (the SLA clock starts at approval, as already decided)

The task recommends starting the clock at creation unless the team decided otherwise. **Decision 2 already decided approval**, so this follows it.

**The formula.** Two segments, each counted like the SLA: the start day doesn't count, and a target ends at the end of a working day, on the client's clock.

| Milestones | Counted from | Target of milestone *n* |
|---|---|---|
| `created`, `approved` | Draft creation (`CreatedAt`), or the submission (`RequestedAt`) when older or seeded data has it earlier | `AddWorkingDays(date of that start, ceil(sum of targets of steps 1..n))` |
| `clinic-scheduled` to `fit-to-work` | Approval (history entry → Approved; for older data `RequestedAt`, as the SLA does) | `AddWorkingDays(date of approval, ceil(sum of targets of steps 3..n))` |

With the seed: `created` +1, `approved` +2 (from creation); `clinic-scheduled` +1, `medical-examination` +2, `results-clearance` +3, `fit-to-work` +4 (from approval).

- **Before approval**, the four later targets are empty, shown as "Set at approval", the same rule as the SLA ("Starts at approval").
- **Working hours:** the calendar has none (decision 2: each working day counts whole). So a target is a **date**, and a half-day sum rounds **up** to the next whole working day. Adding working hours would change the SLA as well, so it is left for the SLA & Performance tab, if the business wants it.
- **One source for both:** the SLA keeps its overall target (`SlaTargetWorkingDays`, decision 2), so the Overview doesn't change. The step targets after approval must add up to no more than it (3.5 ≤ 5 in the seed), so the plan never promises later than the SLA. The definition's validator checks this. The SLA & Performance tab will read the per-step targets from the same snapshot.

**What changes compared with "from creation":** before approval only the first two targets are shown, and the later four move with the actual approval time instead of being fixed at creation.

### D3: step status mapping

The six steps are the six milestones of section 4 of medical-request-detail.md, completed at the same status changes. So this tab, the page header and Step 5 always agree. The step after the last completed one is **In Progress**; its start time is when the previous step was completed.

| Request status | Completed | In Progress | Pending | Cancelled | Skipped |
|---|---|---|---|---|---|
| PendingApproval | 1 | 2 | 3–6 | | |
| Approved | 1–2 | 3 | 4–6 | | |
| Scheduled | 1–3 | 4 | 5–6 | | |
| InProgress | 1–4 | 5 | 6 | | |
| ForReview | 1–5 | 6 | | | |
| Completed (Cleared, Conditionally Cleared or Not Cleared) | 1–6 | | | | |
| Rejected | 1 | | | 2 | 3–6 |
| Cancelled | those reached | | | the step in progress when cancelled | the rest |

- **Not Cleared** has no status of its own (F1). All six steps are completed; step 6's remark says "Closed – Not Cleared" **only to viewers with `view-clearance`**. Others see "Request finalized and released".
- **Rejected** uses Cancelled (the task's five statuses have no Rejected); the remark says it was rejected.
- **Due Today and Overdue** are milestone statuses (D2), only on open requests:
  - **Due Today:** not completed, and today (client date) is the target date;
  - **Overdue:** not completed, and the target date has ended;
  - **Completed** is marked **on time** if reached before the end of its target date, otherwise **late**. No marker when the time or the target is unknown (older data).
  - On an ended request, a milestone not reached shows its step's Cancelled or Skipped.

### D4: owners

- **Completed steps:** the person from the status history entry, with **their current role names** (sorted, joined with ", "; roles have no history). For step 1 the role is the request's **requesting unit** (as the Overview's "Requested by", and as the mockup's "HR – Planning & Deployment"). The system (no user) shows "System".
- **In Progress and Pending steps:** the responsible role from the snapshot.
- **Responsible roles are display-only labels**, not the role catalog. "Clinic / Medical Provider" and "HR – Planning & Deployment" aren't roles here, and every step is done by internal users for now. A link to a real role can be added later as a nullable column.

### D5: remarks and event summaries

Remarks are **a text key plus safe parameters**, or the step's description from the snapshot. Nothing else.
- **Never shown on this tab:** status history notes (including a rejection's reason and a cancellation's note), result values, clearance (except D3's Not Cleared, gated), restrictions, test names and certificate details.
- **Safe parameters only:** service names, clinic name, appointment date and time, approver role names, a cancel reason's name.
- A unit test checks that no section of this tab carries a note or a clinical field, for every status.

The keys are listed in medical-request-detail.md, section 15.5.

### D6: sub-flows (later)

Each row has `kind: "step" | "subEvent"`. A `subEvent` row will carry `parentKey` (its step), a time, an owner and a remark key, for reschedule, escalation and cancellation. **For now only `step` rows are returned.** The cancellation is shown on the step row itself (D3).

### D7: the Process Report (PDF)

The server-side PDF is still postponed (decision 6), so the Q7 pattern of the Request Details tab is reused. The footer button reads **Download Process Report (PDF)** on this tab and opens the browser's print dialog with this tab's print layout ("Choose Save as PDF"). There is **no `process-report.pdf` endpoint**. Nothing leaves the server beyond the tab's data, which is already audited, so there is no extra audit entry. `TODO(pdf)` stays for a server-side report.

### D8: refreshing

There is no polling. The tab loads when it opens; reloads after any action on the page (the page's existing reload); and reloads when the window regains focus or becomes visible again. A focus reload is debounced (1 s) and skipped when the last load was under 30 s ago. Only this tab does the focus reload; the other tabs don't change.

### D9: audit and access

- The tab endpoint follows decision 7: one `medical-request.viewed` per user, request and 30 minutes, so opening the tab after the page frame adds nothing. Denials are audited on their own (`access.denied`).
- Access follows decision 8. `process-tracking` is already in everyone's `visibleTabs` (decision 9); if it weren't, the endpoint answers 404. There are no write actions on this tab.

## 3. Changes to existing behaviour (need approval)

| # | Change | Why |
|---|---|---|
| C1 | Submission (Step 5) also writes the process snapshot, in the same transaction | D1: targets don't move when the definition changes |
| C2 | A data migration backfills a snapshot for every submitted request (new rows only; no existing row changes) | D1 |
| C3 | `HorizontalWorkflowTracker` gets an optional `variant="numbered"` (compact circles with numbers, labels underneath). The default stays as it is. | The task's tracker style |
| C4 | The footer's PDF button is configured per tab: it now also shows on Process Tracking, labelled Download Process Report (PDF). Request Details keeps its button and label. | D7 |
| C5 | The Process Tracking "coming soon" panel is replaced by the tab | The feature |

The Overview, Request Details and Documents responses and screens don't change. The SLA, the header and Step 5 don't change.

## 4. Modules (after approval)

| # | Module | Content |
|---|---|---|
| 1 | Domain and application | Definition and snapshot models and validator; `MilestoneTargetCalculator` and `StepStatusResolver` (pure, clock passed in); event summary builder; the four section builders; unit tests |
| 2 | Infrastructure | The three tables, the seed, the backfill, the history read with names and roles in one query; migration plus idempotent reviewed script |
| 3 | API | `GET /{id}/process-tracking`; integration tests |
| 4 | Frontend building blocks | The tracker's numbered variant; the per-tab footer button |
| 5 | The tab | `detail/tabs/processTracking/…`, the sections, the focus reload, i18n under `medicalRequests.detail.processTracking.*` |
| 6 | Verification | Checks, browser steps, docs |

## 5. Open questions (with my recommendation)

1. **The seed's owners, targets and texts** need business review. *Recommendation:* ship them as above, flagged `NeedsBusinessReview`.
2. **Half-day targets** round up to whole days (D2). *Recommendation:* keep this until the business asks for working hours. Then they come with the SLA & Performance tab, for both at once.
3. **A person's role is their current role** (D4). *Recommendation:* accept it. Role history would be a separate change.

## 6. Verification

**Automated (2026-12-19):** the CI steps run locally: restore, Release build, 1274 unit, 399 integration and 160 database tests, no pending model changes, the idempotent migration script; frontend type check, lint and build. The ProcessTrackingData script was applied twice to a scratch database without errors (Module 2).

**In the browser** (`npm run dev -- --port 5174`, the API with `dotnet run`, after migrating the dev database to `20261218150230_ProcessTrackingData`):

1. Open a **Pending Approval** request → Process Tracking. Workflow Progress says "1 of 6 steps completed (17%)" and the numbered tracker shows step 1 done and step 2 current. The details table shows step 1 with the submitter's name and the requesting unit; Approval is **In Progress**, "Waiting for approval by …"; steps 3 to 6 are **Pending** with their responsible role and description. Key Milestones shows targets for steps 1 and 2 and **Set at approval** for 3 to 6.
2. Approve it (as Test Medical Officer), then open Process Tracking: Approval is **Completed** with the approver's name and role; Clinic Scheduling is **In Progress**; every milestone has a target date on the working calendar (holidays and weekends skipped).
3. Confirm the schedule: Clinic Scheduling's remark is "Appointment confirmed at {clinic} on {date}"; Current Step Details shows Medical Examination with the **Scheduled Date** (date and time) and the **Clinic / Facility**, and **Next: Results & Clearance**.
4. Check in, record results and finalize, opening the tab at each stage: the count, the tracker, the step owners and the milestones follow. Completed milestones show **On time** or **Late**. After finalizing, Current Step Details says **Process completed**; a viewer with `view-clearance` also sees the outcome (e.g. "Closed – Not Cleared"), a viewer without it doesn't.
5. Reject a Pending Approval request: Approval is **Cancelled** ("Request rejected by the approver", never the typed reason), steps 3 to 6 are **Skipped**, and nothing is Overdue. Cancel a Scheduled request: the step in progress is **Cancelled** with the cancel reason's name, the rest **Skipped**.
6. No remark anywhere shows a status note, a rejection reason, a closing note, a result or a restriction.
7. Leave the browser tab for over 30 seconds and come back: the tab refreshes once (no polling; the access log gets no new entry within 30 minutes). After any action from the header, the tab refreshes.
8. **Download Process Report (PDF)** in the footer opens the print dialog; the printout has the tab with the numbered tracker on one row. Request Details still has **Download Summary (PDF)**; Overview and Documents have only Print.
9. The Overview, Request Details and Documents tabs look and behave as before.
