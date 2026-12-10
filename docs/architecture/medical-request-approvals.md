# Medical requests: Approvals queue

**Status:** Module 0 approved on 2026-12-10 with the recommended answers to section 5. Modules 1 (domain and application), 2 (the database query), 3 (the endpoint), 4 (the badge and the way back) and 5 (the page) built on 2026-12-10 (section 6). Module 6 verified it on the dev database on 2026-12-10 (section 7). The browser checklist is waiting for a run.

This page covers the list at `/medical-requests/approvals`, which is a placeholder today. It shows the requests waiting for the signed-in user's decision. It is the second scope of the list endpoint built for [My Requests](medical-request-list.md) (decision L9 there), and it reuses that feature's query, store, table, tabs and pager. Approving and rejecting stay on the detail page, where they already work (medical-request-detail.md, section 9).

## 1. Audit of the repository (2026-12-10)

- **Menu:** `navigation.ts` already has **Approvals** (`medical-requests/approvals`), shown only with `medical-requests.approve` (Administrator and Medical Officer). `App.tsx` renders `ComingSoonPage` for it.
- **The four-eyes rule** (`RequestDecisionService`): a request can be decided only while it is Pending Approval, and never by its submitter (`own-request`, 403). Detail page decision 8: anyone who can approve can open any submitted request in the company.
- **The list endpoint** (`GET /api/medical-requests`) refuses `scope=approvals` with "This list isn't available yet." The store and query are built for `scope=mine`, with `(ClientId, CreatedBy, Stage)` as their index. `(ClientId, Stage)` exists for the pending queue.
- **The request** stores its `Priority` (Standard, Urgent, Critical), `SubmittedBy`, `RequestedAt` (the submission time) and its requesting unit.
- **The detail page:** its breadcrumb and **Back to List** always lead to My Requests.
- **Dev data:** all 17 Pending Approval requests in the dev database were submitted by the administrator (user 21). The administrator's queue will therefore be empty, and Test Medical Officer's will hold all 17. This is the four-eyes rule working, not a bug.

## 2. Decisions to approve

**A1. The queue holds the company's Pending Approval requests that the user didn't submit.** The scope is `Stage = PendingApproval` and `SubmittedBy ≠ me`, using `CreatedBy` for older rows without a submitter, so it uses the same rule as the decision service. It needs `medical-requests.approve`; without it the answer is 403, logged as `access.denied`. Every row can then be approved by the person looking at it.

**A2. Priority tabs instead of status tabs:** **All**, **Critical**, **Urgent** and **Standard**, each with its count (search applied). Every row has the same status, so status tabs would say nothing.

**A3. The default order is most urgent first, then the longest waiting.** That means Critical, then Urgent, then Standard, and within each the oldest submission first. The other sorts are **Waiting longest** (oldest submission first, ignoring priority) and **Target completion** (soonest first). The queue is worked through from the top, so the top should be what needs a decision first.

**A4. Columns:**

| Column | Content |
|---|---|
| Request | the submission number, with the request type below |
| Crew member | name and crew code |
| Purpose | the purpose, with the vessel below |
| Priority | badge: Critical (red), Urgent (amber), Standard (grey) |
| Requested by | the submitter's name, with the requesting unit below |
| Waiting | working days since submission, on the client's calendar (e.g. "1.5 working days"), with the submission time below |
| Target completion | the requested target date |

There is no SLA column: the SLA clock starts at approval, so every row would show "Starts at approval". The list shows no outcome or health data, as with My Requests (L4).

**A5. No approving from the list.** A row opens the detail page, where the Approve and Reject dialogs (note, reason, idempotency, refusals) already exist. There is no bulk approval. A decision should be made with the request in front of the approver, and reusing the dialogs avoids a second path to keep correct.

**A6. The detail page returns to where it was opened from.** Rows in Approvals link to `/medical-requests/{id}?from=approvals`. With that marker, the detail page's breadcrumb reads "Approvals" and **Back to List** returns to the queue, including its tab, search and page. Without it, both lead to My Requests as today. After approving, the approver is one click from the next request.

**A7. Search, paging and audit as in My Requests.**
- Search by request number, crew name or crew ID; 20 per page with `hasMore`.
- Each page is logged as `medical-requests.listed`, with detail `approvals, <tab>, page n: …` and the crew members as subjects, never the search text.

**A8. Empty states:** nothing waiting ("No requests are waiting for your approval"); nothing in this priority tab; no search matches. When the user has submitted pending requests of their own, the empty state also says that their own requests are approved by someone else and are listed in My Requests.

**A9. Not in this feature:**
- a count badge on the sidebar's Approvals item, which would be one more call on every page. I'd add it later with notifications.
- Team Requests (`scope=team`), the next scope.

## 3. Contract

### `GET /api/medical-requests?scope=approvals&priority=all&search=&sort=priority&page=1&pageSize=20`

- **New for this scope:**
  - `priority`: one of `all`, `critical`, `urgent` or `standard`;
  - `sort`: one of `priority` (default), `waiting` or `target`.
- **Rules:**
  - `status` must be left out or be `all`;
  - `priority` and the new sorts are refused for `scope=mine`, and `updated` and `requested` for `scope=approvals`, each with a field error;
  - without `medical-requests.approve`, `scope=approvals` answers 403.
- **Items:** the same as My Requests, plus three fields on every item:

```json
{
  "priority": "Urgent",
  "requestedBy": { "name": "Mark Sumabong", "unit": "HR – Manning & Deployment" },
  "waitingWorkingDays": 1.5
}
```

  - `waitingWorkingDays` is null unless the request is Pending Approval.
  - `requestedBy.name` is null when the submitter's account no longer exists.
- **Counts:** for `scope=approvals`, `counts` is `{ "all": 17, "critical": 2, "urgent": 6, "standard": 9 }`. For `scope=mine` it is unchanged.

## 4. Modules (after approval)

| Module | What |
|---|---|
| 1 | Domain and application: the approvals scope and its validation, the priority tabs and sorts, the waiting time, the new item fields; unit tests |
| 2 | Infrastructure: the approvals query (Pending Approval, not mine, priority order, submitter name and unit) and database tests: another user's own request is excluded, as are another company's and other statuses |
| 3 | API: `approve` required for the scope, audit detail, endpoint tests |
| 4 | Frontend: the priority badge; `from=approvals` on the detail page (breadcrumb, Back to List) |
| 5 | The Approvals page: priority tabs, columns, sorts, empty states; the menu and the route |
| 6 | Verification (as Test Medical Officer, who sees the 17 pending requests) and docs |

## 5. Open questions

1. **Should Administrator see the whole company's queue?** I recommend yes. Administrator holds `approve` like Medical Officer does, and a second approver avoids a queue that only one person can clear.
2. **Should a rejected or approved request vanish from the queue at once?** I recommend yes. The queue is "waiting for a decision", and a decided request is in its creator's My Requests. A "Decided by me" history would be a separate tab, later, if wanted.

## 6. Built so far

### Module 1: domain and application (2026-12-10)

`RequestList.cs` (Application/MedicalRequests), extended without changing My Requests:
- **Scope and tabs:** `RequestListScope.Approvals` and `RequestListPriority` (All, Critical, Urgent, Standard). `RequestListStatuses.PriorityOf` maps each tab to its priority.
- **Sorts:** `RequestListSort` gains `Priority` (the approvals default) and `Waiting`. Each scope accepts only its own sorts, plus `Target`.
- **Validation:** `RequestListQuery.Create` takes an optional `priority`. For approvals, a status filter or a My Requests sort is refused; for My Requests, a priority filter or an approvals sort is refused; each with its own message. `team` is still "not available yet".
- **Rows and items:** `RequestListRow` carries the priority, the submitter's name and the requesting unit. Each item now has:
  - `priority`;
  - `requestedBy` (`{ name, unit }`; no name for a draft);
  - `waitingWorkingDays`: working days since submission on the client's calendar, rounded down to one decimal, and only while Pending Approval.
- **Counts:** `RequestListPriorityCounts` for approvals. `RequestListView.Counts` is declared as `object`, so each scope's counts are written with their own fields.
- **Interim guard:** until Module 2, `RequestListStore` refuses any scope but Mine, so an approvals call can never be answered with the caller's own requests. Module 2 replaced it.
- **Tests:** 13 new unit tests (1063 pass). The endpoint test for unbuilt lists now covers `team` only (8 list endpoint tests pass).

### Module 2: the approvals query (2026-12-10)

`RequestListStore.cs` (Infrastructure/MedicalRequests) now serves both lists:
- **The queue (A1):** requests in Pending Approval whose submitter (the creator when no submitter is recorded) is someone other than the caller. *Corrected in Module 6:* a request with neither recorded is listed, because the decision service lets it be decided (section 7). The query starts from the existing `(ClientId, Stage)` index, so no migration is needed.
- **Search:** the same matching as My Requests (request or submission number, crew name, employee number).
- **Counts (A2):** per priority, with the search applied but not the priority tab.
- **Order (A3):** priority is stored as text, so the query ranks it explicitly: Critical, Urgent, Standard, then oldest submission, then id. Waiting is oldest submission first. Target is soonest target first.
- **Every row**, in both lists, now carries the priority, the submitter's display name and the requesting unit's name. Each is a correlated subquery, so a missing user or unit never drops the row.
- **Scopes:** the switch refuses any scope that isn't built (only `team` today, which validation already turns away).
- **Database tests:** 5 new tests, 13 in `RequestListTests`. The queue is shared by every test in the company, so these tests check only their own requests within it, and check that the counts match the whole queue read page by page.
  - It holds others' pending requests: not the approver's own, not approved ones, not drafts.
  - Each sort, with Critical first and ties broken by the oldest submission.
  - The priority tab narrows the rows but not the counts.
  - A row carries its priority, submitter and unit, and a search narrows the counts.
  - Another company sees none of the queue.
- **Results:** 1063 unit, 339 integration and 136 database tests pass.
- **Permissions:** the store applies no permission check; the controller does (Module 3).

### Module 3: the endpoint (2026-12-10)

`RequestListController.cs` (Api/Controllers):
- **New parameter:** `priority`, passed to `RequestListQuery.Create`. The status, priority and sort rules each answer 400 with their own field error.
- **Permission (A1):** after the parameters are valid, `scope=approvals` needs `medical-requests.approve`.
  - Without it, the answer is 403 ("You can't approve or reject requests."). Nothing is read.
  - The refusal is logged as `access.denied` with detail "approvals list refused, no approve permission".
  - The answer is already decided, so a failed log write is recorded in the application log and the answer stays 403, as for the other refusals (FinalizationController).
  - Bad parameters answer 400 before the permission is checked. A 400 shows nothing about the queue.
- **Audit (A7):** each queue page is logged as `medical-requests.listed`.
  - The detail names the priority tab: "approvals, urgent, page 3, searched: 1 request".
  - The crew members are the subjects. The search text is never logged.
  - If the log can't be written, nothing is shown, as in My Requests.
- **Endpoint tests:** 6 new tests (14 list endpoint tests):
  - the queue's JSON: priority counts, priority, `requestedBy`, `waitingWorkingDays`, and the audit entry;
  - the parameters are read and the search text is never logged;
  - the 403 and its log entry, also when the log can't be written;
  - the queue's 400s;
  - My Requests refuses the queue's priority and sorts.
- **Results:** 1063 unit, 345 integration and 136 database tests pass.

### Module 4: the priority badge and the way back (2026-12-10)

- **Priority badge:** `PriorityBadge` (features/medical-requests) shows a `StatusBadge` whose tone comes from `priorityTone` in `statusConfig.ts`: Critical `danger`, Urgent `warning`, Standard `neutral`. The label always names the priority. The Overview's Priority row now uses it, so an approver sees the same signal in the queue and on the request.
- **Addresses (`routes/appRoute.ts`):**
  - `/medical-requests/approvals` is its own route (`approvals`).
  - A request's route carries `from: 'approvals' | null`, read from `?from=approvals`; any other value is ignored.
  - `appPaths.request` and `appPaths.requestTab` take an optional `from`, so the tabs and the detail page's own redirects keep the marker. A reload still knows where the request was opened from.
- **The way back (`routes/listReturn.ts`, A6):**
  - Each list records its last address (tab, search, sort and page) as it writes them into the address bar. My Requests does so now; the queue will in Module 5.
  - Opened with `from=approvals`, the detail page's breadcrumb reads "Approvals". Breadcrumb and Back to List lead to the queue as it was left; without the marker, to My Requests as it was left.
  - The addresses are kept in memory only, never in browser storage. After a reload, Back to List opens the list's first page.
  - My Requests also gains this: Back to List used to open its first page.
- **App:**
  - The Approvals menu item opens `/medical-requests/approvals`.
  - It shows the "coming soon" placeholder until Module 5, with the same `approve` gate as the menu.
  - The sidebar highlights Approvals on the queue and on a request opened from it.
- **Checks:** typecheck, lint and production build pass. There is no frontend test framework; the browser checks come in Module 6.

### Module 5: the queue page (2026-12-10)

- **Contract addition (A8):** the approvals counts gain `ownPending`, the number of the caller's own requests in Pending Approval.
  - Not searched; a number only, no names.
  - Counted with one more query, by the store.
  - Carried by `RequestListPage.OwnPending` and `RequestListPriorityCounts.OwnPending`.
  - Tests: the service unit test, the queue database test (each user counts their own, an approved request doesn't count) and the endpoint JSON test.
- **Types and service:**
  - `requestList.ts` gains `ApprovalsPriority`, `ApprovalsSort`, `ApprovalsCounts`, and the items' `priority`, `requestedBy` and `waitingWorkingDays`.
  - `RequestList` is generic over its counts.
  - `requestListService.approvals()` calls `scope=approvals`.
- **Strings:** `i18n/approvals.en.ts`, under `medicalRequests.approvals.*`. The search, paging and count texts are shared with My Requests.
- **`ApprovalsPage` (`/medical-requests/approvals`):**
  - Priority tabs with counts (A2).
  - Search: 2 characters or more, 300 ms after the last keystroke.
  - Sorts: Priority (default), Waiting longest, Target completion (A3).
  - Previous and Next paging. The tab, search, sort and page are kept in the address and remembered for Back to List (A6).
  - Columns (A4): request (number, request type), crew (name, code), purpose (and vessel), priority badge, requested by (name, unit), waiting ("2.1 working days"), target.
  - Each row links to `/medical-requests/{id}?from=approvals`. There is no deciding from the list (A5).
- **Empty states (A8):**
  - no matches;
  - an empty priority tab;
  - nothing waiting. This one adds a note with a link to My Requests when the user has requests of their own waiting.
- **Problem states:**
  - a 403 (the permission was removed after sign-in) shows a plain "no approval queue for you" callout instead of the table;
  - other failures show Try again;
  - a page past the end steps back to the last page with rows.
- **Layout:** the page reuses My Requests' layout classes (`MyRequestsPage.css`); `ApprovalsPage.css` holds only the own-requests note.
- **App:** the `approvals` route renders the page, behind the same `approve` gate as the menu.
- **Checks:**
  - 1063 unit, 345 integration and 136 database tests pass;
  - typecheck, lint and production build pass;
  - the dev API was restarted with the new code;
  - the browser checks are Module 6.

## 7. Verification (Module 6, 2026-12-10)

### A correction found on the dev database

- **What the dev database showed:** the demo company has 333 requests in Pending Approval. 316 of them come from the demo seed (2026-12-04) and record neither a submitter nor a creator.
- **Why that was a problem:** Module 2 left such requests out of the queue, but the decision service allows deciding them. `Submitter == userId` is never true for null, so an approver could approve them from the detail page.
- **The fix:** A1 requires the queue to follow the decision service's rule, so the store now lists them. The query tests the null explicitly, because SQL's `NULL <> id` is never true.
- **New database test:** a request with no submitter or creator is in everyone's queue, has no submitter name, and is nobody's `ownPending`. Its update clears the submission record too, as the `CK` constraint on submissions requires.
- **Real requests are unaffected:** submitting always records the submitter.

### The queue on the dev database (read-only queries)

| User | Approve permission | In the queue | `ownPending` |
|---|---|---|---|
| 21, the administrator | yes | 316 (everything but their own 17) | 17 |
| 22, Test Medical Officer | yes | 333 | 0 |

All 333 pending requests are Standard, so the Critical and Urgent tabs are empty in the dev data. Their counts read 0.

### Automated checks

- **Backend:** 1063 unit, 345 integration and 137 database tests pass.
- **Frontend:** typecheck, lint and production build pass.

### Access check

- **Who sees the queue:** only users with `medical-requests.approve` see the menu item and can open the address. The endpoint answers 403 to anyone else and logs `access.denied` (endpoint tests).
- **No outcomes or restricted data:** the queue shows none. The items carry the same fields as My Requests plus priority, requester and waiting time. Every page is audited with the crew members as subjects and without the search text.
- **No deciding from the list (A5):** every Approve and Reject still goes through the detail page and its four-eyes check.

### Browser checklist (to run once, signed in as Test Medical Officer unless noted)

1. The sidebar's Medical Requests → Approvals opens `/medical-requests/approvals`, with the Approvals item highlighted.
2. The tabs read All 333, Critical 0, Urgent 0, Standard 333. The rows are Standard badges, oldest submission first, and the waiting column shows working days.
3. Critical shows the "Nothing here" state. Search for a crew ID narrows the rows and the counts. A search with no matches shows "No matches".
4. Sort by Waiting longest and by Target completion reorders the rows. Next and Previous page through, and the address keeps the tab, search, sort and page.
5. Opening a row:
   - goes to the request with `?from=approvals`;
   - the breadcrumb reads "Approvals / Request Details";
   - the Overview's Priority shows the badge;
   - switching tabs keeps `?from=approvals`;
   - Back to List returns to the same tab, search and page.
6. Approve a request there. Back to List shows the queue without it, and the counts are one lower.
7. As the administrator (user 21):
   - the queue reads All 316;
   - none of the rows are their own;
   - a search matching only their own requests shows "No matches".
   - The own-requests note (A8) shows only when the queue is empty, which the dev data never is; the endpoint test covers `ownPending`.
8. Opening a request from My Requests still shows "My Requests / Request Details", and Back to List returns to My Requests on its tab and page.
9. In Settings → Audit:
   - each queue page appears as "Viewed a request list" with detail "approvals, all, page 1: 20 requests";
   - a search shows ", searched" and never the text.
