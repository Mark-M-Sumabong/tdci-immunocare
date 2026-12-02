# Module 5 — Readiness Trend, Turnaround Time and Request Types

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend only, using sample data |
| **Depends on** | [Module 1](module-01-app-shell.md) to [Module 4](module-04-appointments-cases-compliance.md) |
| **Next module** | [Module 6: Quick Access bar](module-06-quick-access.md) |

## 1. Purpose

Module 5 fills the fourth row of the dashboard with three widgets that show performance over time:

| Widget | Answers the question | Width (of 12 columns) |
|---|---|---|
| Medical Readiness Trend | Is readiness improving month by month, and how far is it from the target? | 4 |
| Medical Process Turnaround Time (TAT) | How long does it take from request to clearance, and is it getting faster? | 3 |
| Top Medical Request Types | Which kinds of medical requests are most common? | 5 |

## 2. Medical Readiness Trend

A bar chart of readiness for each month, with the target drawn as a purple line.

| Month (2026) | Ready | Target |
|---|---|---|
| Jan | 72.4% | 95% |
| Feb | 74.0% | 95% |
| Mar | 75.9% | 95% |
| Apr | 76.8% | 95% |
| May | 77.8% | 95% |
| Jun | 78.7% | 95% |

- **Bars:** blue, with the value written above each one.
- **Target:** a purple line with a dot for each month. Because the target is stored per month, a target that changes mid-year is drawn correctly.
- **Legend** (top right): "Ready (%)" and "Target (95%)". The target shown is the latest month's.
- **Vertical axis:** goes up to 100%. It starts at the 10% step just below the smallest value, so 60% for the sample data, which keeps small changes visible. It never starts below 0%.
- **Last bar:** Jun 78.7% equals the readiness donut in Module 3, as it should.
- **Drawing:** the chart is plain SVG, with no chart library added, and it scales to the card's width.
- With no data, the card says "No readiness data for this period."

Data type `ReadinessTrendPoint` (`features/dashboard/trendPoints.ts`): `month` (`YYYY-MM`), `readyPercent`, `targetPercent`.

## 3. Medical Process Turnaround Time (TAT)

| Left side | Right side |
|---|---|
| **4.2 Days** | **▼ −18%** (green) |
| Average TAT (Request to Clearance) | vs. Previous Period (5.1 Days) |

- **The −18% is calculated, not typed in:** 4.2 ÷ 5.1 − 1 = −17.6%, rounded to −18%.
- **Fewer days is better,** so a drop shows **green ▼** and a rise shows **red ▲**. If the previous period is 0, the change shows "—".

Data type `TurnaroundSummary` (`features/dashboard/tatSummary.ts`): `averageDays`, `previousAverageDays`.

## 4. Top Medical Request Types

Horizontal bars showing each type's share of all requests:

| Type | Sample count | Share |
|---|---|---|
| PEME (Pre-Employment) | 423 | 42.3% |
| Fit-to-Work Clearance | 235 | 23.5% |
| Periodic Medical | 158 | 15.8% |
| Special Exam / Diagnostics | 112 | 11.2% |
| Others | 72 | 7.2% |

- **Counts, not percentages, are stored.** The shares are worked out in the browser, so they always add up to 100%. The sample counts were chosen to give the mockup's percentages.
- **Hover a row** to see the raw count, for example "423 of 1,000 requests".
- **Bar colors** go from strong blue for the most common type to grey for "Others".
- **On a narrow card** (under 340px), the label and percentage go on top and the bar below.

Data type `RequestTypeCount` (`features/dashboard/requestTypeCounts.ts`): `key`, `label`, `count`. List them most frequent first, with "Others" last.

## 5. Layout and screen sizes

| Screen width | Layout |
|---|---|
| Over 1200px | Trend, TAT and Types in one row (4 + 3 + 5 columns) |
| 1200px or less | Two per row |
| 720px or less | One per row |

Checked with screenshots at 1440px (desktop) and 375px (phone).

## 6. Files

Paths are relative to `frontend/src/`.

| File | Change | Role |
|---|---|---|
| `features/dashboard/ReadinessTrend.tsx` / `.css` | New | Trend chart (SVG), legend, hidden data table for screen readers |
| `features/dashboard/trendPoints.ts` | New | `ReadinessTrendPoint` type and sample months |
| `features/dashboard/TurnaroundTime.tsx` / `.css` | New | TAT card |
| `features/dashboard/tatSummary.ts` | New | `TurnaroundSummary` type and sample figures |
| `features/dashboard/RequestTypes.tsx` / `.css` | New | Request-type bars |
| `features/dashboard/requestTypeCounts.ts` | New | `RequestTypeCount` type and sample counts |
| `utils/format.ts` | Changed | Added `formatMonth` ("2026-03" → "Mar") |
| `pages/DashboardPage.tsx` | Changed | Three placeholders replaced by the real widgets |

## 7. Accessibility

- **Trend chart:** the drawing is hidden from screen readers. The same numbers are in a hidden table, "Medical readiness by month", that screen readers read out row by row.
- **Turnaround change:** read as words, for example "Down −18%".
- **Request types:** each percentage is written as text, not shown only by bar length.

## 8. How to check it

Run the app as in [Module 1, section 8](module-01-app-shell.md#8-how-to-run-and-check-it), then:

- [ ] The trend shows six blue bars rising from 72.4% (Jan) to 78.7% (Jun), with a purple target line at 95%.
- [ ] The TAT card shows **4.2 Days** and a green **▼ −18%**, compared with 5.1 days.
- [ ] Request types show five bars: 42.3%, 23.5%, 15.8%, 11.2% and 7.2%.
- [ ] At phone width each widget takes the full width and nothing is cut off.

`npm.cmd run lint` and `npm.cmd run build` both passed.

## 9. Known limitations

| Limitation | Planned in |
|---|---|
| All values are sample data and don't follow the date range. | Module 7 |
| Hovering a bar in the trend chart shows no tooltip. The values are already written above the bars. | Can be added on request |
| The TAT has no breakdown by stage, e.g. waiting for the clinic vs. waiting for review. | Can be added on request |
