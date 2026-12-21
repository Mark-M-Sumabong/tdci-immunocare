# Medical Request: the SLA & Performance tab

**Status:** Module 0 approved 2026-12-19 (S1 to S13, C1 to C7). Module 1 (calculations and section builders), Module 2 (tables, writes, backfill, queries), Module 3 (the endpoint), Module 4 (building blocks), Module 5 (the tab) and Module 6 (verification) done 2026-12-19; see sections 6 to 11. Browser check (section 11.2) passed 2026-12-19. Open question 6 decided and built 2026-12-21 (section 12). Dev database migrated to `SlaPerformanceData` and backfilled (989 outcomes) on 2026-12-19.

The tab at `/medical-requests/{id}/sla`, on the Request Full Details page (medical-request-detail.md). The contract is in medical-request-detail.md, section 16.

**The Overview, Request Details, Documents and Process Tracking tabs don't change, for any status, and neither does any SLA number they show.** Every change to something that already exists is listed in section 3 and needs approval.

## 1. Audit of the repository (2026-12-19)

### 1.1 The task's prerequisites, and what stands in for each

| Prerequisite in the task | In the repository | What this feature uses |
|---|---|---|
| Process Tracking merged (definition, snapshot, target calculator, step resolver, history with who and when) | Merged (`3ce339b`, `294c075`) | Reused unchanged: `MilestoneTargetCalculator`, `StepStatusResolver`, `ProcessSnapshotJson` |
| (tab, status) layout config, `TabSectionsRenderer` | Missing (as for Process Tracking) | The same stand-in: one server-side section list, `SlaTabSectionTypes.Default`, rendered by the tab itself |
| SLA calculator with the working calendar | `SlaCalculator` (decision 2) and `WorkingCalendar` (Monday to Friday minus `ClientHolidays`, the client's time zone, no working hours) | Reused unchanged (decision S1) |
| Final SLA fields from Fit-to-Work / Final | **Not stored.** The final turnaround is calculated when read: `SlaCalculator` (elapsed at the results' recording, R6) and `SlaVarianceCalculator` (F7) | Reused; the tab's closed figures are the same calculation |
| Per-tab PDF button | `FOOTER_PDF_BUTTONS` (Process Tracking, C4) | One more entry |
| AGENTS.md | Not in the repository | `docs/architecture/*`, as for the earlier features |
| "Level 3 evaluator, module availability, ownership" | `[RequirePermission]` on the controller, the store's decision-8 check (creator, or approver for submitted requests) and the client query filter | The same, as on every request-detail endpoint |
| `StatMetricList`, `ProgressSummaryBar`, `StatusChecklist` | `ProgressMeter`, `KeyValueList`, `DeltaIndicator` and `StatusChecklist` exist; `StatMetricList` and `ProgressSummaryBar` don't | `ProgressMeter`; `KeyValueList` with `DeltaIndicator`; `StatusChecklist` for the insights |
| `StatusBadge` with At Risk, Breached, Met, Low, Medium, High | Takes any label and tone | No change: labels and tones in the feature's config, as Process Tracking does |
| Chart library | **None** (dependencies: i18next, lucide-react, oidc-client-ts, react) | A small hand-written SVG chart, no new dependency (decision S11) |
| Company settings | No per-company settings table (settings are app configuration, or columns on `Clients`) | A new `ClientSlaSettings` table (decision S12) |
| `ViewSlaAnalytics` | Missing | Added (decision S9) |

### 1.2 Where SLA is calculated today (task question 1)

| Place | How | Same as the others? |
|---|---|---|
| Crew summary strip (the page frame) | `RequestDetailBuilder.Sla` → `SlaCalculator` | Yes |
| Overview: SLA & Turnaround card, and Fit-to-Work's SLA variance (F7) | The same `RequestDetailBuilder.Sla`, then `SlaVarianceCalculator` | Yes |
| Request Details tab | The same `RequestDetailBuilder.Sla` | Yes |
| My Requests and Approvals lists | `RequestListBuilder.Sla` → `SlaCalculator`, with the same facts read by SQL (earliest Approved entry, `RequestedAt`, `CompletedAt`, `ResultsRecordedAt`, the purpose's target) | Yes |
| Process Tracking: Key Milestones | **Not the SLA.** Per-step targets from the snapshot (D2 there): `fit-to-work` is due at approval + 4 (3.5 rounded up), while the SLA is due at approval + 5; and the SLA stops when the results are recorded, while Process Tracking continues to Fit-to-Work | Different by design (step plan vs. commitment); no number is shown under the same name |
| Dashboard: average turnaround | **Not the SLA.** Calendar days from submission to completion, last 30 days, in `DashboardQueries` | A different measure, on a different page |

**No SLA number disagrees today.** Nothing needs changing for the SLA to match. Two things to be aware of:
- The task guesses the SLA starts at creation. **Decision 2 (approved) starts it at approval**, and Process Tracking followed that. This tab does too.
- The dashboard's "turnaround" is calendar days from submission. This tab never uses the word "turnaround" for an SLA figure. "Clinic Turnaround" here is a step duration in working days (S5). Aligning the dashboard belongs to the Reports & Analytics module (open question 4).

### 1.3 What the data gives

- Each step's start and end: the earliest status-history entry reaching each milestone (as `RequestWorkflow` reads them), and the draft's creation for step 1 (with Process Tracking's fix: the earlier of creation and submission).
- No step ever goes back: the workflow only moves forward. A reschedule keeps the request in Scheduled, so it lengthens step 4 (Medical Examination); it adds no history entry.
- The clinic: `MedicalRequest.ClinicId` (the requested, then confirmed, clinic).
- The SLA's stop: `ResultsRecordedAt` (R6), or `CompletedAt` for older requests without a results record.

## 2. Decisions (each with my recommendation)

### S1: one SLA calculator (question 1)

`SlaCalculator` stays the only SLA calculation, with its facts built by the existing `RequestDetailBuilder.Sla`. The tab's SLA Summary, SLA Progress, SLA Countdown and SLA Compliance are that result, so they always match the summary strip, the Overview card and the lists. **No existing output changes.**

New calculations (step durations, projection, risk, insights) only add to it; none feeds back into the status badge.

### S2: step durations and variance (question 2)

| Case | Duration |
|---|---|
| Step 1, Request Created | Working time from the draft's creation (or the submission, if earlier) to the submission |
| Step n (2 to 6), completed | Working time from when step n − 1 completed (milestone n − 1 first reached) to when step n completed (milestone n first reached) |
| The step in progress | So far: from its start to now (shown as "so far", no variance) |
| The step where the request ended (rejected or cancelled) | From its start to the end; no variance or timeliness |
| Skipped or not reached | None ("—") |
| A time missing (requests from before the status history) | "Not recorded" |

- **Working time:** `WorkingCalendar.WorkingTimeInDays`: weekends and holidays don't count, other days count fully, on the client's clock (Asia/Manila). It is shown to one decimal, rounded down like the SLA, and stored unrounded.
- **Variance:** duration − the step's target from the snapshot, in working days. Negative is faster, positive is slower, and 0 is on target.
- **Timeliness:**
  - completed steps get **On Time** or **Late** with the same rule as Process Tracking's milestones (reached by the end of its target date), so the two tabs never disagree;
  - the current step is **In Progress**, and steps not reached are **Not Started**.
- **Variance and timeliness can differ.** A step can take longer than its own target yet still finish by its cumulative target date, thanks to earlier steps finishing early. Variance is about the step; timeliness is about the plan. The table shows both, as the task asks.
- **Step status:** Process Tracking's statuses (Completed, In Progress, Pending, Skipped, Cancelled), so they match.
- **Known difference:** steps 3 to 5 can add up to a little more than the SLA's Time Elapsed. The SLA doesn't count the rest of the approval day (decision 2); step durations count from the moment of approval. Not changed: the SLA rule is approved, and step times are plain working time.

### S3: projection and risk (question 3)

The SLA stops when the results are recorded (R6), so the projection is for that moment: the end of step 5, Results & Clearance.

```
expected(step) = the company's median duration for this purpose and step, when at least N completed requests have it;
                 otherwise the step's target from the request's snapshot
left           = max(0, expected(current step) − its time so far) + Σ expected(the steps after it, up to Results & Clearance)
projected stop = now + left working days            (new WorkingCalendar.AddWorkingTime)
projected delay = working time from the SLA due time to the projected stop, when positive; otherwise none
slack          = working time from the projected stop to the SLA due time, when positive
```

- **Risk of Delay**, for open requests with a running SLA:
  - **High:** SLA status Breached, or a projected delay above 0;
  - **Medium:** SLA status At Risk, or slack below X;
  - **Low:** otherwise.
- **Thresholds:** **X = 1 working day** (the same as the SLA's At Risk minimum) and **N = 10** completed requests. Both are company settings, flagged for business review (S12).
- **Before approval:** no projection ("The SLA starts at approval").
- **Closed requests:** no projection or risk. Compliance shows Met or Breached and Projected Delay shows "None".
- **Rejected or cancelled requests:** "No SLA applies".

### S4: status thresholds (question 4)

**Unchanged: the existing `SlaCalculator` rule, so the badge matches everywhere.**
- **Not Started:** before approval.
- **On Track:** running, with more than max(1 day, 20% of the target) left.
- **At Risk:** running, with at most that left.
- **Breached:** open past the due time, or closed late.
- **Met:** closed by the due time.
- **Not Applicable:** rejected or cancelled.

The projection does **not** change the status. Adding "projected delay → At Risk" would change the summary strip and the lists, and the lists would need each request's snapshot and company medians. An On Track request can therefore show Risk of Delay High. When that happens the insights say why ("Projected to finish {days} working days late if the remaining steps take their usual time"). Open question 1.

### S5: company figures without background jobs (questions 5 and 6)

**Recommended: one row per ended request instead of monthly buckets.** The read queries then aggregate those rows by company, purpose, month, step or clinic.

- **`MedicalRequestSlaOutcomes`**, one row per ended request (unique per request):
  - who and what: client, request, purpose, clinic;
  - outcome: `Completed`, `Rejected` or `Cancelled`;
  - when: `EndedAt`, and `EndedMonth` (the first day of the month on the client's clock);
  - SLA: status (Met or Breached, Completed only), target, and SLA days (Time Elapsed);
  - durations: approval days (step 2), clinic days (step 5), overall days (submission to completion);
  - `Backfilled`.
- **`MedicalRequestStepDurations`**, one row per completed request and step: client, request, purpose, clinic, step key, duration, target, timeliness, `EndedMonth`. Medians come from here.

Why rows rather than pre-summed buckets:
- the backfill is idempotent by construction (insert where missing, keyed by request);
- medians are exact (`percentile_cont`);
- a failed update can't leave a bucket off by one;
- the volume is tiny: one row per ended request, plus six.

Buckets can come later, in Reports & Analytics, if volumes need them. Open question 2.

- **When rows are written: in the same transaction** as:
  - Finalize & Release (ForReview → Completed);
  - Reject (PendingApproval → Rejected);
  - Cancel (→ Cancelled). Drafts aren't written.
  - If the write fails, the action fails and rolls back (change C1).
  - **Not Cleared requests count**: they are Completed.
- **Backfill:** once, in the migration, from existing ended requests, with their history and snapshots. Running it twice adds nothing.
- **Which requests count:**
  - compliance and cycle times use Completed requests only;
  - Rejected and Cancelled rows are kept and counted separately, but are never in a rate or an average.
- **Month and year to date:** by `EndedAt` on the client's clock (Asia/Manila).
  - Year to date is 1 January of the current year to now.
  - The trend covers the last six calendar months, the current one included.
- **Metrics:**
  - **SLA Compliance Rate:** Met ÷ Completed.
  - **On-Time Completions:** Met.
  - **Delayed Requests:** Breached, as a count and as a share of Completed.
  - **Total Requests:** Completed in the period.
  - **Average Cycle Time:** the average SLA days (approval to results recorded), the same figure the SLA uses.
  - **Clinic Turnaround:** average step 5 duration (check-in to results recorded) at **this request's clinic**.
  - **HR Approval:** average step 2 duration (submission to approval).
  - **Overall {purpose} Cycle:** average working days from submission to completion.
- **Minimum sample: 5 completed requests.**
  - Below it, an average or a rate shows "Not enough data".
  - A trend month below it is a gap in the line, and the text alternative says "not enough data".
  - Counts are always shown.
  - The minimum is a company setting, flagged for business review.

### S6: the tab's sections

- **Layout:** one layout, `default`, for every status but Draft (404, as on Process Tracking).
- **Main column:** `slaSummary`, `slaProgress`, `stepPerformance`, `slaInsights`.
- **Side column:** `slaCountdown`, `slaRequestPerformance`, then Section B: `slaTrend`, `performanceMetricsYtd`, `relatedPerformance`.
- **Failures:** each section is built separately; one that fails is `{ type, error: true }`.

### S7: insights (rule-based)

At most four bullets, most important first. Each one is a text key with safe parameters (numbers, step names, dates), never free text.

| Key | When |
|---|---|
| `not-started` | Pending approval: the SLA starts at approval, with the target |
| `not-applicable` | Rejected or cancelled |
| `breached-open` | Open and past the due time (days overdue) |
| `projected-delay` | Projected past the due time (days) |
| `at-risk` | SLA status At Risk (days left) |
| `on-track` | On Track, Risk Low (days left) |
| `next-critical-steps` | Open: the current step and the next one before the SLA stops |
| `step-slower` | A completed step took longer than its target (the slowest one, with the days) |
| `uses-company-history` | The projection used company medians (with N) |
| `closed-met` / `closed-breached` | Closed: completed in {days}, met, or breached by {days} |
| `no-risk` | Open, Risk Low, and no step late |

### S8: refreshing, audit and access

- **Refreshing:** as Process Tracking: when opened, after actions, and on returning to the window (debounced, skipped within 30 s), with no polling.
- **Audit:** one `medical-request.viewed` entry per page load (30-minute window), detail `request {id}: sla`. No other entries. Denials are logged by `DenialLogging`.
- **Access:**
  - the tab is visible to everyone who can open the request (`RequestDetailTabs.Visible`);
  - a hidden tab is refused in the service, though that can't happen today, as for Process Tracking;
  - another company's request, a draft or an unknown id answers 404.

### S9: the analytics permission (question 7)

- **New permission:** `medical-requests.view-sla-analytics` ("View company SLA performance"). It is added to the catalog, granted to no role, and Administrator has it by definition.
- **Without it:** Section B is left out of the response, not sent empty.
- **What Section B contains:** only aggregates of the session company's rows: counts, rates, averages and medians. It never holds a request, a crew member, a number or a link. The clinic in Related Performance is this request's own clinic, which the viewer already sees.

### S10: the SLA Report (PDF) (question 8)

Decision 6 and D7 stand: no server PDF. **Download SLA Report (PDF)** prints the tab. Section B is in the printout only when it was sent, so the permission is respected by construction. `TODO(pdf)`.

### S11: the trend chart

A small SVG line chart written for this tab (`TrendLineChart`, no dependency):
- six points with month labels and a 0–100% axis;
- the latest value labelled;
- gaps for months with too few completed requests;
- a visually hidden table as the text alternative;
- colours from the page's CSS variables. The app has no dark theme yet; the chart uses the variables, so it will follow one.

### S12: settings for business review

A new table, `ClientSlaSettings`, holds one row per client, seeded for both clients with `NeedsBusinessReview = true`:

| Setting | Value | Used by |
|---|---|---|
| `RiskSlackDays` (X) | 1.0 working day | Risk Medium |
| `MedianMinimumSamples` (N) | 10 | Using company medians in the projection |
| `MinimumSampleSize` | 5 | "Not enough data" |

The SLA's own At Risk thresholds (1 day, 20%) stay constants in `SlaCalculator`, unchanged.

### S13: closed and ended requests on the tab

| Status | SLA Summary and Countdown | Performance | Step table |
|---|---|---|---|
| Pending Approval | Target, "Starts at approval" | "—" | Steps 1–2, the rest Not Started |
| Open (Approved to For Review before results) | Live | Projection and risk | Live |
| For Review with results recorded, or Completed | "Completed in {n} days — Met / Breached" | Compliance only | Final |
| Rejected or Cancelled | "No SLA applies" | "—" | Up to where it ended |

## 3. Changes to existing behaviour (need approval)

| # | Change | Why |
|---|---|---|
| C1 | Finalize & Release, Reject and Cancel also write the request's SLA outcome and step durations in the same transaction; if that write fails, the action fails and rolls back | S5 |
| C2 | A migration backfills outcomes and step durations for existing ended requests | S5 |
| C3 | A new permission in the catalog, `medical-requests.view-sla-analytics`; it appears in the role editor, granted to no role | S9 |
| C4 | The footer's PDF button gets an entry for this tab: Download SLA Report (PDF) | S10 |
| C5 | The SLA & Performance "coming soon" panel is replaced by the tab | The feature |
| C6 | `WorkingCalendar` gains `AddWorkingTime(from, days)`; existing methods unchanged | S3 |
| C7 | A new `ClientSlaSettings` table, seeded per client | S12 |

**No SLA number changes:** not the badge, the due date, Time Elapsed or Remaining, on any tab, the strip or the lists.

## 4. Modules (after approval)

| # | Module | Content |
|---|---|---|
| 1 | Domain and application | Step durations and variance, projection and risk, insight rules, `AddWorkingTime`, outcome builder, the query service's interface with the minimum-sample rule, the nine section builders; unit tests including a regression on the other tabs' SLA output |
| 2 | Infrastructure | The three tables, the seed, the backfill, the outcome writes in the three stores, the aggregate queries; migration plus idempotent reviewed script |
| 3 | API | `GET /{id}/sla`, the permission, integration tests (open, overdue, Met, Breached, Section B with and without the permission, minimum sample, rollback, other company) |
| 4 | Frontend building blocks | `CountdownCard`, `MetricTile` / `MetricList`, `TrendLineChart` |
| 5 | The tab | `detail/tabs/sla/…`, the nine sections, refresh, i18n under `medicalRequests.detail.sla.*` (beside the existing status names there, unchanged) |
| 6 | Verification | Checks, browser steps, docs |

## 5. Open questions (with my recommendation)

1. **The badge ignores the projection (S4).**
   - *Recommendation:* keep it. The task says the badge must match the existing one. Changing the shared rule would change the strip and the lists and make every list row read snapshots and medians. The Risk of Delay and the insights carry the projection.
2. **Rows per ended request instead of monthly buckets (S5).**
   - *Recommendation:* rows. The backfill is idempotent, medians are exact, nothing can drift, and the volume is small. Buckets can be added in Reports & Analytics if they're ever needed.
3. **Thresholds X = 1 day, N = 10 and a minimum sample of 5 (S12).**
   - *Recommendation:* ship them, flagged for business review, alongside the Process Tracking seed.
4. **The dashboard's turnaround** (calendar days, submission to completion) differs from this tab's working-day figures.
   - *Recommendation:* leave the dashboard as is now and align it in the Reports & Analytics module. It's on another page and isn't labelled as SLA.
5. **Variance and timeliness can disagree for a step (S2).**
   - *Recommendation:* keep both, as the task asks. Timeliness matches Process Tracking; variance shows the step on its own.
6. **A stop on a non-working day after the due day counts as Breached (found in Module 6). Decided 2026-12-21: Met; see section 12.**
   - Example: 26 dev requests read "Breached – 0.0 days over".
   - *Recommendation:* change `SlaCalculator` to compare working time used with the target, rather than clock time with the end of the due day. A stop with no working time past the due day is then Met.
   - It is a shared rule (strip, Overview, lists, this tab and the stored outcomes), so it needs approval as its own change, together with re-running the outcomes for affected requests.

## 6. Module 1: what was built and decided (2026-12-19)

Code: `Application/MedicalRequests/SlaPerformance.cs`, `WorkingCalendar.AddWorkingTime` (C6), `SlaCalculator.FactsFor`, the permission (C3) and `RequestViewerContext.CanViewSlaAnalytics`. Tests: `UnitTests/MedicalRequests/SlaPerformanceTests.cs`.

- **One set of SLA facts.** `SlaCalculator.FactsFor` reads a request's SLA facts (the earliest Approved entry, the submission, completion, results, the purpose's target). `RequestDetailBuilder.Sla`, the tab and the outcome rows all use it. A regression test checks every status gives the same result as the code before, and that the tab's summary and countdown match the strip.
- **Service wiring moves to Module 2.** `GetSlaAsync` needs `ISlaPerformanceStore`, which has no implementation until Module 2. Adding it to `RequestDetailService` now would break every request-detail endpoint, so it comes with the store.
- **Periods:**
  - step medians for the projection use completed requests of the last 12 months, the current one included;
  - Clinic Turnaround and HR Approval are year to date, across all purposes;
  - Overall {purpose} Cycle is year to date for the request's purpose.
- **Rounding:** durations, variance and SLA days are rounded down to one decimal, like the SLA. Company averages are rounded to the nearest 0.1, and percents to the nearest whole number.
- **Step rows** also carry `notRecorded`, so the page can tell "Not recorded" (a missing time) from "—" (not reached).
- **SLA Progress `percent`** can go above 100 once the SLA is breached; the bar caps it.
- **Insights:**
  - `on-track` appears only with Risk Low, as S7 says;
  - an On Track request with Risk Medium gets no status bullet, only the steps and history bullets;
  - `next-critical-steps` omits `next` when the current step is the last before the SLA stops.
- **Outcome rows:**
  - built by `SlaOutcomeBuilder` from `SlaOutcomeFacts`, which the stores and the backfill will read in Module 2;
  - step rows only for Completed requests whose times are all known;
  - Rejected and Cancelled rows have no SLA status or SLA days, so they never enter a rate.

## 7. Module 2: what was built and decided (2026-12-19)

Code:
- Domain: `Domain/Medical/SlaPerformance.cs`, with `MedicalRequestSlaOutcome`, `MedicalRequestStepDuration` and `ClientSlaSettings`.
- Configuration: `Persistence/Configurations/SlaPerformanceConfiguration.cs`.
- Infrastructure: `Infrastructure/MedicalRequests/SlaPerformanceStore.cs`, with the writer, the backfill and the queries.
- Migrations: `SlaPerformance` (schema) and `SlaPerformanceData` (settings).
- Start-up: `Api/Hosting/SlaOutcomeBackfillRegistration.cs`.
- Service: `RequestDetailService.GetSlaAsync`.

- **Tables:**
  - every reference includes `ClientId`, so the database refuses another client's request, purpose or clinic;
  - one outcome per request and one duration per request and step, both enforced by unique indexes;
  - check constraints:
    - only Completed rows carry an SLA result, SLA days or overall days;
    - months are first days;
    - days are never negative.
- **Writes (C1):**
  - Finalize & Release, Reject and Cancel write the outcome after their own save and before the commit, in the same transaction;
  - a failure rolls the action back (a database test forces one);
  - these are the only three code paths that end a request.
- **Backfill (C2), changed from the approved plan:**
  - it runs at start-up (`SlaOutcomeBackfillRegistration`, after the standard lookups), not in the migration's SQL;
  - the reason: the outcome needs the SLA calculation, the working calendar and the snapshot's steps, and SQL would be a second copy of the SLA calculation, which S1 rules out;
  - it uses the same code as the actions, adds only missing rows (a second run adds none) and logs counts only;
  - requests with no known end time are skipped and counted.
- **Settings (C7):**
  - the data migration seeds each existing client with the fixed values (1.0, 10, 5), flagged for business review;
  - the start-up sync adds them for later clients;
  - without a row, the store answers the defaults.
- **Queries:**
  - EF queries under the client filter;
  - medians are worked out in memory from the duration rows, exactly (a database test checks them against `percentile_cont`);
  - totals and the trend count Completed requests with an SLA result. A Completed request whose SLA never started (older data without an approval or submission time) isn't in a rate.
- **Service:**
  - `GetSlaAsync` answers 404 for a draft, an unknown request or one without tracking data;
  - it reads Section B only with the permission;
  - if those reads fail, Section B's sections are sent as errors and the rest of the tab still loads.

## 8. Module 3: the endpoint (2026-12-19)

- **The endpoint:** `GET /api/medical-requests/{id}/sla` in `RequestDetailController`. It needs `medical-requests.view`, like every request-detail endpoint.
- **Answers:**
  - 404 for another client's request, a draft or an unknown id;
  - 403 without the view permission; `DenialLogging` logs the denial with the route and the missing permission, never the id.
- **Audit:** one `medical-request.viewed` entry per page load, detail `request {id}: sla`. If that entry can't be written, nothing is served (500).
- **Tests:** `IntegrationTests/SlaEndpointTests.cs`, 28 tests run over in-memory stores, a fixed clock and a calendar with a holiday. They cover:
  - every status, with the summary checked field by field against the page's strip;
  - an open request, an overdue one (High risk), Met and Breached;
  - Section B: absent without the permission; with it, the client's figures, the minimum sample, and no request, crew member or link;
  - Section B as error sections when its reads fail;
  - no note or clinical text in the tab;
  - the 404s, the 403 and the audit entries.
- **Tested in the database tests instead:** the outcome writes and their rollback (Module 2), because they need a real transaction.


## 9. Module 4: the building blocks (2026-12-19)

Three shared components the tab uses. No new dependencies; the chart is drawn by hand in SVG (S11).

- **`components/feedback/CountdownCard`:** a title, the value in large text with a unit ("4.5 working days left"), a caption (the due date) and a status badge. The left border takes the status tone, and the value stays in the text colour. Text and badge carry the meaning, so colour is never the only signal.
- **`components/data/MetricList` (`MetricTile`):** a `dl` grid of label, value and an optional hint, in 1, 2 or 3 columns, and one column under 520px. A `muted` tile is used for "Not enough data".
- **`components/data/TrendLineChart`:** one series, a 0–100% axis, one point per month.
  - **Gaps:** a month without enough data has no point, the line breaks there, and its label is in italics. A point with gaps on both sides shows as a dot only.
  - **Labels:** only the latest value has a label, and no legend because there is one series.
  - **Look:** a 2px line, dots with a surface ring, and a hairline grid. Colours come from the page's CSS variables, and text uses the text colours.
  - **Hover and focus:** each month has a hit area at least 24px wide. It can be focused with the keyboard and shows a tooltip and a crosshair.
  - **Text alternative:** a visually hidden table (month, value, or the gap text).
  - **Print:** the tooltip and crosshair are hidden when printing.
  - **Geometry:** `trendChartGeometry.ts` does the maths, kept apart because of the ESLint fast-refresh rule. **The file name must not differ from `TrendLineChart.tsx` only by case.** On Windows the first name tried was `trendLineChart.ts`, and `./TrendLineChart` then resolved to the wrong file. tsc and lint don't catch this.
- **Checked:**
  - rendered to static HTML and screenshotted at 340px wide: no label collisions or overflow, gaps and the lone point drawn correctly;
  - `tsc -b`, lint and build are clean.

## 10. Module 5: the tab (2026-12-19)

The tab at `/medical-requests/{id}/sla`, in `frontend/src/features/medical-requests/detail/tabs/sla/`, built like Process Tracking's.

- **Files:**
  - `types.ts`: the contract of section 16.4;
  - `services/slaService.ts` (`GET /{id}/sla`) and `services/slaMocks.ts` (a sample and a mock service);
  - `useSla.ts`;
  - `slaText.ts`;
  - `SlaTab.tsx` with `SlaTab.css`;
  - `sections/`, one component per section.
- **Layout (S6):**
  - main column: SLA Summary (with the tab's heading), SLA Progress, Step Performance, SLA Insights;
  - side column: SLA Countdown, Request Performance, then Section B (SLA Compliance Trend, Performance Metrics (YTD), Related Performance);
  - Section B is shown only when the server sent it; a section type the screen doesn't know is left out.
- **The same SLA numbers (S1):**
  - SLA Summary uses the page's own `slaLabel`, `slaTone`, `remainingText` and `slaFinalText`, so status, remaining and result read exactly as on the strip and the Overview;
  - the step status badge is Process Tracking's `stepBadge`.
- **States:**
  - **Loading and load errors:** handled for the whole tab: loading, not found, forbidden, and an error with Try again.
  - **A failed section:** says so, and the others still show.
  - **Empty states:**
    - no step rows;
    - no insights;
    - a trend with no month above the minimum sample;
    - no completed requests this year;
    - "Not enough data" tiles, greyed out;
    - SLA Progress before approval, or with no SLA (a stopped step).
- **Insights (S7):**
  - each line is a text under `sla.insights.*`;
  - the `next-critical-steps` line with a next step uses the i18next context `next`;
  - day parameters are formatted;
  - an unknown key is left out rather than shown raw.
- **SLA Progress:**
  - the bar shows the SLA's time used against its target;
  - past the target it is full and red, and its text gives the percentage (e.g. 124%);
  - each step's time is listed against its own target.
- **Refreshing (S8):**
  - `useSla` follows Process Tracking's rules and imports its constants;
  - the page's `reload` after an action refreshes this tab too.
- **Footer (C4):** `FOOTER_PDF_BUTTONS.sla`, Download SLA Report (PDF). It prints the tab (`TODO(pdf)`).
- **Coming-soon panel (C5):** replaced. The other tabs that are still coming soon keep it.
- **Texts:** `i18n/sla.en.ts`, spread into `medicalRequests.detail.sla` beside the SLA status names, which are unchanged.
- **Checked:**
  - rendered with the mocks in three states, then screenshotted:
    - open, with Section B;
    - closed Breached, without Section B, with a failed section and an unknown insight;
    - not started, with thin and failed Section B;
  - also rendered: the tab-level error;
  - `tsc -b`, lint and build are clean.

## 11. Module 6: verification (2026-12-19)

### 11.1 Results

- **Backend:**
  - build: one known warning (ASP0000 in `Program.cs`);
  - tests: 1,344 unit, 427 integration and 166 database tests, all passing.
- **Frontend:** `tsc -b`, lint and build are clean.
- **Dev database:** the API was restarted on the new code, and the start-up backfill wrote **989 outcomes** (*"989 added, 0 without a known end"*). That is every ended request: none is left without an outcome.

  | Outcome | SLA result | Requests | Average SLA days |
  |---|---|---|---|
  | Completed | Met | 960 | 2.95 |
  | Completed | Breached | 26 | 5.00 |
  | Rejected | — | 2 | — |
  | Cancelled | — | 1 | — |

- **Step rows:** 24, for 4 requests. Only 4 completed requests have status history; the other 982 are older seed data, and the tab shows their steps as "Not recorded" (S2).
  - With fewer than 10 samples per step, no company median is used yet, so projections use the step targets (S3).
- **Finding: weekend stops count as Breached.** All 26 Breached requests stopped on a Saturday or Sunday after their due day, with exactly 5.0 working days used. `SlaCalculator` compares clock time with the end of the due day, so a stop after it counts as Breached even when no working time has passed. Every tab shows these as "Breached – 0.0 days over".
  - This is existing behaviour (decision 2), unchanged by this feature. See open question 6.

### 11.2 Browser steps (passed 2026-12-19)

Sign in on the Vite app (port 5174) with an account that can open requests.

1. **An open request** (Approved or Scheduled), opened from My Requests, then the SLA & Performance tab:
   - the address is `/medical-requests/{id}/sla`;
   - the main column shows SLA Summary, SLA Progress, Step Performance and SLA Insights;
   - the side column shows SLA Countdown and Request Performance;
   - **without** `medical-requests.view-sla-analytics`, there is no trend, YTD or related card.
2. **The numbers match the other tabs:**
   - SLA status, due date and time remaining equal the summary strip and the Overview's SLA & Turnaround card;
   - Step Performance's status column equals Process Tracking's;
   - its timeliness equals Key Milestones' On Time / Late.
3. **A completed request:**
   - the countdown reads "SLA Result", with the days taken and Met or Breached;
   - the summary's Result equals the Overview's;
   - Request Performance shows Projected delay "None".
4. **A Pending Approval request:**
   - "Starts at approval" in the countdown, the summary and SLA Progress;
   - Request Performance shows "—".
5. **A rejected or cancelled request:**
   - "No SLA applies";
   - SLA Progress says no SLA applies.
6. **Company figures:**
   - grant `medical-requests.view-sla-analytics` to a **test role** in the role editor (no grant to an existing role, C3). The permission is listed as "View company SLA performance";
   - sign in again: the trend, Performance Metrics (YTD) and Related Performance appear;
   - the trend has gaps for months under 5 completed requests;
   - hover or tab through the months for the tooltip;
   - nothing names another request or crew member.
7. **Refreshing:**
   - switch to another window and back after 30 s: one new `/sla` request, and no new `medical-request.viewed` audit entry within 30 minutes;
   - after an action (e.g. Confirm Schedule), the tab shows the new state.
8. **Printing:**
   - the footer shows Download SLA Report (PDF) and Print;
   - the print preview holds the tab without tooltips;
   - company figures are printed only for a viewer who has them.
9. **Narrow window (about 400 px):**
   - one column;
   - the step table becomes cards;
   - the chart stays readable.
10. **The other tabs are unchanged:** Overview, Request Details, Documents and Process Tracking look and read as before.

## 12. Days off after the due day (open question 6, 2026-12-21)

**The rule:** a request is late only from the start of the **next working day** after the due day.

- **A stop before then is Met.** This covers a stop on the weekend or holiday right after the due day, which adds no working time.
- **An open request in that gap is At Risk with 0.0 days left,** not Breached with "0.0 days overdue".
  - From the next working day it is Breached, and the time overdue counts from that day's start.
- **Why:** before this, a request whose results were recorded on the Saturday after a Friday due day read "Breached – 0.0 days over" on every tab. That covered 26 requests in the dev data.

**What changed:**
- **`SlaCalculator` only:**
  - one new instant, `lateFrom` = the start of `AddWorkingDays(dueDate, 1)`, used for both stops and open requests;
  - on a working day it equals the old due end, so nothing else moves: not the due date, elapsed, remaining on working days, At Risk thresholds or projections.
  - Every page shows the change at once: the summary strip, the Overview, Request Details, the lists and this tab.
- **Stored outcomes:**
  - migration `SlaWeekendStops` removes the outcome rows, and their step rows, that the rule can affect: Completed, Breached, with SLA days exactly equal to the target;
  - the start-up backfill then writes them again with the current calculation;
  - rewritten rows are marked `Backfilled`;
  - `Down` restores nothing, since the removed rows held the old result.
- **Tests:**
  - 5 new unit tests: Saturday and last-minute Sunday stops are Met; a stop from Monday 00:00 is Breached; an open request on the weekend is At Risk with nothing left; a holiday and a weekend behave the same;
  - 1 database test: the migration removes only matching rows, and the backfill writes them again with the strip's result.
- **Unchanged:** Process Tracking's step targets (Due Today and Overdue). They are per-step plan dates, not the SLA (section 1.2).
- **Dev database:** migrated to `SlaWeekendStops` with `--migrate` on 2026-12-21, with the user's approval. On restart, the backfill wrote the 26 removed outcomes again ("26 added, 0 without a known end"). They are now Met, giving 986 Met, 0 Breached, 2 Rejected and 1 Cancelled. The 24 step rows are unchanged.
