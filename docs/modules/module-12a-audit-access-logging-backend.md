# Module 12a — Audit and Access Logging (Backend)

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Backend: change history of every record, access log of sign-ins and of who saw which personal data, read-only audit API |
| **Depends on** | [Module 11a](module-11a-roles-permissions-backend.md) (permissions), [Module 10a](module-10a-authentication-backend.md) (sign-in) |
| **Next module** | [12b: Audit Log screen](module-12b-audit-screen.md), where an administrator can search the change history and the access log |

## 1. Purpose and decisions

- **Crew medical data is sensitive personal information** under the Philippine Data Privacy Act of 2012. The client must be able to answer two questions at any time: *who changed this record, and what did they change?* and *who has seen this crew member's data?* This module records both. It covers the logging part of P0-5 in the [production readiness review](../architecture/production-readiness-review.md).
- **Two logs, kept apart:**
  - **Change history** (`AuditLogs`): one row for every inserted, updated or deleted record, with the old and new values.
  - **Access log** (`AccessLogs`): sign-ins, failed sign-ins, lockouts and sign-outs, plus every screen that shows personal data, with the ids of the people shown.
- **Logs can't be changed.** The database refuses every `UPDATE` and `DELETE` on both tables, even from the application's own account. There is no API to change or delete an entry.
- **Fail closed for personal data.** If the access log can't be written, the data is not shown. The request answers 500 and nothing personal leaves the server.
- **A change and its history are saved together.** Both are written in the same database transaction, so they are saved together or not at all.

## 2. Change history

Every save of a record with audit fields (every business table) writes one `AuditLogs` row per changed record:

| Column | Contents |
|---|---|
| `OccurredAt` | When (UTC) |
| `ClientId` | The record's client |
| `UserId` | Who made the change; empty for the system (API start, command line, seeding) |
| `Action` | `Insert`, `Update` or `Delete` |
| `EntityType`, `EntityId` | Which table and which row |
| `Changes` | JSON with the values, e.g. `{"IsActive": {"old": true, "new": false}}` |
| `TraceId` | The request's trace id, to find the matching application logs |

The rules for `Changes`:
- **Insert** lists every value as `new`. **Delete** lists every value as `old`. **Update** lists only the columns that changed.
- **Passwords never appear.** `PasswordHash` is always shown as `"(changed)"`.
- **The bookkeeping columns** (`Id`, `CreatedAt`, `CreatedBy`, `ModifiedAt`, `ModifiedBy`) are left out, because the row already records when and by whom.
- **Within one save,** entries are written in the order deletes, updates, inserts. Replacing a user's roles therefore reads "removed VIEWER, added MEDICAL-OFFICER".

Not recorded as changes:
- **Demo data seeding** is skipped on purpose (thousands of fake rows).
- **The sign-in bookkeeping** (failed-attempt count, last sign-in) is a direct database update, not a tracked change. The access log records those events instead.

## 3. Access log

| Event | When | People shown (`SubjectIds`) |
|---|---|---|
| `sign-in.succeeded` | Correct password, account active | — |
| `sign-in.failed` | Wrong password (`Detail`: "Wrong password"), or an unknown email | — |
| `sign-in.refused` | Correct password, but the account is locked or inactive | — |
| `account.locked` | The fifth wrong password in a row locked the account | — |
| `sign-out` | The user signed out | — |
| `dashboard.viewed` | The dashboard was shown | `CrewMember`: the crew members named on it |
| `users.viewed` | The user list was shown | `User`: the users listed |
| `audit.viewed` | Someone read the change history or the access log (with the filter used) | — |
| `access.denied` | A signed-in user got 403 (`Detail`: route template and missing permission). Added with Create Medical Request, Module 3 | — |
| `crew.searched` | The Create Medical Request crew search ran (the search text is not logged). Module 3 | `CrewMember`: the crew members returned |
| `medical-request.viewed` | A medical request draft was opened. Module 3 | `CrewMember`: its crew member |

Every entry also records the user, the client, the IP address and the trace id.

- **"Who saw crew member X?"** is a single query: `GET /api/audit/access?subjectType=CrewMember&subjectId=X`. A GIN index keeps it fast on a large log.
- **The crew member ids stay on the server.** The dashboard query now selects each case's crew member id for the log, but it is not sent to the browser. The JSON the frontend gets is unchanged, and a test checks this.
- **Unknown emails are logged without a user or client.** They cannot belong to a client, so they stay out of every client's log and are visible only in the database. This stops a client from seeing which emails others tried.
- **New screens must log too.** Every future screen that shows crew data (Medical Requests, Crew Records, PEME, ...) calls `IAccessLog.RecordAsync` with the ids it shows, before it returns them.

## 4. Audit API

Both endpoints need the new permission **`audit.view`**. Only the **Administrator** role has it, and a test guards this. Both are limited to the administrator's own client.

| Endpoint | Filters | Answers |
|---|---|---|
| `GET /api/audit/changes` | `entityType`, `entityId`, `userId`, `from`, `to` | 200, 400, 403 |
| `GET /api/audit/access` | `event`, `userId`, `subjectType`, `subjectId`, `from`, `to` | 200, 400, 403 |

- **Paging:** newest first, `limit` 1–200 (default 50). For older entries, pass the answer's `nextBefore` as `before`. `nextBefore` is `null` on the last page. Paging by id is stable while new entries arrive.
- **Each entry includes the user's name** next to the user id, so a screen doesn't need a second call.
- **Reading the logs is logged** (`audit.viewed`, with the filter), so an administrator's searches are visible too.
- **A bad filter** (an invalid date, or a limit of 0 or more than 200) answers 400 and does not run a query.

## 5. Database

Migration `20261204124413_AuditLogging` adds two tables, a trigger function and two triggers.

| Table | Key | Indexes |
|---|---|---|
| `AuditLogs` | `bigint` identity | `(ClientId, Id)`, `(ClientId, EntityType, EntityId)`, `(ClientId, UserId)`, `OccurredAt`; check on `Action` |
| `AccessLogs` | `bigint` identity | `(ClientId, Id)`, `(ClientId, UserId)`, `(ClientId, Event)`, GIN on `SubjectIds` (`integer[]`), `OccurredAt` |

**The log tables are a deliberate exception to the [database standards](module-08-database-standards-clients.md),** and `DatabaseStandardsTests` lists them as such:

| Standard | Log tables | Why |
|---|---|---|
| Integer keys | 64-bit keys | Logs grow without limit |
| Audit fields | None | A log entry never changes, so it has nothing to audit |
| Foreign keys to the records | None | An entry must outlive the record it mentions (a deleted user's history stays) and must never block a change |
| Automatic client filter | None, `ClientId` may be empty | System events and unknown-email attempts have no client. Every reader selects the client explicitly (`AuditQueries`) |
| Indexes led by `ClientId` | `OccurredAt` and the GIN index are not | They serve retention clean-up and "who saw" searches. The client is still filtered in the query |

**Append-only:** the trigger function `"PreventLogChange"` raises error `42501` (insufficient privilege) on any `UPDATE` or `DELETE` of a log row. `TRUNCATE` is still possible for the table owner, so in production the application should not connect as the table owner. That belongs to Module 13 (separate migration and application accounts).

## 6. Files

| File | Purpose |
|---|---|
| `Domain/Auditing/AuditLog.cs`, `AccessLog.cs` | The two log records |
| `Application/Auditing/IAccessLog.cs` | Access event names, `AccessEntry`, `IAccessLog` |
| `Application/Auditing/IAuditQueries.cs` | Filters, paging and the read contract |
| `Application/Authorization/Permissions.cs` | New permission `audit.view` |
| `Infrastructure/Auditing/ChangeHistoryInterceptor.cs` | Writes the change history in the same transaction as each save |
| `Infrastructure/Auditing/AccessLogWriter.cs` | Writes access events at once, on its own connection; fails closed |
| `Infrastructure/Auditing/AuditQueries.cs` | Reads both logs for the current client, with paging |
| `Infrastructure/Persistence/Configurations/AuditLogConfiguration.cs` | Table rules and indexes |
| `Infrastructure/Authentication/UserAccounts.cs` | Logs sign-in outcomes |
| `Infrastructure/Dashboard/DashboardQueries.cs` | Selects the crew member ids shown (for the log only) |
| `Api/Controllers/AuditController.cs` | The audit API |
| `Api/Controllers/DashboardController.cs`, `UsersController.cs` | Log what was shown |
| `Api/Controllers/ConnectController.cs` | Logs sign-out |
| `Api/Authentication/CurrentUserMiddleware.cs` | Passes the IP address to the log |

## 7. Verification

- **Backend tests: 131 pass** (61 unit, 70 integration; up from 119).
  - The dashboard logs the crew members it shows, and their ids are not in the JSON.
  - When the access log fails, the dashboard answers 500 and no crew name is sent.
  - The user list is logged with the ids of the users listed.
  - Both audit endpoints answer 403 without `audit.view` and run no query.
  - Filters and paging are passed through; bad filters answer 400.
  - Reading the logs is logged, with the filter.
  - Only the Administrator role has `audit.view`.
  - The log tables have 64-bit keys, no foreign keys and no client filter, and are the only exceptions besides OpenIddict.
- **End-to-end against the development database: 25 of 25 checks pass.**
  - Setup: two throwaway users (a DEMO administrator and a DEMO viewer), created with the command line and signed in through the real sign-in page.
  - Change history:
    - The viewer's role history reads, in order: added VIEWER (command line, shown as system), removed VIEWER and added MEDICAL-OFFICER (administrator), then removed MEDICAL-OFFICER and added VIEWER (administrator).
    - Admin changes carry the administrator's id, name and a trace id.
    - Creating a user is recorded, with the password hash shown only as "(changed)".
    - Deactivate and reactivate show `true → false` and `false → true`, and list only `IsActive`.
    - The role sync at API start recorded the new `audit.view` grant as a system change.
  - Access log:
    - A wrong password, a successful sign-in, the dashboard view (with the crew members shown) and the sign-out were recorded for the viewer, each with the IP address.
    - "Who saw crew member X" found the viewer.
    - The unknown-email attempt is not in the client's log.
    - Reading the logs was logged with the filter.
    - Paging returned older entries without repeats.
    - The viewer got 403 on both audit endpoints.
  - In the database, `UPDATE` and `DELETE` on both log tables were refused by the trigger.
  - Afterwards the test users and their tokens were deleted, and the development logs were emptied.

## 8. Decisions needed

> **For the dev lead, product owner and Data Protection Officer:**
> 1. **Retention:** how long to keep each log. A common choice is the medical record's retention period for the change history, and 1–3 years for the access log. Nothing is deleted yet.
> 2. **IP addresses** are personal data too. Is storing them in the access log acceptable, and for how long?
> 3. **Who may read the logs:** today only the Administrator. Should a separate "Auditor" or "Data Protection Officer" role read them without being able to manage users?

## 9. Not in this module

| Item | Where |
|---|---|
| Screen to search the change history and the access log | 12b |
| Retention clean-up job (after the decision above) | After the decision, with the month-end job (P1-4) |
| Separate database accounts, so the application can't truncate the logs | Module 13 |
| Logging in screens that don't exist yet (Medical Requests, Crew Records, PEME, ...) | Each of those modules |
| Exporting the logs (e.g. for a Data Privacy request) | When needed |
