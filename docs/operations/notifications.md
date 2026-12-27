# Notifications: running the outbox dispatcher

Every API instance runs a dispatcher that turns outbox messages into in-app notices ([how it works](../architecture/outbox-dispatcher.md)). It sends no email or SMS.

## 1. Settings

| Setting | Default | Meaning |
|---|---|---|
| `Notifications:Dispatcher:Enabled` | `true` | `false` stops this instance's dispatcher. Messages wait, and those older than the maximum age are never sent |
| `Notifications:Dispatcher:PollSeconds` | `10` | How often it looks. 1 or more |
| `Notifications:Dispatcher:MaxAgeHours` | `72` | Older messages are closed as `Expired` without telling anyone. 1 or more |

It is always off in the `Testing` environment.

## 2. Deploying it the first time

The version before the dispatcher can't read its notices: the bell would fail for a user who has one. So turn it on in two steps:
1. Run `--migrate`, then deploy the new version with `Notifications:Dispatcher:Enabled=false`. The migration closes all older messages as `Backlog`, so nobody is told about old events.
2. When no instance of the old version is left, set it to `true` (or remove the setting) and restart. Messages written since step 1 are sent, up to `MaxAgeHours` back.

With a single instance that is stopped before the new one starts, step 2 can be skipped.

**To go back to the version before**, first set `Enabled` to `false` everywhere, then remove the dispatcher's notices with the migration account, and deploy the old version. The messages stay finished, so they aren't sent again later.

```sql
DELETE FROM "InAppNotifications" WHERE "OutboxMessageId" IS NOT NULL;
```

## 3. What to watch

The metrics come from the meter `ImmunoCare.Outbox`. They hold message types and counts, never an id or a person.

| Metric | Meaning |
|---|---|
| `immunocare.outbox.processed` | Finished messages, by `type` and `outcome` |
| `immunocare.outbox.failed_attempts` | Failed attempts, by `type` |
| `immunocare.outbox.notices` | Notices written, by `type` |
| `immunocare.outbox.waiting` | Messages waiting, without the crew's |
| `immunocare.outbox.oldest_waiting_age` | The age of the oldest, in seconds |

The last two describe the whole database, so combine instances with **max**, not sum.

**Alert when:**
- `oldest_waiting_age` is over **15 minutes**: no dispatcher runs, or a message keeps failing;
- `processed` with outcome `Failed` goes up at all.

The dispatcher is not part of `/health/ready`: an instance that can't notify can still serve requests. When it can't reach the database it logs one warning, and one line when it works again.

## 4. Queries

The crew's messages (`CrewUpdateRequested`, `CrewReminderRequested`) wait on purpose; leave them out.

```sql
-- Waiting now
SELECT "Type", count(*), min("OccurredAt") AS oldest, max("Attempts") AS attempts
FROM "OutboxMessages"
WHERE "ProcessedAt" IS NULL AND "Type" NOT IN ('CrewUpdateRequested', 'CrewReminderRequested')
GROUP BY "Type";

-- Failed for good
SELECT "Id", "ClientId", "Type", "OccurredAt", "Attempts", "LastError"
FROM "OutboxMessages" WHERE "Outcome" = 'Failed' ORDER BY "Id" DESC;
```

| `LastError` | Meaning |
|---|---|
| `invalid-payload`, `unknown-payload-version`, `client-mismatch` | The message itself is wrong, and a retry fails again until the code is fixed. An unknown version usually means an older release is running beside a newer one |
| Anything else, e.g. `PostgresException 40001` | The error's type, with PostgreSQL's code. The log line with the message's id has the time |

## 5. Trying a failed message again

Fix the cause first. Then clear the outcome **and** `ProcessedAt` together (a check constraint refuses one without the other):

```sql
UPDATE "OutboxMessages"
SET "ProcessedAt" = NULL, "Outcome" = NULL, "Attempts" = 0, "NextAttemptAt" = NULL
WHERE "Id" = <id> AND "Outcome" = 'Failed';
```

A failed message left no notices, so this can't tell anyone twice. A message older than `MaxAgeHours` is closed as `Expired` instead of being sent.
