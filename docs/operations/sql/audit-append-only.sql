-- Append-only protection for the request journal (medical-request-audit-communication.md, A4, E8, Q2).
--
-- What it does, for the tables MedicalRequestEvents, MedicalRequestVersions and AuditIntegrityChecks:
--   1. makes sure each has the "PreventLogChange" trigger (the RequestJournal migration adds it; this re-adds it if an
--      owner dropped it), so no user, the owner included, can UPDATE or DELETE a row while the trigger is there;
--   2. takes UPDATE, DELETE and TRUNCATE away from the runtime role, as `--migrate` does (DatabaseMigrator).
--
-- It changes no data and grants nothing; it only removes rights and (re)creates triggers. Safe to run again.
--
-- Run as the migration account (the tables' owner), after the RequestJournal migration:
--   psql "host=... dbname=immunocare user=immunocare_migrator" -v runtime_role=immunocare_runtime -f audit-append-only.sql
--
-- To check afterwards:
--   SELECT tgname FROM pg_trigger WHERE tgname LIKE 'TR\_%\_AppendOnly' ESCAPE '\' ORDER BY 1;
--   SELECT table_name, privilege_type FROM information_schema.role_table_grants
--   WHERE grantee = :'runtime_role' AND table_name IN ('MedicalRequestEvents', 'MedicalRequestVersions', 'AuditIntegrityChecks');
--
-- An owner can still disable a trigger or drop a table: that is what the hash chain and the integrity check detect.

\set ON_ERROR_STOP on

BEGIN;

DO $$
DECLARE
    t text;
BEGIN
    IF to_regproc('"PreventLogChange"') IS NULL THEN
        RAISE EXCEPTION 'Function "PreventLogChange" is missing: apply the migrations first (AuditLogging and RequestJournal).';
    END IF;

    FOREACH t IN ARRAY ARRAY['MedicalRequestEvents', 'MedicalRequestVersions', 'AuditIntegrityChecks'] LOOP
        IF to_regclass(format('%I', t)) IS NULL THEN
            RAISE EXCEPTION 'Table "%" is missing: apply the RequestJournal migration first.', t;
        END IF;

        IF NOT EXISTS (
            SELECT 1 FROM pg_trigger
            WHERE tgrelid = format('%I', t)::regclass AND tgname = format('TR_%s_AppendOnly', t) AND NOT tgisinternal
        ) THEN
            EXECUTE format(
                'CREATE TRIGGER %I BEFORE UPDATE OR DELETE ON %I FOR EACH ROW EXECUTE FUNCTION "PreventLogChange"()',
                format('TR_%s_AppendOnly', t), t);
            RAISE NOTICE 'Created trigger TR_%_AppendOnly.', t;
        END IF;

        -- A trigger an owner disabled (ALTER TABLE ... DISABLE TRIGGER) is turned back on.
        EXECUTE format('ALTER TABLE %I ENABLE TRIGGER %I', t, format('TR_%s_AppendOnly', t));
    END LOOP;
END
$$;

REVOKE UPDATE, DELETE, TRUNCATE ON "MedicalRequestEvents", "MedicalRequestVersions", "AuditIntegrityChecks" FROM :"runtime_role";

COMMIT;
