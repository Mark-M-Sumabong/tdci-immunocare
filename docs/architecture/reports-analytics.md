# Reports & Analytics: how the work is going, month by month

**Status:** approved 2027-01-02, with the recommendations of Q1 to Q9 and changes R-1 to R-4. All parts are built: [section 12](#12-part-a1-as-built), [section 13](#13-part-a2-as-built), [section 14](#14-part-b1-as-built) and [section 15](#15-part-b2-as-built). The checks are in [section 16](#16-part-c-the-checks).

## 1. Goal

One page for managers that answers four questions over a chosen period:

1. How much work came in, and how much was finished?
2. Are requests finished on time, and where do they get stuck?
3. Which clinics are fast, and which are slow?
4. What does it cost?

The other pages show today's work and single people. This one shows **totals over time** and **never names a crew member**.

**Out of scope:** reports about one person; fitness results or any clinical detail; predictions; a report builder; scheduled or emailed reports; Excel or PDF files; actual invoices and payments (not in the app).

## 2. What exists already

| Need | What the repository has | Use |
|---|---|---|
| Permission | `reports.view`: Administrator, Medical Officer, Crewing Officer and Viewer hold it. No page uses it | Reuse |
| Menu | `layouts/navigation.ts` has a note to add Reports & Analytics once built | Add the item |
| How requests ended | `MedicalRequestSlaOutcomes`: one row per ended request, with result, SLA days, approval days, clinic days, overall days and clinic | Read only |
| Time per step | `MedicalRequestStepDurations`: one row per completed request and step, with its target | Read only |
| Too few requests | `ClientSlaSettings.MinimumSampleSize` (5): below it, "Not enough data" | Reuse |
| Cost | `MedicalRequestCostEstimates`: total, company and crew share; frozen at approval | Read only |
| Readiness by month | `IDashboardReadiness`, the dashboard's trend, from real records | Reuse |
| Screen parts | `KpiTile`, `TrendLineChart`, `HorizontalBarList`, `DonutChart`, `DataTable`, `CsvWriter` | Reuse |

**Limits of the data**

1. **Costs are estimates.** The app knows no invoices. Every amount says "estimated".
2. **No-shows aren't recorded**, so clinics can't be compared on them.
3. **Requests that ended before the SLA tables existed** were added by a backfill. Some have unknown times and don't count in averages.
4. **Past readiness uses today's rules**, assignments and active crew, because older ones aren't kept.
5. **The SLA targets and the sample size are still marked for business review.**

## 3. Rules

### 3.1 Period

- Whole months on the company's calendar: the last 3, **last 6 (the default)** or last 12 full months, this month so far, or a chosen range of at most 24 months.
- The totals are compared with the same number of months just before. A period that includes the current month isn't compared: part of a month against a full one always looks like a fall.
- A period that ends with the last full month also shows the current one in its charts, marked "so far". It counts in the totals only when the period includes it.
- A period starts at most 5 years back.

### 3.2 Figures

| Figure | Rule |
|---|---|
| Submitted | Requests with a submission date in the period. Drafts never count |
| Completed, Rejected, Cancelled | By the month they ended, from the SLA outcomes |
| Open now | Submitted and not ended, as of today. It doesn't follow the period |
| On time | Met ÷ (Met + Breached), for completed requests. It is the SLA tab's own result |
| Turnaround | **Median** working days from submission to completion (`OverallDays`) |
| Approval, clinic and other step times | Median working days per step, next to the median of their targets |
| Estimated cost | The current, frozen estimate of requests **completed** in the period |
| Ready crew | The dashboard's rate per month |

- **Medians, not averages.** One request that took 60 days would hide that most took 5.
- **A rate or median needs at least 5 requests.** Below that it says "Not enough data". Counts are always shown.
- The same request is never counted as both completed and cancelled: it has one outcome row.
- Incomplete estimates (an unpriced item, or no clinic) stay out of the totals. Their number is shown beside the total.
- Amounts are added up in the database as `numeric(18,2)`, per currency, and never mixed. The page only formats them.

### 3.3 Filters

Period, purpose and clinic. They live in the address, like on the other pages. Ready crew ignores purpose and clinic, and says so.

## 4. Who sees what

| Section | Permission |
|---|---|
| The page, Volume, Readiness | `reports.view` |
| Performance and Clinics | and `medical-requests.view-sla-analytics` |
| Cost | and `medical-requests.view-cost` |

- A section the user may not see is **left out of the answer**, not hidden on the screen.
- Filtering by clinic needs `view-sla-analytics` too: otherwise somebody could compare clinics by counting.
- **No names, crew IDs, request numbers or links to one person.** No fitness results: with few requests in a month, "1 unfit" would point at somebody.
- Every query is limited to the user's company.
- Each view and export is written to the access log as `reports.viewed` or `reports.exported`, with the period and section.

## 5. The page: `/reports`

- **Header:** period, purpose, clinic, and Export.
- **Tiles:** Submitted, Completed, On time, Turnaround, Ready crew, Estimated cost. Each shows its change on the previous period, unless there is too little data.
- **Volume:** submitted and completed per month as lines, then the split by purpose.
- **Performance:** on time per month (without a target line: [section 14](#14-part-b1-as-built)), and a table of steps with median, target and the share on time. The slowest step against its target is marked.
- **Clinics:** completed, on time, clinic days and turnaround per clinic. Clinics with fewer than 5 requests are listed last, with counts only.
- **Cost:** estimated total per month, company and crew share, median per request by purpose, and per clinic.
- **Readiness:** ready crew per month against the target.
- Every chart has its numbers in a table as well. Colour is never the only sign. On a phone the sections stack.
- Each section loads, fails and retries on its own.

**Export:** each table as CSV, with formulas escaped. No names, as on the page.

## 6. API

| Endpoint | Permission | Answer |
|---|---|---|
| `GET /api/reports/options` | `reports.view` | Purposes, the sections the user may see, and clinics when they may compare them |
| `GET /api/reports/volume` | `reports.view` | Months, totals, previous totals, by purpose |
| `GET /api/reports/readiness` | `reports.view` | Months and target |
| `GET /api/reports/performance` | and `view-sla-analytics` | Months, steps |
| `GET /api/reports/clinics` | and `view-sla-analytics` | One row per clinic |
| `GET /api/reports/cost` | and `view-cost` | Months, purposes, and clinics when the user may compare them |
| `GET /api/reports/{section}.csv` | as the section | One of the section's tables, chosen with `table` |

All take `from` and `to` (months), `purpose` and `clinic`. Wrong or too long ranges answer 400 with a message on the field.

**Speed:** the goal is under 500 ms per section with 20,000 ended requests over 24 months. The existing indexes cover purpose, clinic and month. An index is added only if a measurement asks for it.

## 7. Data

No new table, no stored totals and no background job. Totals are worked out when asked, so they can't drift from the requests.

## 8. Changes to existing behaviour

| # | Change | Why |
|---|---|---|
| R-1 | A new menu item, Reports & Analytics, for those with `reports.view` | It is the way in |
| R-2 | The HR Manager and the Operations Head get `reports.view` | They already see company SLA figures on single requests, and are the managers this page is for |
| R-3 | Two new access log events | Reads are audited |
| R-4 | The dashboard's Turnaround Time card gets the words "calendar days" | This page counts working days, so the two numbers differ. Without the words that looks like a mistake |

No other page changes.

## 9. Questions

| # | Question | My recommendation and why |
|---|---|---|
| Q1 | Who are the readers? | **Managers: R-2.** The Viewer keeps Volume and Readiness only, as they have no other permission |
| Q2 | Is a separate export permission needed? | **No.** The files hold totals without names, the same as the page |
| Q3 | Median or average? | **Median.** One very late request would distort an average |
| Q4 | Show how many crew were fit, restricted or unfit? | **No.** Small numbers point at people. The Medical Officer has the records hub for this |
| Q5 | Split by vessel or requesting unit? | **Not in the first version.** Groups are small, so most would say "Not enough data", and a vessel's figures can point at its crew |
| Q6 | Rank clinics? | **No rank or stars, only the figures.** Clinics do different examinations, so a rank would be unfair. Sorting by a column is enough |
| Q7 | Count costs when approved or when completed? | **Completed.** Approved requests can still be cancelled |
| Q8 | PDF or scheduled email reports? | **Later.** The app has no email sender yet. The browser can print the page |
| Q9 | Align the dashboard's turnaround with this page? | **Only its label for now (R-4).** Changing the number itself would surprise people who follow it |

## 10. Parts

| Part | Content |
|---|---|
| A1 | Backend: volume, readiness, options, permissions, access log, tests |
| A2 | The page with tiles, Volume and Readiness, the menu item, R-4 |
| B1 | Backend: performance, clinics and cost, CSV, tests |
| B2 | Their sections on the page, export, phone width |
| C | Check: figures against the database by hand, speed with 20,000 requests, each role, browser |

## 11. Done when

- Every figure equals a count made directly in the database, for two periods and with each filter.
- On time matches the SLA tab's company figures for the same months and purpose.
- A Viewer's answers hold no SLA, clinic or cost field, checked on the response itself.
- No answer or file holds a name, crew ID or request number.
- Each section stays under 500 ms with 20,000 ended requests.
- Unit, API and database tests pass, and the page is checked in the browser, also at 375 pixels.

## 12. Part A1 as built

- `GET /api/reports/options`, `/volume` and `/readiness`, in `ReportsController`, `Application/Reports` and `ReportStore`. No migration.
- **R-2:** the HR Manager and the Operations Head hold `reports.view`. The API gives it to existing roles at its next start.
- **R-3:** `reports.viewed` is logged with the section, the months and which filters were used. `reports.exported` comes with the export in B1. The filters' choices hold no figures, so `options` isn't logged.
- `options` lists only the sections that are built. Performance, clinics and cost join it in B1.
- Asking for a clinic without `medical-requests.view-sla-analytics` is refused with 403 and logged.
- A month starts at midnight on the company's calendar. Submissions are put in their month by the database, and ended requests by the month their outcome already has.
- **Readiness is the dashboard's own trend**, asked for more months, so the two pages can't differ. Months before the first medical record have no figure, instead of 0%.
- Fields that don't apply are left out of the answer: the comparison of a period with the current month, and the clinics for those who may not compare them.
- **Speed:** volume and open requests together take about 50 ms with 20,000 ended requests over 25 months on the development computer. No index was added.

## 13. Part A2 as built

- The page is `frontend/src/features/reports`, at `/reports`, with the filters, four tiles, Volume and Readiness. **On time, turnaround and cost join the tiles in B2**, with their sections.
- **Open now has its own tile**, which says that it doesn't follow the period.
- **R-1:** the menu item is above Settings. **R-4:** the dashboard's card says "Average TAT in calendar days".
- **Changes are counts, not percentages:** "12 more than Jan 2026 – Jun 2026". A percentage of a few requests says little. Ready crew changes in points.
- A saved link to "last 6 months" moves along with the calendar. Chosen months stay as they are.
- The month boxes offer only periods the API accepts. A link with other months shows the server's reason.
- `PeriodLineChart` is new, because `TrendLineChart` draws one line of a fixed size. It shows two lines, a target and the unfinished month (dashed, with a hollow marker). The lines also differ by marker, a dot and a square. No existing chart changed.
- Each chart's numbers are a table under "Show the numbers".
- Export comes with the other sections in B2.

## 14. Part B1 as built

- `GET /api/reports/performance`, `/clinics`, `/cost` and `/{section}.csv`, in `ReportsController`, `ReportFigures`, `ReportCsv` and `ReportStore`. No migration and no new permission grant.
- **On time has no target line.** The app has targets in days for each purpose and step, but no target for the share that should be on time. None was made up. Rates are whole percentages, rounded as on the SLA tab.
- **The slowest step** is the one whose median is furthest over its target. No step is marked when all keep to their targets, or when the step has too few requests.
- Steps have the standard names, because a company's own wording can differ per purpose.
- **Cost:** amounts are sent as text with two decimals, one block per currency. `leftOut` counts the completed requests without a complete estimate. The request's clinic is the one it ended with.
- **Files:** one table per file. `table` is `months` or `purposes` for volume, `months` or `steps` for performance, and `months`, `purposes` or `clinics` for cost. Only the period's months are in a file, so its columns add up to the totals on the page.
- `reports.exported` is logged before a file is sent, with the section, table, months and which filters were used.
- **Checked:** a database test compares on time, medians, steps, clinics and cost with the same figures worked out by PostgreSQL itself, over 1,000 requests, without a filter, by purpose and by clinic.
- **Speed**, with 20,000 ended requests over 24 months on the development computer: clinics and cost about 40 ms, performance about 300 ms (420 ms the first time). PostgreSQL works out the step medians, because there are six step rows per request. No index was added.

## 15. Part B2 as built

- `PerformanceReport`, `ClinicsReport` and `CostReport`, with tiles for On Time, Turnaround and Estimated Cost. The page doesn't ask for a section the user may not see, so no refusal is logged.
- **Export CSV** is beside each table, not once in the header: every button downloads the table next to it, with the filters now chosen. It is off while new figures load.
- Clinics are sorted with a list instead of the column headers, because a phone shows cards without headers. Clinics with too few requests stay last, however it is sorted.
- **Amounts** are shown with the server's own digits. The chart uses whole numbers only to place its points.
- A month without any complete estimate is a gap on the cost chart, and a period without one isn't compared. ₱0 would say that its requests were free.
- The Estimated Cost tile shows the currency most requests are in, and the others under it. It shows the earlier period's amount instead of a difference.
- **Checked in the browser** as the Administrator: all sections, the filters, every export (without saving a file), a failed export, and 375 px.

## 16. Part C: the checks

Done on 2 January 2027 on a private copy of the app with its own database: the demo data, with late requests, step times and estimates in two currencies added. The copy was removed afterwards.

| Done when (section 11) | Result |
|---|---|
| Every figure equals the database, for two periods and with each filter | **536 comparisons, no difference.** Volume, performance, clinics, cost and their files, for Jul–Dec 2026 and Oct–Dec 2025, without a filter, by purpose, by clinic and by both. A separate script worked the figures out from the raw rows, without the app's code |
| On time matches the SLA tab | **Yes**, for three purposes over six months, also where there are too few requests for a rate |
| A Viewer's answers hold no SLA, clinic or cost field | **Yes**, checked on every field name in the answers. The other sections, their files and the clinic filter are refused |
| No answer or file holds a name, crew ID or request number | **Yes**, searched for every family name, employee number, request number and submission number |
| Each section under 500 ms with 20,000 ended requests | **Yes**, measured in Part B1 |
| The page in the browser, also at 375 px | **Yes**, in Parts A2 and B2 |

Each role sees, on the page and from the API:

| Role | Sections | Clinic filter |
|---|---|---|
| Administrator, HR Manager | All | Yes |
| Medical Officer, Operations Head | Volume, Performance, Clinics, Readiness | Yes |
| Crewing Officer | Volume, Cost without clinics, Readiness | No |
| Viewer | Volume, Readiness | No |
| Manning Manager | None: no menu item, and the page says that the role doesn't include it | No |

Every refusal is in the access log, and the page itself caused none. Ready crew was not worked out again here: it is the dashboard's own calculation, compared with the dashboard in Part A2.
