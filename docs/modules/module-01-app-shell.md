# Module 1 — App Shell

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend only |
| **Depends on** | Project scaffold, including the `GET /api/health` endpoint |
| **Next module** | [Module 2: KPI summary cards](module-02-kpi-cards.md) |

## 1. Purpose

Module 1 builds the frame that every ImmunoCare screen sits inside: the top bar, the sidebar menu, the main content area, and the dashboard page layout. The dashboard widgets themselves are built in Modules 2–6. For now, each widget's place on the page is marked by a placeholder card.

## 2. What the user sees

```
┌──────────────────────────────────────────────────────────────────────────────┐
│ SYNAPSE │ ImmunoCare®  [Search…]  ● API online  🔔12  💬  (AU) Admin User ▾  │  Top bar
├────────────────┬─────────────────────────────────────────────────────────────┤
│ Dashboard      │ ImmunoCare Dashboard          [📅 Jan 1 – Jun 25, 2026][⟳][⚙]│
│ Medical Req. ▾ │ ┌───────────────────────── Summary KPIs ────────────────────┐│
│   Create       │ └───────────────────────────────────────────────────────────┘│
│   My Requests  │ ┌ Readiness ┐┌──── Request Pipeline ────┐┌ AI Insights ┐    │
│   Team         │ ┌ Appointm. ┐┌──── Active Cases ────────┐┌ Compliance ┐     │
│   Approvals    │ ┌ Trend ────┐┌ TAT ────┐┌──── Top Request Types ───┐        │
│ Crew Records   │ ┌───────────────────────── Quick Access ────────────────────┐│
│ …              │ └───────────────────────────────────────────────────────────┘│
│ [Quick Access] │                                                              │
└────────────────┴─────────────────────────────────────────────────────────────┘
   Sidebar                         Main content
```

### 2.1 Top bar

| Element | Behavior |
|---|---|
| Menu button (☰ / ✕) | Shown only on screens narrower than 960px. Opens and closes the sidebar. |
| SYNAPSE mark | Platform logo, drawn as inline SVG. |
| ImmunoCare® name and tagline | "Medical Management & Workforce Readiness Intelligence". The tagline is hidden below 1280px. |
| Search box | Removed 2026-12-31: it did nothing. Each list has its own search. |
| API status pill | Calls `GET /api/health` when the page loads. It shows **Checking API…** (orange), **API online** (green) or **API offline** (red). Click it to check again. When the API is offline, hover over the pill to see the reason. |
| Notifications bell | The user's unread notices and a panel with them (since 2026-12-24, [Module F1](../architecture/medical-request-actions.md)). Hidden without `medical-requests.view`. |
| Messages button | Removed 2026-12-24: it did nothing, and the bell already leads to messages. |
| User button | Shows the hard-coded user "Admin User / HR / System Admin" with the initials "AU". Visual only. |

### 2.2 Sidebar

| Menu item | Key | Sub-items |
|---|---|---|
| Dashboard | `dashboard` | — |
| Medical Requests | `medical-requests` | Create Request, My Requests, Team Requests, Approvals |
| Crew Medical Records | `crew-records` | — |
| Clinic Management | `clinics` | Hidden since 2026-12-31, until it is built |
| PEME & Certificates | `peme` | — |
| Workforce Readiness | `workforce` | — |
| Reports & Analytics | `reports` | Hidden since 2026-12-31, until it is built |
| Settings & Administration | `settings` | — |

- **Medical Requests** expands and collapses its sub-items. It starts expanded.
- When a sub-item is selected, its parent shows in bold.
- **Dashboard** opens the dashboard page. Every other item opens a "Coming soon" page with that item's title.
- The **Quick Access** button at the bottom was visual only in Module 1. *Since Module 6 it opens the dashboard and scrolls to the Quick Access bar.*

### 2.3 Dashboard page

- **Header:** the title "ImmunoCare Dashboard", the subtitle, a date-range button ("Jan 1, 2026 – Jun 25, 2026"), and refresh and filter buttons. Since 2026-12-31 the period is plain text and the filter button is gone, because neither did anything; refresh works (Module 7c).
- **Grid:** 12 columns, with one placeholder card per future widget:

| Row | Widget | Width (of 12) | Built in |
|---|---|---|---|
| 1 | Summary KPIs | 12 | Module 2 |
| 2 | Crew Medical Readiness | 4 | Module 3 |
| 2 | Medical Request Pipeline | 5 | Module 3 |
| 2 | ImmunoCare AI Insights | 3 | Module 3 |
| 3 | Upcoming Appointments | 4 | Module 4 |
| 3 | Active Medical Cases (For Action) | 5 | Module 4 |
| 3 | PEME & Certificate Compliance | 3 | Module 4 |
| 4 | Medical Readiness Trend | 4 | Module 5 |
| 4 | Medical Process Turnaround Time (TAT) | 3 | Module 5 |
| 4 | Top Medical Request Types | 5 | Module 5 |
| 5 | Quick Access | 12 | Module 6 |

## 3. Responsive behavior

| Screen width | Changes |
|---|---|
| Over 1280px | Full layout, as in the mockup. |
| 1280px or less | Tagline and API status text hidden (the dot stays). Search box narrowed to 220px. |
| 1200px or less | Dashboard widgets take half the width each. Pipeline and Active Cases take the full width. |
| 960px or less | Sidebar becomes a slide-in panel opened from the ☰ button, with a dark backdrop. Clicking the backdrop or choosing a menu item closes it. SYNAPSE mark, search box and user name hidden. |
| 720px or less | Every dashboard widget takes the full width. |
| 480px or less | Product name shrunk to 17px. |

Module 1 was checked in the browser at 1440px (desktop) and 375px (phone).

## 4. Files

All paths are relative to `frontend/src/`.

| File | Role |
|---|---|
| `App.tsx` | Root component. Holds the selected menu key and chooses `DashboardPage` or `ComingSoonPage`. |
| `layouts/AppShell.tsx` / `AppShell.css` | Page frame: top bar, sidebar, backdrop and main area. Owns the sidebar open/closed state and runs the API health check. The CSS also styles the top bar and sidebar. |
| `layouts/TopBar.tsx` | Top bar markup. |
| `layouts/Sidebar.tsx` | Sidebar menu, expand/collapse, active highlighting, Quick Access button. |
| `layouts/navigation.ts` | The menu structure (`navigation`) and `findNavLabel(key)`. **Edit this file to add or rename menu items.** |
| `components/Panel.tsx` / `Panel.css` | Shared white card (title, optional icon, optional action, body). Every dashboard widget renders inside one. |
| `pages/DashboardPage.tsx` / `DashboardPage.css` | Page header, the 12-column grid and the placeholder `Slot` cards. |
| `pages/ComingSoonPage.tsx` | Placeholder page for menu items that aren't built yet. |
| `hooks/useApiHealth.ts` | Returns `{ health, recheck }`. `health.kind` is `checking`, `healthy` or `unavailable`. |
| `api/health.ts` | `getApiHealth(signal)`: calls `/api/health` with a 10-second timeout. |
| `index.css` | Global reset and design tokens (colors, radius, shadow, font). |

### 4.1 Component tree

```
App
└── AppShell
    ├── TopBar             (uses useApiHealth via AppShell)
    ├── Sidebar            (reads navigation.ts)
    ├── sidebar backdrop   (only while the sidebar is open on small screens)
    └── main
        ├── DashboardPage  → Panel / Slot × 11
        └── ComingSoonPage (every other menu key)
```

## 5. Design tokens

Defined in `index.css` and used throughout. Use these variables instead of hard-coding colors.

| Token | Value | Used for |
|---|---|---|
| `--navy-950` / `--navy-900` / `--navy-800` / `--navy-700` | `#050f27` / `#071a3d` / `#0b2557` / `#123272` | Top bar, sidebar, headings |
| `--blue-600` / `--blue-500` / `--blue-100` | `#1d4ed8` / `#2f6fed` / `#e3ecff` | Active menu item, focus, highlights |
| `--teal-500` | `#14b8a6` | ImmunoCare icon, focus outline in the sidebar |
| `--green-600` / `--orange-500` / `--red-600` / `--purple-600` | `#16a34a` / `#f59e0b` / `#dc2626` / `#7c3aed` | Status colors for later modules |
| `--bg` / `--surface` / `--border` | `#eef2f8` / `#ffffff` / `#dbe3ef` | Page background, cards, borders |
| `--text` / `--muted` | `#13213c` / `#64748b` | Body text, secondary text |
| `--on-dark` / `--on-dark-muted` | `#e6edff` / `#9fb2d9` | Text on the navy top bar and sidebar |
| `--radius` | `10px` | Card corners |
| `--shadow` | two soft layers | Card shadow |

Font: Segoe UI (falling back to system-ui and Roboto), 14px base.

## 6. Accessibility

- The sidebar is a `<nav aria-label="Main navigation">`. The selected item has `aria-current="page"`.
- Expandable menu items and the ☰ button report `aria-expanded`.
- Icon-only buttons have `aria-label`s, for example "Notifications, 12 unread" and "Refresh dashboard".
- Decorative icons have `aria-hidden="true"`.
- The search box has a visually hidden "Search" label.
- Sidebar buttons show a teal focus outline when reached with the keyboard.

## 7. Backend used by this module

Only the health check, which comes from the project scaffold:

| Method | Path | Response |
|---|---|---|
| GET | `/api/health` | `{ "status": "Healthy" }` |

In development, Vite forwards `/api/*` from `http://localhost:5174` to `https://localhost:7396` (see `frontend/vite.config.ts`).

## 8. How to run and check it

1. Start the API. Either open `ImmunoCare.slnx` in Visual Studio and run `ImmunoCare.Api` with the **https** profile, or run this from the repository root:
   ```powershell
   dotnet run --project backend/src/ImmunoCare.Api --launch-profile https
   ```
2. Start the frontend:
   ```powershell
   cd frontend; npm.cmd run dev
   ```
3. Open http://localhost:5174.

**Review checklist**

- [ ] The API pill turns green. If you stop the API and click the pill, it turns red.
- [ ] Clicking each sidebar item highlights it and shows a "Coming soon" page. Dashboard returns to the grid.
- [ ] Medical Requests expands and collapses. Choosing a sub-item makes the parent bold.
- [ ] The dashboard shows 11 placeholder cards in the layout from section 2.3.
- [ ] At phone width (browser DevTools → 375px), the ☰ button opens the sidebar and the backdrop closes it. Nothing overlaps in the top bar.

Automated checks run on every change:

```powershell
cd frontend; npm.cmd run lint; npm.cmd run build
```

Both passed when Module 1 was finished.

## 9. Known limitations (by design for this module)

| Limitation | Planned in |
|---|---|
| No URLs per page. The selected page is held in React state, so a browser refresh returns to the Dashboard and the Back button doesn't move between pages. | Router added when the first non-dashboard page is built |
| Search, notifications, messages, user menu, date range, refresh and filter buttons don't do anything yet. (Quick Access works since Module 6.) | Later modules |
| User name and role are hard-coded. Login is out of scope for this project. | — |
| Dashboard widgets are placeholders. | Modules 2–6 |
| No real data. Widgets will use sample data first. | Module 7 (backend APIs) |

## 10. How later modules plug in

To build a widget, replace its `<Slot … />` line in `pages/DashboardPage.tsx` with the real component, rendered inside a `Panel`. Keep the same `area-*` class so it stays in its grid position. Once every slot has been replaced, delete the `Slot` component and the `.slot` CSS rules.

*Done in Module 6: every placeholder has been replaced, and `Slot` and the `.slot` CSS rules have been removed.*
