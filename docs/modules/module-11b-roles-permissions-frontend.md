# Module 11b — Roles and Permissions (Frontend)

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend: menu and shortcuts by permission, a "no access" page, the Users & Roles screen |
| **Depends on** | [Module 11a](module-11a-roles-permissions-backend.md) (permissions in the access token, user administration API) |
| **Next module** | 12: Audit and access logging |

## 1. Purpose

Module 11a made the API enforce permissions. 11b makes the screen match, so users only see what their roles allow, and gives administrators a screen for users and roles.

> **Hiding is convenience, not security.** The API checks every permission ([Module 11a](module-11a-roles-permissions-backend.md)). The frontend only hides what would be refused anyway.

## 2. What each user sees

| | Administrator | Medical Officer | Crewing Officer | Viewer | No role |
|---|---|---|---|---|---|
| **Menu** | All 8 modules | 7 (no Settings) | 6 (no Crew Medical Records, no Settings) | Dashboard, Reports & Analytics | Empty |
| **Medical Requests sub-pages** | All 4 | All 4 | All except Approvals | — | — |
| **Quick Access** | All 7 shortcuts | All 7 shortcuts | 6 (no Crew Medical Records) | Reports & Analytics | No button |
| **Start page** | Dashboard | Dashboard | Dashboard | Dashboard | "No access yet" |

- **Each menu item, sub-page and shortcut carries the permission it needs** ([navigation.ts](../../frontend/src/layouts/navigation.ts)). These are the same `.view` permissions the API checks, so module access is defined once.
- **A page the user's roles do not allow** shows "Your role (…) does not include this page. If you need access, ask your ImmunoCare administrator."
- **A user without any role** sees "No access yet" instead of an error.
- **The account menu** now also shows the user's roles under the client name.
- **If the dashboard is refused** (a role changed since sign-in), it says "your role does not include the dashboard" instead of "HTTP 403".

The permissions come from `/api/auth/me`. That endpoint returns the permissions in the current access token, which is exactly what the API allows right now.

## 3. Users & Roles screen

Open it from **Settings & Administration**. Only users with `users.manage` (the Administrator role) see it.

**Users table:** name and email, role chips, status (Active, Locked or Inactive), last sign-in, and these actions:

| Action | What happens |
|---|---|
| **Change roles** | A dialog with every role and its description; tick one or more and save. Saving with no role ticked shows a warning that the user then can't open any page. |
| **Deactivate** | Asks for confirmation first: the user can no longer sign in, every open session ends within 15 minutes, and their records are kept. Not offered on your own row. |
| **Reactivate** | Shown for an inactive user. |
| **Unlock** | Shown for a user locked after 5 wrong passwords. |

- **Refusals show the API's reason**, for example "The API refused: This change would leave no active user who can manage users. Give another user that access first."
- **Successes are announced** (for example "Roles of Ana Santos saved."), and the list reloads.
- **A note under the table explains** that role changes reach the user within 15 minutes, or straight away when they sign in again.

**"What each role allows":** a table of every permission (grouped by module) against every role, read from the API. Use it to review the proposed roles with the dev lead.

**Accessibility:**
- The dialogs use the browser's own `<dialog>`: focus stays inside, Escape cancels, and the page behind is hidden from screen readers.
- Messages use `role="status"` and `role="alert"`.
- The checkmarks in the role table are announced as "Yes" and "No".
- On a phone, the tables scroll sideways inside their card, and the page itself never scrolls sideways.

## 4. Also fixed

- **Favicon:** the app had no favicon, so every page load logged a 404 for `/favicon.ico`. A small ImmunoCare shield icon (`public/favicon.svg`) is added.

## 5. Files

| File | Purpose |
|---|---|
| `src/auth/permissions.ts` | Permission codes, the same as the backend's `Permissions.cs` |
| `src/layouts/navigation.ts` | The permission for each menu item and sub-page; `visibleNavigation`, `canOpen`, `startPage` |
| `src/layouts/Sidebar.tsx` | Shows only allowed modules; Quick Access only with the dashboard |
| `src/features/dashboard/QuickAccess.tsx` | Only shortcuts to allowed pages |
| `src/App.tsx` | Start page by permission; "no access" page; Settings opens Users & Roles |
| `src/pages/NoAccessPage.tsx` | "Your role does not include this page" and "No access yet" |
| `src/pages/UsersPage.tsx`, `.css` | Users & Roles: users table, roles dialog, deactivate confirmation, role table |
| `src/features/administration/useAdministration.ts` | Loads users, roles and permissions; reloads after changes |
| `src/api/administration.ts` | Calls to `/api/users`, `/api/roles`, `/api/permissions`; turns refusals into readable messages |
| `src/components/Dialog.tsx`, `.css` | Reusable modal dialog and buttons |
| `src/api/currentUser.ts`, `src/layouts/UserMenu.tsx` | Roles and permissions of the signed-in user |
| `public/favicon.svg`, `index.html` | Favicon |

## 6. Verification

- **Frontend:** lint and production build are clean. Backend: no changes, 119 tests.
- **End-to-end in the browser (Edge) against the development servers: 24 of 24 checks pass.** Two throwaway DEMO users were used, then deleted.
  - Administrator:
    - Sees all 8 modules, all 7 shortcuts, and the role in the account menu.
    - Sees both users, with the own row marked "(you)" and no Deactivate button on it.
    - Sees the role table with 4 roles and 13 permissions; crew records are ticked only for Administrator and Medical Officer.
  - Roles dialog: shows the current role, Escape closes it, and a role change is saved and shown.
  - Removing your own admin role is refused, with the API's reason shown, and the role stays unchanged.
  - Deactivate (with confirmation) and reactivate change the status.
  - Five wrong passwords show "Locked", and Unlock returns the user to "Active".
  - Viewer: the menu is Dashboard and Reports only, and Quick Access is Reports only.
  - No role: the dialog warns; after sign-in the user sees "No access yet" with an empty menu and no Quick Access button.
  - Phone width (390 px): no page-wide sideways scrolling.
  - No unexpected console errors.
- **Found and fixed during the check:**
  - The hidden screen-reader labels in the tables widened the page on phones. The table wrapper is now their positioning box.
  - The missing favicon (section 4).
- **The development database** again has 0 users, plus the standard roles of DEMO and NEWCO.

## 7. Open points

| Item | Where |
|---|---|
| Confirm the role names and the permission table (the role table on this screen shows it) | Dev lead and product owner |
| Every role sees crew names in "Active Medical Cases" on the dashboard; decide whether roles without `crew-records.view` should. *Settled 2026-12-30: names need `workforce.view`.* | Dev lead, with the Data Protection Officer |
| Creating users and resetting passwords from the screen (needs a safe first-password handover) | Later step, to be planned |
| Change history of role changes and deactivations | Module 12 |
