-- Release 2026-12-25 (second): a step of a participant's image order can ask for a number of images ("200 brain MRIs").
-- Adds one nullable column, "ParticipantPriorities"."Count" (blank = no count, as every existing step is). Nothing is
-- dropped or rewritten; a step's categories keep their columns and now may hold several comma-separated values, which
-- needs no schema change. Every step is skipped when already applied, so the script can be re-run. The app's login
-- already has rights on the table (granted by release-2026-12-25-migrations.sql).
-- Apply AFTER deployment/release-2026-12-25-migrations.sql and BEFORE the new image runs (production refuses to start while
-- migrations are pending):
--   1. Back up the database.
--   2. psql "<production connection>" -v ON_ERROR_STOP=1 -f deployment/release-2026-12-25b-migrations.sql
--   3. Start a new Azure Container Apps revision on the new image and check the site.
-- Generated with: dotnet ef migrations script 20261225173610_AddParticipantPriorities 20261225201826_AddParticipantPriorityCount --idempotent

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261225201826_AddParticipantPriorityCount') THEN
    ALTER TABLE "ParticipantPriorities" ADD "Count" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261225201826_AddParticipantPriorityCount') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261225201826_AddParticipantPriorityCount', '10.0.14');
    END IF;
END $EF$;
COMMIT;


