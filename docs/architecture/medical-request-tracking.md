# Medical requests: Team Requests and Track Another Request

**Status:** Module 0 approved 2026-12-26, all recommendations included. All eight modules (A1 to D2) are built and verified (2026-12-28). Section 7 says what each holds; section 8 has the checks and what is still open.

Two features share this document:

- **The hub** at `/medical-requests/team`: tiles, scopes, filters, a table, a preview panel and an export.
- **The tracking flow** at `/medical-requests/track`: Search Request, View Tracking, Full Details, Related Actions.

They are built in four parts, with a review after each: A foundation, B requests list, C search and tracking, D full details and related actions.

## 1. Audit of the repository (2026-12-26)

### 1.1 The task's prerequisites

All are present. Some have other names, or stand-ins approved for earlier tasks.

| The task asks for | What the repository has | Used as |
|---|---|---|
| Request Full Details and its tabs | `RequestDetailController`, eight tabs, all built | Reused |
| Section registry with (tab, status) layouts, `TabSectionsRenderer` | **No single registry.** The Overview has eight layouts by status (`OverviewLayouts`). Documents, Process Tracking, SLA and Cost each have one fixed section list on the server. Audit Trail and Notes have theirs in the browser. Request Details is a fixed record without sections. | Decision 6 |
| Process definition per purpose, snapshot | `ProcessDefinitions`, `MedicalRequestProcessSnapshots` | Reused, see finding 3 |
| SLA calculator and aggregates | `SlaCalculator`, `MedicalRequestSlaOutcomes`, `MedicalRequestStepDurations` | Reused |
| Audit trail, communication threads | `MedicalRequestEvents` with `RequestEventRenderer`; `CommunicationService` | Reused |
| Request action pages, change requests, approval engine | `detail/actions/*`, `Approvals/*` | Reused |
| Results and procedures list | `MedicalRequestProcedures`, the results record | Reused |
| Cost permission | `medical-requests.view-cost` | Reused |
| Outbox and in-app notifications | `OutboxMessages` (no dispatcher then; [built 2026-12-28](outbox-dispatcher.md)), `InAppNotifications` | Reused, see finding 6 |
| `AGENTS.md` | Doesn't exist | `docs/architecture/*`, as before |
| Level 3 evaluator, module availability check | Neither exists. Access is `[RequirePermission]` with the codes in `Permissions.cs` | The same, as for every earlier feature |
| `shared/components`, `StatMetricList`, `DataTableCard` | `frontend/src/components/`, `MetricList`, `DataTable` and `PaginatedTable` | Reused |
| Authorized crew photo, crew department | Neither exists | Initials; the request's requesting unit |

### 1.2 Findings that shape the decisions

1. **No team data exists.** A user has a name, an email and roles. There is no department, org unit, manager or manning office on users. The only related data is `RequestingUnit` ("HR – Manning & Deployment", "Crewing Operations", "Medical Department", "Fleet Personnel"), which every request carries.
2. **Nobody is responsible for a request.** Only note actions have an assignee.
3. **Every process has the same six steps.** `ProcessDefinitionRules` requires exactly the six milestones, in order. A purpose can change their names, owners, targets and texts, not their number. Only PEME and the client's default are seeded. So a Vaccination request shows the same six steps as a PEME, not its own as the mockups suggest.
4. **Two access rules exist today.**
   - **Opening** a request, and the change request commands: the creator; an approver; anyone named on an approval or escalation of it (`ChangeRequestVisibility`, X-7).
   - **The other commands** (schedule, check-in, results, finalize, upload, document review): the creator or an approver only.
5. **`allowedActions` assumes the viewer may act.** It checks the status and the permissions. If more people can open a request, they would see buttons that answer 404, and could send change requests.
6. **Nothing reaches crew members yet.** Crew updates wait in the outbox as "Queued" until a sender exists (IM-233).
7. **The list endpoint's address is taken.** `GET /api/medical-requests` serves My Requests and Approvals (`scope=mine|approvals`), with other filters, no total count and another response. Decision L9 planned `scope=team` as "every request in the company, needing `view`". This task replaces that plan.
8. **The outcome is protected.** The clearance needs `view-clearance` or clinical access. "Ready for Deployment" reveals a clearance, so it needs that too.
9. **Searching a number also finds draft numbers.** `IMC-REQ-2026-001935` and the draft number `MR-2026-001935` belong to different requests, so searching "001935" returns both.
10. **No cache and no CSV code exist.** Both can be written with the framework alone.

## 2. Decisions

### Decision 1: visibility scopes

**Team = the people in the same requesting unit.** A new table, `RequestingUnitMembers` (`ClientId`, `RequestingUnitId`, `UserId`, unique together), says which units a user belongs to. A user may be in several units, or none.

| Scope | Requests | Needs |
|---|---|---|
| `my` | Created by, submitted by, or now assigned to the user | `medical-requests.view` |
| `team` | Raised for a unit the user is in now | `view-team-requests` |
| `all` | Every request of the company | `view-all-requests` |
| `accessible` | Everything the user may open (below), except drafts | `medical-requests.view` |

- **Drafts are in no scope.** They stay in My Requests, for their creator.
- **Only current membership counts.** A user who changes unit loses the old unit's requests and gains the new unit's. A request edited to another unit moves with it.
- **No team:** the Team tab says "You aren't in a team yet. Ask an administrator to add you." Someone in no team who may see all requests starts on All Requests instead (added 2026-12-28).
- **Membership is set by an administrator** (`users.manage`) on the Users page. Changes are audited by the existing change history. Nobody is added automatically.

**Opening and acting are separated:**

| | Who | What |
|---|---|---|
| **Read** | Today's rule, plus the assignee, plus the submitter, plus team members with `view-team-requests`, plus holders of `view-all-requests` | The detail page and all tabs, tracking, preview, lists. Each tab's own permission still applies. |
| **Act** | Today's two rules, unchanged, plus the assignee | Every existing command, with its own permission |

- People who can only read through Team or All get an empty `allowedActions`, can read messages with `view-communication`, and can't post.
- Being assigned gives access, not permissions: an assignee without `schedule` still can't confirm a schedule. The four-eyes rule and the rules for creators stay.
- One class, `RequestScopeFilter`, builds these queries. Every list, count, search, preview and export uses it, and so does opening a request.

*Alternatives considered:* a manager hierarchy (no data, and harder to maintain) and "same role" as team (roles say what someone does, not whom they work with).

### Decision 2: assignment

- **One responsible person per request.** A new table, `MedicalRequestAssignments`, has one row per assignment: assignee, by, when, note, ended when and by whom. One open row per request (partial unique index). The history is kept.
- It is not a column on `MedicalRequests`: that would change the request's version, and every form open at that moment would fail as out of date.
- **Assign, reassign, unassign:** one `PUT` with the user, or null. It needs `assign-request` and read access. The previous assignee is sent back with the request, so two people assigning at once get a 409.
- **Who can be chosen:** active users of the company with `medical-requests.view`. The form warns that the person will be able to open the request.
- **Notifications:** the new assignee and the previous one, in the app, never the person assigning. Two new kinds, `RequestAssigned` and `RequestUnassigned`, so each reads right.
- **Note:** optional, up to 500 characters, with the usual warning about medical details. It isn't copied to the audit text or the notification.
- **Closed requests** keep their assignee, and can't be reassigned (409 `request-closed`).
- **Per step: no.** Each step already shows its responsible role from the snapshot. A person per step adds six assignments to maintain for each request.

### Decision 3: search

| By | Match |
|---|---|
| Request ID | The full `IMC-REQ-…` number, or its last digits (`001935` or `1935`). **Draft numbers never match** (finding 9). |
| Crew ID | Starts with |
| Crew name | Contains, in either order ("Aquino, Ana" or "Ana Aquino") |
| Clinic Reference No. | The full schedule reference, ignoring case |

- At least 2 characters, at most 100. The hub's search box looks in the request ID, crew ID, crew name, clinic name and service type.
- **Service Type is the request's purpose** (PEME, Periodic, Vaccination and so on), as the process and SLA are set per purpose.
- **Nothing found** answers 200 with an empty list, and the same text whether the request doesn't exist or isn't visible: "No request found in your access scope."
- **Indexes:**
  - `MedicalRequests (ClientId, RequestingUnitId, RequestedAt)`, replacing `(ClientId, RequestingUnitId)`, which it covers;
  - `MedicalRequests (ClientId, lower(ScheduleReference))`, where it is set;
  - `MedicalRequestAssignments (ClientId, AssigneeUserId)`, where it is open;
  - the existing `(ClientId, SubmissionNumber)`, `(ClientId, CrewMemberId, DeploymentId)`, `(ClientId, PurposeId)` and `(ClientId, ClinicId, AppointmentDate)`.
- **`pg_trgm` isn't needed.** A name search reads one company's crew list, thousands of short rows, then finds requests by index. Look at it again if a company passes about 100,000 crew members.

### Decision 4: tiles and With Issues

Each tile counts requests of the tab's scope **submitted in the date range** (default: the last 30 days, today included, on the company's clock). Clicking a tile applies its filter, so the table shows the same number.

| Tile | Definition |
|---|---|
| Total Requests | All of them. The change compares with the period of the same length just before. "—" when that period had none. |
| Scheduled | Status Scheduled |
| In Progress | Every other open status: Pending Approval, Approved, Medical Examination, Results & Clearance |
| Completed | Status Completed |
| With Issues | Open requests with at least one issue (below). They are also counted in Scheduled or In Progress. |
| Avg. Turnaround | The average working days from submission to completion (`OverallDays` of `MedicalRequestSlaOutcomes`) of the completed ones, with their number. "—" without any. |

Total = Scheduled + In Progress + Completed + Closed. Closed (Rejected and Cancelled) is a line under Total.

**Issues** (open requests only; every one can be seen today by anyone who opens the request):

| Code | When |
|---|---|
| `sla-breached` | The SLA calculator says Breached |
| `sla-at-risk` | It says At Risk |
| `escalation-open` | An escalation is open |
| `document-rejected` | A required request document was rejected and not replaced |
| `document-missing` | A required request document is missing |
| `approval-overdue` | Pending Approval for longer than the Approval step's target in the request's snapshot |
| `appointment-passed` | Approved or Scheduled, and the appointment day has passed without a check-in |

- A "Not Cleared" outcome is never an issue, because the count would reveal it. Issues never name a document.
- SLA and document rules run in the existing C# rules, not in SQL, so the figures can't differ from the request's own page. Only open requests in the scope are evaluated.
- **Cache: 60 seconds, for the tiles and the preset counts only.** It is kept in the server's memory, per company, user, scope, dates and permissions. Lists, search, preview and export are never cached. With several servers, each has its own cache.

### Decision 5: Quick Track presets

| Preset | Definition |
|---|---|
| My Recent Requests | Scope `my`, submitted in the last 7 days |
| In Progress Requests | As the In Progress tile |
| Pending Results | Status Medical Examination |
| For Clearance | Status Results & Clearance |
| Ready for Deployment | Completed, clearance Cleared, and valid today or later. Requests whose crew member has a newer recorded outcome other than Cleared are left out. **Hidden without `view-clearance` or clinical access.** |

- Except for My Recent, presets have no date limit, so an old open request isn't missed. Their counts can be higher than the tiles'.
- "Conditionally Cleared" isn't in Ready for Deployment.

### Decision 6: the tracking layout context

- A new class, `RequestTabLayouts.For(context, tab, request)`, answers the section list. For `detail` it returns what the existing code returns, so **the existing endpoints and builders don't change**. For `tracking` it reads the new table below.
- Existing section types keep their builders and data. A snapshot test compares every existing tab, in every status, before and after.

| Tracking tab | Sections, in order | New |
|---|---|---|
| `request-details` | `requestInformation`, `requestTimeline`, `documentStatusList`, the clinic card, the procedures card, `trackingInsight` | `requestInformation`, `documentStatusList`, `trackingInsight` |
| `medical-procedures` | The procedures card, `resultsClearanceDetails` once recorded | |
| `documents-results` | `requiredDocumentsChecklist`, `uploadedDocuments`, `missingPendingDocuments`, `resultsClearanceDetails` once recorded | |
| `sla-performance` | `slaSummary`, `slaProgress`, `stepPerformance`, `slaInsights`, `slaCountdown`, `slaRequestPerformance`. Company figures stay on the full SLA tab. | |
| `activity-history` | `processTrackingDetails`, `linkedRequests`, `assignmentHistory`, `activityLog` | `linkedRequests`, `assignmentHistory`, `activityLog` |
| `notes-communication` | The existing Notes & Communication tab as it is | |

**The cards that change with the status:**

| Status | Clinic card | Procedures card |
|---|---|---|
| Pending Approval, Approved, Rejected, Cancelled | `requestedSchedule` | None: "Tests are listed once the schedule is confirmed" |
| Scheduled | `clinicScheduleDetails` | `scheduledProcedures` |
| Medical Examination | `clinicScheduleDetails` | `examinationProgress` |
| Results & Clearance | `clinicScheduleDetails` | `examinationResults` |
| Completed | `clinicScheduleDetails` | `examinationSummary` |

Older requests without a schedule, check-in or results record use the first row, as they do on the Overview.

**Rules that stay:**

- `notes-communication` needs `view-communication`.
- `resultsClearanceDetails` shows the outcome only with `view-clearance` or clinical access; others see that it is restricted. The task says viewers without clinical access see "just the outcome"; today's stricter rule is kept.
- `activityLog`, and the History of the preview, need `view-audit-trail`. Without it, viewers see the status timeline instead, which everyone who opens the request already sees.
- Clinical documents without access show their stage and status only.

### Decision 7: embedded actions

Step 4 shows an action's form in the middle panel. The form, its checks, its preview and its command are the existing ones.

| Action | Component | How |
|---|---|---|
| Reschedule | `useReschedule`, `RescheduleForm`, `RescheduleFooter` | Panel |
| Cancel after approval | `useCancelRequest`, `CancelForm`, `CancelFooter` | Panel |
| Cancel while pending | `CancelDialog` | Panel |
| Approve, Reject | `DecisionDialog` | Panel |
| Confirm Schedule | `ConfirmScheduleDialog` | Panel |
| Check In, Update Progress | `CheckInDialog`, `UpdateProgressDialog` | Panel |
| Finalize | `FinalizeDialog` | Panel |
| Upload Document | `UploadDocumentDialog` | Panel |
| Add Note | `NoteItemDialog`; "Open conversation" goes to the notes tab | Panel |
| Assign, Send Reminder, Link | New forms | Panel |
| **Record Results** | `RecordResultsDialog` | **Its dialog, over the page.** It is the longest form and holds clinical data, which shouldn't stay open beside other panels. |
| **Edit, Escalate, Reopen** | Their pages | **The full page.** Edit compares old and new values with a cost effect; Escalate shows levels, recipients and documents; Reopen belongs to the cancellation's page. |

- **How a dialog fits in a panel:** the detail page's dialogs all use the shared `FormDialog`. It gets a second way to draw itself: inside a `FormPanelHost` it renders in place, without the modal. Without the host nothing changes. The confirmations that Reschedule and Cancel open before sending stay modal.
- **Update Request Status** isn't a form. It lists the next-step commands that `allowedActions` holds (Approve, Reject, Confirm Schedule, Check In, Update Progress, Record Results, Finalize). There is no free status change.
- A form with unsaved changes asks before another action is chosen, with the existing leave guard.

### Decision 8: the new small actions

**Send Reminder to Crew**
- Templates, fixed in code: `appointment` (Scheduled), `documents` (a request document is missing or rejected) and `contact-us` (any open status). Each says nothing clinical. An optional note, up to 500 characters, has the usual warning.
- It posts to the crew thread and queues an outbox event, `CrewReminderRequested`, with ids and the template code only.
- **One reminder per request in 24 hours**, whoever sends it, checked under the request's lock (409 `reminder-limit`, with the time the next one is possible). A new table, `MedicalRequestCrewReminders`, holds them.
- Needs `send-crew-reminder` and `view-communication`, on an open request.
- **The crew member doesn't receive it yet** (finding 6). The form and the history say "Queued".

**Link to Other Request**
- Types: Related, Follow-up of, Duplicate of, Replaces. The other request shows the reverse: Related, Followed by, Duplicated by, Replaced by.
- **One row for both directions** (`MedicalRequestLinks`), one link per pair. The two sides can never disagree, and removing one removes both. Removed links are kept, marked with who and when.
- The user must be able to open both requests. Follow-up, Duplicate and Replaces need the same crew member. A request can't be linked to itself or to a draft. Closed requests can be linked.
- **A linked request the viewer can't open isn't shown.**
- A link changes nothing else: marking a duplicate doesn't cancel it.

**All new commands** take an `Idempotency-Key`, write a journal event (`assignment.changed`, `reminder.crew-sent`, `link.created`, `link.removed`) and appear as a Process Tracking sub-event, except links. They need read access and their own permission, so a team lead can assign a request they can't otherwise act on.

### Decision 9: export

- **Columns:** Request ID, Crew ID, Crew Name, Service Type, Requested By (unit), Clinic, Appointment Date, Appointment Time, Status, Current Step, Progress %, Requested On, Target Completion, Completed On, SLA Status, Turnaround (working days), Responsible Person, Issues.
- **No clinical data, no clearance and no cost.** The task allows cost with `view-cost`; it is left out because a file leaves the app's control. The Ready for Deployment preset can't be exported (400), because the list itself would reveal who was cleared.
- **At most 5,000 rows.** A larger list isn't cut silently: it answers 400 `export-too-large` with the count, and asks for narrower filters.
- **Selected rows:** up to 200 ids, still limited to the scope. Ids outside it are left out without a message.
- **Escaping:** every value is quoted, and quotes are doubled. A value starting with `=`, `+`, `-`, `@`, a tab or a line break gets a leading `'`. The file is UTF-8 with a byte order mark, for Excel.
- **Audit:** one access entry, `medical-requests.exported`, written before the file is sent; if it can't be written, there is no file. It holds the scope, the filters, the row count and the crew members included. A search is recorded as "search: yes", never its text.

### Decision 10: permissions

| Constant | Code | Allows |
|---|---|---|
| `ViewTeamRequests` | `medical-requests.view-team` | The Team scope, and reading its requests |
| `ViewAllRequests` | `medical-requests.view-all` | The All scope, and reading every submitted request |
| `ExportRequests` | `medical-requests.export` | The CSV export |
| `AssignRequest` | `medical-requests.assign` | Assign, reassign, unassign |
| `SendCrewReminder` | `medical-requests.send-crew-reminder` | Send Reminder to Crew |
| `LinkRequests` | `medical-requests.link` | Add and remove links |

The Administrator role holds every permission by definition, so it gets these at the next start. **The other roles' 21 grants were approved on 2026-12-26**, at the end of Part A; the API applies them when it starts:

| | Medical Officer | Crewing Officer | HR Manager | Manning Manager | Team Lead | Operations Head |
|---|---|---|---|---|---|---|
| View team | Yes | Yes | Yes | Yes | Yes | Yes |
| View all | Yes | | Yes | | | Yes |
| Export | Yes | Yes | Yes | | | Yes |
| Assign | Yes | Yes | Yes | | Yes | |
| Send crew reminder | Yes | Yes | | | | |
| Link | Yes | Yes | | | | |

Medical Officers can already open every submitted request, so "view all" only adds the list.

### Smaller rules

- **Views:** `GET {id}/tracking` is logged on every load, as the page frame is. The preview and the tracking tabs are logged unless the user viewed the request in the last 30 minutes (decision 7 of the detail document). Clinical results are logged every time.
- **Lists and search** write one access entry per answer, with the crew members on it, as My Requests does (L8). Search text is never logged.
- **Progress** = completed steps ÷ total steps of the snapshot, from the code Process Tracking uses. The code doesn't assume six steps.
- **By Crew and By Clinic** group the `accessible` scope. A group shows its number of requests, in progress, completed and with issues; opening it filters the table.
- **Reports & Export** is the same table with the export options open. The Reports & Analytics module isn't part of this.
- **View Clinic Location** shows the clinic's address, and Contact Clinic uses the existing contact links. No map service is added.
- **Download Report** opens the browser's print dialog, as on the existing tabs. **Share** copies the page's address; whoever opens it needs their own access.

## 3. Changes to existing behaviour (each needs approval)

| # | Change | Why |
|---|---|---|
| T-1 | **More people can open a request:** the assignee, team members with `view-team`, and holders of `view-all`. Read only for the last two. Applies to the detail page, its tabs, its notifications and who can be mentioned. | Decision 1 |
| T-2 | **The assignee can act:** the change request commands, scheduling and its options, check-in and progress, results, finalize, upload and document review accept the assignee beside the creator and approvers | Decision 2 |
| T-3 | `allowedActions` is empty, and posting is refused, for people who can only read through Team or All. Everyone who can open a request today keeps exactly what they have. | Finding 5 |
| T-4 | **The Users page** gets a "Teams" field for each user, saved by a new endpoint | Decision 1 |
| T-5 | **`FormDialog`** can also draw itself in a panel. Dialogs look and work as today. | Decision 7 |
| T-6 | Cards inside `OverviewTab.tsx` move to files of their own, so tracking can use them. No visible change. | Reuse |
| T-7 | The notifications panel, the Audit Trail and Process Tracking show the new events | Decisions 2 and 8 |
| T-8 | A request opened from the hub goes back to the hub (`?from=team`) | As Approvals does |
| T-9 | L9's plan for `scope=team` is replaced. `GET /api/medical-requests` keeps `mine` and `approvals`, unchanged. | Finding 7 |

## 4. Contract

All paths are under `/api`, need `medical-requests.view`, and take the company from the token. A request that isn't visible answers 404, like one that doesn't exist. A missing permission is logged independently.

### 4.1 Lists

**`GET /medical-requests/tracking`**: the hub's table. *(The task has this at `GET /medical-requests`, which is taken: finding 7.)*

| Parameter | Values |
|---|---|
| `scope` | `my` (default), `team`, `all`, `accessible` |
| `q` | 2 to 100 characters |
| `serviceType` | A purpose id |
| `clinicId`, `crewId` | Ids |
| `status` | A status name (`PendingApproval`, …), or `in-progress`, `with-issues`, `closed` |
| `preset` | `my-recent`, `in-progress`, `pending-results`, `for-clearance`, `ready-for-deployment`; not together with `status` |
| `from`, `to` | Days, on the submission date. Without them: no limit. The hub sends its default. |
| `groupBy` | `crew` or `clinic` |
| `sort` | `requested`, `appointment`, `crew`, `status`, `target`, with `-` for descending. Default `-requested`. |
| `page`, `pageSize` | From 1; 1 to 50, default 10 |

```json
{
  "items": [{
    "id": 1958, "requestNumber": "IMC-REQ-2026-001935",
    "crew": { "id": 179, "name": "Aquino, Ana", "code": "CRW-00179" },
    "serviceType": { "id": 1, "name": "PEME (Pre-Employment Medical Examination)" },
    "clinic": { "id": 3, "name": "MetroHealth", "appointmentDate": "2026-12-26", "appointmentTime": "14:40" },
    "status": "Completed",
    "progress": { "completed": 6, "total": 6, "percent": 100 },
    "assignee": null, "requestedAt": "2026-12-25T09:12:00Z", "issues": []
  }],
  "total": 248, "page": 1, "pageSize": 10
}
```

With `groupBy`, `items` is empty and `groups` holds the groups by name: `{ "key": 179, "name": "…", "code": "…", "total": 4, "inProgress": 1, "completed": 3, "withIssues": 0 }`. `sort` with `groupBy` is a 400. Requests without a clinic are in no clinic's group.

`scope=team` or `all` without its permission: 403, logged.

**`GET /medical-requests/dashboard?scope=&from=&to=`** (`scope` defaults to `my`)

```json
{
  "from": "2026-11-27", "to": "2026-12-26",
  "total": { "count": 248, "previous": 221, "changePercent": 12.2 },
  "scheduled": 31, "inProgress": 88, "completed": 117, "closed": 12, "withIssues": 19,
  "turnaround": { "averageDays": 4.6, "sample": 117 },
  "calculatedAt": "2026-12-26T03:00:00Z"
}
```

**`GET /medical-requests/quick-track?scope=`** (default `accessible`): `{ "presets": [{ "key": "in-progress", "count": 88 }], "calculatedAt": "…" }`. Presets the viewer may not see are left out.

**`GET /medical-requests/search?by=requestId|crewId|crewName|clinicRef&value=&…`**: with the list's filters, `crewId` for one crew member by record id, and `mine=true` for "Include My Requests Only". `by` and `value` go together; without them, at least one filter is needed. The scope is `accessible`. It answers the list's shape, 10 at a time. With exactly one match, `match` also holds the crew's position and vessel, the requesting unit, and the steps with their dates. That is shown like a preview, so it counts as a view.

**`GET /medical-requests/export.csv?…`**: the list's filters, or `ids=1,2,3` with `scope` and `sort` only. Needs `export`. 400 `export-too-large`, with the `count`.

### 4.2 One request

**`GET /medical-requests/{id}/preview?tab=tracking|details|documents|results|history`** (default `tracking`): `{ "header": {…}, "tab": "…", "sections": [{ "type": "…", "data": {…} }], "restricted": null }`. `restricted` is `outcome` or `audit-trail` when the viewer's permissions leave something out.

**`GET /medical-requests/{id}/tracking`** (Step 2)

| Part | From |
|---|---|
| `frame` | The page frame's own data: number, status, strip, version, `allowedActions`, visible tabs |
| `sla` | `slaTurnaround` |
| `steps` | Snapshot steps: name, state, actual or planned date |
| `progress` | Completed, total, percent |
| `currentStatus` | Status, and a text key for its one-line description |
| `nextAction` | The existing resolver |
| `activity` | The last 5 audit rows by the existing renderer, or without `view-audit-trail` the last 5 Process Tracking rows that have happened (decision 6; Module C1) |
| `documents` | `documentStatusList`, and whether there are results: `pending`, `released` or `none` |
| `assignee`, `links`, `issues` | New |
| `shortcuts` | Step 4's actions, from `allowedActions` and the new permissions |

**`GET /medical-requests/{id}/tabs/{tab}?context=tracking`** (Step 3): `{ "context": "tracking", "tab": "…", "layout": "…", "sections": […], "allowedActions": […], "restricted": null }`. `layout` is the Overview's name for the status. `allowedActions` is there on `documents-results` only. `restricted` is `outcome` or `audit-trail` when something is left out. Only `context=tracking` is answered, anything else is 400; `detail` keeps its own endpoints. An unknown tab is 404. `notes-communication` has no answer here: it uses the existing endpoints.

**`GET /medical-requests/{id}/tracking/actions`** (Step 4; the task names no endpoint for it): the actions with their group and how each opens (`panel`, `dialog`, `page`), the last 5 actions, the recommendations (text keys), and when the next reminder is possible.

### 4.3 Commands

All take an `Idempotency-Key`. Common answers: 400 with field errors, 403 for the permission, 404, 409 with a `code`.

| Endpoint | Body | 409 codes |
|---|---|---|
| `PUT /medical-requests/{id}/assignee` | `{ "assigneeUserId": 26, "previousAssigneeUserId": null, "note": "" }` | `stale`, `request-closed` |
| `POST /medical-requests/{id}/reminders/crew` | `{ "template": "appointment", "note": "" }` | `reminder-limit`, `request-closed`, `template-not-applicable` |
| `POST /medical-requests/{id}/links` | `{ "requestId": 1950, "type": "FollowUp" }` | `already-linked` |
| `DELETE /medical-requests/{id}/links/{linkId}` | | |

### 4.4 Supporting endpoints (not in the task)

| Endpoint | For | Needs |
|---|---|---|
| `GET /medical-requests/{id}/assignable-users?q=` | The Assign form | `assign` |
| `GET /requesting-units` | The Teams field | `users.manage` |
| `GET` and `PUT /users/{userId}/requesting-units` | The Teams field | `users.manage` |

**`GET /medical-requests/tracking/filters`** (added in B2): the service types and clinics of the requests the user can open, by name, for the hub's filters. It names no crew member and isn't logged.

### 4.5 Addresses in the browser

`/medical-requests/team`, `/medical-requests/track`, `/medical-requests/track/{id}`, `/track/{id}/details/{tab?}` and `/track/{id}/actions/{action?}`. None clashes with `/medical-requests/{id}`, which only accepts numbers.

## 5. New tables

| Table | Main columns | Rules |
|---|---|---|
| `RequestingUnitMembers` | Unit, user | Unique per company, unit and user |
| `MedicalRequestAssignments` | Request, assignee, by, at, note, ended at, ended by, key | One open row per request |
| `MedicalRequestCrewReminders` | Request, template, message, sent by, sent at, key | Read under the request's lock |
| `MedicalRequestLinks` | From, to, type, created, removed at, removed by, key | One active link per pair; never to itself |

All belong to a company, with same-company foreign keys and the standard audit fields. One migration for Part A, with an idempotent script. No new package and no PostgreSQL extension.

## 6. Questions for approval

Approved 2026-12-26, each with its recommendation. Q10's grants were approved the same day, at the end of Part A.

| # | Question | Recommendation | Reason |
|---|---|---|---|
| Q1 | Is a team the users of a requesting unit, in a new membership table? | **Yes** | Every request already carries its unit, so it works for old requests at once. It is the smallest model that does. |
| Q2 | Approve T-1 to T-9? | **Yes** | Without T-1 a listed request couldn't be opened. T-3 keeps the wider access read only. |
| Q3 | Do assignees act, with their own permissions? | **Yes** | A responsible person who can only read can't do the work |
| Q4 | Keep six steps for every service? | **Yes, for now** | Steps are tied to the statuses, so different steps mean a different workflow. That is a task of its own. |
| Q5 | The hub's list at `/medical-requests/tracking`? | **Yes** | Two different answers from one address would risk My Requests and Approvals |
| Q6 | Tiles by submission date, and seven issue rules? | **Yes**, marked for business review | The tiles then add up and match the table. The rules use only what exists. |
| Q7 | Is Ready for Deployment hidden without access to the outcome? | **Yes** | Otherwise the list reveals who was cleared |
| Q8 | Export without cost, refused above 5,000 rows? | **Yes** | Less data leaves the app, and nobody mistakes a cut list for a full one |
| Q9 | Build Send Reminder although nothing is delivered yet? | **Yes**, shown as "Queued" | It is ready when the sender exists. Until then, crew must be contacted another way. |
| Q10 | Decide the grants (decision 10) at the end of Part A? | **Yes**, with the table above | You can check the scopes first. Before the hub goes live, somebody needs them. |

## 7. What is built

### Module A1: domain and application

The rules, without tables or endpoints.

| Rule | Where (`ImmunoCare.Application/Tracking`) |
|---|---|
| Scopes, and reading versus acting | `RequestScopes.cs`: `RequestScopeFilter` for queries, `RequestAccessRules` for one request. A test checks that they agree. |
| Progress, and the responsible role of the current step | `RequestStepProgress.cs`; Process Tracking uses the same percentage |
| With Issues | `RequestIssues.cs` |
| Tiles, date range, presets | `RequestDashboard.cs` |
| Assign, reminder, link, unlink | `TrackingCommands.cs`: `TrackingCommandService` over `ITrackingStore` |
| Entities | `ImmunoCare.Domain/Medical/RequestTracking.cs` |

Details settled while building:

- **Submitter:** someone who submitted a request that another person created can read it, because it is in their My scope. Submitter and creator are the same person in the app today.
- **Read-only viewers (T-3):** `RequestDetailData.ReadOnly` removes every acting flag from the viewer in one place, so the header, the tabs' row actions and Next Action offer nothing. Messages and notes are refused and logged. The store sets the flag since A2.
- **Approval overdue** is counted in working time since the submission. Process Tracking's target date counts from the draft's creation, so the two can differ by the time the draft waited.
- **Document missing** also counts after check-in, when it can no longer be uploaded on the Documents tab. For business review with the other rules.
- **Dashboard range:** at most two years.
- **Links** write a row on both requests, each from its own side, without the other's number.
- **Assignments and links** are in the Audit Trail's Request category, because the browser calls the Actions category "Change Requests". Reminders are in Communication.
- **Send Reminder** shares the thread, message and outbox code of Send Update to Crew.

### Module A2: tables, endpoints and wider access

| Part | Where |
|---|---|
| Tables (section 5) | `Persistence/Configurations/RequestTrackingConfiguration.cs`, migration `20261226021119_RequestTracking`, script `docs/operations/sql/request-tracking.sql` |
| Scopes as queries; every list, count, search and opened request starts here | `ImmunoCare.Infrastructure/Tracking/RequestScopeReads.cs` |
| List, groups, tiles, presets, search | `TrackingQueries.cs` (`RequestTrackingService`), `RequestTrackingStore.cs`, `RequestTrackingController.cs` |
| Assign, reminder, link, unlink, assignable users | `TrackingStore.cs`, `RequestTeams.cs`, `RequestTrackingController.cs` |
| A user's requesting units | `RequestingUnitsController.cs` |
| T-1 to T-3 | `RequestDetailStore`, `ChangeRequestVisibility`, the notification inbox, and the assignee condition in the command stores |

Details settled while building:

- **The grants** of decision 10 are in `SystemRoles.cs`. Team shows nothing until users are added to requesting units.
- **Who can act:** the creator, approvers and the responsible person. Team, All and a submitter who isn't the creator only read, and get "not found" on change-request pages. Cancelling a pending request stays with the creator and approvers.
- **Search by request ID** accepts the whole number, or its last digits. A crew ID matches from its start, a clinic reference in full, a crew name in part. Upper and lower case are the same.
- **The counts** are kept for a minute, per user, permissions, scope and dates. Lists are never kept.
- **The access log** gets one entry for each page of the list or search, with the crew shown and never the text searched for. Counts name nobody and aren't logged. A search with one match also counts as a view, at most once in 30 minutes.
- **Two people assigning at once:** the second gets `stale`. Reminders and links are also safe against double clicks.
- **An inactive requesting unit** keeps its team, because its earlier requests remain.
- **Speed:** with 30,000 more requests than the test data, most reads took under 0.35 seconds. The slowest were in the All scope: grouping by clinic (2 seconds) and With Issues (1 second). A group reads the scope once and then the names. The first version checked the scope for each crew member and could run past the database's 30-second limit.
- **Mentions follow what a user can open.** HR Managers and Operations Heads can open every submitted request, so they can be mentioned on any of them. When they only read the request, they can't reply there.

### Module B1: preview and export

| Part | Where |
|---|---|
| Preview | `RequestPreview.cs` (`RequestPreviewService`), `GET {id}/preview` in `RequestTrackingController.cs` |
| Export | `TrackingExport.cs` (columns, texts, `CsvWriter`), `RequestTrackingService.ExportAsync`, `GET export.csv` |
| Grouped results | Built in A2 (`groupBy`); a test now checks that each group opens as many rows as it counted |

**The preview has no rules of its own.** Each tab takes what the full page's service answers this viewer, and shortens it:

| Tab | Sections | Shortened how |
|---|---|---|
| `tracking` | `processTrackingDetails` | Only the rows that have a time |
| `details` | `requestInformation`, `schedulingPreference` | The profile and scheduling panels, without the remarks |
| `documents` | `documentStatusList`, `missingPendingDocuments` | Type, stage and status; no file names, review texts or actions |
| `results` | The Overview's outcome and results cards | Without the closing note; empty until results are recorded |
| `history` | `activityLog`, or `requestTimeline` without `view-audit-trail` | The last 10 rows |

Details settled while building:

- **A clinical document without access** shows its stage and status only. The Documents tab leaves it out, and Request Details names its type.
- **History** is logged like the Audit Trail tab: every time in the access log, and once per visit in the request's journal.
- **Completed** is called "Completed" in the file, not "Fit-to-Work / Final" as in the app. Beside the name of someone who wasn't cleared, the app's label could be misread.
- **Turnaround** is the stored figure behind the Average Turnaround tile: submission to completion.
- **Selected rows** can't be combined with filters (400), and an empty selection is a 400, not the whole list.
- **Speed:** 5,000 rows take about half a second.

### Module B2: the hub

`/medical-requests/team`, opened by the sidebar's Team Requests. All under `frontend/src`.

| Part | Where |
|---|---|
| Page: tiles, tabs, filters, table, groups, preview, export, print | `features/medical-requests/tracking/hub/` |
| The address: tab, filters, dates, sort and page | `hub/hubQuery.ts` |
| API calls, and mocks that keep the same rules | `tracking/services/` |
| Texts | `i18n/tracking.en.ts` (`medicalRequests.tracking.*`) |
| Shared components | `components/data/KpiTile`, `ProgressBarCell`, `SelectableTable`; `components/navigation/NumberedPager`. The side panel is the existing `DetailPanel`. |
| Teams on the Users page (T-4) | `pages/UsersPage.tsx` |
| Back to the hub (T-8) | `?from=team` in `routes/appRoute.ts` |
| Service types and clinics of the filters | `GET /medical-requests/tracking/filters` |

Details settled while building:

- **The filters' choices** have their own endpoint. Create Request's lookups need `medical-requests.create`, which approvers and medical officers don't have.
- **First tab:** Team Requests with `view-team`, otherwise My Requests. Someone in no team who has `view-all` starts on All Requests; `inTeam` in `GET /api/auth/me` says whether the user is in one, and grants nothing. Tabs the user has no permission for aren't shown.
- **A tile** applies its status and drops the search, service type, clinic and crew member, because its number counts without them. The table's total is then the tile's number. The counts can be a minute old.
- **Avg. Turnaround** opens the completed requests. Closed is a line under Total.
- **Completed** is called "Completed" here, as on its tile and in the export.
- **Dates** are the browser's days; both are always sent.
- **The selection** is kept across pages (200 at most) and emptied by another tab or filter. It is only for export and print.
- **Print** takes the selected rows, or the first 200 of the filtered list with a note when there are more. On By Crew and By Clinic, export and print also give the requests, not the groups.
- **The preview** doesn't link to change requests, so nobody is sent to a page that answers "not found".
- **Track Request** and Track Another Request lead to `/medical-requests/track` (Module C2).

### Module C1: View Tracking, backend

| Part | Where |
|---|---|
| The answer, its rules and its service | `Tracking/RequestTrackingView.cs` (`RequestTrackingViewService`) |
| Assignee and links | `Tracking/RequestTrackingViewStore.cs` (Infrastructure) |
| What the detail page already works out | `IRequestDetails.GetTrackingPartsAsync`: the frame, the SLA and Next Action cards and Process Tracking, read once |
| Endpoint | `GET {id}/tracking` in `RequestTrackingController.cs` |

**Like the preview, it has no rules of its own.** SLA, Next Action, steps, documents and audit rows come from the code behind the full page; issues come from the code behind the hub's list, so the list and the page always agree.

Details settled while building:

- **A step's dates:** `at` when it was completed (or the request ended there), `since` when the step in progress began, `plannedOn` for what is still to finish. The examination's plan is its appointment; the others use the target date of the request's own process.
- **SLA and Next Action** are answered in every status, also where the Overview has no such card (Pending Approval, Rejected and Cancelled).
- **The activity log leaves out who opened the request.** Every visit to this page is such a row, so for people with `view-access-log` it would soon show nothing else. The Audit Trail tab still has them.
- **Without `view-audit-trail`** the log shows finished steps, change requests, assignments and reminders. The Overview's timeline has no date for a rejection or cancellation, and no remark.
- **A link names no crew member**, only the other request's number, status and service type. A link to a request the viewer can't open is left out without saying so.
- **The status description** has one text key per status, so it never hints at the outcome.
- **Shortcuts** are the header's actions, then `assign`, `remind-crew`, `link` and `add-note`, each by its command's own rule. A closed request can still be linked, and noted by someone with more than read access. The 24-hour reminder limit is checked in Step 4.

### Module C2: Search Request and View Tracking, frontend

Everything is under `frontend/src/features/medical-requests/tracking/`.

| Part | Where |
|---|---|
| Page frame, four-step stepper | `flow/TrackFlowPage.tsx`, `flow/TrackFlowLayout.tsx` |
| Step 1: search, Quick Track, result | `flow/step1-search/` |
| Step 2: the cards | `flow/step2-tracking/` |
| The request shared by steps 2 to 4 | `flow/TrackedRequest.tsx` |
| API calls | `services/search.ts`, `services/quickTrack.ts`, `services/tracking.ts` |
| Addresses | `/medical-requests/track` and `/medical-requests/track/{id}[/details|/actions]` in `routes/appRoute.ts` |

Details settled while building:

- **The search is in the address**, like the hub's filters. Back and Track Another Request bring it back, and a search can be bookmarked.
- **One match** shows the "Request Found" card, more show a list to choose from, none shows "No request found in your access scope."
- **Quick Track** opens its list on this page, not in the hub: the hub filters by date range and the presets don't, so the numbers would differ. A preset always shows a list, also with one request.
- **The Crew / Employee filter** finds people through the hub's By Crew list, because Create Request's lookup needs `medical-requests.create`. That list's search also looks at a request's number, service type and clinic, so such a word can suggest crew members too. The choice goes to the search as `crewId`; `by=crewId` matches the start of a crew ID, so it can't name one person.
- **One load for steps 2 to 4**, so walking through the steps logs one view. Refresh loads again and logs another. Nothing refreshes by itself.
- **Shared parts:** `RequestSummary` can leave out its SLA items and progress bar and take extra items, `SlaTurnaroundCard` can take a title, and the preview's document list is now `hub/DocumentStatusList.tsx`. The pages that already used them look the same.

### Module D1: Full Details and Related Actions, backend

| Part | Where |
|---|---|
| Layouts by context, tab and status | `RequestTabLayouts` in `Tracking/TrackingTabs.cs` |
| The tabs and the analysis rules | `TrackingTabService`, `RequestAnalysisRules` (the same file) |
| Related actions and the recommendation rules | `Tracking/RelatedActionsView.cs` |
| Assignment history, last reminder | `Tracking/RequestTrackingViewStore.cs` (Infrastructure) |
| Endpoints | `GET {id}/tabs/{tab}?context=tracking` and `GET {id}/tracking/actions` in `RequestTrackingController.cs` |
| Proof that the detail page didn't change | `DetailPageRegressionTests`, `Snapshots/detail-page.txt` |

**The sections are the detail page's own**, read through its services for the same viewer, so access rules and figures can't differ. Two small internal changes made that possible, neither of which changes an answer: the Overview's builder can be given the list of sections, and the SLA insights' number format is shared.

**The snapshot** holds the frame and the Overview, Request Details, Documents, Process Tracking and SLA tabs in all eight statuses for three viewers (requester, medical officer, team reader). It was recorded before anything was changed. After an intended change to the page, run the test with `UPDATE_SNAPSHOTS=true` and review the difference.

Details settled while building:

- **Insight - Request Analysis** has at most six sentences, warnings first: the SLA tab's two most important insights, the issues, a waiting change request and the progress. It names no document and never hints at the outcome.
- **An assignment's note** is one colleague's words to another, so it needs `view-communication`.
- **The activity log** shows ten rows without the views, as in Step 2.
- **Related actions** are exactly Step 2's shortcuts, in Step 4's order. An action without a place in the list fails a test instead of going missing.
- **A reminder that has to wait** stays in the list with `available: false`, and `reminder.nextAt` says when. Every other action the viewer can't do is left out.
- **Recommendations** (at most five) come from the status, the issues, the documents' status and the viewer's actions. A step someone else has to take is named without an action. While a cancellation waits for approval, the next step and the document steps are left out, because the request may end. The rules are for business review.
- **The log:** each tab and the actions page count as a view, once in 30 minutes. Clinical results, clinical documents and audit rows are logged every time.

### Module D2: Full Details and Related Actions, frontend

Under `frontend/src/features/medical-requests/tracking/flow/`:

| Part | Where |
|---|---|
| Step 3: the tabs, their sections, the footer | `step3-details/` (`FullDetailsPage`, `TabSectionsRenderer`, `FullDetailsFooter`) |
| Step 4: the list, the panel, the new forms | `step4-actions/` (`RelatedActionsPage`, `ActionPanel`, `AssignNotifyForm`, `SendCrewReminderForm`, `LinkRequestForm`) |
| Reschedule and Cancel in the panel | `step4-actions/ChangeRequestPanels.tsx`, over the pages' own hooks, forms and footers |
| A dialog's form drawn in place (T-5) | `components/FormPanelHost.tsx`, `formPanel.ts`, `FormDialog.tsx` |
| The Overview's cards in a file of their own (T-6) | `detail/overviewCards.tsx` |

Details settled while building:

- **Every tab and every action is an address**, so it can be bookmarked and shared. A tab the viewer doesn't have opens the first one; an action they can't do says so.
- **Edit, Escalate and Reopen** leave step 4 for their page, also from step 2's shortcuts. Back skips the address in between.
- **After an action** steps 2 to 4 load again. The hub loads its rows each time it is opened, so it needs nothing more.
- **A form that was refused stays open** with what was entered, even when the reload no longer offers its action.
- **Unsaved changes:** anything typed or chosen counts. Another action, a tab or Back asks first. Close doesn't ask, as in the dialogs; for Reschedule and Cancel it does, as on their pages.
- **Show history** in Documents & Results loads the replaced documents from the request page's endpoint, because the tracking tab only answers the current ones.
- **Removing a link** is part of the Link form, and asks first.
- **Download Report** and Print open the print dialog. Share copies the address of the tab.
- **The texts are checked against the server's lists:** `laterSteps.test.ts` reads the action, recommendation and analysis keys from the C# files, so a new one without a text fails.

## 8. Final verification (2026-12-28)

### Checks

- The Release build, all backend tests (unit, API and database), the type check, lint, frontend tests and the frontend build pass.
- **With the development data,** mainly as the Crewing Officer and the Administrator: the hub, the search and steps 2 to 4 of the tracking flow. The HR Manager and Clinic Coordinator were used for the start tab and the closing screens.
- **One test request went through to its end** (IMC-REQ-2026-001928): assigned, a crew reminder, a document, a reschedule, and a cancellation with all three approval levels. It is Cancelled, its appointment is given up, and the hub, the tracking page and the related actions agree.

### Changed during the verification

| Change | Why |
|---|---|
| Team Requests starts on All Requests for people in no team who may see everything | Their Team tab is always empty |
| No next step is recommended while a cancellation waits | "Confirm the schedule" was suggested for a request that was about to end |

### Not tried in the browser

Covered by automated tests only:

- In step 4's panel: submitting Add Note, Approve, Reject, Confirm Schedule, Check In, Update Progress, Record Results and Finalize. Approve, Confirm Schedule, Check In, Record Results and Finalize were used for real on the request's own page, with the same forms.
- Share, Download Report and Print, and how a page looks on paper.

### For the business to decide

| Question | Recommendation | Reason |
|---|---|---|
| Are the seven "With Issues" rules and the recommendation rules right? | Review them with real requests | They use what the system records, not an agreed policy. Almost every request of the test data has an issue, so the tile says little there. |
| Should Previous Medical Record and Vaccination Record be clinical documents? They are "Standard" now. | **Yes**; the medical officer decides | They hold medical information, and people without clinical access can open them |
| Should a Vaccination request have its own steps? | **Later**, as a task of its own | Steps are tied to the statuses (Q4) |
| Who belongs to which requesting unit? | An administrator fills this in before go-live | Without it every Team tab is empty |

### Open

- Crew reminders stay "Queued" until a sender exists (IM-233). Until then crew must be contacted another way.
- ~~The SLA & Turnaround card's Variance can read "−5.0 day" instead of "days".~~ Fixed 2026-12-28.
