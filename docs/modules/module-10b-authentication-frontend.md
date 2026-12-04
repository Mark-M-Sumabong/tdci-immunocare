# Module 10b — Authentication (Frontend)

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Sign-in page, sign-in flow in the app, automatic token renewal, sign-out, the real user in the top bar. Small backend fixes found while connecting the frontend (section 5). |
| **Depends on** | [10a: Authentication (backend)](module-10a-authentication-backend.md) |
| **Jira** | IM-32 (sign-in page), IM-33 (stay signed in during a shift), IM-34 (sign out, real user) |
| **Next module** | 11: Role-based access |

## 1. Purpose

Module 10a closed every API endpoint behind an access token. Module 10b lets people sign in from the browser and use the dashboard again. Each user sees only their own client's data.

## 2. What the user sees

| Situation | What happens |
|---|---|
| Opens any page while signed out | Taken to the sign-in page. After signing in, returned to the page they asked for. |
| Wrong password, unknown email or locked account | One message for all of them: "The email or password is incorrect, or the account is temporarily locked." The password field is cleared. |
| Too many attempts from one network | "Too many sign-in attempts. Wait … and try again." |
| Signed in | The top bar shows their name, initials and client (the "Admin User" placeholder is gone). |
| Reloads the page or opens a new tab within the shift | Back in without the form: a quick redirect, because the 8-hour sign-in cookie is still valid. |
| Working for hours | The 15-minute access token is renewed in the background about a minute before it expires. No interruption. |
| Shift over (8 hours), account deactivated, or signed out in another tab | The screen is cleared and the sign-in page says "Your session has ended. Sign in again to continue." |
| Account menu → **Sign out** | The screen is cleared, the session is ended on the server and the sign-in page says "You have signed out." |
| Back button after signing out | No data: the page is checked again and ends on the sign-in page. |

The sign-in page follows the ImmunoCare design, works on phones, supports password managers (`autocomplete`) and has a show/hide password button. "Forgot your password?" points to the administrator: there is no self-service reset yet (section 7).

## 3. How it works

The frontend uses [oidc-client-ts](https://github.com/authts/oidc-client-ts) 3.5.0, the standard OpenID Connect client for browser apps. It runs the authorization-code flow with PKCE described in [10a §2](module-10a-authentication-backend.md#2-how-signing-in-works):

```text
1. App starts, no tokens          → /connect/authorize (PKCE S256)
2. No sign-in cookie              → /login?returnUrl=/connect/authorize?…      (sign-in page)
3. Password accepted (cookie set) → back to /connect/authorize → /auth/callback?code=…
4. App exchanges the code         → access token (15 min), refresh token (to the end of the shift)
5. Every API call                 → Authorization: Bearer <access token>
6. ~1 minute before expiry        → new tokens with the refresh token (no page change)
```

**Moving to Microsoft Entra ID or Amazon Cognito later** changes the `authority` and `client_id` in [session.ts](../../frontend/src/auth/session.ts). The rest of the app stays the same.

### Where tokens are kept

| Item | Kept in | Why |
|---|---|---|
| Access, ID and refresh tokens | **Memory only** (lost on reload) | A script injected into the page cannot read them from `localStorage` or `sessionStorage` later. Reload and new tabs simply sign in again using the cookie. |
| Sign-in cookie | HttpOnly, Secure cookie (from 10a) | Scripts cannot read it at all; it only proves the password to the authorization endpoint. |
| PKCE verifier during a sign-in | `sessionStorage`, this tab only | Must survive the redirect; removed when the callback completes. |
| "Signed out" / "session ended" notice | `sessionStorage`, read once | So the sign-in page can explain why the user is there. |

### Safety checks

- **No open redirect:** after the password is accepted, the sign-in page only continues to this site's own `/connect/authorize`. A link like `/login?returnUrl=https://evil.example/...` is ignored. The return path inside the app is also checked to be an app page on this site.
- **One retry on 401:** if the API rejects a token, the app renews it once and retries. If that also fails, the session has ended and the user is sent to sign in.
- **Back button:** a page restored from the browser's back/forward cache is reloaded, so the sign-in check runs again instead of showing old data.

## 4. Development setup

The Vite dev server now also forwards `/connect` and `/.well-known` to the API. The browser sees **one address**, `http://localhost:5174`, for the app, the API and sign-in. That matches production, where the API serves the app from one domain ([Module 9](module-09-cloud-ready-foundation.md)).

`Authentication:Issuer` is set to `http://localhost:5174/` in `appsettings.Development.json`. As a result the discovery document advertises the sign-in endpoints at the Vite address and not at the API's own port (section 5).

To sign in locally, create your user once. You type the password at a hidden prompt:

```powershell
dotnet run --project backend/src/ImmunoCare.Api --launch-profile https -- --create-user --client DEMO --email you@example.com --name "Your Name" --role ADMINISTRATOR
```

Then start the API and `npm run dev`, and open http://localhost:5174.

## 5. Backend changes

Three problems were found while connecting the frontend to the 10a backend. All three are fixed and tested.

| Change | Why | Test |
|---|---|---|
| **The session really ends after one shift.** OpenIddict extended the refresh token's expiry each time it was used, by default. Now each new refresh token keeps the first one's expiry (`DisableSlidingRefreshTokenExpiration`). | Without this, an open tab could stay signed in forever, contrary to the 8-hour rule in 10a. | Integration test; database check below |
| **Sign-out revokes the user's refresh tokens.** `/connect/endsession` revokes all of the user's tokens and authorizations. | Another tab or device still open (e.g. a shared clinic PC) could otherwise keep renewing its tokens for up to 8 hours after someone signed out. Now it is signed out within at most 15 minutes, when its access token expires. | End-to-end test and database check below |
| **Discovery uses the configured public address.** When `Authentication:Issuer` is set, every endpoint is advertised under it (requests still match by path). | Behind the Vite proxy, or a load balancer with a different internal address, discovery advertised the API's internal address, so the browser would have left the app's domain. | Integration test |

## 6. Files

| File | Purpose |
|---|---|
| `frontend/src/auth/session.ts` | OIDC client settings, sign-in, sign-out, token renewal, safe return addresses |
| `frontend/src/auth/AuthGate.tsx`, `AuthGate.css` | Shows the app only when signed in; completes the callback; handles session end and the back button |
| `frontend/src/auth/sessionContext.ts` | The signed-in user and the sign-out action for components |
| `frontend/src/pages/LoginPage.tsx`, `LoginPage.css` | The sign-in page |
| `frontend/src/api/login.ts` | `POST /api/auth/login` and its messages (401, 400, 429, unavailable) |
| `frontend/src/api/apiFetch.ts` | Adds the access token to API calls; renew-and-retry once on 401 |
| `frontend/src/api/currentUser.ts` | `GET /api/auth/me` |
| `frontend/src/layouts/UserMenu.tsx` | Name, initials, client and **Sign out** in the top bar |
| `frontend/src/main.tsx`, `layouts/TopBar.tsx`, `layouts/AppShell.css`, `api/dashboard.ts`, `api/apiError.ts` | Wiring |
| `frontend/vite.config.ts` | Proxy for `/connect` and `/.well-known` |
| `backend/.../Authentication/AuthenticationSetup.cs` | One-shift session; endpoints under the public address |
| `backend/.../Controllers/ConnectController.cs` | Sign-out revokes the user's tokens |
| `backend/.../appsettings.Development.json` | `Authentication:Issuer` = `http://localhost:5174/` |
| `backend/tests/.../AuthenticationTests.cs` | 2 new tests |

New frontend package: `oidc-client-ts` 3.5.0 (Apache-2.0; one dependency, `jwt-decode`). `npm audit` reports 0 vulnerabilities.

## 7. How it was tested

- **Automated:** 86 backend tests pass (49 unit, 37 integration; 2 new: the one-shift session and the public-address discovery). Frontend lint and production build are clean.
- **End to end in a real browser (Microsoft Edge, scripted),** with a throwaway test user, twice. Once against the Vite dev server, and once against the **production layout**: the built app served by the API on one HTTPS address with the full content security policy. **22 of 22 checks passed both times:**
  - A signed-out visit goes to the sign-in page; the return address is the authorize request with PKCE S256.
  - A wrong password gives the generic message and clears the password field.
  - Signing in returns to the app; the top bar shows the real user and client; the dashboard loads live figures (1,248 crew); API calls carry a bearer token.
  - The sign-in cookie is HttpOnly; no tokens are found in `localStorage` or `sessionStorage`.
  - With the browser clock moved forward, the access token is renewed with the refresh token before it expires.
  - A second tab opened at `/reports?tab=monthly` signs in without the form and keeps that address.
  - Sign out ends on the sign-in page with "You have signed out", and the cookie is removed.
  - The back button after signing out shows no data.
  - The second tab, still open, is sent to sign-in with "Your session has ended" once its token expires. Its refresh token had been revoked.
  - A crafted `returnUrl` pointing to another site is not followed.
  - The sign-in page fits a phone screen (390 px).
  - No content security policy violations and no unexpected console errors.
- **Database check:** a renewed refresh token kept the original expiry (issued 06:46:16, expires 14:46:15, the first token's expiry). After sign-out, every token of the user was `revoked`.
- The test user, its 45 token records and 9 authorizations were deleted afterwards; the database has no users.

## 8. Known limits

| Limit | Planned |
|---|---|
| Sign-out signs the user out **everywhere** (all tabs and devices), because their refresh tokens are revoked. Other tabs keep working until their current access token expires (at most 15 minutes). | By design for shared computers. Per-device sign-out can come with user screens if wanted. |
| No self-service password reset or change; an administrator resets passwords. | With the user screens (Module 11) |
| No multi-factor authentication. | Later; or through Entra ID / Cognito |
| Every signed-in user sees the whole dashboard of their client; there are no roles yet. | Module 11 |
| Reloading the page runs the sign-in redirect again (about a second). This is the cost of keeping tokens out of browser storage. | Accepted |
| No automated frontend tests in the repository yet (the end-to-end script above ran from a scratch folder). | Module 13 (Vitest and Playwright in CI) |
| Notifications ("12"), search and some buttons are still placeholders. | Production readiness P1-9 |
