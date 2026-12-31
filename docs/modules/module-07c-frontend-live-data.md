# Module 7c — Dashboard on Live Data

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend: the dashboard loads its figures from `GET /api/dashboard` |
| **Depends on** | [Module 7b: Dashboard API](module-07b-dashboard-api.md) |
| **Next module** | To be decided after the talk with the dev leads about the real data source |

## 1. Purpose

Modules 1–6 showed sample numbers stored in the frontend. From 7c on, **every widget shows figures calculated from the database**, which for now holds the [dummy data](module-07a-database-demo-data.md). The sample numbers are gone, so the screen can never show made-up figures by mistake.

> The docs for Modules 1–6 still describe their sample values. Those values show how each widget looks; the live values now come from the API.

## 2. What you see

| Situation | Screen |
|---|---|
| **Loading** (first visit) | A spinner card, "Loading dashboard…". Quick Access already works. |
| **Loaded** | All widgets with live figures. The header shows **"Updated 09:17 AM"** and the real period, e.g. **"Jan 1, 2026 – Dec 4, 2026"**. |
| **Refresh button** (↻ in the header) | Loads the figures again. The icon spins and the current figures stay on screen meanwhile. |
| **First load fails** | A card: "The dashboard could not be loaded.", the reason, and a **Try again** button. |
| **A refresh fails** | The figures stay on screen with a red bar: "Could not refresh. Showing figures from 09:17 AM." and a **Try again** button. |

**Error messages are written for people:**
- API not running → "The API is unavailable. Make sure it is running."
- No answer in 15 seconds → "The API did not respond within 15 seconds."

**When there is nothing to compare with yet**, for example a new database with no monthly history:
- **KPI cards:** the trend line is left out instead of showing a false "0%".
- **Turnaround card:** shows "—".

## 3. Changes to the widgets

| Widget | Change |
|---|---|
| KPI cards | "vs. prior period" → **"vs. last month"** (what the figure really compares). No trend line without history. |
| Turnaround time | "vs. Previous Period" → **"vs. Prior 30 Days"**. Shows "—" when a window has no completed requests. Hover over the main value to see "Requests completed in the last 30 days". |
| Active Medical Cases | The red badge is now the number of **open cases** from the API. |
| Upcoming Appointments | Shows **today's** real slots (4 with the dummy data, including the 3:00 PM vaccination). |
| Readiness trend | The last six months up to today (Jul–Dec). |
| Page header | Real period and "Updated" time. Refresh works. Since 2026-12-31 the period is plain text and the filter button is gone, because neither did anything. |

## 4. Files

Paths are relative to `frontend/src/`.

| File | Change | Role |
|---|---|---|
| `api/dashboard.ts` | New | `getDashboard()`: calls the API with a 15-second timeout and checks the response shape |
| `api/apiError.ts` | New | Turns a failed call into a readable sentence (shared with the API status check) |
| `api/health.ts`, `hooks/useApiHealth.ts` | Changed | Use the shared error helper |
| `features/dashboard/useDashboard.ts` | New | Loading, loaded, refreshing and error states; `refresh()` |
| `pages/DashboardPage.tsx` / `.css` | Changed | Uses the API; loading and error cards; refresh bar; header period and "Updated" time |
| `features/dashboard/*.ts` (9 data files) | Changed | Sample values removed, types kept. Change fields and turnaround can be `null`; new `CasesForAction` type. |
| `features/dashboard/KpiCards.tsx` | Changed | No trend line when there is no history; "vs. last month" |
| `features/dashboard/TurnaroundTime.tsx` | Changed | Handles missing figures; "vs. Prior 30 Days" |
| `utils/format.ts` | Changed | Added `formatTimestampTime` ("Updated 09:17 AM") |

## 5. How to check it

Start both the API and the frontend (see [Module 1, section 8](module-01-app-shell.md#8-how-to-run-and-check-it)), open http://localhost:5174, then:

- [ ] The header shows "Updated …" and "Jan 1, 2026 – *today*".
- [ ] The KPI cards show 1,248 crew, 37 appointments today and 96.6% compliance.
- [ ] Upcoming Appointments says "Today" and lists 4 slots.
- [ ] Click ↻: the icon spins briefly and the "Updated" time changes.
- [ ] Stop the API and reload the page: the error card appears. Start the API again and click **Try again**: the figures come back.
- [ ] At phone width everything stacks and nothing is cut off.

**Checked on 2026-12-04:**
- `npm.cmd run lint` and `npm.cmd run build` pass.
- Screenshots taken at 1440px (loaded and API stopped) and at 375px.
- The dummy data was re-seeded first, so "today" matches the current date.

## 6. Keeping the dummy data current

The dummy data is built around the day it was seeded. On later days "today" has different appointments, and due dates drift into the past. To refresh it, follow [Module 7a, section 4](module-07a-database-demo-data.md#4-how-to-create-and-fill-the-database): empty the tables, then run the seed command again.

## 7. Known limitations

| Limitation | Planned in |
|---|---|
| The figures don't update by themselves; click ↻ or reload. | Auto-refresh can be added on request |
| The dashboard has no date picker or filters. | When they are requested |
| "View All", "View Details" and "View Full Schedule" lead nowhere yet. | The modules for those pages |
| No login. | Authentication module (before real data) |
| No automated frontend tests. The states are checked by hand and with screenshots. | When a frontend test setup is added |
