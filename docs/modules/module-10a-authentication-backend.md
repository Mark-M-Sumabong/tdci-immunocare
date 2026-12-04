# Module 10a — Authentication (Backend)

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Backend: users, password sign-in, an OpenID Connect token server, access tokens on every API call |
| **Depends on** | [Module 8](module-08-database-standards-clients.md) (clients), [Module 9](module-09-cloud-ready-foundation.md) (cloud-ready hosting) |
| **Next module** | [10b: Authentication (frontend)](module-10b-authentication-frontend.md): sign-in page, token renewal, sign-out |

## 1. Purpose and decisions

- **ImmunoCare has its own login** (dev lead decision): its own users, passwords and tokens, with no dependency on Synapse.
- **It is built on the OpenID Connect (OIDC) standard**, using [OpenIddict](https://documentation.openiddict.com/) inside the API. The API only trusts standard signed access tokens (JWT), so it can later also accept tokens from Microsoft Entra ID or Amazon Cognito. That would mean configuration changes, not a rewrite.
- **Every endpoint is closed by default.** An endpoint is open only if it is explicitly marked, and a test lists the open ones (section 4).
- **Each user belongs to one client.** The token carries the client, and every query is limited to it ([Module 8](module-08-database-standards-clients.md)). The temporary Development setting that picked the DEMO client is removed.

> **Between 10a and 10b** the dashboard in the browser showed "The API responded with HTTP 401", because there was no sign-in page yet. [Module 10b](module-10b-authentication-frontend.md) adds it.

## 2. How signing in works

```text
Browser (React app)                       ImmunoCare API
1. POST /api/auth/login {email, password}  → checks password, lockout, rate limit
                                            ← 204 + sign-in cookie (HttpOnly, Secure, 8 hours)
2. GET /connect/authorize (PKCE, S256)     → cookie proves the sign-in
                                            ← 302 to /auth/callback?code=…
3. POST /connect/token (code + verifier)   ← access token (15 min), ID token, refresh token (8 h)
4. GET /api/... with "Authorization: Bearer <access token>"
5. Before the access token expires: POST /connect/token (refresh_token) ← new tokens
```

Step 1 is ImmunoCare's own login form. Steps 2–5 are the standard **authorization code flow with PKCE**, which OAuth 2.1 recommends for browser apps.

- **Swapping in Microsoft Entra ID or Cognito later** replaces step 1 and the token server. The API's token checks and the frontend's OIDC library stay the same.
- **No password grant:** the outdated "password grant" (sending the password to the token endpoint) is deliberately not supported. A test checks this.

| Endpoint | Purpose | Open to |
|---|---|---|
| `POST /api/auth/login` | Check email and password; set the sign-in cookie | Anyone (rate-limited) |
| `GET /connect/authorize` | OIDC authorization; sends signed-out users to `/login?returnUrl=…` | Anyone (validated by OpenIddict) |
| `POST /connect/token` | Exchange a code or refresh token for tokens | Anyone (rate-limited, PKCE required) |
| `GET /connect/endsession` | Sign out: ends the sign-in session and returns to the app | Anyone |
| `GET /.well-known/openid-configuration` | Standard discovery document and signing keys | Anyone |
| `GET /api/auth/me` | The signed-in user and client, for the top bar | Access token |
| Every other `/api/...` | | Access token with a client |

## 3. Security measures

| Threat | Measure |
|---|---|
| Stolen password database | Passwords are stored as PBKDF2-HMAC-SHA512 hashes with 210,000 iterations and a per-user salt (OWASP recommendation). Older hashes are upgraded at the next sign-in. |
| Password guessing on one account | 5 wrong passwords in a row lock the account for 15 minutes. |
| Password guessing in bulk | At most 20 password attempts per minute per network address (429 Too Many Requests). Token requests have a separate budget of 60 per minute, so normal refreshes never block sign-ins in an office that shares one address. |
| Finding out which emails have accounts | Wrong password, unknown email, locked or inactive account: all get the same message. An unknown email still runs a password check, so the response time doesn't give it away either. |
| Weak passwords | At least 12 characters, at most 128, not repetitive, not containing the email name. No forced symbol rules (NIST SP 800-63B). |
| Stolen authorization code | PKCE with SHA-256 is required (`plain` is switched off); codes live 2 minutes and work once. |
| Stolen refresh token | Each refresh token works once. A second use (after a 30-second grace window that lets two tabs refresh at the same time) cancels the whole sign-in, including newer tokens. |
| Stolen access token | Valid 15 minutes only; tied to this API (`aud = immunocare-api`); any tampering breaks the signature. |
| Deactivated user keeps working | Every refresh checks that the user and their client are still active, so access ends within 15 minutes. |
| Sign-in cookie misuse | HttpOnly (scripts cannot read it), Secure, SameSite=Lax. The API never accepts it, only the authorization endpoint does. |
| Login CSRF | The login endpoint accepts JSON only, so a cross-site form post cannot reach it. |
| A new endpoint accidentally left open | Fallback policy: everything needs a token with a client. A test fails if a new endpoint is marked open without review. |

**Token contents** (access token): `sub` (user id), `immunocare_client` (client id), `name`, `email`, `aud`, `scope`, issuer and expiry. Nothing medical, and no password data.

## 4. Open endpoints (reviewed list)

Only these endpoints work without an access token, and `AuthenticationTests.OnlyReviewedEndpointsAllowAnonymousAccess` enforces the list:

`/api/auth/login`, `/api/health`, `/connect/authorize`, `/connect/token`, `/connect/endsession`, `/health/live`, `/health/ready`.

Static files of the bundled app and its page fallback are also open (they contain no data), as is the OpenAPI document in Development.

## 5. Database

New table **`Users`**:

| Column | Notes |
|---|---|
| `Id`, `ClientId` | The user belongs to one client (filtered and linked like all client data) |
| `Email`, `NormalizedEmail` | `NormalizedEmail` is unique across all clients, because the email alone identifies the user (and client) at sign-in |
| `DisplayName` | Shown in the top bar |
| `PasswordHash` | Never the password itself |
| `IsActive` | Users are deactivated, never deleted |
| `FailedLoginCount`, `LockoutEndsAt`, `LastLoginAt` | Sign-in bookkeeping; updating these does **not** change `ModifiedAt`/`ModifiedBy` |
| `ExternalIssuer`, `ExternalSubject` | Reserved for linking an Entra ID or Cognito identity later |
| Audit fields | As on every table |

Check constraints: `CK_Users_FailedLoginCount` (not negative), `CK_Users_ExternalIdentity` (issuer and subject set together), `CK_Users_CanSignIn` (a password or an external identity).

**OpenIddict tables** (`OpenIddictApplications`, `OpenIddictAuthorizations`, `OpenIddictScopes`, `OpenIddictTokens`) hold the registered app, sign-in sessions and token records, so tokens can be revoked. They use integer keys and PascalCase names. They are the one deliberate exception to the audit-field standard, because their design belongs to the library; `DatabaseStandardsTests` names them explicitly.

Migration: `20261204055414_Authentication`.

## 6. Decisions to confirm with the dev lead

1. **Audit columns have no foreign key to `Users`.** `CreatedBy`/`ModifiedBy` hold the user id, written only by the auditing interceptor from the access token. A database foreign key would add two indexes to every table and couple every table to `Users`, and users are never deleted anyway. The Module 8 doc had planned the foreign keys; this is the trade-off made instead.
2. **Email is unique across all clients**, so one person can't have accounts in two clients with the same email. A user who works for two clients would need two emails, or a later "switch client" feature.
3. **Session length:** sign-in lasts one working shift (8 hours), then the user signs in again. Shorter or longer is a configuration change.

## 7. Running it

Apply the migration and create your own user. The password is typed at a hidden prompt, twice:

```powershell
dotnet ef database update --project backend/src/ImmunoCare.Infrastructure --startup-project backend/src/ImmunoCare.Api
dotnet run --project backend/src/ImmunoCare.Api -- --create-user --client DEMO --email you@example.com --name "Your Name"
```

The command refuses weak passwords, unknown clients and duplicate emails, and changes nothing in those cases. It works in every environment; it is how the first administrator of a new environment is created until user screens exist.

**Configuration** (`Authentication` section):

| Setting | Development | Staging / production |
|---|---|---|
| `SpaClient:RedirectUris` | `http://localhost:5174/auth/callback` | `https://<domain>/auth/callback` |
| `SpaClient:PostLogoutRedirectUris` | `http://localhost:5174/` | `https://<domain>/` |
| `SigningCertificate`, `EncryptionCertificate` (`Base64`, `Password`) | Not needed (self-signed development certificates in the Windows certificate store) | **Required**, from the secret store; the API refuses to start without them |
| `Issuer` | `http://localhost:5174/` (the Vite dev server; added in [10b](module-10b-authentication-frontend.md)) | Optional, e.g. `https://<domain>/`. Set it when the API is reached through a proxy at another address; discovery then advertises every endpoint under it |

At startup the API creates or updates the app's registration (`immunocare-spa`, a public client with PKCE) from these settings.

## 8. Files

| File | Purpose |
|---|---|
| `Domain/Users/User.cs` | The user, with the lockout rules |
| `Application/Authentication/IUserAccounts.cs`, `PasswordPolicy.cs` | Sign-in contract and password rules |
| `Infrastructure/Authentication/UserAccounts.cs` | Password checks, lockout bookkeeping, user creation |
| `Infrastructure/Persistence/Configurations/UserConfiguration.cs` | Table, indexes, constraints |
| `Infrastructure/DependencyInjection.cs` | OpenIddict stores, password hasher |
| `Api/Authentication/AuthenticationSetup.cs` | Token server, cookie, closed-by-default policy, rate limits, certificates |
| `Api/Authentication/CurrentUserMiddleware.cs` | Token → current user and client for the request |
| `Api/Authentication/SpaClientRegistration.cs` | Registers the React app as an OIDC client |
| `Api/Controllers/AuthController.cs`, `ConnectController.cs` | Login, current user, OIDC endpoints |
| `Api/CreateUserCommand.cs` | `--create-user` |
| `tests/.../AuthenticationTests.cs`, `UnitTests/Authentication/*` | New tests |

Removed: `DevelopmentClientSelectionMiddleware` and the `Tenancy:DevelopmentClientCode` setting.

Packages: `OpenIddict.AspNetCore` and `OpenIddict.EntityFrameworkCore` 7.10.1, `Microsoft.Extensions.Identity.Core` 10.0.15 (password hasher only). OpenIddict needs EF Core 10.0.15, so all Microsoft packages and `dotnet-ef` moved from 10.0.12 to 10.0.15, a servicing update.

## 9. How it was tested

- **84 automated tests pass** (26 new):
  - **Integration:** login success and cookie flags, the same generic failure for a wrong password and an unknown email, missing fields, the rate limit, token requests not using up password attempts, the cookie not accepted by the API, `/api/auth/me`, the discovery document (code flow and S256 only), the password grant refused, and the reviewed list of open endpoints. Existing dashboard and hosting tests now run as a signed-in test user, and also check 401 without a token and 403 for a user without a client.
  - **Unit:** lockout rules and email normalisation; password rules.
- **End-to-end against the development database**, with two throwaway users created through `--create-user` with random passwords that were never displayed, then deleted:
  - 401 without a token.
  - Signed out, authorize sends the browser to `/login`.
  - Login: 401 with a wrong password, 204 and the cookie with the right one.
  - Authorize returns a code and keeps `state`.
  - A wrong PKCE verifier is refused; the right one gets tokens.
  - The dashboard with the access token shows the same figures (1,248 crew).
  - `/api/auth/me` works with the token; the cookie alone gets 401; a tampered token gets 401.
  - Refresh works; reusing an old refresh token after the grace window is refused and cancels the newer token too.
  - Sign-out ends the session.
  - Five wrong passwords lock the account, and the right password then gets the same generic message.
  - The rate limit returns 429.
  - In the database: the hash format, lockout bookkeeping that doesn't touch `ModifiedAt`, and the app registered as a public client.
- **Production without certificates** stops at startup with a clear message.

## 10. Known limits

| Limit | Planned |
|---|---|
| ~~No sign-in page yet; the dashboard shows HTTP 401 in the browser.~~ | Done in [10b](module-10b-authentication-frontend.md) |
| ~~Refresh tokens slid forward on every use, so the 8-hour session could be extended indefinitely.~~ | Fixed in [10b](module-10b-authentication-frontend.md) |
| No roles or permissions: every signed-in user sees their client's whole dashboard. | Module 11 |
| No self-service password reset or change; an administrator would reset by SQL for now. | With the user screens |
| No multi-factor authentication. | Later; or via Entra ID / Cognito |
| Expired token records are not cleaned up automatically. | Module 13 (scheduled pruning) |
| In the container, sign-in cookies use keys held in memory: a restart or a second instance signs users out of the sign-in session (tokens keep working). | Module 13 (shared data-protection keys) |
| Sign-in events (success, failure, lockout) are only in the application log. | Module 12 (access logging) |
