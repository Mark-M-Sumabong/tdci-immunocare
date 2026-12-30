# Module 11a — Roles and Permissions (Backend)

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Backend: permissions, roles per client, permission checks on every API endpoint, user administration API |
| **Depends on** | [Module 10a](module-10a-authentication-backend.md) (sign-in and tokens), [Module 8](module-08-database-standards-clients.md) (clients) |
| **Next module** | [11b: Roles and permissions (frontend)](module-11b-roles-permissions-frontend.md): menu by permission, Users & Roles screen |

## 1. Purpose and decisions

- **ImmunoCare has its own RBAC** (dev lead decision): roles, permissions and module access, independent of Synapse.
- **Permissions are fixed in code; roles are data.** The code is what checks permissions, so the list of permissions lives in the code ([Permissions.cs](../../backend/src/ImmunoCare.Application/Authorization/Permissions.cs)). Roles group permissions and are stored per client in the database.
- **Module access is the module's `.view` permission.** Without it, the module's API answers 403. In 11b the module is also hidden in the menu.
- **Roles belong to a client.** A DEMO role can never be given to a NEWCO user. The database enforces this with foreign keys that include `ClientId`, the same as all other client data.
- **Permissions travel in the access token**, which is standard OIDC. The API checks the token, with no extra database query per request. This also fits a later move to Entra ID or Cognito, where roles arrive in the token as well.

## 2. Permissions

| Module | Permission | Allows |
|---|---|---|
| Dashboard | `dashboard.view` | View the dashboard |
| Medical Requests | `medical-requests.view` | View medical requests |
| | `medical-requests.create` | Create medical requests |
| | `medical-requests.approve` | Approve or reject medical requests |
| Crew Medical Records | `crew-records.view` | View crew medical records |
| | `crew-records.edit` | Edit crew medical records |
| Clinic Management | `clinics.view` | View clinics and contracts |
| | `clinics.manage` | Add and edit clinics and contracts |
| PEME & Certificates | `peme.view` | View PEME results and certificates |
| | `peme.manage` | Record PEME results and certificates |
| Workforce Readiness | `workforce.view` | View workforce readiness |
| Reports & Analytics | `reports.view` | View reports and analytics |
| Settings & Administration | `users.manage` | Manage users and their roles |

Only the dashboard and user administration exist so far. The other permissions are ready for the modules that will use them, so the roles don't change when those modules are built.

## 3. Standard roles (proposal, to confirm)

Every client gets these four roles. They are created automatically, and at every API start they are brought back in step with the code ([SystemRoles.cs](../../backend/src/ImmunoCare.Application/Authorization/SystemRoles.cs)).

| Permission | Administrator | Medical Officer | Crewing Officer | Viewer |
|---|:-:|:-:|:-:|:-:|
| `dashboard.view` | ✓ | ✓ | ✓ | ✓ |
| `medical-requests.view` | ✓ | ✓ | ✓ | |
| `medical-requests.create` | ✓ | ✓ | ✓ | |
| `medical-requests.approve` | ✓ | ✓ | | |
| `medical-requests.escalate` | ✓ | ✓ | ✓ | |
| `medical-requests.request-reschedule` | ✓ | ✓ | ✓ | |
| `medical-requests.cancel` | ✓ | ✓ | ✓ | |
| `medical-requests.reopen` | ✓ | ✓ | ✓ | |
| `crew-records.view` | ✓ | ✓ | | |
| `crew-records.edit` | ✓ | ✓ | | |
| `clinics.view` | ✓ | ✓ | ✓ | |
| `clinics.manage` | ✓ | | | |
| `peme.view` | ✓ | ✓ | ✓ | |
| `peme.manage` | ✓ | ✓ | | |
| `workforce.view` | ✓ | ✓ | ✓ | |
| `reports.view` | ✓ | ✓ | ✓ | ✓ |
| `users.manage` | ✓ | | | |

- **Crew medical records** are sensitive personal information under the Data Privacy Act, so only the Administrator and the Medical Officer can see them. A unit test guards this.
- **A user can hold several roles** and gets every permission any of them grants.
- **Codes are stable, names are not.** Role codes (`MEDICAL-OFFICER`) and permission codes are stored in the database and must never be renamed. Display names can change freely.

> **For the dev lead and product owner to confirm:**
> 1. The role names and the table above.
> 2. Whether the dashboard should show crew names in "Active Medical Cases" to roles without `crew-records.view` (today every role sees the dashboard). *Settled 2026-12-30: that list became Crew Needing Attention, and names need `workforce.view`.*
> 3. Whether clients need their own custom roles. The tables already support them (`IsSystem = false`), but there is no API to create them yet.

## 4. How a permission is checked

```text
Sign-in or token refresh:
  Users → UserRoles → Roles → RolePermissions → access token claims "immunocare_permission"

Every API request:
  1. Fallback policy: a valid access token with a client (Module 10a)
  2. [RequirePermission("dashboard.view")] on the controller: the token must carry that permission → else 403
  3. The client filter limits every query to the user's client (Module 8)
```

- **The attribute is `[RequirePermission(Permissions.X)]`.** It also requires the client claim, so a permission never applies outside a client.
- **Endpoints are closed by default.** A test lists every `/api/` endpoint without a permission. Today only `/api/auth/me` is on that list ("who am I" works for any signed-in user). A new endpoint without `[RequirePermission]` fails this test (and so CI) until it gets one, or until it is added to the list on purpose.
- **Role changes take effect at the next token refresh**, within 15 minutes at most, because the refresh rebuilds the token from the database. Signing in again applies them at once.
- **`/api/auth/me` now also returns** the user's role names (from the database) and permissions (from the access token, so exactly what the API allows right now). 11b uses them to build the menu.

## 5. User administration API

All of these need `users.manage` and work only inside the administrator's own client. Another client's user id answers 404, the same as an id that doesn't exist.

| Endpoint | Purpose | Answers |
|---|---|---|
| `GET /api/users` | The client's users with roles, active, locked and last sign-in (never password data) | 200 |
| `GET /api/roles` | The client's roles with their permissions | 200 |
| `GET /api/permissions` | Every permission with its module and description | 200 |
| `PUT /api/users/{id}/roles` `{ "roleIds": [..] }` | Replace the user's roles | 204, 400 unknown role, 404, 409 |
| `PUT /api/users/{id}/active` `{ "isActive": false }` | Deactivate or reactivate | 204, 404, 409 |
| `POST /api/users/{id}/unlock` | End a lockout early (after 5 wrong passwords) | 204, 404 |

Rules:
- **There is always at least one administrator.** A change that would leave the client without an active user holding `users.manage` is refused with 409 "Last administrator". This covers removing your own admin role, deactivating the last admin, and dropping all roles.
- **You cannot deactivate your own account** (409 "Own account").
- **Deactivation ends every session of the user at once.** All of their refresh tokens are revoked, so no tab or device can renew. The current access token stays valid for 15 minutes at most.
- **Who changed what is recorded** in the audit fields: `CreatedBy` on a new role assignment, `ModifiedBy` on the user. Full change history is Module 12.

## 6. Creating users

New users are still created on the command line, now with a role:

```powershell
dotnet run --project backend/src/ImmunoCare.Api --launch-profile https -- --create-user --client DEMO --email you@example.com --name "Your Name" --role ADMINISTRATOR
```

- **`--role` is required.** Valid values are `ADMINISTRATOR`, `MEDICAL-OFFICER`, `CREWING-OFFICER` and `VIEWER`. An unknown role is refused and nothing is changed.
- **The command creates the client's standard roles first** if they don't exist yet, so it also works on a brand-new client.
- **Creating users from the screen** needs a safe way to hand over the first password: a one-time sign-up link or a forced password change. That is a separate step, not part of 11a.

## 7. Database

Migration `20261204115437_Authorization` adds three tables. All are client-owned, with audit fields and integer keys, and they pass the existing `DatabaseStandardsTests`.

| Table | Columns | Rules |
|---|---|---|
| `Roles` | `ClientId`, `Code`, `Name`, `Description`, `IsSystem` | Unique `(ClientId, Code)`; `Code` is upper-case letters, digits and hyphens (check constraint) |
| `RolePermissions` | `ClientId`, `RoleId`, `Permission` | Unique `(ClientId, RoleId, Permission)`; FK `(ClientId, RoleId)` → `Roles`; format check on `Permission` |
| `UserRoles` | `ClientId`, `UserId`, `RoleId` | Unique `(ClientId, UserId, RoleId)`; FKs `(ClientId, UserId)` → `Users` and `(ClientId, RoleId)` → `Roles` |

The composite foreign keys make a cross-client role assignment impossible in the database itself, not only in the code.

## 8. Files

| File | Purpose |
|---|---|
| `Application/Authorization/Permissions.cs` | The permission list, with module and description |
| `Application/Authorization/SystemRoles.cs` | The four standard roles |
| `Application/Authorization/IUserAdministration.cs` | Administration contract and outcomes; `ISystemRoleSync` |
| `Domain/Users/Role.cs` | `Role`, `RolePermission`, `UserRole` |
| `Infrastructure/Authorization/SystemRoleSync.cs` | Creates the standard roles per client and keeps them in step with the code |
| `Infrastructure/Authorization/UserAdministration.cs` | Users and roles within the current client; the last-administrator rule |
| `Infrastructure/Authentication/UserAccounts.cs` | Loads roles and permissions at sign-in and refresh; `--create-user` assigns the role |
| `Infrastructure/Persistence/Configurations/RoleConfiguration.cs` | Table rules for the three tables |
| `Api/Authorization/RequirePermissionAttribute.cs` | `[RequirePermission]` and its handlers |
| `Api/Authorization/SystemRoleRegistration.cs` | Runs the role sync at API start |
| `Api/Authentication/SessionRevocation.cs` | Revokes all of a user's sessions (used on deactivation) |
| `Api/Controllers/UsersController.cs`, `RolesController.cs` | The administration API |
| `Api/Controllers/ConnectController.cs` | Puts the permissions into the access token |

## 9. Verification

- **Backend tests: 119 pass** (61 unit, 58 integration; up from 86).
  - Unit tests check the permission and role rules: unique codes that fit the database checks, only known permissions, the Administrator has everything, only the Administrator manages users, and crew records are limited to medical roles. They also check `Unlock`.
  - Integration tests check:
    - The dashboard answers 403 without `dashboard.view`.
    - Every administration endpoint answers 403 without `users.manage` and changes nothing, and also without a client.
    - Each outcome maps to the right HTTP answer.
    - Deactivation revokes the sessions; a refused deactivation or a reactivation does not.
    - Every API endpoint has a permission, except `/api/auth/me`.
- **End-to-end against the development database: 31 of 31 checks pass.**
  - Setup: three throwaway users (a DEMO administrator, a DEMO viewer and a NEWCO administrator) signed in through the real sign-in page and used their real access tokens.
  - Tokens: the right permissions in each user's token.
  - Viewer: blocked from every administration endpoint.
  - Client separation:
    - Each administrator sees only their own client's users and roles.
    - The NEWCO administrator gets 404 for a DEMO user.
    - The DEMO administrator gets 400 for a NEWCO role.
  - Administration actions:
    - A role change is reflected in the next sign-in's token.
    - Removing your own admin role, deactivating yourself and the sole NEWCO admin dropping all roles are each refused with 409.
    - Deactivate, reactivate and unlock work.
  - In the database:
    - Deactivation revoked all of the user's tokens.
    - The role assignment recorded the administrator in `CreatedBy`.
  - The test users and their tokens were deleted afterwards. The development database again has 0 users, plus the four standard roles for DEMO and NEWCO.
- **Command line:** `--create-user` with `--role SUPERUSER` is refused with the list of valid roles.

## 10. Not in this module

| Item | Where |
|---|---|
| Menu filtered by permission; Users & Roles screen | 11b |
| Creating users and resetting passwords from the screen (needs a safe first-password handover) | Later step, to be planned |
| Custom roles per client (the tables support them; no API yet) | When a client needs them |
| Full change history and read-access logging | Module 12 |
