-- Approvals queue, Module A2 (medical-request-actions.md, section 23): one index for the queue's Approved and Rejected
-- tabs, their counts and the tiles.
--
-- What it does: adds a partial index on MedicalRequestStatusHistory with the decisions on new requests. It changes no
-- data, grants no permission to any role, and does nothing when the migration is already applied. While the index is
-- built, the table can be read but not written, for a moment.
--
-- The normal way is `--migrate`. Take a backup first.
--
-- Generated with: dotnet ef migrations script --idempotent 20261227155153_OutboxDispatcher 20261228023841_ApprovalsQueue

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261228023841_ApprovalsQueue') THEN
    CREATE INDEX "IX_MedicalRequestStatusHistory_Decisions" ON "MedicalRequestStatusHistory" ("ClientId", "MedicalRequestId", "ToStatus", "ChangedAt") WHERE "FromStatus" = 'PendingApproval';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261228023841_ApprovalsQueue') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261228023841_ApprovalsQueue', '10.0.16');
    END IF;
END $EF$;
COMMIT;

