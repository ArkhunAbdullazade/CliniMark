-- Data change 2026-12-30 (b): the study lead asked to bring back into the study the 6 images that a specialist had
-- already finished before Obstetrics/Gynecology was retired (data-2026-12-30-retire-categories.sql), filed under the
-- closest speciality that is still offered. Modality and body region stay as they are: the specialist who annotated them
-- confirmed both in the label check (one modality answer was "can't tell"), and all are values the app still offers.
-- Speciality chosen from word counts on each image's own text and terms (counts only, no text read):
--   263, 264 (Ultrasound, Pelvis; uterine mass)       -> Oncology
--   302      (CT, Pelvis; ovarian mass)                -> Oncology
--   665, 666 (CT, Abdomen; ovarian teratoma)           -> Oncology
--   364      (CT, Pelvis; pregnancy, no disease words) -> Emergency/Critical Care
-- What it does, per image, only if it is still out of the study with speciality Obstetrics/Gynecology:
--   * the image's speciality is changed and "ExcludedAt" cleared (like "Restore to study"); it stays done, so nobody is
--     given it again;
--   * the speciality copied onto its saved specialist answers is changed the same way, so exports agree;
--   * an admin-log row "restore-image" records the old and new speciality.
-- Label-check answers are left as given (they record the value the specialist was shown).
-- Re-runnable: images already back in the study are left alone. Prints what it found and did.
-- Apply after a backup:  psql "<connection>" -v ON_ERROR_STOP=1 -f deployment/data-2026-12-30b-restore-finished-obgyn.sql

BEGIN;

CREATE TEMP TABLE restore_images ("Id" int PRIMARY KEY, "NewSpeciality" text NOT NULL) ON COMMIT DROP;
INSERT INTO restore_images VALUES
    (263, 'Oncology'), (264, 'Oncology'), (302, 'Oncology'), (665, 'Oncology'), (666, 'Oncology'),
    (364, 'Emergency/Critical Care');

CREATE TEMP TABLE restoring ON COMMIT DROP AS
SELECT m."Id", m."IsAnnotated", r."NewSpeciality"
FROM "MedDatas" m JOIN restore_images r ON r."Id" = m."Id"
WHERE m."ExcludedAt" IS NOT NULL AND lower(trim(coalesce(m."Speciality", ''))) = 'obstetrics/gynecology';

SELECT 'images to restore: ' || count(*) || ' of 6 (done by a specialist: ' || count(*) FILTER (WHERE "IsAnnotated") || ')'
FROM restoring;

INSERT INTO "AdminActions" ("At", "AdminUserId", "Action", "MedDataId", "TargetUserId", "Details")
SELECT now(), NULL, 'restore-image', "Id", NULL,
       json_build_object('reason', 'finished before Obstetrics/Gynecology was retired; restored at the study lead''s request',
                         'specialityFrom', 'Obstetrics/Gynecology', 'specialityTo', "NewSpeciality")::text
FROM restoring;

UPDATE "AnnotatedMedDatas" a
SET "Speciality" = r."NewSpeciality"
FROM restoring r
WHERE a."MedDataId" = r."Id" AND lower(trim(coalesce(a."Speciality", ''))) = 'obstetrics/gynecology';
SELECT 'saved answers relabelled: ' || count(*) FROM "AnnotatedMedDatas" a JOIN restoring r ON r."Id" = a."MedDataId"
WHERE a."Speciality" = r."NewSpeciality";

UPDATE "MedDatas" m
SET "Speciality" = r."NewSpeciality", "ExcludedAt" = NULL
FROM restoring r
WHERE m."Id" = r."Id";

SELECT 'restored now: ' || string_agg(m."Id" || ' ' || m."Speciality" || ' / ' || m."Modality" || ' / ' || m."BodyRegion"
       || CASE WHEN m."IsAnnotated" THEN ' (done)' ELSE '' END, '; ' ORDER BY m."Id")
FROM "MedDatas" m JOIN restore_images r ON r."Id" = m."Id" WHERE m."ExcludedAt" IS NULL;
SELECT 'still in the study with a retired category: ' || count(*) FROM "MedDatas"
WHERE "ExcludedAt" IS NULL
  AND (lower(trim(coalesce("Speciality", ''))) = 'obstetrics/gynecology' OR lower(trim(coalesce("BodyRegion", ''))) = 'whole body');
SELECT 'images in the study now: ' || count(*) FILTER (WHERE "ExcludedAt" IS NULL) || ' of ' || count(*) FROM "MedDatas";

COMMIT;
