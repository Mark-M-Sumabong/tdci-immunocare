# Medical requests: My Requests list

**Status:** Module 0 approved on 2026-12-10 with the recommended answers to section 5. Module 1 (domain and application) built on 2026-12-10 (section 6).

This page covers the list at `/medical-requests/mine`, which is a placeholder today. Team Requests and Approvals will use the same endpoint later with a different scope (decision L9). For the lifecycle the list shows, see the [lifecycle overview](medical-request-lifecycle.md).

No design was supplied. The page follows the style of the Request Full Details mockups: the same header, the same status badge colours as the stage badge, the same SLA badge and the same card styling.

## 1. Audit of the repository (2026-12-10)

- **No list endpoint.** `api/medical-requests` has the wizard's draft endpoints (`GET/PUT drafts/{id}`), the detail endpoints (`GET {id}`, `{id}/overview`) and the commands. Nothing lists requests.
- **The index already exists.** `MedicalRequestConfiguration` has `(ClientId, CreatedBy, Stage)`, commented "My drafts (and later My Requests)". The other indexes are `(ClientId, Stage)`, `(ClientId, RequestedAt)` and `(ClientId, CompletedAt)`. No migration is needed for the "mine" scope.
- **Drafts already belong to their creator.** The draft store filters on `CreatedBy == userId`. A draft is resumed at `/?draft={id}` (the wizard).
- **The paging convention** is `page`, `pageSize` and `hasMore`, with no count query (`CrewPage`, `ClinicPage`; see `MedicalRequestLookups.cs`).
- **SLA:** `SlaCalculator.Calculate(SlaFacts, WorkingCalendar, now)` is pure and needs only the stage, the timestamps and the target days, so it can run per row.
- **Frontend:**
  - `routes/appRoute.ts` already has the `my-requests` route, and `App.tsx` renders `ComingSoonPage` for it.
  - The detail page's breadcrumb and its **Back to List** button already point to `/medical-requests/mine`.
  - There's no shared table component; the dashboard's `CrewAttention` uses a plain `<table>`.
  - `StatusBadge`, `statusConfig.ts`, `PageHeader` and `FilterPopover` can be reused.

## 2. Decisions to approve

**L1. "Mine" means the requests I created.** The scope is `CreatedBy = me`, which is the same rule the drafts already use and the existing index covers. Every request in the list can therefore be opened: the detail page lets the creator open their own requests (decision 8). Only the creator can submit a draft, so "created" and "submitted" are the same person in practice.

**L2. Drafts are included.** A draft row opens the wizard at `/?draft={id}`; every other row opens `/medical-requests/{id}`. Today there is no way back to a saved draft, so the list gives drafts a home.

**L3. Columns:**

| Column | Content |
|---|---|
| Request | submission number (or the draft number for a draft), with the request type below |
| Crew member | name and crew code |
| Purpose | the purpose name, plus the vessel when there's a deployment |
| Status | the stage badge, using the detail page's labels and colours (Draft, Pending Approval, Approved, Clinic Scheduled, Medical Examination, Results & Clearance, Fit-to-Work / Final, Rejected, Cancelled) |
| Clinic & appointment | the clinic name and the appointment date and time, or "—" |
| SLA | the detail page's badge (On Track, At Risk, Breached, Met) with the working days left or overdue; "—" before approval and for rejected or cancelled requests |
| Updated | when the request last changed |

**L4. No outcome in the list.** Cleared / Not Cleared, Valid Until, readiness and Expired stay on the detail page, where their permissions are checked (lifecycle overview, section 3). The list shows only the stage. This keeps the list free of health data, so it needs no clinical-read audit.

**L5. Filters and search:**
- Status tabs: **All**, **Drafts**, **In progress** (Pending Approval to Results & Clearance), **Completed** and **Closed** (Rejected and Cancelled). Each tab shows its count, taken from one grouped query over the index.
- Search by request number, crew name or crew code. A search must be at least 2 characters long.
- Sort: **Updated** (newest first, the default), **Requested on** (newest first; drafts last) or **Target completion** (soonest first).

**L6. Paging:** 20 per page, up to 50, with `hasMore` as elsewhere. The page shows Previous and Next buttons rather than numbered pages, because there is no count query.

**L7. Permission:** `medical-requests.view`, the same permission that opens the module and the detail page. Someone without it gets the existing No Access page.

**L8. Audit:** each list call writes `medical-requests.listed` with the scope, the status tab and the page number. The search text is never logged, because it may be a crew member's name. This matches how `dashboard.viewed` and `crew.searched` are logged.

**L9. One endpoint for all three lists.** `scope=mine` is built now. `scope=team` (every request in the company, needing `view`) and `scope=approvals` (Pending Approval requests I'm allowed to approve and didn't submit, needing `approve`) are added later as one small module each. Any other scope answers 400 for now.

**L10. Empty states:** no requests at all ("You haven't created a request yet", with a **Create Request** button); nothing in this tab; nothing matches the search.

**L11. Mobile:** below the tablet breakpoint, each row becomes a card with the same fields.

**L12. Download Clearance.** The Fit-to-Work / Final mockup has a **Download Clearance** button next to **View Certificate**. Module 5 found it already built: `FinalDetailsCard` shows it, labelled with `overview.resultsClearance.downloadClearance`. Nothing was changed.

## 3. Contract

### `GET /api/medical-requests?scope=mine&status=all&search=&sort=updated&page=1&pageSize=20`

- **Parameters:**
  - `status` is one of `all`, `drafts`, `active`, `completed` or `closed`;
  - `sort` is one of `updated`, `requested` or `target`;
  - a bad value answers 400 with field errors, as the lookups do.
- The list is always scoped to the user's company and to `CreatedBy = me`.

```json
{
  "items": [
    {
      "id": 1950,
      "isDraft": false,
      "number": "IMC-REQ-2026-004728",
      "requestType": "New",
      "crew": { "id": 458, "name": "Santos, Jhiron D.", "code": "CR-10456" },
      "purpose": "PEME (Pre-Employment Medical Examination)",
      "vesselName": "MV Ocean Star",
      "status": "PendingApproval",
      "clinic": { "name": "WellCare Medical Clinic", "appointmentDate": "2026-02-20", "appointmentTime": "10:15" },
      "sla": { "status": "OnTrack", "remainingDays": 1.2, "overdue": false },
      "requestedAt": "2026-02-19T10:24:00+08:00",
      "targetDate": "2026-02-24",
      "updatedAt": "2026-02-19T10:24:00+08:00"
    }
  ],
  "page": 1,
  "pageSize": 20,
  "hasMore": false,
  "counts": { "all": 12, "drafts": 3, "active": 6, "completed": 2, "closed": 1 }
}
```

- When there is no SLA (before approval) or no clinic, `sla` and `clinic` are `null`.
- **Errors:**
  - 400 for invalid parameters;
  - 403 without `medical-requests.view`, logged as `access.denied`;
  - 400 for `scope=team` or `scope=approvals` until those scopes are built.

## 4. Modules (after approval)

| Module | What |
|---|---|
| 1 | Domain and application: the query, its validation, the status groups, the row builder with SLA, and unit tests |
| 2 | Infrastructure: the list store (one page query and one grouped count, both over the existing index) and database tests, including another company's and another user's requests |
| 3 | API: the endpoint, permission, audit and endpoint tests |
| 4 | Frontend building blocks: a reusable `DataTable` (a table on desktop, cards on mobile), status tabs with counts, and paging |
| 5 | The My Requests page: search, tabs, sort, empty states and links to the wizard or the detail page; plus Download Clearance (L12) |
| 6 | Verification and docs; the README row |

## 5. Open questions

1. **Should HR see the whole company's requests here or only their own?** I recommend only their own, with the company-wide view in Team Requests (L9). That keeps "My" meaning mine, and Team Requests is a small module once this endpoint exists.
2. **Should Approvals come before Team Requests?** I recommend building Approvals first, right after this feature. Today an approver has to be sent a link to find the requests waiting for them, and that blocks the lifecycle more than anything else.

## 6. Built so far

### Module 1: domain and application (2026-12-10)

- `RequestList.cs` (Application/MedicalRequests):
  - `RequestListQuery.Create` validates the parameters into field errors, the same way as the crew search. Values are case-insensitive and names only (`"1"` is refused). `team` and `approvals` answer "This list isn't available yet." The search must be 2–100 characters, and the page size 1–50 (default 20).
  - `RequestListStatuses` maps each stage to its tab.
  - `RequestListBuilder`:
    - `Item` builds a row: the submission number, or the request number for a draft; the crew member as "Family, Given" with their code; the clinic, or null.
    - `Sla` uses `SlaCalculator`, with the same facts as the detail page, the results time included (R6). It returns null when no clock applies.
    - `Counts` adds up the stage counts per tab.
  - `IRequestListStore` returns a page, `hasMore` and the stage counts (search applied, status not). It is implemented in Module 2.
  - `RequestListService` (`IRequestLists`) answers null without a signed-in user and doesn't write the access log; the API does (L8).
- Tests: `RequestListTests`, 32 unit tests.

### Module 2: infrastructure (2026-12-10)

- `RequestListStore` (Infrastructure/MedicalRequests) makes two EF queries, both scoped by the client query filter and starting from `CreatedBy = me` (the `(ClientId, CreatedBy, Stage)` index):
  - **Stage counts:** a `GROUP BY "Stage"` with the search applied and the status tab not.
  - **The page:** the tab's stages, in the chosen order, with one extra row to tell `hasMore`.
    - Updated sorts by `ModifiedAt ?? CreatedAt` descending.
    - Requested sorts by `RequestedAt` descending with drafts last; Postgres would otherwise put nulls first.
    - Target sorts by the target date ascending.
    - The id breaks ties every time.
  - The page query also reads the purpose and its SLA target, the vessel (from the deployment), the clinic name, and the first approval time (from the status history), for the SLA.
  - **Search:** `ILIKE` contains on the request number, the submission number, "Family, Given", "Given Family" and the crew code. `%` and `_` are literal (`LikePattern`), as in the crew search.
- Registered in `DependencyInjection.cs` (`IRequestListStore`, `IRequestLists`). No migration: the model has no pending changes.
- Tests: `RequestListTests` (DatabaseTests), 8 tests:
  - only the user's own requests appear, and another user's never do;
  - another company sees none of them;
  - an empty list for a new user;
  - search by crew code and by request number, with the counts narrowed;
  - wildcards are treated as text;
  - paging with `hasMore`;
  - order by last change (moves after an edit) and by target date;
  - an approved request's row: numbers, clinic and appointment, approval time, the Active and Drafts tabs, and the Requested order with the draft last.
- Full suite: 1050 unit, 331 integration and 131 database tests pass.

### Module 3: API, authorization and audit (2026-12-10)

- `RequestListController` handles `GET /api/medical-requests`. It needs `medical-requests.view` only, so it is separate from `MedicalRequestsController`, which also needs `create`.
  - Every parameter is optional. Bad values answer 400 with the field errors (`scope`, `status`, `search`, `sort`, `page`, `pageSize`); `team` and `approvals` answer "This list isn't available yet."
  - Without the permission it answers 403, logged as `access.denied` by the permission filter. Without a signed-in user it answers 401.
- **Audit (L8):** `AccessEvents.RequestsListed` (`medical-requests.listed`) is written before the page is returned. If the log can't be written, nothing is shown (500).
  - Its subjects are the crew members on the page; an empty page has none.
  - Its detail names the scope, the tab, the page and the row count, plus "searched" when a search was applied, but never the search text. Example: `mine, completed, page 2, searched: 1 request`.
  - The audit screen labels the event "Viewed their request list".
- Tests: `RequestListEndpointTests` (IntegrationTests), 9 tests:
  - the JSON shape (numbers, draft and submitted rows, crew, clinic, SLA, target, counts);
  - the parameters reaching the store;
  - the search kept out of the log;
  - an empty page;
  - the 400s, including the scopes not built yet;
  - 403 with `access.denied`;
  - 401;
  - failing closed when the log can't be written.
- Full suite: 1050 unit and 340 integration tests pass. The database tests are unchanged by this module; 131 passed in Module 2.

### Module 4: frontend shared building blocks (2026-12-10)

- `components/data/DataTable.tsx`/`.css`: a generic table, with columns defined by `{ id, header, cell, primary?, align? }`.
  - **Primary cell:** a row header (`<th scope="row">`) whose first link covers the whole row through a stretched `::after`. A click anywhere opens the row, and there is still one link per row for keyboards and screen readers; the focused row gets an outline.
  - **Other states:** a visually hidden caption; `busy` dims the old rows while a page loads (`aria-busy`); `empty` replaces the table when there are no rows.
  - **Narrow screens (760px and below):** each row becomes a card, and each cell is labelled by its header (`data-label`).
- `components/navigation/FilterTabs.tsx`/`.css`: a group of toggle buttons (`aria-pressed`) with counts. A screen reader hears the count as text, e.g. "3 requests". They are buttons rather than links or a tablist because they filter one list.
- `components/navigation/Pager.tsx`/`.css`: Previous, "Page n" and Next, for a list paged with `hasMore` and no total. It is hidden when there is only one page.
- `types/requestList.ts` holds the contract's types. `services/requestListService.ts` (`list`) sends `scope=mine` by default and leaves out empty parameters.
- Checks: lint, type check and build pass.

### Module 5: the My Requests page (2026-12-10)

- `features/medical-requests/list/MyRequestsPage.tsx`/`.css`, at `/medical-requests/mine`:
  - **The page:** the header (with Create Request when the user may create), a search box, a sort select, the status tabs with counts, the table and the pager.
  - **Rows:** every row links to `/medical-requests/{id}`. For a draft, that address hands over to the wizard, as it already did (the frame answers a draft reference), so drafts need no special link.
  - **Columns (L3):** the number and request type, or "Continue in the wizard" for a draft; the crew name and code; the purpose and vessel; the status badge (the detail page's labels and tones); the clinic and appointment, or "Not chosen yet"; the SLA badge with the days left or overdue, or "Starts at approval" / "—"; and when the row was last updated.
  - **Search:** runs 300 ms after the last keystroke. Below 2 characters it isn't sent, and a hint says so; a clear button empties it.
  - **The address keeps the list's state** (`?status=&search=&sort=&page=`, replaced rather than pushed), so Back from a request returns to the same tab, search and page.
  - **Loading:** while a new query's answer is on the way, the old rows stay, dimmed. A page past the end steps back one page. A failure shows the message and Try again.
  - **Screen readers** hear a status line with the row count or "Loading your requests…".
  - **Empty states (L10):** no requests yet (with Create Request), nothing in this tab, and no matches for the search.
- `i18n/list.en.ts` (`medicalRequests.list.*`) holds the page's texts.
- `App.tsx`:
  - The menu's My Requests now opens `/medical-requests/mine` instead of the "not built yet" placeholder.
  - The route renders the page.
  - The wizard's Cancel returns to My Requests.
- The dev API was restarted with the new endpoint.
- Checks: lint, type check and build pass.

### Module 6: verification and docs (2026-12-10)

**Automated checks (the local equivalent of CI):**
- Release build: 0 errors. The only warning is the existing ASP0000.
- Tests: 1050 unit, 340 integration and 131 database tests pass.
- No pending model changes; the idempotent migration script is generated (149 KB). This feature needs no migration.
- Frontend: lint, type check and build pass.
- `npm ci` and the container image weren't run. The Vite dev server locks a rolldown file during `npm ci`, and Docker isn't installed here. The lockfile is unchanged.

**What the dev database predicts for the administrator** (requests created by user 21):

| Tab | All | Drafts | In progress | Completed | Closed |
|---|---|---|---|---|---|
| Count | 33 | 9 | 18 (17 Pending Approval, 1 Approved) | 4 | 2 |

The ~1,900 demo requests were created by the seed, not by a user, so they don't appear in anyone's My Requests.

**Browser checklist** (http://localhost:5174, signed in as the administrator):
1. The sidebar's My Requests opens the list, not "not built yet". The tab counts match the table above.
2. Each tab narrows the rows. In progress shows Pending Approval and Approved badges in the detail page's colours.
3. Searching a crew ID or part of a request number narrows the rows and the counts. One character shows the "at least 2 characters" hint. The clear button resets the search.
4. Sort by Requested on puts drafts last; Target completion puts the soonest first.
5. With more than 20 rows in a tab, Next and Previous page through them.
6. Clicking a draft row opens the wizard on that draft. Clicking a submitted row opens its detail page, and Back returns to the same tab, search and page.
7. At 760px or narrower, the rows become cards with labelled fields.
8. The audit screen shows "Viewed their request list" entries, with the crew members as subjects and no search text. The stage events now have labels too.
9. Signed in as Test Medical Officer, My Requests is empty ("You haven't created a request yet"). It lists only that user's own requests, even though an approver can open others from the detail page.

**Docs and labels:**
- README.md has a My Requests row.
- The audit screen now labels every access event the backend writes. Nine of them, added with the later stages, showed raw names before.
