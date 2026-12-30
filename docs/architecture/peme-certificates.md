# PEME & Certificates: what to renew next, and where each PEME is waiting

**Status:** the draft's recommendations (Q1 to Q10, P-1 to P-4) were approved 2026-12-30. Module 0 then checked it against the code and corrected it ([section 12](#12-module-0-what-the-code-check-changed)), also approved 2026-12-30. Part A1, the rules, is built ([section 13](#13-part-a1-as-built)), and so is Part A2, the API ([section 14](#14-part-a2-as-built)), and Part B1, the Certificates page ([section 15](#15-part-b1-as-built)), and Part B2, the PEME and Rules tabs and the menu ([section 16](#16-part-b2-as-built)). Part C, the full verification, is done ([section 17](#17-part-c-the-verification)).

## 1. Goal

One page with two working lists:

1. **Certificates:** which required certificates run out next, and is a renewal already under way that will finish in time?
2. **PEME:** where is each pre-employment medical waiting, since when, and who has to act?

No page answers these today:

| Page | Answers | Doesn't answer |
|---|---|---|
| Crew Medical Records | Is this person's record complete? One row per **person**, for medical staff | Which **certificates** to renew this month |
| Workforce Readiness | Can this person join? One row per person, by joining date | Certificates of crew who have no joining planned |
| Team Requests | How is this request doing? Every kind of request | What a PEME is waiting for at the clinic, and whether it finishes before joining |

**Out of scope:** a second way to record results or file certificates (section 2); booking clinics; training and licences; checking with an issuer that a certificate is genuine; reading files automatically (`TODO(ocr)`); reminders (Q7).

## 2. What exists already

| Need | What the repository has | Use |
|---|---|---|
| Recording a PEME | The medical request: approve, book, examine, record results, finalize | Link to it. No second form |
| Filing a certificate | Finalizing a request files its certificates. The records wizard's Upload Certificate files outside ones | Link to it. No second form |
| Certificates and requirements | `CrewCertificates`, `CrewCertificateTypes`, `CertificateRequirements` | Read only |
| Certificate status | `CrewCompliance.Lines` and `StatusOf`: Valid, Expiring (30 days), Expired, Missing | Reuse. No second rule |
| Which request renews what | `FinalizedRecords.CertificateTypesFor(purpose)` | Reuse |
| Which requests a user may open | `RequestScopeFilter`, scope Accessible | Reuse |
| Who sees an outcome | `ClearanceAccess.CanSeeOutcome` | Reuse |
| Missed appointments | `RequestIssueRules` (`appointment-passed`) | Reuse |
| Permissions | `peme.view`: Administrator, Medical Officer, Crewing Officer. `peme.manage`: Administrator, Medical Officer. Nothing checks either yet, except the menu | Reuse |
| Menu | "PEME & Certificates", the dashboard shortcuts PEME Management and Medical Compliance, and "Certificates & Clearances" under Crew Medical Records all lead to "Coming soon" | Point at the new page |
| Screen parts | `KpiTile`, `HorizontalBarList`, `SelectableTable`, `FilterTabs`, `DetailPanel`, `StatusBadge`, `CsvWriter` | Reuse |

**Limits found while checking the code**

1. **Nearly everyone's certificates are missing.** The demo database has very few real records, so a list of everything missing would have about two rows per crew member. The page therefore opens on what to **renew**, and Missing is a tile of its own.
2. **Request Renewal can't renew a vaccination.** It always starts a PEME or a Periodic request, and neither gives a vaccination certificate. See P-3.
3. **The permission's text promises too much.** `peme.view` says "View PEME **results** and certificates", but the Crewing Officer holds it and may not see results. See P-4.
4. **Nobody can see the certificate rules.** Which certificates are required, for whom and for how long is only in the database, and business and medical must review it before go-live. See Q5.
5. **Vessel type isn't recorded, and flag state is mostly empty.** Rules that depend on them show "To be confirmed" and don't count, as elsewhere.

## 3. Rules

All dates are on the company's calendar. The expiry date is the last valid day.

### 3.1 Certificates

One row per active crew member and certificate type, when the type is required or a certificate in use exists. "Other Certificate" can have several rows. A type that is only "To be confirmed" and has no certificate gets no row; the side panel shows it.

Rows the viewer may not see (section 4) are removed **before** searching, filtering, counting and exporting, so no filter or number gives them away.

| Status | When |
|---|---|
| Valid, Expiring, Expired, Missing | As in Crew Medical Records, from the same code |

**Renewal** says whether an open medical request will replace the certificate:

| Renewal | When |
|---|---|
| **In progress** | An open request gives this certificate type, and its target date is not past and not after the expiry date. For an expired or missing certificate, any target date from today on will do |
| **Renewal late** | There is such a request, but its target date has passed or is after the expiry date |
| **Not started** | No open request gives this type |

- "Open" means submitted and not Completed, Rejected or Cancelled, as in Workforce Readiness.
- With several such requests, the best one counts.
- A certificate that doesn't expire needs no renewal, and "Other Certificate" shows none: any open request for another medical service would seem to renew all of them.
- **No request gives a Drug & Alcohol Test certificate.** Its renewal is always Not started, and the panel offers Upload Certificate but no request.
- A request whose recorded result is Pending or Not Cleared still counts as In progress until it is finalized. Showing anything else would reveal the result. Workforce Readiness does the same.
- A row shows the request's number and stage only to someone who may open it. Others see the renewal status alone.

**To renew** is the page's default list: **required**, expired or expiring within 60 days, and the renewal isn't In progress. Soonest expiry first, so expired ones come first. Missing certificates aren't in it: there is nothing to renew, and Workforce Readiness already lists those who are about to join.

### 3.2 PEME

One row per submitted medical request with the purpose PEME that the user may open. Rejected and Cancelled ones are left out, and Completed ones are shown only when asked for.

Each open PEME waits for exactly one thing. The first that applies counts:

| Code | Shown as | When | Who acts |
|---|---|---|---|
| `answer` | Waiting for an answer | Pending Approval, with an open clarification | Whoever was asked |
| `approval` | Waiting for approval | Pending Approval | Approver |
| `missed` | Appointment missed | Approved or Scheduled, and the appointment day has ended at the clinic | Crewing: rebook |
| `confirmation` | Clinic to confirm | Approved. The wizard has already chosen a clinic and time | Clinic, then Crewing records it |
| `appointment` | Booked for {date} | Scheduled | Nobody yet |
| `examination` | At the clinic | In progress, with tests still to do. The Fit-to-Work evaluation isn't one: it is recorded with the results | Clinic |
| `results` | Waiting for results | In progress, every test completed, waived or not required; or an older request in Results & Clearance without recorded results | Clinic, then Medical |
| `evaluation` | Further evaluation | Results recorded, clearance Pending | Medical |
| `release` | Ready to finalize | Results recorded, any other clearance | Medical or Crewing |

- **"Further evaluation" and "Ready to finalize" reveal an outcome.** Someone without outcome access sees **Under medical review** for both, and can't filter them apart.
- An open edit, reschedule or cancellation request doesn't change what the PEME waits for. The request page shows it.
- **Waiting since** is when the current step began, from the status history. An answer waits since the question was sent, an approval waits again since that answer, a missed appointment since its day, results since the last test was finished. No limit is invented for "too long": the row shows the days, and Won't finish in time marks the late ones.
- **Won't finish in time** compares the target date with the crew member's next joining, by Workforce Readiness's rule. Without a joining, only a passed target date counts.

## 4. Privacy

**This module is health data.** The Crewing Officer uses it without access to medical records.

| Shown with `peme.view` | Needs more |
|---|---|
| Crew ID, name, position, vessel, next joining | |
| Certificates that are **required**, or whose requirement is to be confirmed: type, status, issue and expiry date, renewal | Certificates that aren't required: `crew-records.view`. That someone had a special exam or a drug test says something about them |
| Each PEME the user may open: number, clinic, appointment, what it waits for, tests done as a count | Cleared, Conditionally Cleared or Not Cleared: `medical-requests.view-clearance` or clinical access |
| | Issuer, certificate number and file: `crew-records.view-clinical`, in the existing record page only |

- **Never in any answer of this module:** test names or results, diagnoses, restriction text, notes, costs, file names.
- Restricted fields are **left out of API responses**, not just hidden.
- A certificate with an unacceptable outcome (a positive drug test, say) reads **Missing**, for everyone, as it does without clinical access today; when its type isn't required, it isn't shown at all. Medical staff see "Problem found" in the record.
- Lists, panels and exports are written to the access log before anything is sent, with the crew shown. Filters are named, never their values.
- Every query is limited to the user's company. Another company's crew member or request is 404.

## 5. The page: `/peme-certificates`

Two tabs, each with its own address: `/peme-certificates` (Certificates) and `/peme-certificates/peme`. A third, **Rules**, is for `peme.manage` (Q5). Filters are kept in the address.

### 5.1 Certificates

**Tiles.** Each filters the list to the same rows, so the number always equals them. They count required certificates; the text below gives the number of crew.

| Tile | Counts |
|---|---|
| To renew | Section 3.1; the default |
| Expired | Expired |
| Expiring in 30 days | Expiring |
| Expiring in 31 to 90 days | What comes next |
| Renewal in progress | Expired or expiring within 90 days, with a renewal In progress |
| Missing | Required, and there is none |

**Charts**

- **Expiring by month:** bars for this month and the next 11, required certificates only. Click a month to filter.
- **By type:** crew with a valid certificate out of those who need it, the same figures as the dashboard's bars.

**List.** Crew ID, name, position, vessel, certificate, status, expiry date, days left, renewal, next joining.
Filters: search, certificate type, status, renewal, expiry period, vessel, position. Paged and sorted on the server.

**Side panel.** One crew member: all certificates this viewer may see, their renewals, and the next joining. Actions, shown only to those who may use them:

- **Request Renewal**, or **Request Medical** without a certificate: opens the existing request wizard with the crew member and the purpose that gives this certificate (P-3). Not offered while the renewal is In progress.
- **Open Request** and **Open Medical Record**: go to the existing pages.
- **Upload Certificate**: opens the existing records wizard, for a certificate issued elsewhere. Needs `crew-records.edit` and `crew-records.view-clinical`.

### 5.2 PEME

**Tiles:** open PEMEs, waiting for approval or an answer, waiting for the clinic to confirm (with missed appointments below), at the clinic, waiting for results or review, won't finish in time.

**List.** Request number, crew ID, name, position, clinic, appointment, tests done ("4 of 7", without the evaluation), waiting for, who acts, since, target date, next joining. With outcome access: the outcome and Valid Until of completed ones.
Filters: search, waiting for, clinic, appointment period, won't finish in time, completed ones. A row opens the existing request page; there is no second detail view.

**A user sees only the PEMEs they may open**, so a Crewing Officer's count can be lower than a Medical Officer's. The page says so.

### 5.3 For both

**Export** of the filtered list as CSV: formulas escaped, at most 5,000 rows, the status level of section 4 for everyone.

**States:** loading, empty, no match, error with retry, no access. Keyboard and screen reader support as on the other pages. Colour is never the only sign of a status. Texts go through i18next.

## 6. API

| Method and path | Answers | Permission |
|---|---|---|
| `GET /api/peme-certificates/certificates` | The list: filters, sort, page | `peme.view` |
| `GET /api/peme-certificates/certificates/summary` | Tiles and charts; kept for 60 seconds per company | `peme.view` |
| `GET /api/peme-certificates/certificates/crew/{crewId}` | The side panel; access logged | `peme.view` |
| `GET /api/peme-certificates/certificates/crew/{crewId}/request-start?type=` | The crew member and purpose for the wizard, nothing about their record; access logged | `peme.view` and `medical-requests.create` |
| `GET /api/peme-certificates/certificates/export.csv` | The export; access logged | `peme.export` (new) |
| `GET /api/peme-certificates/requests` | The PEME list with its tile counts, for this user | `peme.view` and `medical-requests.view` |
| `GET /api/peme-certificates/requests/export.csv` | The export; access logged | `peme.export` and `medical-requests.view` |
| `GET /api/peme-certificates/filters` | Vessels, positions, certificate types, clinics | `peme.view` |
| `GET /api/peme-certificates/rules` | The Rules tab | `peme.manage` |

All are read only.

## 7. Data and speed

- **No new tables, no stored statuses.** Everything is worked out when read, so nothing goes stale at midnight.
- **One form of every rule in C#**, as in Workforce Readiness: list, tiles, charts, panel and export read the same evaluated rows, so a tile can't differ from its list. The certificate summary is kept for a minute, so its tiles can lag the list by that long.
- Certificates and requirements are read for all active crew, not only for a page of them. **Target: under 500 ms for 5,000 crew.** Part A2 measures it on PostgreSQL before the page is built; if it is slower, I report it with options instead of adding a second rule in SQL.
- **No migration.** The API gives the new permission to its roles when it starts, as it does for every standard role.
- The crew, planned joinings, open requests, certificates and requirements come from Workforce Readiness's store (`LoadAsync`, `RecordsAsync`, `OpenableAsync`), so both pages read the same data. Today `RecordsAsync` is only used for some of the crew at a time, which is why the speed check matters.

## 8. Changes to existing behaviour (each needs approval)

| # | Change | Why |
|---|---|---|
| P-1 | The menu item, the dashboard's **PEME Management** (PEME tab) and **Medical Compliance** (Certificates tab) shortcuts, and **View Details** on the dashboard's compliance bars open the new page | They lead to "Coming soon" or do nothing |
| P-2 | **Certificates & Clearances** under Crew Medical Records opens the Certificates tab, for those who may see it | It was planned as the same list. Two would drift apart |
| P-3 | The request wizard's start for a crew member (`?for=`) accepts an optional certificate type (`&certificate=`), which decides the purpose: Vaccination starts a Vaccination request, Special Exam a Diagnostic Tests one, Other Certificate an Other Medical Service one, and the Medical Certificate and Fit-to-Work Clearance a PEME or Periodic one, chosen as today. Without it, nothing changes | A renewal that can't give the certificate would never clear it from the list |
| P-4 | The two permissions' texts become "View PEME progress and certificates" and "View the certificate rules". Their codes stay | The current texts promise results, and a second way to record them |

Recording results, finalizing, filing certificates, Crew Medical Records and Workforce Readiness don't change.

## 9. Decisions

Approved 2026-12-30, as recommended.

| # | Question | Recommendation and reason |
|---|---|---|
| Q1 | Is this page for working lists only, with recording left where it is? | **Yes.** A second form would skip the approvals, document checks and audit that requests already have, and the two could disagree about the same exam |
| Q2 | May the Crewing Officer see required certificates of all crew here? | **Yes.** They see the same types and dates in Workforce Readiness today. Certificates that aren't required stay hidden from them. The Data Protection Officer should confirm both together |
| Q3 | Should the PEME tab show only the requests a user may open? | **Yes.** It is the rule everywhere else. The alternative, company-wide rows without a link, would give crewing staff a view of other teams' medicals that they don't have today |
| Q4 | PEME only, or periodic exams too? | **PEME only,** as the module is named. Periodic exams still show as renewals on the Certificates tab. Adding them later is one more filter |
| Q5 | Show the certificate rules (required types, for whom, critical, validity months)? | **Yes, read only, for `peme.manage`.** Business and medical must review them before go-live and can't see them today. Not editable yet: changing a rule changes everyone's compliance at once, so it needs its own approval step and design |
| Q6 | Who may export? | **Medical Officer and Crewing Officer,** through a new `peme.export` permission (2 grants; the Administrator gets every permission). They hold the matching Workforce Readiness permission today |
| Q7 | Send expiry reminders? | **Not in this module.** Nearly every certificate is missing in the current data, so the first run would flood people. Decide it once real records are in. It also needs the email sender (IM-233) |
| Q8 | Is 60 days the right window for To renew? | **Yes to start.** Workforce Readiness uses 60 days too. Business should confirm that booking and results fit in it |
| Q9 | Request renewals for several crew at once? | **Not now.** Each request needs its own clinic slot, documents and coverage, so a bulk button would only create half-finished drafts |
| Q10 | Should Manning Manager and Operations Head get the page, as they did Workforce Readiness? | **Not yet.** They decide on joinings, and Workforce Readiness covers that. Add them if they ask |

## 10. Parts

| Part | Delivers |
|---|---|
| **Module 0** | Check this draft against the code in detail, correct it, and wait for approval |
| **A1** | The rules: renewal status, To renew, what a PEME waits for, what each viewer sees; unit tests |
| **A2** | Queries, endpoints, the export permission and its 2 grants, access log, the speed check; API and PostgreSQL tests |
| **B1** | The Certificates tab: tiles, charts, list, side panel, actions (P-3), export |
| **B2** | The PEME tab and the Rules tab; the menu, shortcuts and texts (P-1, P-2, P-4) |
| **C** | Full verification, in the browser too, and documentation |

After each part: the files changed, the decisions made and the open questions, then wait.

## 11. Done when

- [x] Each tile's number equals the rows its filter shows. *`EachTile_AndChart_CountsTheRowsItOpens`, and in the browser: every tile of both tabs and every month.*
- [x] A certificate that ends today is Expiring; one that ended yesterday is Expired. Both show the same status in Crew Medical Records. *`TheLastDay_IsExpiring_AndTheNextIsExpired_AsInCrewMedicalRecords`, and in the browser for one crew member.*
- [x] A renewal whose target date is the expiry day is in time; one a day later isn't. *`ARenewal_IsInTime_UntilTheExpiryDay`.*
- [x] A Fit-to-Work request doesn't count as a renewal of a Medical Certificate. *`OnlyARequestThatGivesTheCertificate_RenewsIt`, `ToRenew_IsWhatRunsOut_WithoutARenewalInTime`.*
- [x] A viewer without `crew-records.view` can't find a certificate that isn't required, by type filter, search, count or export. *`WhatIsntRequired_CantBeFound_WithoutAccessToRecords`. In the browser as a Crewing Officer, for a crew member with a drug test that isn't required: not in the panel, the filter's choices, or a type filter typed into the address.*
- [x] Requesting a renewal of a vaccination starts a Vaccination request. *`ARenewal_StartsWithThePurposeThatGivesTheCertificate`, and in the browser.*
- [x] Finalizing a PEME takes its certificates off To renew with no extra step. *`Finalizing_TakesTheCertificatesOffToRenew_AndThePemeOffTheOpenOnes`, through the real Finalize & Release.*
- [x] Every open PEME waits for exactly one thing. *`EveryOpenPeme_WaitsForOneVisibleThing_AndAClosedOneForNothing`, `EachPeme_WaitsForOneThing_SinceItsStepBegan`.*
- [x] A Crewing Officer's raw answers contain no certificate that isn't required, no test name, no result and no restriction text. *`ACertificateThatIsntRequired_NeedsAccessToRecords`, `WithoutOutcomeAccess_NoAnswerTellsAnOutcome`, and the raw answers in the browser. The number of tests is sent, never their names.*
- [x] A user without outcome access can't tell "Further evaluation" from "Ready to finalize", by row, filter or count. *`TheFilters_NeverTellTheTwoReviewStepsApart`, `WithoutOutcomeAccess_TheReviewStepsAreOne_AndNoOutcomeIsSent`.*
- [x] Another company's crew and requests never appear. *`AnotherCompany_SeesNothingOfThis`.*
- [x] Panel views and exports are in the access log. *`PemeCertificatesEndpointTests`; panel and list views also in the browser's Audit Log.*

## 12. Module 0: what the code check changed

| # | The draft said | The code | Now |
|---|---|---|---|
| 1 | Approved PEMEs are "To be booked" | The wizard already chose a clinic and time. An approved request waits for the clinic to confirm it | "Clinic to confirm" |
| 2 | Pending Approval waits for the approver | An approver can ask a question, and the approval then waits for the answer | New step "Waiting for an answer" |
| 3 | Every test done means waiting for results | The Fit-to-Work evaluation stays Pending until the results are recorded, so no PEME would ever have got there | The evaluation isn't counted as a test |
| 4 | Every certificate has a renewal status | No request gives a Drug & Alcohol Test certificate, and any "other service" request would seem to renew every Other Certificate | Section 3.1 |
| 5 | An open request counts as a renewal | Its recorded result may already be Not Cleared | It counts until finalized, so the page doesn't reveal the result |
| 6 | Certificates that aren't required are left out of the answer | A type filter, a search or a count could still reveal them | They are removed first |
| 7 | Request Renewal takes the purpose from the certificate | `RenewalRules` only knows PEME and Periodic | P-3 lists the purpose for each type |
| 8 | "No migration is expected" | Confirmed. The new permission reaches the roles when the API starts | Section 7 |

**Confirmed as drafted:** the permissions and who holds them; that nothing but the menu checks `peme.view` or `peme.manage`; the certificate statuses, finalizing and replacing; that a user who can only read a request still sees its outcome by the same rule; the shortcuts and links that lead nowhere.

**Not changed, but worth knowing:** someone without any medical record is started on a **Periodic** exam, not a PEME, from Workforce Readiness and so from here. Many of them are long-serving crew whose records haven't been entered, so I would leave it; the purpose can be changed in the wizard.

## 13. Part A1 as built

| File | Holds |
|---|---|
| `PemeCertificates/CertificateRenewals.cs` | The rows a viewer may see, the renewal status, To renew, Renewal in progress, 31 to 90 days |
| `PemeCertificates/PemeProgress.cs` | What a PEME waits for and since when, the steps a viewer can see, Won't finish in time, the codes |

**Moved, with no change in behaviour,** so there is one form of each rule:

- `CrewCompliance.WithoutProblems`: a certificate with a problem reads as Missing. Taken out of `CertificateLineView.For`, which now calls it.
- `RequestIssueRules.AppointmentPassed` is public.
- `RenewalRules.PurposeCodeFor` is new, next to `PurposeCode`. Nothing calls it before B1.

**Decided while building**

- When several open requests give a certificate but none is in time, the row shows one whose target is still to come rather than one that has passed.
- A certificate with a problem whose type is only "to be confirmed" isn't listed, like having none. Listing it would reveal the problem.
- An older request at the clinic without a recorded check-in stays At the clinic: it says nothing about its tests.

## 14. Part A2 as built

| File | Holds |
|---|---|
| `PemeCertificates/CertificateBoard.cs`, `PemeBoard.cs` | Each list's filters, orders and tiles. A tile counts with the filter it opens, so they can't disagree |
| `PemeCertificates/PemeCertificateQueries.cs` | The queries; `PemeCertificateViews.cs` what they answer, `PemeCertificateExport.cs` the two files |
| `Infrastructure/PemeCertificates/PemeStore.cs` | PEME requests, clinics and rules. Crew and certificates come from Workforce Readiness's store |
| `Controllers/PemeCertificatesController.cs` | The nine endpoints of section 6 |

**Speed.** On PostgreSQL with 5,000 crew, 10,000 certificates, 5,000 planned joinings and 1,000 open PEMEs, on the development computer: a page of certificates 150 to 220 ms, a page of PEMEs about 25 ms, the side panel about 6 ms. The target was 500 ms.

**Changed in existing code**

- `IRecordRenewals.PrefillAsync` takes the certificate to renew (P-3). Crew Medical Records and Workforce Readiness pass none and get the same purpose as before.
- `peme.export`, for the Medical Officer and the Crewing Officer (Q6). No migration.
- Six access events: each list, a crew member's panel, a started request, each export.

**Decided while building**

- The Missing tile and filter include required certificates only, like every tile. What is only to be confirmed is in the side panel.
- The `waiting` filter refuses `evaluation` and `release` without access to outcomes, naming only the steps the viewer can use.
- The two outcome columns are left out of the PEME file, header too, without access to outcomes.
- Completed PEMEs replace the open ones in the list when asked for. The tiles always count the open ones.
- Every order puts rows without a vessel, clinic or date last, in both directions.
- The Rules tab's answer shows a rule that can't be read as "not for everyone, without conditions": it never counts.

## 15. Part B1 as built

In `frontend/src/features/peme-certificates/`:

| File | Holds |
|---|---|
| `CertificatesPage.tsx` | The page at `/peme-certificates`; its filters, order, page and open panel are in the address (`certificateQuery.ts`) |
| `CertificateTiles.tsx`, `CertificateCharts.tsx` | Six tiles, expiring by month, valid by type |
| `CertificateFilterBar.tsx`, `CertificateTable.tsx`, `CertificatePanel.tsx` | The filters, the list and the side panel with its actions |
| `certificateRights.ts` | What each user is offered. The API checks again |

**Changed in existing code**

- The request wizard accepts `/?for=8&certificate=VACCINATION` (P-3) and says it was started from PEME & Certificates. Without `certificate` nothing changes.
- `PeriodDates` and `Choice` moved from the Workforce Readiness filter bar to `filterParts.tsx`, to be shared. Its `refusalNamed` takes the text to show. No change in behaviour.

**Decided while building**

- The page opens with To Renew, shown as a removable "Showing: To Renew". Clear filters returns to it.
- A tile or month drops the other filters, so the list shows exactly its number. A status, renewal or expiry chosen by hand takes the tile off; search, type, vessel and position combine with it.
- The request buttons are beside each certificate in the side panel, because the certificate decides the purpose.
- Upload Certificate is offered only to those who can use the records wizard.
- Without access to medical records, the page says that only required certificates are shown.
- A renewal that isn't in time reads **Renewal late**, not "Won't finish in time": the certificate can still be valid for months when only the request's target date has passed. The rule didn't change.

## 16. Part B2 as built

| File | Holds |
|---|---|
| `PemeRequestsPage.tsx`, `pemeQuery.ts` | The PEME tab at `/peme-certificates/peme`, and its state in the address |
| `PemeTiles.tsx`, `PemeFilterBar.tsx`, `PemeTable.tsx` | Its six tiles, filters and list |
| `PemeRulesPage.tsx`, `rulesText.ts` | The Rules tab at `/peme-certificates/rules`, read only |
| `PemeHeader.tsx` | The title and the tabs, for those who may open them (`pemeTabs`) |

**Changed in existing code**

- P-1: the menu item, **PEME Management**, **Medical Compliance** and the compliance bars' **View Details** open the page. View Details and PEME Management are hidden from someone who can't open what they lead to.
- P-2: **Certificates & Clearances** opens the Certificates tab for those with `peme.view`. For others it stays as it was.
- P-4: the two permissions' texts. The API updates the standard roles when it starts; no migration.
- The certificate file says "Renewal late", like the page.

**Decided while building**

- Two tiles count several steps. Waiting for has each group as one choice, so the filter always shows what the tile applied.
- Completed PEMEs replace the open ones, and take the step and late filters off: a completed one waits for nothing. Their columns are the completion date and, with outcome access, the outcome and Valid Until.
- "Who acts" stands under each step, and crew ID and position under the name, so the list fits without scrolling sideways.
- A step this user can't tell apart is dropped from an old link instead of being refused.
- The Rules tab names a rule that can't be read as one that never counts.

## 17. Part C: the verification

30 December 2026. No application code changed; each item of [section 11](#11-done-when) names what proves it.

| File | Added |
|---|---|
| `FitToWorkFinalTests` | A PEME whose renewal is late: finalizing alone takes both certificates off To renew, and the PEME from Ready to finalize to Completed |
| `PemeCertificatesTests` | A certificate on its last day and the day after, here and in Crew Medical Records |

**Not checked in the browser, only by tests**

- A viewer without outcome access: every standard role that can open the PEME tab has it.
- The CSV exports: their contents and their log entries.

**End to end, in the browser**

- IMC-REQ-2026-001936 (CRW-01083) was started from a missing certificate as a Crewing Officer, and approved and scheduled as a Medical Officer. Each step showed at once on both tabs and the dashboard. On its appointment day, 31 December 2026, it was checked in, given made-up results and finalized as Cleared: the PEME went from Ready to finalize to Completed, and both certificates from Missing to Valid until 31 December 2027.
- IMC-REQ-2026-001937 (CRW-01048) was scheduled, then cancelled through the HR Manager, Manning Manager and Clinic Coordinator, in that order; it then left the PEME tab.
- Each role opened exactly the pages its permissions give.
- Both requests, with their eleven system-test files and CRW-01083's new medical record, are test data to remove before go-live.

**Known**

- Requesting from the panel, then pressing Back and Forward, shows the Dashboard instead of the form. That is the app shell's rule for every form started from another page (Back never leads to an old form); the panel's button opens it again.
- Nearly every open demo PEME won't finish in time, and most crew have no certificate, because of the demo data's dates.
