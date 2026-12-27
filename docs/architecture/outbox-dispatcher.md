# The outbox dispatcher

Built 2026-12-28. Commands write an outbox message in their own transaction (`OutboxMessages`, [lifecycle section 4](medical-request-lifecycle.md)). The dispatcher reads those messages afterwards and tells the right people **in the app**, in the header's bell. Running it is described in [notifications.md](../operations/notifications.md).

## 1. Scope

- **In-app notices only.** No email or SMS is sent, and no package was added.
- **Crew messages wait.** Crew members have no email address, phone number or sign-in, so `CrewUpdateRequested` and `CrewReminderRequested` are never picked up and keep showing "Queued": `TODO(crew-notifications)`.
- **Clinics are not told** by this: `TODO(clinic-integration)`. `ProcessedAt` means "the people were dealt with"; a clinic integration keeps its own record of what it delivered. Rows are never deleted, so it can still read them all.

## 2. Who is told

`OutboxRules.All` (Application, `Notifications/OutboxRules.cs`) lists every type. A unit test fails when a new event type is missing there.

| Message | Told | Notice kind |
|---|---|---|
| `MedicalRequestSubmitted` | Everyone who can approve the request, while it is still Pending Approval; never its requester | `RequestSubmitted` |
| `MedicalRequestApproved` | Requester, responsible person | `RequestApproved` |
| `MedicalRequestRejected` | Requester, responsible person | `RequestRejected` |
| `MedicalRequestScheduled` | Requester, responsible person | `RequestScheduled` |
| `MedicalRequestRescheduled` | Requester, responsible person, minus the change request's requester | `RequestRescheduled` |
| `MedicalRequestCancelled` | Same | `RequestCancelled` |
| `MedicalRequestEdited` | Same | `RequestEdited` |
| `MedicalClearanceRecorded` | Requester, responsible person | `RequestResultsUpdated` |
| `MedicalRequestCompleted` | Requester, responsible person | `RequestCompleted` |
| `MedicalRequestCheckedIn`, `MedicalRequestProgressUpdated` | Nobody: routine, and on the timeline | |
| `EscalationOpened`, `ApproverNotified`, `TeamBroadcast` | Nobody more: the command that wrote it already notified the same people in the app | |
| `CrewUpdateRequested`, `CrewReminderRequested` | Left waiting (section 1) | |

For every notice:
- the requester is who submitted the request, or who created it; the responsible person is the one assigned **now**;
- never the person who did it (the message's `CreatedBy`);
- never the requester of an approved change: `ApprovalDecided` told them already, which is why those three payloads carry `changeRequestId`;
- each person once, and only active users who can open the request **now**;
- the text names the event and nothing else. It never says an outcome, a reason, or that results were corrected.

## 3. How one message is processed

One database transaction, in a dependency-injection scope of its own:
1. Lock the oldest due message of a handled type with `FOR UPDATE SKIP LOCKED`.
2. Set the scope's client from the row. The usual client filters and the save guard apply from here. A payload that names another client is refused.
3. Older than the maximum age (72 hours): finish it as `Expired`, telling nobody.
4. Work out who is told, add the notices, set `ProcessedAt` and `Outcome`, and commit.

| `Outcome` | Meaning |
|---|---|
| `Notified` | At least one person has a notice |
| `NoRecipients` | Nobody was left to tell |
| `NotNeeded` | A type that tells nobody |
| `Backlog` | Written before the dispatcher existed; closed by the migration |
| `Expired` | Too old when a dispatcher got to it |
| `Failed` | Gave up; `LastError` has the code |

**Never twice.** The notices and the "finished" mark commit together, so a crash leaves both or neither. A unique index on `InAppNotifications` (`ClientId`, `OutboxMessageId`, `UserId`) refuses a second notice whatever the code does, and the foreign key includes the client.

**Several instances.** Every API instance runs a dispatcher. `SKIP LOCKED` gives each message to one of them, and a dead instance's lock ends with its connection. Two messages about one request can be handled out of order within moments; each text stands on its own.

**Failures.** The transaction is rolled back and the failure recorded separately. It is tried again after 30 seconds, 2 minutes, 10 minutes, 1 hour and 6 hours, then finished as `Failed`. A malformed payload, an unknown payload version or a client mismatch fails at once, because trying again can't help. `LastError` holds an error type, a PostgreSQL code or our own code, never a message, which could contain data. While the database itself is unreachable, no attempt is used up.

## 4. The backlog

Messages had been collecting since submissions were built. Sending them would have told people about requests finished long ago, so the `OutboxDispatcher` migration closes every unprocessed message as `Backlog`, except the crew's two types, before any dispatcher runs. The maximum age covers the same danger later, for example after the dispatcher was switched off for a week.

A future crew sender finds old crew messages still waiting and **must choose its own cut-off date**.

Migrating down removes the new columns and the dispatcher's notices, whose kinds the version before can't read, but leaves finished messages finished. For the same reason the first deployment has two steps ([notifications.md](../operations/notifications.md), section 2).

## 5. Payload versions

| Message | Version 2 |
|---|---|
| `MedicalRequestRescheduled`, `MedicalRequestCancelled`, `MedicalRequestEdited` | Adds `changeRequestId`, null when the change needed no approval |
| `MedicalClearanceRecorded` | `requestId`, `clientId`, `recordedBy`, `recordedAt`. The result, clearance, validity date and correction flag are gone |
| `MedicalRequestCompleted` | `requestId`, `clientId`, `crewMemberId`, `finalizedBy`, `finalizedAt`. The clearance, validity date and readiness are gone |

The dispatcher reads both versions. Older rows keep the payload they were written with.

## 6. Where the code is

| Part | Place |
|---|---|
| Rules, payload reading, retry times | `Application/Notifications/OutboxRules.cs` |
| Processing one message | `Application/Notifications/OutboxDispatcher.cs` |
| Metrics | `Application/Notifications/OutboxMetrics.cs` |
| Locking, reading and saving | `Infrastructure/Notifications/OutboxDispatchStore.cs` |
| Who can approve or open a request, shared with Communication | `Infrastructure/Tracking/RequestReaders.cs` |
| The background worker | `Api/Hosting/OutboxDispatcherWorker.cs` |
| The bell's texts and links | `frontend/src/features/notifications` |

**To add a message type:** add its rule; if it tells someone, add a `NotificationKind` and its text in `notifications/i18n/en.ts`; then add it to section 2 and the lifecycle table. A new kind can't be read by the version before it, so deploy it as notifications.md section 2 says.

**When a payload changes:** raise its `PayloadVersion`, and keep the ids the dispatcher reads (`requestId`, `clientId`, `changeRequestId`) readable in every version.
