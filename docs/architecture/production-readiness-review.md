# ImmunoCare — Production Readiness Review

| | |
|---|---|
| **Date** | 2026-12-04 |
| **Scope** | Dashboard Modules 1–7 as they stand after Module 8 (database standards and clients): backend, frontend, database, CI |
| **Method** | Architecture and code review against production needs: security, data privacy, reliability, operations, deployment, testing |
| **Reviewer note** | Done by the same assistant that built the modules. An independent review of the security items (by the dev lead or a second reviewer) is recommended. |

## 1. Summary

**Not production-ready yet. The foundation is sound.** The architecture, database design and client separation are production-grade and need no rework. The gaps are mainly operational and security capabilities that a dashboard on dummy data did not need yet: login, privacy controls, deployment, monitoring.

- **Before real data:** six items (P0). Four are **fixed** (P0-2, P0-3, P0-4, P0-6); P0-1 is built apart from two open points, and P0-5 needs privacy decisions outside the code.
- **Before go-live:** ten items (P1).
- **No P0 item requires redesigning existing modules.**

## 2. Scorecard

| Area | Status | Notes |
|---|---|---|
| Layered architecture | ✅ Ready | Domain → Application → Infrastructure → Api; business rules unit-tested without a database |
| Database design | ✅ Ready | Quoted PascalCase, integer keys, audit fields, constraints, indexes (Module 8) |
| Client data separation | ✅ Ready | Enforced in queries, on save and by composite foreign keys; fails closed; automated standards test |
| Secrets (development) | ✅ Ready | None in git; User Secrets locally |
| Error handling | ✅ Fixed | RFC 9457 problem JSON with traceId; no internal details leak (P0-6) |
| Time zones | ✅ Fixed | Each client has its own time zone (P0-4) |
| CI | 🟡 Partial | Build, test, lint, container image build; since 2026-12-21 vulnerable-package checks, CodeQL, Dependabot and SHA-pinned actions. Deployment stages and required checks on `main` still open |
| Testing depth | 🟡 Partial | 138 backend tests, plus 17 against a real PostgreSQL 18 in CI (Module 13a), including client separation; no automated frontend tests yet (13b). **Update 2026-12-23:** frontend unit tests (Vitest) run in CI, and the API types are checked against the API's OpenAPI description ([platform-hardening.md](platform-hardening.md)). End-to-end tests are still open |
| Frontend placeholders | 🟡 Partial | Real signed-in user since 10b; notification count and some buttons still placeholders |
| Authentication and authorization | 🟡 Partial | Sign-in done (Modules 10a and 10b); roles and permissions enforced by the API (11a), menu by permission and Users & Roles screen (11b) |
| Data privacy controls | 🟡 Partial | Change history and read-access logging built (Module 12a); encryption, retention and DPO sign-off still need decisions (P0-5) |
| Deployment and migrations | ✅ Ready | Cloud-neutral container image and health probes (Module 9); `--migrate` deployment step with separate migration and runtime accounts, readiness waits for migrations (Module 13a, P0-3) |
| Observability | 🟡 Partial | OpenTelemetry traces, metrics and logs; JSON logs in the container (Module 9). Alerts not set up yet |

## 3. P0: before any real data

| # | Finding | Risk | Action | Status |
|---|---|---|---|---|
| P0-1 | **No authentication or authorization.** Anyone who can reach the API can read the dashboard. | Data exposure | Module 10 (own login on the OIDC standard, users, tokens) and Module 11 (roles and permissions). Add login rate limiting and account lockout from the start. | 🟡 Authentication done (10a, 10b): OIDC token server, users, lockout, rate limits, API closed by default, sign-in page, 8-hour session, sign-out revokes tokens. Roles and permissions on every API endpoint (11a), menu by permission and Users & Roles screen (11b). Open: confirm role names; first-password handover for creating users from the screen |
| P0-2 | **The dummy-data command could run in production**, creating fictional clients and crew in a real database. | Data corruption | Command refuses to run outside Development. | ✅ Fixed |
| P0-3 | **No safe way to update the production database.** Migrations are only applied by the dummy-data command. The runtime database user owns the tables and could drop them. | Failed or unsafe deployments | Produce a reviewed, idempotent SQL script or EF migration bundle in CI and apply it as a deployment step. Use two database users: a **migration owner** (DDL) and a **runtime user** (data only). | ✅ Fixed (Module 13a): `--migrate` as a one-off deployment job with the owner account, which also sets the runtime account to data only (log tables append-only); CI attaches the idempotent `migrations.sql` for review; `/health/ready` waits for migrations. See [database-accounts.md](../operations/database-accounts.md) |
| P0-4 | **"Today" followed the server's clock.** On a UTC server, a Manila client's day would start at 08:00 local time, putting appointments and due dates on the wrong day. | Wrong figures | `Clients.TimeZoneId`; every "today" is calculated in the client's zone. | ✅ Fixed |
| P0-5 | **Crew medical records are sensitive personal information** (Philippine Data Privacy Act of 2012). No privacy controls are decided yet. | Legal and compliance | Decide and implement: encryption at rest; TLS to the database (`SSL Mode=Require`); **read-access logging** (who viewed which crew member's records; built in Module 12a); a retention and deletion policy; encrypted backups with tested restores. Involve the Data Protection Officer. | **Decision needed** |
| P0-6 | **No global error handling.** Failures returned empty 500 responses and weren't usefully logged. | Hard to support; possible leaks | Problem-details JSON for all errors, with a traceId that matches the log; generic 500 for crashes. | ✅ Fixed |

## 4. P1: before go-live

| # | Finding | Action |
|---|---|---|
| P1-1 | **Hosting topology undefined.** The frontend reaches the API through the Vite dev proxy, which doesn't exist in production. | ✅ Mostly fixed (Module 9): the API serves the built frontend from one origin; HSTS, CSP and other security headers are on. `AllowedHosts` and the token issuer are required and checked at start-up outside Development (platform hardening, Module 2). Still open: choose the cloud. |
| P1-2 | **Health check is liveness only.** | ✅ Fixed (Module 9): `/health/live` and `/health/ready` (database). |
| P1-3 | **No observability.** | 🟡 Module 9 added OpenTelemetry traces, metrics and logs (OTLP) and JSON console logs. Still open: choose the central store and set alerts on error rate and latency. |
| P1-4 | **Monthly readiness snapshots are not created.** The trend chart and "vs. last month" figures depend on them. | Scheduled month-end job, per client and in the client's time zone, safe to rerun. |
| P1-5 | **Source of truth for readiness is undefined.** `Readiness` and `AvailableForDeployment` are stored values, so a crew member could show "Ready" with an expired certificate. | Decide whether they are **calculated** from certificates and cases, or set manually under rules, before building data entry. Add optimistic concurrency (row version) for edits. |
| P1-6 | **No tests against a real database.** Query filters, constraints and dashboard SQL were verified by hand. | Testcontainers PostgreSQL tests in CI, with an automated **client-separation test** as a must. Add frontend unit tests (Vitest) and a few end-to-end tests (Playwright). 🟡 Real-database tests done (Module 13a): 17 tests on PostgreSQL 18 in CI, without Docker (a service container), including client separation; frontend tests remain (13b). 🟡 **Update 2026-12-23:** frontend unit tests (Vitest) in CI. End-to-end tests (Playwright) are still open. |
| P1-7 | **CI is build and test only.** | Add dependency vulnerability scanning (Dependabot, `npm audit`, `dotnet list package --vulnerable`), CodeQL and secret scanning, a missing-migration check, a container build, and staging and production deployment stages. 🟡 Container build (Module 9) and missing-migration check (13a) done. Scanning done 2026-12-21: `dotnet list package --vulnerable` and `npm audit` in CI, CodeQL, Dependabot, actions pinned by SHA ([development-workflow.md](../operations/development-workflow.md)). Open: secret scanning and branch protection (repository settings), deployment stages once the cloud is chosen. |
| P1-8 | **Production configuration.** | Validate required settings at startup; tune the database pool and timeouts; use a secret store (e.g. Azure Key Vault or AWS Secrets Manager); set up separate dev, staging and production environments. 🟡 **Update 2026-12-23:** settings checked at start-up, listing every problem at once ([platform-hardening.md](platform-hardening.md), Module 2). Pool and timeouts are documented in [database-accounts.md](../operations/database-accounts.md). Staging and production settings, shared Data Protection keys, image promotion and the deployment runbook are done ([environments.md](environments.md)). Open: the secret store and the hosting, which wait for the cloud choice. |
| P1-9 | **Frontend placeholders.** ~~The "12" notification count is hard-coded~~ (real since 2026-12-24; "Admin User" replaced by the real user in 10b). Search, the date range, filters and "View All" links do nothing. | Wire up or hide them before go-live. Add a React error boundary so one failing widget can't blank the page. 🟡 Error boundary done 2026-12-21 (app, page and request-detail tab levels); placeholders still open. |
| P1-10 | **Product naming.** The panel is titled "ImmunoCare AI Insights" but uses fixed rules. The header shows the SYNAPSE brand although ImmunoCare is independent of Synapse. | Rename the panel or add a note (important in a medical context); confirm the branding. |

## 5. P2: as usage grows

| Item | Reason |
|---|---|
| Per-client dashboard caching (30–60 seconds) | About 15 queries per page load; cheap protection against refresh bursts |
| Generate TypeScript types from the OpenAPI spec | Prevents the C# and TypeScript contracts drifting apart. ✅ Done 2026-12-23 with a drift check in CI; the SLA tab is the pilot, and other areas move over when touched |
| API versioning (`/api/v1`) | Safe changes once other systems integrate |
| Treat warnings as errors in CI | Keeps the build clean |
| Show "—" instead of "0.0%" compliance for a client without crew | Cosmetic |

## 6. Already production-grade

- **Architecture:** a clean layered architecture, with the dependency direction respected.
- **Client separation:** enforced on three layers and fails closed. `DatabaseStandardsTests` blocks any new table that breaks the naming, key, audit or client-separation standards.
- **Database rules:** constraints and indexes, with every index led by `ClientId` (except two on the append-only log tables, which filter the client in the query). All timestamps are stored in UTC, and audit fields are filled in automatically.
- **Configuration and access:** no secrets in the repository, and an allow-list CORS policy.
- **Frontend resilience:** request timeouts, cancellation, and clear loading, error and refresh states.
- **Accessibility:** screen-reader text and reduced-motion support.
- **Documentation:** every module has its own doc in [docs/modules/](../modules/README.md).

## 7. Recommended order

| Step | Contents |
|---|---|
| Done | P0-2, P0-4, P0-6 (with Module 8) |
| Built (awaiting review) | Module 9: Cloud-ready foundation. P1-2, most of P1-1 and P1-3, security headers, container image |
| Module 10a: Authentication (backend) | Built (awaiting review): own OIDC token server (OpenIddict), users, secure passwords, lockout, rate limits; every endpoint closed by default |
| Module 10b: Authentication (frontend) | Built (awaiting review): sign-in page, automatic token renewal, sign-out that revokes the user's tokens, the real user in the top bar, 8-hour session limit enforced |
| Module 11a: Roles and permissions (backend) | Built (awaiting review): permissions, standard roles per client, a permission on every endpoint, user administration API |
| Module 11b: Roles and permissions (frontend) | Built (awaiting review): menu and shortcuts by permission, "no access" page, Users & Roles screen |
| Module 12a: Audit and access logging (backend) | Built (awaiting review): change history of every record, access log of sign-ins and of who saw which crew data, append-only log tables, read-only audit API (part of P0-5) |
| Module 12b: Audit Log screen | Built (awaiting review): search the access log and the change history, "who saw crew member X" |
| Module 13a: Database foundation | Built (awaiting review): P0-3, the real-database part of P1-6, the missing-migration check of P1-7 |
| Module 13b: CI security and production configuration | The rest of P1-6 (frontend tests) and P1-7 (scanning), P1-8. **Built 2026-12-21 to 23** as the platform hardening and environments work. Still open: end-to-end tests, secret scanning and branch protection (repository settings), and the secret store (waits for the cloud) |
| Before go-live | P0-5 privacy sign-off, P1-1 hosting and backups, P1-4 month-end job, P1-9 and P1-10 cleanup |

## 8. Decisions needed from the dev lead or product owner

1. **Privacy (P0-5):** encryption approach, retention period (including how long to keep the change history, the access log and its IP addresses; see Module 12a), and whether the Data Protection Officer must sign off.
2. **Readiness source of truth (P1-5):** calculated or manually maintained.
3. **Hosting (P1-1):** cloud provider, managed PostgreSQL, single domain or separate API domain.
4. **Branding (P1-10):** keep "Synapse" in the header? Rename "AI Insights"?
5. **Roles (Module 11a):** confirm the four standard roles and their permissions, and whether roles without access to crew medical records should see crew names on the dashboard.
