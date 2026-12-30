# Workforce Readiness: who can join, who can't, and why

**Status:** the draft's recommendations (Q1 to Q10, W-1 to W-3) were approved 2026-12-30. Module 0 then checked it against the code and corrected it: [section 13](#13-module-0-what-the-code-check-changed). The corrections and W-4 were approved 2026-12-30. All parts are built and verified: [section 14](#14-what-is-built).

## 1. Goal

One page answers three questions for the people who plan deployments:

1. Who is medically ready today?
2. **Will they still be ready on the day they join the vessel?**
3. For everyone else: what is blocking them, and who needs to act?

Crew Medical Records answers "is this record complete?" for medical staff. This module answers "can this person join?" for crewing staff, who may not open medical records.

**Out of scope:** planning or editing deployments, vessels and contracts; training and licences; reliever matching; expiry reminders; predictions.

## 2. What exists already

| Need | What the repository has | Use |
|---|---|---|
| Readiness rule | `CrewCompliance.ReadinessOf`: Ready for Onboarding, Ready with Restrictions, Not Ready, Expired | Reuse. No second rule |
| Certificates and requirements | `CrewCertificates`, `CertificateRequirements`, `CrewMedicalProfiles` | Read only |
| Planned joinings | `CrewDeployments`: vessel, position, joining date, status (Planned, Onboard, Completed, Cancelled) | Read only |
| Work in progress | Medical requests (stage, target date) and record update requests | Read only |
| Permission | `workforce.view`: Administrator, Medical Officer and Crewing Officer hold it | Reuse |
| Menu | "Workforce Readiness", and the dashboard's "Deployment Readiness" shortcut, both to an unbuilt page | Point at the new page |
| Screen parts | `KpiTile`, `DonutChart`, `SelectableTable`, `StatusBadge`, `DetailPanel`, `CsvWriter` | Reuse |

**Limits of the data**

1. **No contract end date.** The app can check the joining day, but not the whole contract.
2. **No screen or import maintains crew or deployments.** Today they are demo data. The page is only as good as that data, so go-live needs a source for it.
3. **Vessel type isn't recorded, and flag state is mostly empty.** Requirements that depend on them show "To be confirmed" and don't count.
4. **The dashboard's readiness figures are demo data** (`CrewMember.Readiness`, `MedicalCertificates`, `ReadinessSnapshots`), so they will differ from this page until they are switched over (section 8).
5. **Most crew will show as Not Ready at first**, because few real records exist. That is correct, not a fault.

## 3. Rules

### 3.1 Readiness today

Taken as is from `CrewCompliance.ReadinessOf`, on the client's date.

### 3.2 Readiness on the joining date

For a crew member with a Planned deployment, the same rule is applied with the joining date in place of today.

| Result | When |
|---|---|
| **Ready to join** | Ready today, and still ready on the joining date |
| **Ready, with restrictions** | The same, with the status Fit with Restrictions |
| **Expires before joining** | Ready today, but a critical certificate ends before the joining date |
| **Not ready** | Not ready today |
| **Overdue** | The joining date has passed and the deployment is still Planned |

- The expiry date is the last valid day, as everywhere else. A certificate that ends on the joining date is still valid that day.
- **Validity margin:** a company setting, in days after joining, that a critical certificate must still cover. It stands in for the missing contract length. At 0 it only checks the joining day.
- A crew member with several Planned deployments is judged on **the earliest one still to come**. Only without one does the latest that has passed count, as Overdue. Nothing completes a deployment, so an old one left Planned would otherwise hide a joining next week.
- **Someone on board can have a next joining too.** The vessel shown is the one they are on; the joining is their next Planned one. The records hub picks only one deployment, Onboard first, so its query can't be reused for this.
- Overdue is checked first. The row also shows today's readiness.
- **Nothing in the app moves a deployment from Planned to Onboard** or completes one. So every Planned joining becomes Overdue in time, until crew data has a source (Q8). Overdue rows stay out of Joining in 30 days and Needs attention.
- The certificates needed are those for the crew member's current assignment, as the profile stores them. A flag state rule of the next vessel isn't applied until they are assigned to it.

### 3.3 Blockers

Each crew member who isn't ready has one or more blockers, in this order. The first is the main one.

| Code | Shown as | Who acts |
|---|---|---|
| `not-cleared` | Not medically cleared | Medical |
| `no-record` | No medical record | Crewing: request a medical |
| `certificate-expired` | {Certificate} expired on {date} | Crewing: request a renewal |
| `certificate-missing` | {Certificate} missing | Medical |
| `expires-before-joining` | {Certificate} ends {date}, before joining | Crewing: request a renewal |

`not-cleared` covers Unfit and Pending alike. The answer never says which.

### 3.4 In progress

A crew member is **in progress** when their open medical requests would give every certificate they lack. The row then shows the request's number, stage and target date. When that comes after the joining date, or has already passed, the row shows **Won't finish in time**.

- What a request gives depends on its purpose, by the mapping finalizing uses. A vaccination doesn't help someone without a Fit-to-Work Clearance, and a Fit-to-Work request doesn't replace a missing Medical Certificate. Counting them would hide people from Needs attention.
- Not Cleared and No Record need a Fit-to-Work Clearance.
- Open means submitted and not Completed, Rejected or Cancelled. A target on the joining day is in time.
- A target date that has passed counts as late (approved 2026-12-30): it says nothing about when the request will finish, and counting it as in time hid people from Needs attention. Without a planned joining, or with an overdue one, there is no date to be late for, so the row shows In progress.
- Record update requests don't count: they fix paperwork, not fitness.

A user who may not open that request sees "In progress" with no number or link.

### 3.5 Needs attention

Joining within 30 days, not ready, and nothing in progress or it won't finish in time. This is the list to work from each morning, so it is the page's default sort: soonest joining first.

## 4. Privacy

**This module is health data**, and it is meant for people without access to medical records.

| Shown to anyone with `workforce.view` | Never in the answer |
|---|---|
| Crew ID, name, position, vessel, joining date | Diagnoses, results, findings, notes, physician |
| Readiness and blockers, as worded in 3.3 | "Unfit" or "Pending" as a reason |
| Certificate type, issue and expiry date | Restriction text, certificate files |
| Request number, stage and target date, when they may open the request | Costs |

- Restricted fields are **left out of API responses**, not just hidden.
- "Ready with restrictions" says that restrictions exist, not what they are. Users with `crew-records.view` get a link to the record, where the existing rules decide what they see.
- The list, a crew member's panel and every export are written to the access log, as in the records hub, under new `workforce.*` event names. Blockers never go into logs or notifications with crew identifiers.
- Every query is limited to the user's company.

## 5. The page: `/workforce-readiness`

**Tiles.** Each opens the list filtered to the same people, so the number always equals the rows.

| Tile | Counts |
|---|---|
| Active crew | Active crew of the company |
| Ready now | Ready today, with and without restrictions; count and % |
| Joining in 30 days | Crew whose next joining is from today to day 30 |
| Ready to join | Of those, the ones ready on their joining date; count and % |
| Needs attention | Section 3.5 |
| Expiring in 60 days | Ready now, with a critical certificate that ends within 60 days |

**Charts**

- Readiness donut: the four results of 3.1 as shares of active crew, against the target.
- Blockers: a bar per main blocker, for crew who aren't ready.
- Joinings by week for the next 12 weeks: ready against not ready. Click a week to filter. Weeks run Monday to Sunday; the first starts today.

**By vessel.** A table with one row per vessel: joining soon, ready, not ready, next joining date. Click a row to filter. The three counts are for the next 30 days, so the list shows those joining by then, or, when there are none, whoever joins later.

**Crew list.** Crew ID, name, position, vessel, joining date, days to joining, readiness today, readiness on joining, main blocker, in progress.
Filters: search, vessel (on board of it, or joining it next), position, readiness today and on joining, blocker, joining period, in progress. Filters are kept in the address. Paged and sorted on the server.

**Side panel.** Deployment, readiness today and on joining, a checklist of required certificates with dates, all blockers, and any open request. Actions, each shown only to those who may use it:

- **Request Medical** or **Request Renewal**: opens the existing request wizard with the crew member and purpose filled in (W-4). Needs `medical-requests.create`.
- **Open Request** and **Open Medical Record**: go to the existing pages.

**Export.** The filtered list as CSV, with formulas escaped and at most the row limit the other exports use.

**States:** loading, empty, no match, error with retry, no access. Keyboard and screen reader support as on the other pages. Colour is never the only sign of a status. Texts go through i18next.

## 6. API

| Method and path | Answers | Permission |
|---|---|---|
| `GET /api/workforce-readiness` | The list: filters, sort, page | `workforce.view` |
| `GET /api/workforce-readiness/summary` | Tiles, charts and vessels; cached for 60 seconds per company | `workforce.view` |
| `GET /api/workforce-readiness/filters` | Vessels and positions | `workforce.view` |
| `GET /api/workforce-readiness/{crewId}` | The side panel; access logged | `workforce.view` |
| `GET /api/workforce-readiness/{crewId}/request-start` | The crew member and purpose for the wizard, and nothing about their record; access logged | `workforce.view` and `medical-requests.create` |
| `GET /api/workforce-readiness/export.csv` | The export; access logged | `workforce.export` (new) |

All are read only. Another company's crew member is 404, as elsewhere.

## 7. Data and speed

- **No new crew tables.** Readiness is worked out when read and never stored, so it can't go stale.
- **Two new columns on `Clients`**, next to the hub's `RecordComplianceTargetPercent`: `ReadinessTargetPercent` (95) and `ReadinessMarginDays` (0). The 30-day window stays a constant, like the hub's. No screen edits these columns yet.
- One new index on `CrewDeployments` (company, status, joining date). Today's index starts with the crew member, so it can't serve "who joins soon".
- `CrewMedicalProfiles` already holds what the rule needs (`MedicalStatus`, `CriticalMissing`, `CriticalExpiry`), so readiness on any date needs no certificates. A crew member without a profile row counts as No Record. Certificates are read only for the rows on the page and for blocked crew with an open request.
- Which requests a user may open comes from `RequestScopeFilter` (Accessible), the one place that decides it.
- Target: under 500 ms for 5,000 crew. Measured on a local PostgreSQL: about 80 ms.
- **One form of every rule.** The list, tiles, charts, panel and export all read the same evaluated crew in C#. There is no SQL copy to keep in step, so a tile can't differ from its rows. The planned SQL filters were dropped because whether a request helps depends on the certificates. The summary is kept for a minute, so it can lag the list by that long.

## 8. Changes to existing behaviour (each needs approval)

| # | Change | Why |
|---|---|---|
| W-1 | The menu item and the dashboard's Deployment Readiness shortcut open the new page | They lead to a placeholder now |
| W-2 | The dashboard's readiness tiles and trend read the real records instead of demo data (`TODO(readiness-sync)`). **Extended on 30 December 2026, approved:** the Medical Compliance tile and the certificate bars too | Two pages must not disagree about the same thing |
| W-3 | ~~A monthly job writes `ReadinessSnapshots`~~ **Dropped.** The trend is worked out from the records' own dates, by the same `CrewRecordTimeline` as the hub's trends | The app has no scheduler, and none is needed: the history is already in the records |
| W-4 | **New, approved 2026-12-30.** The request wizard can also be opened for a crew member without their record (`?for=`). It fills in the crew member and purpose, and saves no link to a record. Opening it normally, or with `?renew=`, doesn't change | Request Renewal needs `crew-records.view`, in its endpoint and again when the draft is saved. The Crewing Officer doesn't have it, so the button would be refused for the people this page is for |

**W-2 will make the dashboard's figures drop sharply** in the demo database, because few real records exist. It is best done last, in its own part.

## 9. Decisions

Approved 2026-12-30, as recommended.

| # | Question | Recommendation and reason |
|---|---|---|
| Q1 | May the Crewing Officer see that someone is "Not medically cleared"? | **Yes, in those words.** They can't plan without it, and the wording doesn't reveal Unfit or a diagnosis. The Data Protection Officer should confirm |
| Q2 | Whose crew does a user see? | **All active crew of the company.** Crew aren't assigned to teams in the data, so a team limit can't be worked out |
| Q3 | What validity margin after joining? | **0 days to start, as a setting.** Any other number is a business rule I would be inventing. The business should set it, probably close to the usual contract length |
| Q4 | What readiness target? | **95%, as a setting,** the same as the records hub, marked for business review |
| Q5 | Who may export? | **Medical Officer and Crewing Officer,** through a new `workforce.export` permission (2 grants; the Administrator gets every permission). A file leaves the app, so it deserves its own permission |
| Q6 | Should HR Manager, Manning Manager and Operations Head see the page? | **Manning Manager and Operations Head: yes** (2 grants), since they decide on deployments. **HR Manager: not yet;** add it if they ask |
| Q7 | Should the page send notices, such as "joining in 14 days and not ready"? | **Not in this module.** The rules need to prove themselves first, or people will learn to ignore the notices |
| Q8 | Should deployments be editable here? | **No.** It is a module of its own. But decide where crew and deployment data will come from before go-live: a crewing system import or screens in the app |
| Q9 | Switch the dashboard to real data (W-2)? | **Yes, as the last part,** so this page can be checked first |
| Q10 | Build View Full Record at the same time? | **After Part B, as its own piece.** Open Medical Record can go to the hub's preview until then |

## 10. Parts

| Part | Delivers |
|---|---|
| **Module 0** | Check this draft against the code, correct it, and wait for approval |
| **A1** | The rules: joining date, blockers, in progress, needs attention; unit tests |
| **A2** | Queries, endpoints, settings, permissions and grants, access log; API and PostgreSQL tests |
| **B1** | The page: tiles, charts, vessels, list, filters |
| **B2** | The side panel, actions (W-4), export |
| **C** | The dashboard on real data (W-2) |
| **D** | Full verification, in the browser too, and documentation |

After each part: the files changed, the decisions made and the open questions, then wait.

## 11. Done when

- [x] Each tile's number equals the rows its filter shows. *`EachTile_CountsTheRowsItOpens`, and in the browser.*
- [x] A certificate that ends the day before joining blocks; one that ends on the joining day doesn't. *`WorkforceRulesTests`.*
- [x] A Crewing Officer sees who is blocked, and no answer from the API contains Unfit, Pending, restriction text or results. *`NoAnswer_SaysWhySomeoneWasNotCleared_WhateverTheViewerHolds` reads the raw answers. In the browser too, as a Crewing Officer, for a crew member finalized as Unfit: the list, panel and export only say "Not medically cleared".*
- [x] Finalizing a medical request changes the crew member's readiness here with no extra step. *`Finalizing_ChangesTheReadinessPageAndTheDashboard_ByItself`, and in the browser.*
- [x] A request that finishes after the joining date, or has passed its target date, is marked Won't finish in time. *`WorkforceRulesTests`, `ARequestPastItsTarget_IsLate_UntilAnotherIsInTime`, and in the browser.*
- [x] Another company's crew never appear. *`SomeoneWhoLeft_AndAnotherCompany_AreNotFound`.*
- [x] Panel views and exports are in the access log. *`WorkforceReadinessEndpointTests`.*
- [x] Rules are tested on fixed dates and time zones, never on the real clock.
- [x] All existing tests still pass, and existing pages are unchanged except for the approved W items.

## 12. Constraints

- Strict TypeScript, no `any`. No business logic in controllers.
- No new dependencies or external services, and no grants to existing roles, without approval.
- Existing behaviour changes only through an approved W item.
- Migrations and seeding of the development database only after approval.

## 13. Module 0: what the code check changed

| # | Finding | What changed |
|---|---|---|
| 1 | Request Renewal needs `crew-records.view` twice: to start and to save | W-4 and the `request-start` endpoint |
| 2 | The app has no scheduler, and `CrewRecordTimeline` already works out past figures | The monthly job is dropped |
| 3 | Company settings are columns on `Clients`; there is no settings table | Two columns instead of a new row |
| 4 | The hub shows one deployment per crew member, Onboard first | This page finds the next joining on its own |
| 5 | Nothing ever changes a deployment's status | Overdue is kept apart from the working lists |
| 6 | No index serves "who joins soon" | One new index |
| 7 | The dashboard shows three groups (Ready, In Process, For Action), this module four | For W-2: Ready is Ready with or without restrictions, In Process is not ready with an open request, For Action is the rest |

**Checked and confirmed:** the readiness rule and its order, the certificate wording for people without clinical access (a certificate with a problem reads as missing), the 5,000-row export limit, the access log, `workforce.view` and who holds it, and the menu and shortcut targets.

**Migration:** one, additive (two columns and an index), in A2. The development database is migrated only after approval.

**Grants (4, approved with Q5 and Q6):** `workforce.export` to the Medical Officer and Crewing Officer; `workforce.view` to the Manning Manager and Operations Head.

## 14. What is built

| Part | Where | What |
|---|---|---|
| A1 | `Application/Workforce/JoiningReadiness.cs` | Readiness on the joining date, blockers and who acts, joining soon, expiring, needs attention |
| A1 | `Application/Workforce/WorkforceProgress.cs` | In progress and won't finish in time |
| A1 | `FinalizedRecords.CertificateTypesFor` | The purpose-to-certificate mapping, now readable by this module. Finalizing works as before |
| A1 | `UnitTests/Workforce/WorkforceRulesTests.cs` | 57 tests on fixed dates. One checks 1,225 combinations, so the filters (from the profile) and the panel (from the certificates) can't disagree |
| A2 | `Application/Workforce/WorkforceBoard.cs`, `WorkforceQueries.cs`, `WorkforceViews.cs`, `WorkforceExport.cs` | Filters, orders, tiles, charts, panel, request start and the CSV file |
| A2 | `Infrastructure/Workforce/WorkforceStore.cs` | The reads. They only fetch |
| A2 | `Api/Controllers/WorkforceReadinessController.cs` | The six endpoints of section 6 |
| A2 | `workforce.export` and the 4 grants | `Permissions.cs`, `SystemRoles.cs`; roles get them at the API's next start |
| A2 | `workforce.listed`, `.crew-viewed`, `.request-started`, `.exported` | Access log events. They hold crew ids, and never a search, a filter's value or a blocker. If the entry can't be written, nothing is sent |
| A2 | Migration `WorkforceReadiness`, `docs/operations/sql/workforce-readiness.sql` | Two settings with checks (target 1 to 100, margin 0 to 730) and the index. It can be run twice and taken back |
| A2 | `WorkforceBoardTests`, `WorkforceReadinessEndpointTests`, `WorkforceReadinessTests` | Unit, API and PostgreSQL tests |
| B1 | `frontend/src/features/workforce-readiness/` | The page: tiles, charts, vessels, list and filters. It works out no rule itself |
| B1 | `App.tsx`, `appRoute.ts` | The address `/workforce-readiness`; the menu item and the dashboard's shortcut open it (W-1) |
| B1 | `SelectableTable` | An optional first order for the phone's Sort by list. Other tables don't use it and are unchanged |
| B1 | `workforceQuery.test.ts`, `workforce.test.tsx` | 22 tests, one of which checks that every tile, week and vessel count equals the rows it opens |
| B2 | `WorkforcePanel.tsx`, `workforceRights.ts` | The side panel and its actions, each only for those who may use it |
| B2 | `medical-requests/create/` (`renewalUrl.ts`, `useRenewalStart.ts`, `RenewalNotice.tsx`), `App.tsx` | The wizard's second start, `?for=<crew id>` (W-4). `?renew=` and the normal opening work as before |
| B2 | Export CSV on the page | The filtered list in its current order, for `workforce.export` |
| B2 | `--seed-demo-joinings` (`DemoJoiningSeeder.cs`, `SeedDemoJoiningsCommand.cs`) | Development only: fictional joinings for the demo client, chosen by crew id |
| B2 | `workforce.test.tsx`, `renewal.test.ts`, `WorkforceReadinessTests` | The panel's texts and actions, the wizard's two starts, and the seed on PostgreSQL |
| C | `Application/Dashboard/DashboardReadiness.cs` | The dashboard's readiness, compliance and trend, worked out with this module's and the records hub's own rules (W-2) |
| C | `CrewRecordTimeline.On(day).Ready` | How many crew were ready on a past day, for the trend |
| C | `DashboardQueries`, `features/dashboard/` | The dashboard reads those figures; requests, appointments, cases and turnaround are as before |
| C | `DashboardReadinessTests`, `WorkforceReadinessTests` | The three groups and the trend on fixed dates; on PostgreSQL, the dashboard equals this page and the records hub |
| D | `FitToWorkFinalTests` | A new crew member goes from no record to ready to not cleared, on this page and the dashboard, by finalizing alone |

**B1 notes**

- Tiles, weeks and vessels replace the other filters, so the list shows exactly the number clicked. Choosing the same week or vessel again removes it.
- The weekly chart is blue and orange, with stripes on Not ready: green and red failed the colour-blindness check (ΔE 5.0, where 8 is needed). Every week also says both figures to screen readers.
- Passed joining dates are mentioned above the charts, with a link to them, because they mean the crew data needs an update.
- A request's number is a link when the user may open it.
- "Next 30 days" counts from the company's today, which the summary gives, not from the computer's.

**B2 notes**

- A click anywhere on a row opens the panel, and `?crew=<id>` keeps it through a reload and Back. Changing the filters, order or page closes it.
- Every panel opened is logged (`workforce.crew-viewed`), every export too (`workforce.exported`).
- The button says **Request Renewal** when a certificate has expired or ends too early, or when nothing is in the way. It says **Request Medical** when there is no record, a certificate is missing or the crew member isn't cleared. Both open the same wizard.
- With a request already open, **Open Request** comes first; a second request can still be started, as from the wizard itself.
- A start with `?for=` fills in the crew member and purpose and saves no link to a medical record. If an address has both, `?renew=` counts.
- Between 1,101 and 1,750 pixels wide, the list hides Position and Vessel while the panel is open. The panel shows both.
- `--seed-demo-joinings` gives about one crew member in five a planned joining within 81 days, one in forty an overdue one, and puts one in twenty on board. Anyone with a planned or current assignment is left alone, so a second run adds nothing. If the demo client has no vessel at all, it gets the demo data's six first.

**C notes**

- **Ready** is Ready with or without restrictions. **In Process** is not ready with any open medical request, whatever its purpose. **For Action** is the rest. The three always add up to the total.
- **The trend** is worked out from the records' own dates, for up to six months, and its last bar equals the donut. Months before the company's first record are left out: 0% would read as if everyone had been unfit. Past months use today's crew and requirements, like the records hub's trends.
- **Ready for Deployment** is ready crew who are also marked available. That mark (`AvailableForDeployment`) is still demo data.
- **Medical Compliance** is the records hub's share of compliant crew. The bars show each certificate type that someone needs, so PEME and training no longer have one.
- **Total Crew** no longer shows a change against last month: past crew numbers aren't kept.
- The target is the company's readiness target setting.
- **Crew Needing Attention** replaced the demo Active Medical Cases list after part D. It is this page's Needs Attention: the same rule, number and order, with the five soonest to join. The insight ("118 crew need attention before joining") uses the same number. It is smaller than For Action, which also counts crew who aren't joining soon.
- **Names need `workforce.view`.** The dashboard is open to more roles than this page. Without that permission the API sends the number only, no names. The names shown are recorded in the access log as before.
- Nothing reads `CrewMember.Readiness`, `MedicalCertificates`, `ReadinessSnapshots` or `MedicalCases` any more. They stay in the database, and the demo seed still fills them.

**D notes** (30 December 2026)

- IMC-REQ-2026-001924 (CRW-00815) was taken from approval to Finalize & Release as Not Cleared, with made-up results. Recording the results changed nothing here; finalizing changed the crew member from Ready to Not ready on this page, and the dashboard from 4 ready to 3, with no other step.
- **Fixed:** the list, panel and export showed a request's draft number (`MR-…`), while every other page shows the number it got when submitted (`IMC-REQ-…`). The two series share digits, so the number could be read as another request's.
- That request, its two system-test files and its medical record are test data to remove before go-live.
