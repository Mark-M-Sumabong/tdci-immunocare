-- Workforce Readiness, Module A2 (workforce-readiness.md, section 7).
--
-- What it does: adds two settings to every client, ReadinessTargetPercent (95) and ReadinessMarginDays (0), and an index
-- on CrewDeployments for "who joins soon". It changes no other value or grant, and does nothing when the migration is
-- already applied. Needs medical-request-renewals.sql first.
--
-- The normal way is `--migrate`. Take a backup first.
--
-- Generated with: dotnet ef migrations script --idempotent 20261229115241_MedicalRequestRenewals 20261229164828_WorkforceReadiness

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261229164828_WorkforceReadiness') THEN
    ALTER TABLE "Clients" ADD "ReadinessMarginDays" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261229164828_WorkforceReadiness') THEN
    ALTER TABLE "Clients" ADD "ReadinessTargetPercent" integer NOT NULL DEFAULT 95;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261229164828_WorkforceReadiness') THEN
    CREATE INDEX "IX_CrewDeployments_ClientId_Status_JoiningDate" ON "CrewDeployments" ("ClientId", "Status", "JoiningDate");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261229164828_WorkforceReadiness') THEN
    ALTER TABLE "Clients" ADD CONSTRAINT "CK_Clients_ReadinessMarginDays" CHECK ("ReadinessMarginDays" BETWEEN 0 AND 730);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261229164828_WorkforceReadiness') THEN
    ALTER TABLE "Clients" ADD CONSTRAINT "CK_Clients_ReadinessTargetPercent" CHECK ("ReadinessTargetPercent" BETWEEN 1 AND 100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261229164828_WorkforceReadiness') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261229164828_WorkforceReadiness', '10.0.16');
    END IF;
END $EF$;
COMMIT;

