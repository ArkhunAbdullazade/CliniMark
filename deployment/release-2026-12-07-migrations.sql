START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    ALTER TABLE "Notifications" ADD "Recipient" character varying(256);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    ALTER TABLE "AspNetUsers" ADD "AccessDecidedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    ALTER TABLE "AspNetUsers" ADD "AccessDecidedBy" character varying(450);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    ALTER TABLE "AspNetUsers" ADD "AccessStatus" character varying(16) NOT NULL DEFAULT 'pending';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    UPDATE "AspNetUsers" SET "AccessStatus" = 'approved';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    ALTER TABLE "AspNetUsers" ADD "AllowedBodyRegion" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    ALTER TABLE "AspNetUsers" ADD "AllowedModality" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    ALTER TABLE "AspNetUsers" ADD "AllowedSpeciality" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    CREATE INDEX "IX_AspNetUsers_AccessStatus" ON "AspNetUsers" ("AccessStatus");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211315_AddParticipantAccess') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207211315_AddParticipantAccess', '10.0.14');
    END IF;
END $EF$;
COMMIT;

