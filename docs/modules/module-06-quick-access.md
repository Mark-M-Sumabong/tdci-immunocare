# Module 6 — Quick Access

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend only |
| **Depends on** | [Module 1](module-01-app-shell.md) to [Module 5](module-05-trend-tat-request-types.md) |
| **Next module** | Module 7: backend APIs and database (replaces all sample data) |

## 1. Purpose

Module 6 adds the **Quick Access** bar at the bottom of the dashboard: one-click shortcuts to the most-used pages. It also makes the sidebar's **Quick Access** button work.

This is the last visual module. **The dashboard now matches the mockup**, and every "Coming in Module N" placeholder is gone.

Unlike the "View Details" links in earlier modules, **these shortcuts really work.** Each one opens its page through the same navigation as the sidebar. Those pages still show "This page has not been built yet", because only the dashboard exists so far.

## 2. The shortcuts

| Shortcut | Opens (sidebar item) | Navigation key |
|---|---|---|
| Create Medical Request | Medical Requests → Create Request | `medical-requests/create` |
| Crew Medical Records | Crew Medical Records | `crew-records` |
| Clinic Directory & Contracts | Clinic Management | `clinics`, hidden since 2026-12-31 until it is built |
| PEME Management | PEME & Certificates | `peme` |
| Medical Compliance | PEME & Certificates | `peme` |
| Deployment Readiness | Workforce Readiness | `workforce` |
| Reports & Analytics | Reports & Analytics | `reports`, hidden since 2026-12-31 until it is built |

**Medical Compliance** has no page of its own in the sidebar, so for now it opens **PEME & Certificates**, where certificate compliance belongs. To change where a shortcut goes, edit the `shortcuts` list in `QuickAccess.tsx`.

## 3. Look and layout

- A navy band like the top bar, with a "⚡ Quick Access ›" label on the left and light tiles. Each tile has an icon and a name.
- Tiles lift slightly when you hover over them, and show a teal outline when reached with the keyboard.

| Screen width | Layout |
|---|---|
| Wide desktop | Label on the left, all 7 tiles in one row |
| 960px or less | Label on its own row above the tiles. Tiles wrap as needed. |
| 480px or less (phone) | Tiles in 2 columns |

## 4. Sidebar "Quick Access" button

Clicking **Quick Access** at the bottom of the sidebar:

1. Opens the **Dashboard**, if you're on another page.
2. Scrolls the Quick Access bar into view, with a smooth scroll.
3. Puts keyboard focus on the bar, so keyboard users can Tab straight into the shortcuts.
4. Closes the slide-in sidebar on phones.

If Windows' "reduce motion" accessibility setting is on, the scroll is instant instead of animated.

**How it works:** `App.tsx` keeps a counter, `quickAccessRequest`, that goes up each time the button is clicked. When the counter changes, or the bar appears while the counter is above 0, the bar scrolls itself into view. Normal navigation resets the counter to 0, so going back to the Dashboard from the sidebar doesn't jump to the bar.

## 5. Files

Paths are relative to `frontend/src/`.

| File | Change | Role |
|---|---|---|
| `features/dashboard/QuickAccess.tsx` / `.css` | New | Quick Access bar and its scroll-into-view behavior |
| `pages/DashboardPage.tsx` | Changed | Quick Access placeholder replaced. Takes `onNavigate` and `quickAccessRequest`. The placeholder `Slot` component is removed, because no placeholders are left. |
| `pages/DashboardPage.css` | Changed | Removed the placeholder (`.slot`) styles |
| `App.tsx` | Changed | Passes navigation to the dashboard. Adds the `quickAccessRequest` counter. |
| `layouts/AppShell.tsx` | Changed | Passes the sidebar's Quick Access click up to `App` and closes the sidebar |
| `layouts/Sidebar.tsx` | Changed | The Quick Access button now calls `onQuickAccess` |

## 6. Accessibility

- The bar is a `<section>` labelled by its "Quick Access" heading.
- Every shortcut is a real `<button>`, so it works with the keyboard (Tab, then Enter or Space).
- Icons are decorative. The name is always written out.

## 7. How it was checked

`npm.cmd run lint` and `npm.cmd run build` both passed. I also ran the built app in a headless browser and clicked things automatically:

| Test | Result |
|---|---|
| Click the "Create Medical Request" tile | ✅ The "Create Request" page opens |
| Click the "Reports & Analytics" tile | ✅ The "Reports & Analytics" page opens |
| From that page, click the sidebar's Quick Access | ✅ Back on the Dashboard, and the bar has keyboard focus |
| On the Dashboard, click the sidebar's Quick Access | ✅ The bar has keyboard focus |
| Scroll to the bar (instant mode) | ✅ The page scrolls down so the bar is on screen |
| Desktop (1440px) and phone (375px) screenshots | ✅ One row of 7 tiles on desktop, 2 columns on phone |

The headless test browser doesn't animate smooth scrolling, so I checked the scroll in instant mode. The smooth version uses the same code with the animation turned on. **Please click the sidebar's Quick Access button once in your own browser to confirm it scrolls smoothly.**

## 8. How to check it

Run the app as in [Module 1, section 8](module-01-app-shell.md#8-how-to-run-and-check-it), then:

- [ ] The Quick Access bar at the bottom shows 7 tiles in one row.
- [ ] Clicking a tile opens its page, and the sidebar highlights the matching item.
- [ ] From any page, the sidebar's **Quick Access** button returns to the Dashboard and scrolls down to the bar.
- [ ] At phone width the tiles show in 2 columns.

## 9. Known limitations

| Limitation | Planned in |
|---|---|
| The pages the shortcuts open aren't built yet ("This page has not been built yet"). | Later, page by page |
| Medical Compliance shares the PEME & Certificates page. | When a separate compliance page is built |
| Shortcuts are the same for every user. | Could follow user roles if login is added |
