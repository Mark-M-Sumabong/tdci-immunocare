# Module 3 — Readiness, Pipeline and AI Insights

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend only, using sample data |
| **Depends on** | [Module 1: App shell](module-01-app-shell.md), [Module 2: KPI cards](module-02-kpi-cards.md) |
| **Next module** | [Module 4: appointments, active cases, compliance](module-04-appointments-cases-compliance.md) |

## 1. Purpose

Module 3 fills the second row of the dashboard with three widgets:

| Widget | Answers the question | Width (of 12 columns) |
|---|---|---|
| Crew Medical Readiness | How much of the crew is medically ready, and how far are we from the target? | 4 |
| Medical Request Pipeline | How many medical requests are at each step of the process? | 5 |
| ImmunoCare AI Insights | What should HR pay attention to right now? | 3 |

## 2. Crew Medical Readiness

A donut chart with a legend beside it.

| Part | Content (sample data) |
|---|---|
| Donut center | **78.7%** Ready (982 / 1,248) |
| Donut segments | Ready (blue), In Process (purple), For Action (amber), starting at 12 o'clock |
| Legend | Ready 982 (78.7%) · In Process 201 (16.1%) · For Action 65 (5.2%) |
| Target box | Target Readiness ≥ 95% |

- It uses the **same numbers as the KPI cards**, from `DashboardSummary`, so the two can never disagree.
- Percentages = count ÷ Total Crew. If Total Crew is 0, the center shows "—" and the ring stays empty.
- Small gaps separate the segments. A segment with a count of 0 isn't drawn.
- **One change from the mockup:** in the mockup the legend icons are green, blue and amber, but the donut is blue, purple and amber. Here each legend icon uses the **same color as its segment**, so it's clear which is which.
- The target (95%) is a new field, `readinessTargetPercent`, in `DashboardSummary`. It will later come from Settings.

## 3. Medical Request Pipeline

Five arrow-shaped stages, left to right:

| Stage | Who / what | Sample count | Color |
|---|---|---|---|
| Request | HR / Crewing | 316 | Light blue |
| Scheduled | Clinic | 298 | Blue |
| In Progress | Tests / Results | 201 | Light purple |
| For Review | HR / Medical | 112 | Purple |
| Completed | & Cleared | 982 | Green |

- **View Details ›** in the corner doesn't do anything yet. It will open the request list once that page is built.
- When the card is narrower than 380px (for example on a phone), the arrows turn into stacked rows, so the text stays readable. This depends on the **card's** width, not the screen's (a CSS container query).

Data type `RequestPipeline` (in `features/dashboard/pipelineCounts.ts`):

| Field | Meaning | Sample |
|---|---|---|
| `requested` | Raised by HR / crewing, not yet scheduled | 316 |
| `scheduled` | Booked with a clinic | 298 |
| `inProgress` | Tests done or results pending | 201 |
| `forReview` | Waiting for HR / medical review | 112 |
| `completed` | Reviewed and closed (crew cleared) | 982 |

## 4. ImmunoCare AI Insights

A card with a purple header and an **AI** badge, listing short findings:

| Icon | Kind | Sample text |
|---|---|---|
| ✓ green | `positive` | Readiness at 78.7% (+3.8 pp) |
| ⚠ amber | `warning` | 48 crew require immediate action — *(expired or incomplete requirements)* |
| ↗ purple | `trend` | PEME completion trending up (+12% WoW) |
| 💡 amber | `suggestion` | Optimize clinic schedule to reduce turnaround time by 18% |
| 🛡 purple | `info` | No critical compliance risk detected |

**Important:** these sentences are **sample text from the mockup**. Nothing is being analyzed yet. In Module 7 the server will produce them from the real figures, using rules such as "if more than X crew are For Action, add a warning". The card only displays whatever list it's given. If the list is empty, it shows "No insights for this period."

Each insight (type `DashboardInsight` in `features/dashboard/dashboardInsights.ts`) has:

| Field | Meaning |
|---|---|
| `id` | Unique id |
| `kind` | `positive`, `warning`, `trend`, `suggestion` or `info`. Decides the icon and color. |
| `text` | Main sentence |
| `detail` (optional) | Smaller second line |

## 5. Layout and screen sizes

| Screen width | Layout |
|---|---|
| Over 1200px | All three widgets in one row (4 + 5 + 3 columns), as in the mockup |
| 1200px or less | Readiness and Insights side by side. Pipeline takes the full width. |
| 720px or less | One widget per row |

- In the wide layout, the Insights card is the tallest, so the Readiness and Pipeline content is **centered vertically** in its card instead of leaving a gap at the bottom.
- Checked with screenshots at 1440px (desktop) and 375px (phone).

## 6. Files

Paths are relative to `frontend/src/`.

| File | Change | Role |
|---|---|---|
| `features/dashboard/ReadinessDonut.tsx` / `.css` | New | Readiness donut, legend and target |
| `features/dashboard/RequestPipeline.tsx` / `.css` | New | Pipeline arrows |
| `features/dashboard/pipelineCounts.ts` | New | `RequestPipeline` type and sample counts |
| `features/dashboard/AiInsights.tsx` / `.css` | New | AI Insights card |
| `features/dashboard/dashboardInsights.ts` | New | `DashboardInsight` type and sample insights |
| `utils/format.ts` | New | Shared number formatting: `formatCount`, `formatOneDecimal`, `percentOf`, `formatShare` |
| `features/dashboard/dashboardSummary.ts` | Changed | Added `readinessTargetPercent` (sample: 95) |
| `features/dashboard/KpiCards.tsx` | Changed | Now uses `utils/format.ts`. Cards look the same. |
| `components/Panel.css` | Changed | Added `.panel-link` (header links like "View Details ›") and `.panel--center-body` (vertical centering) |
| `pages/DashboardPage.tsx` | Changed | Three placeholders replaced by the real widgets |

## 7. Accessibility

- The donut has `role="img"` with a full spoken description, for example "78.7% of crew medically ready. Ready: 982, In Process: 201, For Action: 65."
- The pipeline is an **ordered list**, so screen readers announce the steps in order.
- Insights are a list. Their icons are decorative, and the meaning is in the text.
- Every number is also shown as text, never by color alone.

## 8. How to check it

Run the app as in [Module 1, section 8](module-01-app-shell.md#8-how-to-run-and-check-it), then:

- [ ] The donut shows 78.7% in the middle, a large blue segment, and smaller purple and amber segments.
- [ ] The legend reads 982 / 201 / 65 with 78.7% / 16.1% / 5.2%, and the target reads ≥ 95%.
- [ ] The pipeline shows five arrows reading 316 → 298 → 201 → 112 → 982.
- [ ] The AI Insights card has a purple header and five lines.
- [ ] At phone width the pipeline becomes stacked rows and nothing is cut off.

`npm.cmd run lint` and `npm.cmd run build` both passed.

## 9. Known limitations

| Limitation | Planned in |
|---|---|
| All values and insight sentences are sample data. | Module 7 |
| "View Details ›" doesn't navigate yet. | When the request list page is built |
| The readiness target is fixed at 95%. | Settings page (later) |
| Clicking a donut segment or pipeline stage doesn't filter anything. | Not planned yet. Can be added on request. |
