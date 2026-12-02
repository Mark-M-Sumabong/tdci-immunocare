# Module 2 — KPI Summary Cards

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend only, using sample data |
| **Depends on** | [Module 1: App shell](module-01-app-shell.md) |
| **Next module** | [Module 3: readiness, pipeline, insights](module-03-readiness-pipeline-insights.md) |

## 1. Purpose

Module 2 adds the row of colored summary cards across the top of the dashboard. They give the headline numbers for the selected period at a glance. They replace the "Summary KPIs" placeholder from Module 1.

## 2. The cards

There are **7 cards**, matching the mockup. Earlier plans said 8; a closer look at the mockup shows 7.

| # | Card | Sample value | Line under the label | Icon | Color |
|---|---|---|---|---|---|
| 1 | Total Crew | 1,248 | ▲ +3.2% vs. prior period (green) | Users | Navy |
| 2 | Medically Ready | 982 | (78.7%) of total crew (green) | Clipboard with plus | Teal |
| 3 | In Process | 201 | (16.1%) of total crew | Refresh arrows | Blue |
| 4 | For Action | 65 | (5.2%) of total crew (light red) | Warning triangle | Red |
| 5 | Appointments Today | 37 | — | Calendar | Purple |
| 6 | Ready for Deployment | 92 | — | Plane | Sky blue |
| 7 | Medical Compliance | 98.6% | ▲ +1.4 pp (percentage points, green) | Shield with check | Green |

### 2.1 How the numbers are calculated

- **Percentages on cards 2–4** are worked out in the browser: the card's count ÷ Total Crew × 100, rounded to one decimal. For example, 982 ÷ 1,248 = 78.7%. If Total Crew is 0, the card shows "(—)" instead of dividing by zero.
- **Trend lines** (cards 1 and 7) show ▲ in green when the change is positive, ▼ in light red when negative, and ■ when there is no change.
- Medically Ready + In Process + For Action add up to Total Crew in the sample data (982 + 201 + 65 = 1,248).
- Numbers use thousands separators (1,248).

## 3. Data

The cards read one object, `DashboardSummary`, defined in `features/dashboard/dashboardSummary.ts`:

| Field | Meaning | Sample |
|---|---|---|
| `totalCrew` | All crew in the selected period | 1248 |
| `totalCrewChangePercent` | Change in total crew vs. the previous period, in % | 3.2 |
| `medicallyReady` | Crew cleared as medically fit | 982 |
| `inProcess` | Crew with a medical process still running | 201 |
| `forAction` | Crew whose medical case needs action | 65 |
| `appointmentsToday` | Medical appointments scheduled today | 37 |
| `readyForDeployment` | Medically ready crew who can be deployed now | 92 |
| `medicalCompliancePercent` | Share of crew with valid PEME and certificates, in % | 98.6 |
| `medicalComplianceChangePoints` | Change in compliance vs. the previous period, in percentage points | 1.4 |

The API only needs to send raw counts. Percentages and formatting are done by the frontend.

For now the dashboard passes `sampleDashboardSummary` (the mockup's figures). In Module 7 this will be replaced with data from an API endpoint that returns the same shape.

## 4. Layout and screen sizes

| Screen width | Layout |
|---|---|
| Wide desktop | All 7 cards in one row |
| Narrower | Cards wrap onto more rows automatically. Each card stays at least 150px wide. |
| 480px or less (phone) | 2 cards per row, with a smaller icon and number |

Checked with screenshots at 1440px (one row of 7) and 375px (2 per row, nothing cut off).

## 5. Files

Paths are relative to `frontend/src/`.

| File | Change | Role |
|---|---|---|
| `features/dashboard/dashboardSummary.ts` | New | `DashboardSummary` type and `sampleDashboardSummary` data |
| `features/dashboard/KpiCards.tsx` | New | Turns the summary into the 7 cards and renders them |
| `features/dashboard/KpiCards.css` | New | Card grid, card style, the 7 color themes, phone layout |
| `pages/DashboardPage.tsx` | Changed | The Summary KPIs placeholder is replaced by `<KpiCards summary={sampleDashboardSummary} className="area-kpis" />` |
| `pages/DashboardPage.css` | Changed | Removed the placeholder height rule for `.area-kpis` |

### 5.1 Changing a card

All card definitions are in the `buildKpis()` function in `KpiCards.tsx`. Each card has:

| Property | Meaning |
|---|---|
| `key` | Unique id |
| `label` | Text under the number |
| `value` | Formatted main number |
| `icon` | A `lucide-react` icon |
| `tone` | Color theme: `navy`, `teal`, `blue`, `red`, `purple`, `sky` or `green` |
| `note` (optional) | Small line, with tone `positive`, `negative` or `neutral` |
| `trend` (optional) | Change value, unit (`percent` or `points`) and optional comparison text |

To change a card's colors, edit its `.kpi--<tone>` rule in `KpiCards.css`. Each theme is a two-color gradient (`--kpi-from`, `--kpi-to`), dark enough for white text.

## 6. Accessibility

- The row is a `<section aria-label="Summary KPIs">` containing a list, so screen readers announce "list, 7 items".
- Icons are decorative (`aria-hidden`).
- Trend arrows are hidden from screen readers and replaced by spoken words, e.g. "Up +3.2% vs. prior period".

## 7. How to check it

Run the app as described in [Module 1, section 8](module-01-app-shell.md#8-how-to-run-and-check-it), then:

- [ ] Seven cards appear above the other widgets, in the order and colors listed in section 2.
- [ ] The values match the mockup: 1,248 · 982 (78.7%) · 201 (16.1%) · 65 (5.2%) · 37 · 92 · 98.6%.
- [ ] Narrowing the browser wraps the cards onto more rows without overlapping text.
- [ ] At phone width the cards show 2 per row.

Automated checks (`npm.cmd run lint` and `npm.cmd run build`) passed.

## 8. Known limitations

| Limitation | Planned in |
|---|---|
| Values are sample data and don't change with the date range. | Module 7 |
| Cards can't be clicked yet (for example, to open the list of "For Action" crew). | When the matching pages are built |
| No loading or error state, because no data is fetched yet. | Module 7 |
