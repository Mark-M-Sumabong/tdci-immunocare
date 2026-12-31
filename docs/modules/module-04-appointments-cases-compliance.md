# Module 4 — Appointments, Active Cases and Compliance

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend only, using sample data |
| **Depends on** | [Module 1](module-01-app-shell.md), [Module 2](module-02-kpi-cards.md), [Module 3](module-03-readiness-pipeline-insights.md) |
| **Next module** | [Module 5: readiness trend, TAT, top request types](module-05-trend-tat-request-types.md) |

## 1. Purpose

Module 4 fills the third row of the dashboard. These widgets show what needs doing day to day:

| Widget | Answers the question | Width (of 12 columns) |
|---|---|---|
| Upcoming Appointments | Who is going to which clinic, and when? | 4 |
| Active Medical Cases (For Action) | Which crew cases are the most urgent? | 5 |
| PEME & Certificate Compliance | How compliant is the crew in each area? | 3 |

## 2. Upcoming Appointments

The day's clinic appointments, earliest first. **Since 31 December 2026** they are the medical requests' own bookings: every request with today's appointment whose schedule the clinic has confirmed, also after the crew member arrived. A proposed slot that isn't confirmed yet doesn't count. The type is the request's type. The demo `Appointments` table is no longer read. Each row shows:

| Part | Example |
|---|---|
| Time | 08:00 AM |
| Number of crew | 12 Crew |
| Appointment type | PEME (Pre-Employment) |
| Clinic | 📍 HealthFirst Clinic – Pasay |

Sample rows:

| Time | Crew | Type | Clinic |
|---|---|---|---|
| 08:00 AM | 12 | PEME (Pre-Employment) | HealthFirst Clinic – Pasay |
| 10:30 AM | 8 | Medical Fit-to-Work | PrimeCare Medical Center |
| 01:30 PM | 15 | Laboratory / Diagnostics | MetroHealth Clinic |

- **Date in the header:** shows the schedule's date. "Today, " is added only when that date really is today on your computer. The sample date is Jun 25, 2026 (the end of the dashboard's date range), so it currently shows just "Jun 25, 2026".
- **Times** are stored in 24-hour form ("13:30") and shown as "01:30 PM".
- **Long text** wraps instead of being cut off.
- **"View Full Schedule ›"** and the row arrows were removed on 2026-12-31: there is no schedule page to open yet.
- With no appointments, the card says "No appointments scheduled."

Data type `AppointmentDay` (`features/dashboard/appointmentSchedule.ts`):

| Field | Meaning |
|---|---|
| `date` | Day of the schedule, `YYYY-MM-DD` |
| `appointments[]` | Each one has `id`, `time` (`HH:mm`, 24-hour), `crewCount`, `type`, `clinic` |

## 3. Active Medical Cases (For Action)

A table of the most urgent cases, with a red badge showing how many cases need action in total.

| Crew Name | Case / Requirement | Status | Due Date |
|---|---|---|---|
| Dela Cruz, Mark | PEME – Incomplete Tests | 🟡 Pending Results | Jun 28, 2026 |
| Santos, Miron | Expired Medical Certificate | 🔴 For Renewal | Jun 30, 2026 |
| Reyes, Alvin | Additional Diagnostics (CXR) | 🔵 In Process | Jul 2, 2026 |
| Villanueva, Carlo | Fit-to-Work Clearance | 🟣 For Review | Jul 5, 2026 |

- **Badge (65):** uses `forAction` from the dashboard summary, the same number as the red "For Action" KPI card. The table shows only the top few rows.
- **Avatars:** the mockup has photos. Here each crew member gets a circle with their initials (for example "MD" for Mark Dela Cruz) until crew photos exist.
- **Due dates:** the last two due dates were unreadable in the mockup image, so I used Jul 2 and Jul 5, 2026, keeping the list in due-date order. I also changed "Jun 31" to Jun 30, because June has no 31st.
- **Status colors:** Pending Results = amber, For Renewal = red, In Process = blue, For Review = purple.
- **On a narrow card** (under 400px, e.g. a phone), each row becomes a small stacked card: name and due date on top, then the requirement, then the status.
- **"View All ›"** doesn't do anything yet.
- With no cases, the card says "No cases need action."

Data type `ActiveCase` (`features/dashboard/casesForAction.ts`):

| Field | Meaning |
|---|---|
| `id` | Unique id |
| `crew` | `{ familyName, givenName }`, shown as "Family, Given" |
| `requirement` | What's missing or needs doing |
| `status` | `pending-results`, `for-renewal`, `in-process` or `for-review` |
| `dueDate` | `YYYY-MM-DD` |

## 4. PEME & Certificate Compliance

One progress bar per compliance area:

| Area | Sample | Bar color |
|---|---|---|
| PEME Completion | 96.2% | Green |
| Medical Certificate Validity | 98.1% | Blue |
| Vaccination / Immunization | 94.7% | Purple |
| Training Medical Fit | 97.4% | Gold |

- **One change from the mockup:** the mockup puts the label, bar and percentage on one line. This card is narrow, so the label and percentage go on top with the bar below. Long labels like "Medical Certificate Validity" then fit without being cut.
- **"View Details ›"** is at the bottom of the card instead of the header, so the title doesn't squeeze onto three lines. It doesn't do anything yet.
- Values below 0 or above 100 are clamped to that range when drawing the bar.

Data type `ComplianceRate` (`features/dashboard/complianceRates.ts`): `key` (`peme`, `certificate`, `vaccination` or `training`), `label` and `percent`.

## 5. Layout and screen sizes

| Screen width | Layout |
|---|---|
| Over 1200px | All three widgets in one row (4 + 5 + 3 columns) |
| 1200px or less | Appointments and Compliance side by side. Active Cases takes the full width. |
| 720px or less | One widget per row. The cases table switches to stacked cards. |

Checked with screenshots at 1440px (desktop) and 375px (phone). Nothing is cut off and nothing spills outside its card.

## 6. Files

Paths are relative to `frontend/src/`.

| File | Change | Role |
|---|---|---|
| `features/dashboard/UpcomingAppointments.tsx` / `.css` | New | Appointments card |
| `features/dashboard/appointmentSchedule.ts` | New | `AppointmentDay` type and sample schedule |
| `features/dashboard/ActiveCases.tsx` / `.css` | New | Cases table, status pills, phone layout |
| `features/dashboard/casesForAction.ts` | New | `ActiveCase` type and sample cases |
| `features/dashboard/ComplianceBars.tsx` / `.css` | New | Compliance bars |
| `features/dashboard/complianceRates.ts` | New | `ComplianceRate` type and sample rates |
| `utils/format.ts` | Changed | Added `formatDate` ("Jun 28, 2026"), `formatTime` ("01:30 PM") and `isToday`. Dates are read as local dates, so they never shift by a day because of time zones. |
| `components/Panel.css` | Changed | Added `.panel-footer` for centered links at the bottom of a card |
| `pages/DashboardPage.tsx` | Changed | Three placeholders replaced by the real widgets |

## 7. Accessibility

- The cases table is a real `<table>` with column headers, so screen readers announce "Crew Name", "Status" and so on. In the phone layout the headers are hidden visually but still read out.
- Times and dates use `<time>` elements with machine-readable values.
- The case badge is read as "65 cases in total".
- Statuses and percentages are written as text, never shown by color alone.

## 8. How to check it

Run the app as in [Module 1, section 8](module-01-app-shell.md#8-how-to-run-and-check-it), then:

- [ ] Appointments shows three rows (08:00 AM, 10:30 AM, 01:30 PM) with crew counts and clinics.
- [ ] Active Cases shows a red **65** badge and four rows with colored status pills, in due-date order.
- [ ] Compliance shows four bars: 96.2%, 98.1%, 94.7% and 97.4%.
- [ ] At phone width the cases table turns into stacked cards and nothing is cut off.

`npm.cmd run lint` and `npm.cmd run build` both passed.

## 9. Known limitations

| Limitation | Planned in |
|---|---|
| All rows and percentages are sample data. | Module 7 |
| "View Full Schedule", "View All", "View Details" and the row arrows don't navigate. | When those pages are built |
| Crew show initials, not photos. | When crew records with photos exist |
| Overdue cases aren't highlighted yet. | Module 7, once real due dates can be compared with today |
