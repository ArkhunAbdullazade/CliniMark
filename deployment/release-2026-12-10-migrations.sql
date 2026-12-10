START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210180011_AddOutlineCopiedFrom') THEN
    ALTER TABLE "AnswerRevisions" ADD "OutlineCopiedFrom" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210180011_AddOutlineCopiedFrom') THEN
    ALTER TABLE "AnnotatedMedDatas" ADD "OutlineCopiedFrom" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210180011_AddOutlineCopiedFrom') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261210180011_AddOutlineCopiedFrom', '10.0.14');
    END IF;
END $EF$;
COMMIT;

