# Record Requests: who was asked to update a record, and what is still open

**Status:** approved 2027-01-02, with the recommendations of [section 9](#9-questions-for-approval) (Q1 to Q9) and the changes R-1 to R-3. Part A1, the backend ([section 10](#10-part-a1-as-built)), and Part A2, the page ([section 11](#11-part-a2-as-built)), are built.

## 1. Goal

One page that answers three questions about the crew's medical records:

1. **What do I have to do?** Update requests assigned to me, and my own unfinished record updates.
2. **What is still open?** Every request that waits, for whom, and since when.
3. **What happened to it?** Requests that were done, cancelled, applied or rejected, by whom and when.

The menu item Crew Medical Records › Record Requests exists and says "Coming soon". No other page answers these:

| Page | Answers | Doesn't answer |
|---|---|---|
| All Records | Does this crew member have something open? | Who was asked, by when, and what is overdue, across all crew |
| Approvals › Crew records | Which record updates wait for **my decision**? | Updates I submitted, and requests nobody has started |
| The bell | I was told something | What is still open after the notice is read |

**Out of scope:** medical requests (they have Team Requests), medical summaries and deployment clearances; approving (that stays in Approvals); clinical history and its reviews (Parts B to D of [crew-medical-records.md](crew-medical-records.md), section 17); reminders and email; requests from crew members or HR.

## 2. What exists already

| Need | What the repository has | Use |
|---|---|---|
| "Please update this record" | `RecordUpdateRequests`: reason from a list, due date, requester, assignee; Open, Fulfilled or Cancelled | Read, and one new action (D5) |
| "Change these values" | `RecordUpdates`: type, reason, priority, needed by, number `MRU-…`; Draft, Pending Approval, Applied, Rejected or Withdrawn | Read only |
| Cancel, mark as done | `POST /update-requests/{id}/cancel` and `/fulfil`, with `CloseUpdateDialog` | Reuse |
| Start the update | The record update flow, which can close the open request | Link to it |
| Who may be asked | `RecordUpdateAssignees` | Reuse |
| One update | Its own page, which also decides who may open it | Link to it |
| Audit | `CrewRecordsListed` for lists, `AuditLogs` for changes | Reuse |
| Screen parts | `KpiTile`, `FilterTabs`, `SelectableTable`, `StatusBadge` | Reuse |

**Limits found while checking the code**

1. **A closed update request can't be seen anywhere.** The hub and the preview show only the open one.
2. **An update request can't be given to someone else.** When the assignee is away, it must be cancelled and made again, and the history then shows a cancelled request.
3. **A draft update is hard to find again.** Only its author may see it, and the only way back is to start an update for the same crew member.
4. **The two kinds have different audiences.** An update request holds no clinical value, because its reason comes from a list. A record update can concern an examination or a fitness outcome, and its page needs `view-clinical`.
5. **Update requests have no number**, so the page names them by crew member and date.
6. **Only the Administrator and the Medical Officer have `crew-records.view`**, so today only they would open this page.

## 3. Decisions

### D1: two kinds, one list

The page shows **Update requests** and **Record updates** in one list, with a Kind column and filter. Both answer "what is open about this crew member's record", and one often leads to the other.

They stay two tables with their own rules. The list only reads them.

### D2: who sees what

| | Update requests | Record updates |
|---|---|---|
| Needs | `crew-records.view` | `crew-records.view` and `view-clinical` |
| Drafts | – | Only the author's own |
| Without `view-clinical` | Shown | **Left out of the answer**, its counts and its filters, not just hidden |

- **No new permission and no new grant.**
- The list never holds a value: no outcome, restriction, diagnosis, certificate number, field change, note or remark.
- A record update's row says what kind of change it is and the reason from the list, as Approvals › Crew records does. It says "Examination" or the certificate's type, nothing more.
- Another company's rows don't exist for the user: 404.

### D3: the status shown

One wording for both kinds, worked out when read:

| Shown | Update request | Record update |
|---|---|---|
| **Draft** | – | `Draft`, own only |
| **Open** | `Open` | – |
| **Waiting for approval** | – | `PendingApproval` |
| **Done** | `Fulfilled` | `Applied` |
| **Rejected** | – | `Rejected` |
| **Cancelled** | `Cancelled` | `Withdrawn` |

**Overdue** is a mark beside Open, Draft or Waiting for approval, not a status: the due date ("Needed by" for a record update) is before today in the company's calendar. On the day itself it isn't overdue. Without a date it is never overdue.

### D4: views

| View | Holds | Default order |
|---|---|---|
| **For me** (opens first) | Open update requests assigned to me; my own drafts; my own updates that were rejected in the last 30 days | Overdue first, then by date, then oldest |
| **Open** | Everything not finished that I may see | The same |
| **Closed** | Done, rejected and cancelled | Newest first |

- Three tiles above it: **For me**, **Open**, **Overdue**. They count what the list shows, by the same query, so they can't disagree with it.
- Filters: kind, reason, assignee, vessel, and search by crew ID or name. The search text is never logged.
- The view, filters and page are in the address, as on the other lists. 20 rows a page, at most 100.
- "For me" leaves out updates that wait for my approval. It shows one line with their number and a link to Approvals, so there is only one place to decide.

### D5: actions on a row

| Action | For | Who | Exists |
|---|---|---|:-:|
| Open the crew member | Both | Everyone who sees the row | ✓ |
| Start the update | Open request | `request-update` and `view-clinical` | ✓ |
| Continue, or open the update | Record update | As its page decides | ✓ |
| Mark as done | Open request | `crew-records.edit` | ✓ |
| Cancel | Open request | The requester, or `crew-records.edit` | ✓ |
| **Change assignee or due date** | Open request | The requester, or `crew-records.edit` | **New** |

**Changing the assignee:**

- The same rules as for a new request: an active user who can update records, and a due date of today or later. An old due date that isn't changed may stay.
- It uses the row version. Somebody else's change in between gives 409 `stale-version`; a closed request 409 `update-request-closed`.
- The new assignee gets the existing notice. The earlier assignee's notice then reads "A medical record update no longer needs you", as it does when the request is closed. Changing only the date sends nothing.
- The change history keeps the old and new assignee and date. No reason is asked.
- No bulk actions. Every change is one decision about one person's record.

### D6: no export

The list names people next to medical record work, and nobody has asked for a file. Export Records and the Compliance Report cover reporting.

### D7: audit

Each opened page of the list writes one `CrewRecordsListed` entry with the crew ids on it, the view and the number of rows, before the answer is sent. No names, no search text. Refusals are written as elsewhere.

## 4. Changes to existing behaviour (each needs approval)

| # | Change | Why |
|---|---|---|
| R-1 | The menu's Record Requests opens this page instead of "Coming soon" | The goal |
| R-2 | "You were asked to update a medical record" opens this page with that request marked, instead of the crew member's preview. The preview is one click further | The assignee can then start, pass on or close it in one place |
| R-3 | An earlier assignee's notice changes its text when the request goes to someone else | D5 |

The records hub, Quick Access, the preview, Approvals and the figures on every page stay as they are. **Pending Updates** keeps counting crew members; this page counts requests. The tile's help text will say so.

## 5. Contract

The base address is `/api/crew-medical-records`. Everything needs `crew-records.view`.

| Endpoint | Also needs | Notes |
|---|---|---|
| `GET /record-requests` | | `view` (`mine`, `open`, `closed`), `kind` (`request`, `update`), `reason`, `assignee` (id), `vessel` (id or `none`), `overdue`, `q`, `page`, `pageSize`. 400 for an unknown value |
| `GET /record-requests/filters` | | Reasons, assignees and vessels; the three counts; how many updates wait for the user's approval |
| `POST /update-requests/{id}/reassign` | The requester, or `edit` | `{ assigneeUserId, dueDate, version }`. 409 `stale-version`, `update-request-closed` |

**A row:** `kind`, `id`, `number` (record updates), `crewId`, `employeeNumber`, `crewName`, `crewActive`, `vesselName`, `about`, `subject`, `changeType`, `reasonName`, `priority`, `status`, `overdue`, `dueOn`, `requestedByName`, `requestedAt`, `assignee`, `closedByName`, `closedAt`, `version`, and what this user may do: `canStart`, `canOpen`, `canComplete`, `canCancel`, `canReassign`.

`kind=update` without `view-clinical` is refused with 403, and written down. Without `kind` the updates are left out silently.

## 6. Database

**No migration.** Everything needed is stored. Both tables are small: one open request per crew member, one draft per user and crew member. An index is added only if a measurement on 1,248 crew and 5,000 closed rows shows a need.

## 7. The page

`/crew-medical-records/requests`, with the title "Record Requests".

- Tiles, view tabs, filters, then the list. On a phone the rows become cards.
- Columns: Crew member (with crew ID and vessel), What, Reason, Status with the overdue mark, Due, Assigned to, Requested by.
- One main button per row: **Start update**, **Continue** or **Open**. The rest is in the row's menu.
- **New Request** opens the existing flow: choose a crew member first, then the dialog or the record update, as Quick Access does. Who can do both chooses ([section 11](#11-part-a2-as-built)).
- Empty "For me": "Nothing waits for you." with a link to Open. Every view has its own loading, empty and error text.
- Texts go into `i18n/recordRequests.en.ts`. Dates follow the company's calendar.

## 8. Parts

| Part | Contents | Done when |
|---|---|---|
| **A1** backend | The list, counts, filters, reassign, audit, notices | Unit, API and database tests pass: statuses, overdue on and after the day, each view, `view-clinical` left out, drafts only for their author, another company, two people changing one request |
| **A2** page | The page, the dialog, the menu and the notice's link | Frontend tests; checked in the browser as Medical Officer and as a role without access, on a phone width too |

## 9. Questions for approval

| # | Question | Recommendation | Why |
|---|---|---|---|
| Q1 | Both kinds in one list? | **Yes** | A request usually becomes an update. Two pages would each show half of the work |
| Q2 | Leave record updates out without `view-clinical`? | **Yes** | They can concern an examination. This is today's rule for their page and approvals |
| Q3 | Allow changing the assignee and due date? | **Yes** | Otherwise an absence means cancelling and asking again |
| Q4 | May the requester change it too, not only someone with `edit`? | **Yes** | The requester can already cancel it, which does more |
| Q5 | Open the notice on this page (R-2)? | **Yes** | The person who was asked can act there straight away |
| Q6 | Let other roles, such as HR or Crewing, open the page? | **No, not now** | They have no access to crew records today. Giving it is a privacy decision of its own, for the DPO |
| Q7 | Export? | **No** | D6. Easy to add later if somebody needs it |
| Q8 | Give update requests a number? | **No** | One is open per crew member, so the crew ID identifies it. Numbers would need a migration |
| Q9 | Reminders for overdue requests? | **Not now** | There are no background jobs or email yet. The Overdue tile shows them |

**To approve:** Q1 to Q9 and R-1 to R-3. No new permission, role grant, dependency or migration is needed.

## 10. Part A1, as built

| Where | What |
|---|---|
| `Application/CrewRecords/RecordRequests.cs` | The list's question, its one wording for both kinds, what a user may do with a row, and the counts |
| `Infrastructure/CrewRecords/RecordRequestStore.cs` | Both tables' rows in one order, paged by the database |
| `RecordUpdateRequest.Reassign`, `RecordUpdateService.ReassignAsync` | The new action, with the same lock, version and permission checks as closing a request |
| `Api/Controllers/RecordRequestsController.cs`; `reassign` on `CrewMedicalRecordsController` | The endpoints of section 5 |

**Details settled while building**

- **The filters' answer has two lists of people:** `assignees` for the filter, also with people who were asked before and can't be asked now, and `assignable` for the dialog.
- **Filtering by assignee leaves record updates out**, because they aren't assigned to anybody.
- **Requests about crew who have left are listed too**, or nobody could close them. `crewActive` is false, and there is nothing to start.
- **A row names an examination with `about`**, since a draft that hasn't chosen a certificate type has no `subject` either.
- **`canComplete` instead of `canClose`**, and **`canOpen`** for a record update.
- **A notice about an update request carries `updateRequestId` and `forYou`**, for R-2 and R-3. The bell uses them since Part A2.
- No migration was needed.

## 11. Part A2, as built

The page is in `frontend/src/features/crew-medical-records/requests/`, with its texts in `i18n/recordRequests.en.ts` and its calls in `services/recordRequests.ts`. Asking for, finishing and cancelling a request use the records hub's dialogs.

**Details settled while building**

- **A notice opens the view that holds its request now** (For me, Open or Closed), searched by the crew ID, with the row marked "From your notice". So the request is found however long the list is.
- **The Kind filter isn't shown** to users who get one kind only.
- **Overdue only isn't offered under Closed**, where nothing is overdue.
- **After a refused change** ("Someone else changed this update request") the list is loaded again when the dialog closes.
- **Speed:** with 30 open and 5,000 closed requests and 1,248 crew, most of the list’s queries took 1 to 3 ms; the slowest took 26 ms, and the closed list up to 16 ms. No index was added.

**Who prepares the update (added after Part A2).** Only the Administrator and the Medical Officer have `crew-records.request-update`, and both also have clinical access. C-10 sends them straight to preparing the update, so nobody with a standard role could ask a colleague. New Request on this page therefore asks them: **Prepare it myself** (chosen at first) or **Ask a colleague**, which opens the hub's dialog. Somebody without clinical access isn't asked and always asks a colleague. Quick Access on the records hub works as before. The server already allowed both, so no permission changed.
