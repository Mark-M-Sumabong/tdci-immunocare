# Module 7b — Dashboard API

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Backend only: one read-only endpoint that calculates every dashboard widget from the database |
| **Depends on** | [Module 7a: database and dummy data](module-07a-database-demo-data.md) |
| **Next module** | 7c: the dashboard uses this API instead of its sample files |

> **Changed since:** readiness, compliance, the trend and the target now come from the crew medical records, not from the demo tables and snapshots described here. See [workforce-readiness.md](../architecture/workforce-readiness.md), section 14, "C notes".

## 1. Purpose

Module 7a filled the database. Module 7b adds the API that turns those tables into the numbers the dashboard shows. The frontend does not use it yet; that is 7c.

```
GET https://localhost:7396/api/dashboard
```

**One call returns all ten widgets.** The page needs everything at once, so a single request is simpler and faster than ten. With the dummy data it answers in about 50 ms.

## 2. The response

Property names are camelCase and dates are `YYYY-MM-DD`. Each part matches a type the frontend already uses.

| Property | Widget | Frontend type |
|---|---|---|
| `period` | Date range in the page header (`from`, `to`) | new |
| `generatedAt` | When the figures were calculated (UTC) | new |
| `summary` | KPI cards and readiness donut | `DashboardSummary` |
| `pipeline` | Medical Request Pipeline | `RequestPipeline` |
| `insights` | ImmunoCare AI Insights | `DashboardInsight[]` |
| `appointments` | Upcoming Appointments | `AppointmentDay` |
| `attention` | Crew Needing Attention: `totalCount` (the badge) and `items` (the rows; `null` without `workforce.view`). It replaced `cases`: see [workforce-readiness.md](../architecture/workforce-readiness.md), section 14 | `CrewForAttention` |
| `compliance` | PEME & Certificate Compliance | `ComplianceRate[]` |
| `readinessTrend` | Medical Readiness Trend | `ReadinessTrendPoint[]` |
| `turnaround` | Turnaround Time (TAT) | `TurnaroundSummary` |
| `requestTypes` | Top Medical Request Types | `RequestTypeCount[]` |

**Changes the frontend must handle in 7c:**

| Change | Why |
|---|---|
| `totalCrewChangePercent`, `medicalComplianceChangePoints`, `turnaround.averageDays` and `previousAverageDays` can be `null` | There may be nothing to compare with, for example in a new database. The page should show "—", not a false 0. |
| `cases` is `{ totalCount, items }`, not a bare list | The badge shows the number of open cases, not the number of crew marked "For Action". |
| `turnaround.windowDays` added | Lets the card say which period it covers. |

## 3. How each figure is calculated

**Shared rules:**

- Only **active** crew count, together with their requests, cases, certificates and appointments.
- **"Today" and the period** use the server's time zone. Timestamps are stored in UTC.
- **The period** runs from 1 January of this year to today, the same range the page header shows.
- **"Last month"** means the latest monthly snapshot, which is the end of the previous month.
- **Percentages** are rounded to one decimal; halves round up (78.65 → 78.7).

| Figure | Rule | Today's value |
|---|---|---|
| Total crew | Active crew | 1,248 |
| Total crew change | Against last month's total | +3.2% |
| Medically ready / In process / For action | Crew by readiness status | 982 / 201 / 65 |
| Appointments today | Crew booked today | 37 |
| Ready for deployment | Ready **and** marked available | 92 |
| Medical compliance | Valid certificates ÷ certificates required (4 per crew member). A missing certificate counts as not valid. | 96.6% |
| Compliance change | Against last month, in percentage points | −0.6 pp |
| Readiness target | Last month's target; 95% if there is no history | 95% |
| Pipeline: Requested to For review | Open requests at each stage **now** | 316 / 298 / 201 / 112 |
| Pipeline: Completed | Requests completed **in the period** | 982 |
| Compliance bars | Share of crew holding a valid certificate of that type today | 96.2 / 98.1 / 94.7 / 97.4% |
| Readiness trend | The last 5 monthly snapshots, plus **this month so far**. The last bar always equals the donut. | Jul 74.0% to Dec 78.7% |
| Turnaround time | Average days from request to completion, for requests completed in the **last 30 days**, against the **30 days before** | 4.2 vs. 4.6 days (−9%) |
| Request types | Requests raised in the period, by type; most frequent first, "Others" last | 767 / 500 / 299 / 216 / 127 |
| Appointment slots | Today's appointments grouped by time, clinic and type | 4 slots |
| Case rows | The 5 open cases due soonest (overdue first) | 5 of 65 |

**Turnaround uses a rolling 30 days, not the period.** The period starts on 1 January, so in early January there would be almost nothing to compare.

## 4. The "AI Insights"

These are **fixed rules**, not a machine-learning model. Each one is easy to explain and to check. A rule that has nothing to say is left out.

| # | Insight | Rule | Today |
|---|---|---|---|
| 1 | Readiness | Readiness now against last month. Green if up, amber if down. | "Readiness at 78.7% (+0.4 pp)" |
| 2 | Needs attention | Workforce Readiness's Needs Attention: joining within 30 days, not ready, and nothing will finish in time | "118 crew need attention before joining" |
| 3 | PEME trend | PEME requests completed in the last 7 days against the 7 days before | "PEME completion trending down (−48% WoW)" |
| 4 | Follow-up | Open requests raised more than 14 days ago | "Follow up on 127 requests open for over 14 days" |
| 5 | Compliance risk | Any compliance bar under 95%. The lowest is named; otherwise "No critical compliance risk detected". | "Vaccination / Immunization below 95% (94.7%)" |

The thresholds (7 days, 14 days, 95%) are constants at the top of `DashboardQueries.cs` and can be changed on request.

## 5. Differences from the mockup (dummy data)

The mockup's numbers were illustrations; these are calculated. The ones that differ:

| Figure | Mockup | Now | Reason |
|---|---|---|---|
| Medical compliance | 98.6% (+1.4) | 96.6% (−0.6) | Now calculated from the certificates; it equals the average of the four bars. |
| PEME trend | +12% | −48% | The dummy data has no completions in the last 5 days, so this week looks low. Real data will not have this gap. |
| Request types | 423 / 235 / … | 767 / 500 / … | Counts every request raised this year. The shares are close to the mockup's. |
| Trend months | Jan–Jun | Jul–Dec | The chart always shows the last six months up to today. |
| Previous TAT | 5.1 days | 4.6 days | Random dummy data. |

## 6. Files

Paths are relative to `backend/`.

| File | Change | Role |
|---|---|---|
| `src/ImmunoCare.Application/Dashboard/DashboardResponse.cs` | New | Response records (the API contract) |
| `src/ImmunoCare.Application/Dashboard/IDashboardQueries.cs` | New | "Get the dashboard" contract |
| `src/ImmunoCare.Application/Dashboard/DashboardMath.cs` | New | Rounding, percentages, signed numbers ("+3.8", "−1.3") |
| `src/ImmunoCare.Application/Dashboard/DashboardLabels.cs` | New | Keys and labels for each stored value |
| `src/ImmunoCare.Application/Dashboard/DashboardInsightRules.cs` | New | The five insight rules |
| `src/ImmunoCare.Infrastructure/Dashboard/DashboardQueries.cs` | New | Database queries and assembly of the response |
| `src/ImmunoCare.Infrastructure/DependencyInjection.cs` | Changed | Registers `DashboardQueries` |
| `src/ImmunoCare.Api/Controllers/DashboardController.cs` | New | `GET /api/dashboard` |
| `tests/ImmunoCare.UnitTests/Dashboard/*` | New | 31 tests: rounding, every insight rule, label keys |
| `tests/ImmunoCare.IntegrationTests/DashboardEndpointTests.cs` | New | JSON shape and CORS for the endpoint, with the database replaced by fixed figures |

## 7. How to check it

1. Start the API (see [Module 1, section 8](module-01-app-shell.md#8-how-to-run-and-check-it)).
2. Open **https://localhost:7396/api/dashboard** in the browser. Firefox and Edge show the JSON readably.
3. Check that:
   - [ ] `summary.totalCrew` is 1248 and `summary.appointmentsToday` is 37.
   - [ ] `pipeline` shows 316 / 298 / 201 / 112 / 982.
   - [ ] `appointments.date` is today and lists 4 slots.
   - [ ] `cases.items` are ordered by `dueDate`, earliest first.
   - [ ] The last `readinessTrend` month is this month, at 78.7.

**Verified on 2026-12-03:**

- **Build:** 0 warnings, 0 errors.
- **Tests:** 38 of 38 pass (31 unit, 7 integration).
- **Endpoint:** every count in the response matched a direct SQL query on the seeded database. This includes the 26 crew needing action and the 127 stale requests.

## 8. Known limitations

| Limitation | Planned in |
|---|---|
| The dashboard still shows its sample files. | 7c |
| The period is always "this year to today". The header's date button doesn't let you choose another range yet. | When a date picker is requested |
| No login: anyone who can reach the API can read the figures. | Authentication module (before real data) |
| The endpoint's SQL is checked by hand against the dev database, not by an automated test. An automated test would need its own PostgreSQL test database. | When CI gets a test database |
| Monthly snapshots are not written automatically at month-end yet. The trend uses the seeded history. | A scheduled job, once the data source is decided |
