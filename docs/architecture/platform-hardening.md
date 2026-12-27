# Platform hardening (step 2 of the 2026-12-21 architecture review)

**Status:** Module 0 approved 2026-12-21 with the recommended answers (Q1 to Q7), including the two new dev dependencies (`vitest`, `openapi-typescript`). Module 1 (start-up tasks) built and committed 2026-12-21 (section 2.1). Module 2 (configuration checks) built and committed 2026-12-21 (section 2.2). Module 3 (Vitest) built 2026-12-21 (section 2.3). Module 4 (generated API types) built 2026-12-23 (section 2.4). Module 5 (frontend clean-up) built 2026-12-23 (section 2.5). Module 6 (verification) done 2026-12-23, browser check passed (section 2.6). **Platform hardening complete.**

This is step 2 of the review in [production-readiness-review.md](production-readiness-review.md). It covers the rest of the planned Module 13b (P1-6 frontend tests, P1-8 production configuration), the `AllowedHosts` part of P1-1, and frontend debt found in the review. No screen changes what it shows, and no permissions or grants change.

## 1. What the survey found

### 1.1 Start-up jobs (backend)

Four `IHostedService`s run in `StartAsync`, one after the other, **before the API starts listening**:

| Order | Job | Registered in | Skipped when |
|---|---|---|---|
| 1 | `StandardLookupRegistration`: purposes, requesting units, service types, packages | `Program.cs` | Testing |
| 2 | `SlaOutcomeBackfillRegistration`: SLA outcomes of ended requests | `Program.cs` | Testing |
| 3 | `SystemRoleRegistration`: standard roles and their permissions | `AuthenticationSetup.cs` | Testing |
| 4 | `SpaClientRegistration`: the frontend's OIDC client | `AuthenticationSetup.cs` | no redirect address configured |

Problems:
- **Start-up waits for them.** On a large database the backfill can take long, and a container platform may kill the instance for not answering its probes.
- **Not safe with two instances.** Two instances starting together run the same inserts at the same time. Today this only works because there is one instance and each job checks what is missing first.
- **Readiness doesn't know about them.** `/health/ready` checks only the database and migrations.
- **The order is spread over two files.** The roles must exist before users sign in, but nothing states that order.

### 1.2 Configuration (backend)

- **Already checked at start-up:** the connection string, the attachment storage provider, `MinDaysBeforeJoining` and `MaxReschedules` (all `throw` in `DependencyInjection.cs`), and the token certificates outside Development.
- **Not checked:**
  - **`AllowedHosts` is `*`.** Any `Host` header is accepted.
  - **`Authentication:Issuer` is optional.** When it is empty, the token issuer is taken from the request's address. Together with `AllowedHosts: *`, that means a request with a forged `Host` header gets tokens with a forged issuer.
  - **Address settings aren't checked:** `Cors:AllowedOrigins` and the SPA redirect addresses aren't checked for absolute HTTPS addresses outside Development. A typo is found only when sign-in fails.
- **No common pattern.** Some settings use `IOptions`, others are read once with `Get<T>()` and checked by hand.

### 1.3 Frontend

- **No tests.** There are 28,500 lines of TypeScript and React with no test runner.
- **The API types are written by hand.** There are 91 files of exported types, and nothing checks them against the API. The API's OpenAPI description is already good: 72 endpoints and 164 types, with only 3 success responses that have no described body (223 `ProducesResponseType` attributes).
- **Duplicated code:**
  - The "refresh when the user comes back" code is copied between `useSla.ts` and `useProcessTracking.ts`. The two copies are identical apart from names, and `useSla` imports its constants from the Process Tracking hook.
  - Three `SectionFailed` components: `DocumentsTab.tsx`, `processTracking/sections` and `sla/sections`.
- **One 784 KB JavaScript bundle.** Every page, including the create wizard and administration, loads at first visit.
- **The router is hand-written** (`routes/appRoute.ts`, 98 lines). It is small, tested by use, and adding a router package would be a new dependency. **No change proposed.**

## 2. Modules

| Module | What | Main files |
|---|---|---|
| 0 | This design | this file |
| 1 | Start-up tasks: one ordered runner, in the background, with a database lock and readiness | `Api/Hosting/StartupTasks*.cs`, `HealthEndpoints.cs`, the four registrations |
| 2 | Configuration checked at start-up; `AllowedHosts` and `Issuer` required outside Development | `Api/Hosting/ConfigurationChecks.cs`, settings classes, `appsettings*.json`, `docs/operations` |
| 3 | Frontend test runner (Vitest) and the first tests, run in CI | `frontend/package.json`, `vitest.config.ts`, `*.test.ts`, `ci.yml` |
| 4 | API types generated from OpenAPI, with a drift check in CI, piloted on the SLA tab | an integration test that writes `openapi.json`, `frontend/src/api/generated/`, `ci.yml` |
| 5 | Frontend clean-up: one refresh-on-return hook, one `SectionFailed`, pages loaded on demand | `useSla.ts`, `useProcessTracking.ts`, `App.tsx`, `main.tsx` |
| 6 | Verification: full test run, browser check, docs, readiness review | docs |

### 2.1 Module 1: start-up tasks

- **One runner.** A new `StartupTaskRunner` (a `BackgroundService`) runs the four jobs in one fixed order: roles, OIDC client, lookups, SLA backfill. The roles come first because sign-in needs them. Each job becomes an `IStartupTask` with a name. Behaviour inside each job does not change.
- **In the background.** The API starts listening at once. `/health/live` answers immediately.
- **Readiness.** A new `startup-tasks` check, tagged ready, makes `/health/ready` answer 503 until the runner has finished, so a load balancer doesn't send users to an instance whose roles aren't in step yet. A job that fails is logged as an error, and the instance still becomes ready, as today (Q2).
- **A database lock for two instances.** The runner takes a PostgreSQL session advisory lock (`pg_advisory_lock`, one fixed key) on its own connection and holds it while the jobs run. A second instance waits for the lock, then runs the jobs itself. They only add what is missing, so its run changes nothing. No new table, no new dependency.
- **Stopping.** The runner is cancelled with the host's stop token. The lock is released when its connection closes.
- **Waiting for the database.** Before taking the lock, the runner checks that the database is reachable and has every migration (the readiness check's own test). Until it does, the runner retries every 10 s and logs a warning once. So a version deployed before its `--migrate` runs its tasks as soon as the migration is applied; before, they failed once and only ran again at the next restart.
- **Tests.**
  - Integration tests: the running order of the real tasks; the order under the lock; a failing task doesn't stop the next one; retries while the database is down; stopping ends the wait; and `/health/ready` answers 503 while a task runs and 200 after, with `/health/live` answering at once.
  - Database tests: a second instance waits for the lock until the first releases it; stopping ends the wait; and no pooled connection keeps the lock.

**Built 2026-12-21.**
- New files: `Api/Hosting/StartupTasks.cs` (`IStartupTask`, `StartupTaskRunner`, `StartupTaskStatus`, the readiness check), `Application/Abstractions/IStartupLock.cs` and `Infrastructure/Persistence/PostgresStartupLock.cs` (key `0x494D4D554E4F5354`).
- The four jobs are now `IStartupTask`s. Their work and their error messages are unchanged; `IsEnabled` replaces the old early return.
- `Program.cs` and `AuthenticationSetup.cs` no longer register hosted services; `AddImmunoCareStartupTasks()` registers all four in one place.
- Checked on the dev API: `/health/live` answered 200 at once, and `/health/ready` answered 503 until the four tasks finished (about 1.2 s), then 200.
- While the tasks run, every readiness probe logs one `fail:` line from the health-check service. That is the framework's normal logging for an unhealthy check, the same as when the database is down.

### 2.2 Module 2: configuration checks

- **One place.** A new `ConfigurationChecks` runs at start-up of the web host only, not `--migrate` or the other commands. It collects **all** problems and stops start-up with one message that lists them; it never prints values. The existing `throw`s move there, with their messages unchanged.
- **New rules outside Development and Testing:**
  - `AllowedHosts` is set and is not `*`.
  - `Authentication:Issuer` is set, and is an absolute `https` address.
  - Every `Authentication:SpaClient` redirect and post-logout address is an absolute `https` address.
  - Every `Cors:AllowedOrigins` entry is an absolute `https` origin without a path. The list may be empty, because the bundled frontend is the same origin.
- **Everywhere:** the existing number checks, and every configured address must parse.
- **Settings files:** `appsettings.Development.json` gets `"AllowedHosts": "localhost"`, and `appsettings.json` loses `"AllowedHosts": "*"`.
- **Docs:** the deployment doc lists the required settings.
- **Tests:** unit tests for each rule, plus one integration test showing that start-up fails with the combined message.

**Built 2026-12-21. Changes from the design above:**
- **The existing checks stay where they are.** The number checks and the file storage check stay in Infrastructure, because moving them would take them away from `--migrate` and the database tests, which use Infrastructure without the API. The certificate loading stays in `AuthenticationSetup`.
- **`ConfigurationChecks` also covers** the connection string and whether the certificates are set. That way, a fresh environment with nothing configured gets the whole list in one message, not one error per start.
- **It runs for every command except `--migrate`**, before the services are built: the web host, `--check-database`, both seed commands and `--create-user`. They use the same settings as the API.
- **No trailing-`/` rule on the issuer.** `AuthenticationSetup` already adds the `/` itself; an existing test caught the wrong rule.
- **Files:**
  - `Api/Hosting/ConfigurationChecks.cs`, called first in `Program.cs` after the `--migrate` branch;
  - the two `appsettings` files;
  - [configuration.md](../operations/configuration.md), the new settings reference;
  - `ConfigurationCheckTests.cs`, with 21 tests.
- **Checked on the dev API:** it starts and becomes ready, the Vite proxy still reaches it, and a request with a forged `Host` header gets 400.

### 2.3 Module 3: Vitest

- **Dependency:** `vitest`, as one new **dev** dependency (Q3). No DOM library yet.
- **Scripts:** `npm test` (`vitest run`); CI runs it after lint.
- **First tests cover the pure helpers with real logic:**
  - `trendChartGeometry.ts` (gaps, the 0–100 scale);
  - `slaText.ts`;
  - `utils/zonedDateTime.ts` and `utils/format.ts`;
  - `routes/appRoute.ts` (`readRoute` and `appPaths` both ways);
  - `api/apiError.ts`.
- **Where tests live:** next to the file as `*.test.ts`. The build ignores them.

**Built 2026-12-21.**
- **Dependency:** `vitest` 5.1.2, dev only. `npm audit` still finds 0 vulnerabilities.
- **Config:** `vitest.config.ts` runs `src/**/*.test.ts` in Node, with the time zone fixed to `Asia/Manila` (UTC+8, the users' zone), so date helpers are tested off UTC and give the same results everywhere.
- **Tests:** 47 tests in 5 files:
  - `trendChartGeometry` (10): scale, clamping, gaps, latest label, hover bands, a scale with no range, paths;
  - `slaText` (15): working days, variance signs, badge tones, insight texts (unknown key, the "then" form), month labels, averages;
  - `zonedDateTime` (9): both directions, midnight, the daylight-saving gap and repeat, unknown zones;
  - `format` (6) and `appRoute` (7): every route both ways, a trailing `/`, `?from=`, ids longer than nine digits.
- **Proof the tests can fail:** two helpers were broken on purpose (a percentage, a minus sign). Both were caught, then restored from git.
- **CI:** a `Test` step after `Lint` in the Frontend job, so it is part of the required Frontend check.
- **`npm test` runs `scripts/test.mjs`, not `vitest run`.** On Windows, Vitest started from a folder spelled with a lower-case drive letter ("e:\\...", as VS Code terminals often are) loads itself twice, and every test fails with "Cannot read properties of undefined (reading 'config')". Changing the folder or the root inside the config is too late. The script starts Vitest from the same folder with an upper-case drive letter; Linux and CI are unaffected.
- **Not covered yet:** `api/apiError.ts`. Importing it loads the sign-in session, which needs `window`. It gets its test with the first DOM tests (Q3).

### 2.4 Module 4: generated API types

- **Writing the description without a new NuGet package:** an integration test hosts the API in Testing, reads `/openapi/v1.json` and compares it with the committed `frontend/src/api/generated/openapi.json`. With `UPDATE_OPENAPI=true` it writes the file instead.
  - The document is mapped in Testing as well as Development. It stays off in production, as today.
- **Generating the types:** `openapi-typescript`, one new **dev** dependency with no runtime code (Q4), writes `frontend/src/api/generated/schema.d.ts`. `npm run api:types` regenerates it.
- **Drift check:** CI fails when the committed description or types differ from what the code produces, so a backend change that breaks the frontend's types fails the pull request.
- **Pilot:** the SLA tab's `types.ts` becomes aliases of the generated types. The other 90 files move over gradually as each area is touched (Q5); there is no big-bang rewrite.

#### As built (Module 4)

**The description.**
- `OpenApiDocumentTests` (integration) compares `/openapi/v1.json` with `frontend/src/api/generated/openapi.json`. The comparison uses indented JSON with LF line endings, so it gives the same bytes on every machine. `UPDATE_OPENAPI=true` rewrites the file.
- A second test checks that two reads give the same document.
- `OpenApiSetup.IsMapped` serves the description in Development and Testing only, and a test pins that rule for Staging and Production.
- The anonymous-endpoint review test lists `openapi/{documentName}.json` with that reason.

**Three corrections to the default description** (`OpenApiSetup`). They change the description only, never the API's behaviour. All three were found while piloting:
1. **Numbers are numbers.** ASP.NET Core describes every integer and decimal as "number or string", because it *accepts* numeric strings. The API always *sends* numbers, so the generated ids would have been `number | string`.
2. **The tab payloads are described.** A section's `data` is an `object`, so no payload (`SlaSummarySection`, `CostOverviewSection` and the rest) appeared in the description at all.
   - Every public `*Section` record in the Application layer is now added to the components, apart from the four wrappers that carry `object? Data`. They're found by convention, so a new tab is covered without any registration.
   - A test samples one payload from every tab.
3. **Nullable records stay nullable.** Schemas made outside an endpoint inline their nested records and drop `null` (`MoneyView? Actual` became a plain object). The C# nullability annotations restore it, per property and recursively. Endpoint schemas were already right (`oneOf: [null, $ref]`).

**The types.**
- `openapi-typescript` 7.13.0 is a dev dependency (approved in Module 0, Q4). `npm run api:types` writes `src/api/generated/schema.d.ts`.
- **Peer-dependency conflict:** the package declares TypeScript `^5`, and the project uses 6.0. A scratch-folder run showed that it works with 6.0 (6,147 lines, compiling cleanly). An npm `overrides` entry, `"openapi-typescript": { "typescript": "$typescript" }`, scoped to this one package, lets it use the project's TypeScript. `--legacy-peer-deps` would have switched peer checks off for every package. The install adds 25 transitive packages, with 0 vulnerabilities.
- `src/api/apiTypes.ts` provides:
  - `ApiSchemas`;
  - `Narrow<T, U>`, an API type with some fields narrowed (for example `kind: string` becoming a union of known values). It **fails to compile** when a narrowed field no longer exists or no longer fits the API's type;
  - `ItemOf<T>`.

**The pilot (Q5).**
- The SLA tab's `types.ts` is built from the generated types. Only `key` (`MilestoneKey`), `state`, `status`, `tone` and the countdown `kind` are narrowed.
- `StepTimeliness` and `DelayRisk` are derived from the API.
- No component changed.
- **Proof:** renaming `kind` in the generated file broke the build in two places (the type helper and the SLA mock data), and regenerating fixed it.

**CI.**
- The Backend job's tests fail when the committed description is stale.
- A new Frontend step, *Check the generated API types*, regenerates `schema.d.ts` and fails on any difference.
- After an API change, run the backend tests with `UPDATE_OPENAPI=true`, then `npm run api:types`, and commit both files.

**Not done (by design, Q5).** The other tabs' type files move over when each area is next touched. The section wrappers' `data` stays `unknown` in the generated types; each tab's own union (`SlaSection`) still maps `type` to its payload.

### 2.5 Module 5: frontend clean-up

- **One refresh hook.** A new `useRefreshOnReturn(enabled, refresh, lastLoadedAt)` in `src/hooks/` holds the focus and visibility logic and the constants. `useSla` and `useProcessTracking` use it; their rules (1 s debounce, no reload within 30 s) don't change.
- **One `SectionFailed`** in `components/feedback/`, used by Documents, Process Tracking and SLA. The text and the look don't change.
- **Pages loaded on demand.**
  - These pages get `React.lazy` with a quiet loading state: the create wizard, the request detail page, My Requests, Approvals, Users & Roles, and Audit.
  - When a chunk fails to load, usually because a new version was deployed, the page-level `ErrorBoundary` already catches it and offers "Try again". In that case it shows "Reload page" instead.
  - The goal is a first load under 300 KB of JavaScript. I'll measure before and after.
- The date formatter that exists twice was found to differ only in style ("02:30 PM" vs "2:30 PM"). It's **not merged here**, because merging it would change what screens show (Q6).

#### As built (Module 5)

- **Refresh hook.** `src/hooks/useRefreshOnReturn.ts` exports the hook and its two constants: `FOCUS_DEBOUNCE_MS` (1 s) and `FOCUS_MIN_AGE_MS` (30 s). `useSla` and `useProcessTracking` now call it. Nothing else imported the constants.
- **SectionFailed.**
  - `components/feedback/SectionFailed.tsx` takes the message and renders the same `role="alert"` paragraph as before.
  - Each tab keeps a one-line wrapper with its own text: Cost, Process Tracking, SLA and Documents. Documents says "Reload the page to try again", which the others don't, so the texts stay per tab.
- **Lazy pages.**
  - `App.tsx` loads these pages with `lazy()`, inside the page `ErrorBoundary`: create, detail, My Requests, Approvals, Users & Roles, and Audit (and, since IM-234, the submitted page).
  - While a page loads, a `Suspense` fallback shows `PageLoading`: an empty area with a screen-reader-only "Loading the page…".
  - The dashboard stays in the main bundle, because it is the first screen.
- **Failed chunk loads.**
  - `isChunkLoadError` (with tests) recognises the browsers' "failed to fetch dynamically imported module" messages.
  - For such an error the `ErrorBoundary` says that ImmunoCare was probably just updated, and offers "Reload page" at any scope.
- **Measurements** (`npm run build`, JavaScript only):

| | Main bundle, raw | Main bundle, gzip |
|---|---|---|
| Before | 820 KB (one file) | 220 KB |
| After | 568 KB | 162 KB |

  - The detail page (184 KB) and the other pages (8–24 KB each) now load only when they are first opened.
  - **The 300 KB raw goal is not reachable** with the current libraries. Minified, react-dom alone is 260 KB, oidc-client-ts 70 KB and i18next 52 KB: about 380 KB (99 KB gzip) before any app code.
  - The goal is therefore restated as **gzip size**: 162 KB now, against 220 KB before.
  - The largest remaining app piece is the screen texts. All of them are in the main bundle; `detail.en.ts` alone is 51 KB of source (Q8).
- **Library chunks (IM-234, 2026-12-24).** The Audit Trail and Communication tabs brought the main bundle to 588 KB and Vite's 500 KB warning back.
  - The detail page was already loaded on demand (261 KB), so splitting its tabs would not have helped: the main bundle was mostly libraries.
  - `vite.config.ts` puts the libraries in three chunks of their own: `vendor-react` (react, react-dom, scheduler; 189 KB), `vendor-auth` (oidc-client-ts, jwt-decode; 67 KB) and `vendor` (the rest; 87 KB). A release that changes only app code leaves them, and the browser's cached copies, unchanged.
  - The submitted page is now loaded on demand too. It shares the create wizard's panels, which had pulled the wizard into the main bundle.
  - Result: main bundle 145 KB (41 KB gzip); the first screen loads 488 KB in all (instead of 588 KB), and the warning is gone. The screen texts are still in the main bundle (Q8).

### 2.6 Module 6: verification

**Full test run, 2026-12-23, on commit `fb3c1c9`:**

| Suite | Result |
|---|---|
| Backend unit tests | 1,393 passed |
| Backend integration tests (including the OpenAPI drift check) | 480 passed |
| Database tests (PostgreSQL 18) | 193 passed |
| Frontend unit tests | 79 passed |
| Type check, lint, production build | clean |
| Generated API types (`npm run api:types`) | no difference |
| `npm audit` and `dotnet list package --vulnerable` | none found |
| CI, CodeQL and the release run on GitHub | passed. The release's production step fails by design until the `production` environment has approvers ([environments.md](environments.md) §9) |

**Dev API:** `/health/live` and `/health/ready` answer 200, and `/openapi/v1.json` is served in Development.

**Browser check (by the dev lead): passed 2026-12-23.**
- the dashboard loads;
- each lazy page opens with a brief loading state: create, request detail, My Requests, Approvals, Users & Roles, and Audit;
- the SLA and Process Tracking tabs reload after the window has been away for more than 30 s;
- nothing on screen differs from before.

**Readiness review.** Each problem the survey found (section 1) is fixed, apart from those listed as still open:

| Survey finding | Now |
|---|---|
| Start-up waits for the jobs; not safe with two instances; readiness doesn't know about them; the order is spread over two files | Fixed (Module 1) |
| `AllowedHosts: *`; optional issuer; addresses not checked | Fixed (Module 2) |
| No frontend tests | 79 unit tests in CI (Module 3). Component and end-to-end tests are still open |
| Hand-written API types | Drift check in CI; SLA tab converted (Module 4). Other areas move over when touched (Q5) |
| Duplicated refresh code and `SectionFailed` | Fixed (Module 5) |
| One 784 KB bundle | First load 568 KB raw, 162 KB gzip (Module 5). Splitting the screen texts is deferred (Q8) |

[production-readiness-review.md](production-readiness-review.md) has been updated for P1-1, P1-6, P1-8 and the P2 type generation.

## 3. Changes to existing behaviour (need approval)

1. **The API answers before the start-up jobs finish.** `/health/ready` answers 503 until they do. In development, the first seconds after a start may show data from before the jobs ran. While the database is down or migrations are missing, the jobs wait and retry instead of failing once (built in Module 1).
2. **Start-up fails outside Development when `AllowedHosts`, `Authentication:Issuer` or an address setting is missing or wrong.** A deployment that started before may now stop with a clear message. That is intended, but every environment's settings must be checked before the upgrade.
3. **The OpenAPI document is also mapped in the Testing environment.** It stays off in production.
4. **Lazy-loaded pages show a short loading state** on first visit. A failed chunk load offers "Reload page".

## 4. Open questions, with recommendations

| # | Question | Recommendation | Why |
|---|---|---|---|
| Q1 | Run the start-up jobs inside the API (background, with a lock) or move them into the `--migrate` deployment step? | **Inside the API, with the lock.** | Developers start the API without running `--migrate` when there is no migration, and role changes in code must still apply. The lock makes it safe with several instances, and readiness covers the timing. |
| Q2 | If a start-up job fails, should the instance stay not-ready? | **No: log the error and become ready, as today.** | Each job's failure is already designed to leave the API usable (old roles, missing backfill rows). Staying not-ready would turn one bad row into an outage of every instance. |
| Q3 | Which test dependencies? | **Only `vitest` now** (dev only); add `jsdom` and Testing Library in a later module, when the first component test is needed. | The code worth testing first is pure functions. Every dependency is a supply-chain item to watch. |
| Q4 | How to generate types: `openapi-typescript` (types only) or a client generator (generated fetch code)? | **`openapi-typescript`, types only.** | `apiFetch.ts` already handles tokens, errors and problem details. A generated client would replace that and add runtime code. Types alone catch drift with zero runtime cost. |
| Q5 | Convert all 91 type files now? | **No: pilot on the SLA tab, then convert each area when it's next touched.** | A big-bang rewrite touches every screen, and its value is mostly in the drift check, which the pilot already proves. |
| Q6 | Merge the two date formatters? | **Not in this module.** Decide the house style ("2:30 PM" or "02:30 PM") first, then merge in a small follow-up. | Merging changes what users see, so it's a product choice, not a refactor. |
| Q7 | Keep the hand-written router? | **Yes.** | 98 lines, five routes, no bugs found. A router package is a new runtime dependency for no current gain. |
| Q8 | Split the screen texts so each page loads its own (`detail.en.ts` with the detail page)? | **Not now; do it with the remaining i18n work (step 4).** | It would save about 45 KB raw (roughly 12 KB gzip) on first load, but it changes how every feature registers its texts, and a missing text would show a raw key. Step 4 touches those files anyway. |

## 5. Out of scope

- Privacy decisions (P0-5), the month-end snapshot job (P1-4), and hosting and cloud choice (P1-1).
- The outbox dispatcher (since built, 2026-12-28: [outbox-dispatcher.md](outbox-dispatcher.md)), RLS, the backend refactors (`MedicalRequest.cs` setters, duplicated store write paths), and the remaining i18n. These are steps 3 and 4 of the review.
