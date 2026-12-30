-- Data change 2026-12-30: the study lead retired the speciality Obstetrics/Gynecology ("We will not consider it for our
-- research") and the body region Whole Body. The app no longer offers either value (sign-up, Filters page, label check,
-- admin filters); this script takes their images out of the study the way the admin's "Remove from study" button does:
--   * "ExcludedAt" is set, so nobody is given the image and it leaves every count, the Overview, Analysis and Medical terms;
--   * any specialist or student lock on it is released;
--   * saved answers, outlines, label checks and comments are kept (the image page shows them, and "Restore to study"
--     brings an image back);
--   * each image gets an admin-log row ("retire-category-remove-image") naming its category.
-- Participants' saved selections are not changed: a retired value simply matches no image any more.
-- No schema change. Re-runnable: images already out of the study are left alone. Prints what it found and did.
-- Apply after a backup:  psql "<connection>" -v ON_ERROR_STOP=1 -f deployment/data-2026-12-30-retire-categories.sql

BEGIN;

CREATE TEMP TABLE retired_images ON COMMIT DROP AS
SELECT "Id", "LockedByUserId", "LockedByStudentUserId", "IsAnnotated",
       CASE WHEN lower(trim(coalesce("Speciality", ''))) = 'obstetrics/gynecology' THEN 'Obstetrics/Gynecology' ELSE 'Whole Body' END AS category
FROM "MedDatas"
WHERE "ExcludedAt" IS NULL
  AND (lower(trim(coalesce("Speciality", ''))) = 'obstetrics/gynecology' OR lower(trim(coalesce("BodyRegion", ''))) = 'whole body');

SELECT 'images to remove: ' || count(*)
    || ' (Obstetrics/Gynecology ' || count(*) FILTER (WHERE category = 'Obstetrics/Gynecology')
    || ', Whole Body ' || count(*) FILTER (WHERE category = 'Whole Body') || ')'
FROM retired_images;
SELECT 'of these: done by a specialist ' || count(*) FILTER (WHERE "IsAnnotated")
    || ', locked now ' || count(*) FILTER (WHERE "LockedByUserId" IS NOT NULL OR "LockedByStudentUserId" IS NOT NULL)
    || ', with saved specialist answers ' || (SELECT count(DISTINCT a."MedDataId") FROM "AnnotatedMedDatas" a JOIN retired_images r ON r."Id" = a."MedDataId")
    || ' images (' || (SELECT count(*) FROM "AnnotatedMedDatas" a JOIN retired_images r ON r."Id" = a."MedDataId") || ' answers, all kept)'
FROM retired_images;

INSERT INTO "AdminActions" ("At", "AdminUserId", "Action", "MedDataId", "TargetUserId", "Details")
SELECT now(), NULL, 'retire-category-remove-image', "Id", NULL,
       json_build_object('category', category, 'releasedSpecialist', "LockedByUserId", 'releasedStudent', "LockedByStudentUserId")::text
FROM retired_images;

UPDATE "MedDatas" m
SET "ExcludedAt" = now(), "LockedByUserId" = NULL, "LockedAt" = NULL, "KeywordStates" = NULL,
    "LockedByStudentUserId" = NULL, "StudentLockedAt" = NULL
FROM retired_images r
WHERE m."Id" = r."Id";

SELECT 'still in the study with a retired category: ' || count(*) FROM "MedDatas"
WHERE "ExcludedAt" IS NULL
  AND (lower(trim(coalesce("Speciality", ''))) = 'obstetrics/gynecology' OR lower(trim(coalesce("BodyRegion", ''))) = 'whole body');
SELECT 'images in the study now: ' || count(*) FILTER (WHERE "ExcludedAt" IS NULL) || ' of ' || count(*) FROM "MedDatas";
SELECT 'accounts whose selection names a retired value: ' || count(*)
    || ' (of which Obstetrics/Gynecology is their only speciality: '
    || count(*) FILTER (WHERE lower(trim(coalesce("Speciality", ''))) = 'obstetrics/gynecology') || ')'
FROM "AspNetUsers"
WHERE ',' || lower(replace(coalesce("Speciality", ''), ', ', ',')) || ',' LIKE '%,obstetrics/gynecology,%'
   OR ',' || lower(replace(coalesce("BodyRegion", ''), ', ', ',')) || ',' LIKE '%,whole body,%';

COMMIT;
