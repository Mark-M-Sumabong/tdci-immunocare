# Module 12b — Audit Log Screen

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend: the Audit Log page (access log and change history, with filters). Backend: crew and user names in the access log, and a people search |
| **Depends on** | [Module 12a](module-12a-audit-access-logging-backend.md) (the logs and the audit API), [Module 11b](module-11b-roles-permissions-frontend.md) (menu by permission) |
| **Next module** | 13: Production foundation |

## 1. Purpose

An administrator (permission `audit.view`) can answer two questions on screen, without database access:
- **Who has seen this crew member's data?** Search for the crew member by name or employee number, or click their name in any entry.
- **Who changed what?** Search by user, or click a record to see its whole history.

The page is **read-only**. It offers no way to change or delete an entry, and the database refuses that anyway (Module 12a).

## 2. Where it is

**Settings & Administration** is now a menu group with two pages:

| Page | Needs | Was |
|---|---|---|
| Users & Roles | `users.manage` | The whole "Settings & Administration" item (Module 11b) |
| Audit Log | `audit.view` | New |

- **The group shows when the user may open either page,** so a future Auditor role with only `audit.view` would see Audit Log without Users & Roles.
- **The group opens by itself** when one of its pages is the current page.
- **Today only the Administrator has `audit.view`.** Other roles don't see the page; if they reach it anyway, they get the "no access" page and the API answers 403.

## 3. The page

Two tabs. **Access log** is first, because that is the privacy question.

| Tab | Columns | Filters |
|---|---|---|
| Access log | When, Who, What (event), Details (crew or users shown, extra detail), IP address | User or crew member, Event, From, To |
| Change history | When, Who, What (added / changed / removed), Record, Values | User or crew member, Record type, From, To |

How it works:
- **User or crew member search.** Type at least 2 characters of a name, an email or an employee number (e.g. `CRW-00560`). Then pick a result:
  - **A user** shows what they did (access log) or what they changed (change history).
  - **A crew member** shows who saw them (access log) or the changes to their record (change history).
- **Click to filter.** Clicking a user's name, a crew member's name or a record (e.g. "User #20") sets that filter. Active filters show as chips above the table; each chip can be removed, or "Clear all filters" removes them all.
- **Values in the change history:**
  - A change shows `old → new` for the changed columns only.
  - An addition or removal shows the values.
  - Column names are made readable (`PasswordHash` → "Password hash"), and the password hash only ever shows as "(changed)".
- **"System"** in the Who column means no user made the change: the API at start-up, or the command line.
- **Dates** are shown on this computer's clock. The To date includes the whole day.
- **50 entries at a time**, newest first. **Show older entries** adds the next 50. Hovering the time shows the trace id, which links an entry to the application logs.
- **Phone:** the filters stack, and the table scrolls sideways inside its card.

## 4. Backend changes

The access log only stores ids, and the screen needs names. So:

| Change | Detail |
|---|---|
| Names next to ids | `GET /api/audit/access` entries have a new `subjects` field, e.g. `[{ "id": 560, "name": "Flores, Kristine (CRW-00560)" }]`. Users show their display name. A record deleted since shows as `#id`. |
| People search | New `GET /api/audit/people?search=...` (`audit.view`, 2–100 characters) returns up to 10 users (by name or email) and up to 10 crew members (by name or employee number) of the current client. `%` and `_` are searched as typed. |
| Logging what the audit screen shows | Showing a crew member's name is an access to their data, so the `audit.viewed` entry now lists the crew members the page named, the same way the dashboard does. This covers the access log (crew named in entries), the change history (crew member records) and the people search (crew found). |
| No search text in the log | The people search may be a name, so the search text is not logged, only the number of matches and which crew members were shown. |

**A side effect, by design:** an administrator who reads the access log appears in "who saw" for the crew members named on that page. Reading about someone's access is itself access to their name.

## 5. Files

| File | Purpose |
|---|---|
| `frontend/src/pages/AuditPage.tsx`, `AuditPage.css` | The page: tabs, filters, person search, both tables |
| `frontend/src/features/audit/useAuditLog.ts` | Loads a page of entries for the current filter; "show older" |
| `frontend/src/api/audit.ts` | Audit API calls and types |
| `frontend/src/auth/permissions.ts` | `audit.view` |
| `frontend/src/layouts/navigation.ts`, `Sidebar.tsx`, `App.tsx` | Settings group with Users & Roles and Audit Log |
| `backend/.../Application/Auditing/IAuditQueries.cs` | `SubjectName`, `PersonMatch`, `SubjectTypes`, `FindPeopleAsync` |
| `backend/.../Infrastructure/Auditing/AuditQueries.cs` | Names for ids; the people search |
| `backend/.../Api/Controllers/AuditController.cs` | `GET /api/audit/people`; logs the crew members shown |

## 6. Verification

- **Backend tests: 137 pass** (61 unit, 76 integration; up from 131). The new tests check that:
  - the access log returns names;
  - showing crew names is logged as access to those crew members;
  - a change history page without crew records logs no crew;
  - the people search returns users and crew, logs the crew found, and never logs the search text;
  - the people search needs `audit.view`, and a missing or 1-character search answers 400.
- **Frontend:** type check, lint and production build are clean.
- **End-to-end against the development database: 26 of 26 checks pass** (run twice). Two throwaway users were used: a DEMO administrator and a DEMO viewer.
  - Menu:
    - The viewer has no Settings & Administration.
    - For the administrator, the group shows Users & Roles (still working) and Audit Log.
  - Access log:
    - It opens first.
    - The viewer's dashboard view lists the 5 crew members shown by name and employee number.
    - Sign-ins, the user list view and IP addresses are shown.
  - "Who saw":
    - Clicking a crew name lists the viewer and the administrator, and every row names that crew member.
    - Finding the crew member by employee number gives the same result.
  - Filters:
    - Picking a user shows only their entries and clears the search box.
    - The event filter combines with the user filter.
  - Change history:
    - User creation shows its values, with the password hash as "(changed)", by "System".
    - Clicking a record shows only that record, and the record type is locked while it's picked.
    - The record type filter works.
    - A date range with no entries says so.
  - Paging: "Show older entries" goes from 50 to 100 entries.
  - Phone (390 px): the page is no wider than the screen.
  - No console errors.
  - Afterwards the test users were deleted and the development logs were emptied.

## 7. Not in this module

| Item | Where |
|---|---|
| Exporting entries (e.g. CSV for a Data Privacy request) | When needed |
| A separate Auditor or DPO role (only the Administrator has `audit.view` today) | After the decision in [Module 12a](module-12a-audit-access-logging-backend.md#8-decisions-needed) |
| Hiding the administrator's own audit reads by default (they are many) | If it turns out to be noisy in practice |
| Retention clean-up | After the retention decision |
