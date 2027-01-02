# Changelog

What changed in CliniMark and why, newest first. Git holds every line of every change; this file explains them in plain language, with the commit that delivered each one. The researcher's requests behind these changes, word for word, are in [docs/requests-log.md](docs/requests-log.md).

Database changes are in `src/CliniMark.Presentation/Migrations`, and each release that changes the database has a script in `deployment/`.

## 2027-01-02 (later): view a participant's page, pastel Progress window, sky blue terms (went live with the round below)

At the study lead's request:

- **Final round before going live.** Skip the case is disabled while a shape is drawn, like Not Visible/Abstract and Uncertain/Skip (it still works when the image fails to load). Overall Project Progress is light pastel blue instead of periwinkle. The Comments and Report a technical problem boxes are back to the column's full width and half their former height (the earlier change had halved the width by mistake).

- **View their annotation page** (admin participant page, opens in a new tab): a specialist's annotation page exactly as they see it, read-only. It shows the image they hold now, or else the one they would be given next, with their saved answers, their header Progress: M/N and their Progress window. Nothing is written: no lock is taken or refreshed, no time is recorded, and every save (answers, comments, label checks, skips, log out) is blocked with a note "Preview only: nothing is saved" (`previewMode.js`). The annotation endpoints refuse admins as well. No password is needed or seen: passwords are stored one-way and can't be read, and resetting them would lock participants out. A banner names whose page it is, with Exit preview. The image picking is shared with the real assignment (`MedDataRepository.NextFreeAsync`, `PeekProfessionalImageAsync`), so the preview shows what they would really get. The page's sub-views and tool icons now use full paths so it renders from the admin too.
- **Terms still to answer** (and those answered Not visible or Uncertain) are sky blue text with no highlight; only the current term is highlighted (red).
- **Progress window** in pastel warm colours: warm green for Clinician's Progress, warm blue for Overall Project Progress; the category list in the project block is blue too.

## 2027-01-02: Progress window for specialists (test site first)

At the study lead's request:

- **Buttons under the image.** Skip the case now sits right after Save and Next Term. Its old place, the bottom right corner, holds a new light blue **Progress** button. On mid-size screens the buttons are slightly tighter so they stay on one line; when they still don't fit beside Filters they wrap instead of covering it.
- **Progress window.** Progress opens a window that loads fresh each time (`Home/Progress`, `AnnotatorProgressService`):
  - **Your daily progress:** the medical terms the specialist answered each day, in their local time, drawn like the Overview's Annotation activity chart.
  - **Your annotations:** images, medical terms (one per image) and unique medical terms they annotated, and what remains in their filters (images they can still be given, the terms on them nobody has answered, and the distinct terms among those). An image counts once they answered all its terms, as on the participant page.
  - **The whole study:** images, medical terms and unique medical terms annotated and remaining, counted exactly as on the Overview and the Medical terms page, and the Overview's Progress by category chart with its Speciality / Modality / Body region list.
- Nothing in the window names or compares another participant. The image timer pauses while it is open. Students' pages are unchanged. No database change.
- **Third round, same day (went live).** The Progress button moved to the header in place of the old counter and reads **Progress: M/N**: M is the images the specialist completed, N is M plus the images still open to them in their filters (HomeController, `AnnotatorProgressService.CountsAsync`). Tutorial is filled red with white text. The label check is titled "Please confirm". The "full credit" under the image no longer names MedAnnotate: the dataset's note is shown as "Text shortened; image unchanged." (`CreditText`; the stored credit line and the export are unchanged, and the short note keeps the Creative Commons "changes made" notice). Terms still to answer (and those answered Not visible or Uncertain) are highlighted in light sky blue instead of mustard. On laptop and desktop screens the Comments and Report a technical problem boxes open at half the column's width under their own buttons, at the same height.
- **Second round, same day.** Only the note under the window's title remains; the other explanations are gone. The window is split into two coloured blocks, **Clinician's Progress** (green-teal: daily progress, their annotations, and their image order) and **Overall Project Progress** (the Overview's blue). "Unique medical terms" now reads "Distinct medical terms". **Your image order** shows the steps the study team set on their participant page, read-only, with the same counts, progress and "next new image comes from here" marker.

## 2026-12-30: retired categories, A to Z lists, Previous/Next from any list, answers by kind

At the study lead's request:

- **Two categories retired.** The speciality Obstetrics/Gynecology and the body region Whole Body are no longer offered anywhere (sign-up, Filters page, label check, admin filters). Their images (241 and 4 in the dataset) leave the study with `deployment/data-2026-12-30-retire-categories.sql`, the same way "Remove from study" works: nobody is given them, any lock is released, saved answers are kept, each image gets an admin-log entry, and "Restore to study" can bring one back. Participants' saved selections are unchanged; a retired value simply matches nothing. Admin filter lists now come from images in the study only.
- **Overview.** The "Things to check" card is gone. Progress by category lists values A to Z, with their proper names (CT and MRI, not "Ct" and "Mri").
- **A to Z everywhere terms are listed.** Every category list in the admin filters (Images, Medical terms, Analysis, a participant's Images by category, Image order, Images worked on), the Overview and Students charts, participants' selections (Participants and Students lists, participant profile, access card), the Responses page's Speciality and Modality lists (now with proper names too), the label check's added values, and the Medical terms table by default (other orders stay in its Order menu).
- **Menu.** Participants comes right after Overview.
- **Previous and Next from the Images list.** An image opened from the Images page (or from a term on Medical terms) steps through the same filtered list with Previous, Next and the arrow keys, shows "Image 12 of 230", and links back to the list at the right page.
- **Participant page.** Their saved term answers by kind (outlined, Not visible / Abstract, Uncertain) and the cases they skipped, each opening the matching answers or images. Images worked on now includes skipped cases, shows each image's body region and answer mix, and has its own filters (speciality, modality, body region, status, answers); Previous and Next on the image page follow the filtered list.
- **Medical terms: Not visible / Abstract and Uncertain.** A new "Answered as" filter lists the terms answered Outlined, Not visible / Abstract or Uncertain at least once, with those three counts at the top. A term now opens the Images page for that exact term with the page's filters (and the chosen answers), so its images can be stepped through.

Data script: `deployment/data-2026-12-30-retire-categories.sql` (no schema change; re-runnable).

## 2026-12-25: a number of images per step of the image order

At the study lead's request, each step of a participant's image order can say how many images they should annotate in it, for example "200 brain MRIs, then 200 gastroenterology CTs, then 300 histopathology ultrasound images of the chest".

- **Count.** A new box next to the three lists when adding a step, and on every step to change it later (blank means no count). A step with a count hands over to the next step once the participant has completed that many images in it; a step without a count lasts until nothing is left in it, as before. When every step is done, they continue with the rest of their selection as usual.
- **Several values per category, any combination.** Modality, Speciality and Body region each take several values when adding a step (tick boxes, as on the Images page). Any one, two or all three may be chosen; a list left at "Any" doesn't restrict the step.
- **How images count.** Only images the participant completes (every term answered) after the step was added count towards it, and each image counts once, towards the first step in the order that it fits and that hasn't reached its count. The participant page shows each step's progress ("37 of 200 done · 163 to go"), how many images are still left for them there, and which step their next new image comes from. The claim of their next image uses the same count.
- The same combination may appear twice only when at least one of them has a count ("100 brain MRIs, then 50 CTs, then 100 more brain MRIs"). Adding, changing the count of, moving and removing steps are all in the admin log.

Database script: `deployment/release-2026-12-25b-migrations.sql` (adds the nullable `Count` column to `ParticipantPriorities`; existing steps keep no count; nothing is removed or rewritten).

## 2026-12-25: Medical terms page, and students on a page of their own

- **Medical terms (new menu entry).** Every distinct medical term of the images in the study, counted once however many images list it (case and surrounding spaces ignored). The top of the page gives the number of unique terms matching the filters, how many are annotated (a specialist answered the term on at least one of its images), how many are not annotated yet, how many are annotated on all their images, and how many term–image pairs are answered. Speciality, modality and body region take several values each, as on the Images page; the list can also be narrowed to terms not annotated yet, annotated on some or on all of their images, searched, and ordered by most images, most still to annotate, or A to Z. Each row shows the term's images, how many are answered (outlined, Not visible, Uncertain, each image counted once) and how many are left, and links to the images listing it.
- **Students (new menu entry).** Everything about the medical students' cases is now on one page: their progress and progress by category, the students themselves (each linking to their own page), their activity and sign-ups, their locks (with Release), every group they saved (with a CSV download), and each image's student side (the image with the students' groups drawn on it and the student lock).
- **Every other page shows specialists only.** The Overview (progress, figures, warnings and charts), Images (no student column, filter or groups count), the image page (no student groups, student lock or student shapes), Locks, Participants (students are listed on the Students page), Responses (specialist answers only), Full data and Export no longer show anything about students. The results archive itself still holds every table, students' included, so nothing is lost from the exports.
- No database change.

## 2026-12-25: study balance, image order per participant, removing participants

At the study lead's request, five additions to the admin panel, so the team can steer annotation towards a balanced set:

- **Images: several values per filter, and the count at the top.** Speciality, Modality, Body region and both status filters now take several values each (any ticked value matches; the filters together must all match). Each opens a list of tick boxes with Select all and Clear (and a search when the list is long); closing the list applies it, so ticking several values costs one page load. The number of matching images now heads the page, with how many of them a specialist has done, how many are in progress and how many are not started. Paging keeps every ticked value.
- **Analysis (new menu entry).** Every combination of modality, speciality and body region among the images specialists can be given, measured against a goal the team sets (10 annotated images per combination by default, or all of a combination's images when it has fewer). The combinations furthest from the goal come first, then those needing the most images. Each row shows what is done, what is still needed, what is open, and which approved specialists have the combination in their selection; **Nobody** marks a combination no current clinician covers, so the team knows whom to recruit. Tiles count the combinations behind, the annotations still needed, the combinations with nothing annotated and those nobody covers. **Balance by category** shows each modality, speciality and body region's share of its goal, least covered first, marking as **Far behind** a value with nothing annotated yet or under half the typical share of its category. The analysis can be narrowed to some modalities, specialities or body regions, and to combinations with a minimum number of images.
- **Participant page: images by category.** For the categories the admin picks (the participant's own selection when none are picked), every combination with the images the participant completed, those still waiting for them, those done by others and those open in the study. Combinations outside their selection are marked as such, because they would never be given those images.
- **Participant page: image order.** The admin can set the order in which a participant gets images: a list of steps, each a modality, speciality and body region (any of them may be left as "any"). Each new image comes from the first step that still has an image for them, always within their own selection; after the last step they continue with the rest of their selection in the usual order. Steps can be added from a form or straight from the images-by-category table, moved up or down and removed; each step shows how many images it still holds for them, or that it is skipped because it is outside their selection or used up. An image the participant already has open stays theirs. Every change is in the admin log. Table `ParticipantPriorities`.
- **Participant page: remove from the study.** Closes the account and takes it off every admin list (participants, overview counts, analysis). The person can no longer annotate; signing in shows that the account was closed. The account itself is kept rather than erased (new access status `removed`), so the export codes of everyone else stay the same. Their saved work can first be moved to another participant of the same role: answers (with the receiver's name and details), earlier versions, own findings, label checks, image comments, time spent, and the lock on any unfinished image, which then stays reserved for the receiver. If both saved work on the same image nothing is changed, and the images are named. Without a receiver, the work stays in the data under "Removed account" and their images go back to the pool. The removal, with what moved, is in the admin log.

Database script: `deployment/release-2026-12-25-migrations.sql` (adds the `ParticipantPriorities` table and its grant; nothing is removed or rewritten).

## 2026-12-10: one outline for several terms

Clinicians reported that several terms of an image often mark the same area. At the study lead's request, an outline can now be reused instead of drawn again, with one green button at the top of the drawing tools, the same size as them. Its short name is always shown beside it, like a tool's name on hover, and changes the moment the first shape is drawn or the last one removed. Room is kept for the name, so the image moves a little left rather than the name covering the right-hand column (only on narrow, tablet-size windows is the image also a little smaller). Pointing at or clicking anywhere on the green area, icon or name, opens its list under the name. What it offers depends on what is on the image:

- **Same as…** (nothing drawn for the term in hand). The list holds the terms already outlined on this image. Choosing one puts its outline on the term in hand, ready to move, resize or change and save as usual. With nothing outlined yet, the button turns pale and the list says why.
- **Apply to…** (shapes drawn). The list holds the image's terms with no answer yet; several can be ticked. Ticked terms are marked in the description, the button shows how many (+2), and the save button becomes **Save for N terms**. One click saves the outline for all of them in one request: either every term is saved or none is. Each gets its own answer, listed under Saved terms, and can still be changed on its own. Only outlines are shared, never Not Visible or Uncertain.
- **On a saved term opened to change it**, the same button works too: copy another term's outline onto it once its shapes are deleted, or apply its outline to terms with no answer yet, even if the term itself is left as it was (it then gets no new version).
- **Where the outline came from.** Each answer records the term whose outline it reused (`OutlineCopiedFrom`):
  - the term it was saved with, when it was ticked under Apply to…;
  - the term chosen under Same as…, even if the outline was adjusted afterwards.
  The field is empty when the outline was drawn for that term, and drawing it again by hand clears it.
- **Where it shows.** `specialist_responses` and `answer_revisions` in the export have the new column (explained in its README). The admin image page shows "Outline from …" under the answer.
- **No double-counted time.** Copies saved through ticking have no drawing times, so the timing figures count each outline once.

Database script: `deployment/release-2026-12-10-migrations.sql` (adds the `OutlineCopiedFrom` column to `AnnotatedMedDatas` and `AnswerRevisions`; nothing is removed).

## 2026-12-10: "Photo" in the label check

- At the study lead's request, **Photo** is now one of the image modalities a specialist can choose in the label check: select **No** next to Image modality (or **Choose** when none is set) and search for it. It is a listed value, so everyone picks the same spelling, and it is not marked "added by a clinician".
- It is offered **only** there. The Filters page doesn't offer it, and the server refuses it as a filter: no image carries it yet, so a filter would find nothing.
- The answer is saved like any other label correction (`MetadataChecks`, export `metadata_checks`). The image's own modality is not changed, so filters and assignment stay as they are.
- The admin Overview's Label check card shows how many images specialists marked as Photo, whatever the spelling. At the end of the study, Photo joins the modalities.
- No database change.

## 2026-12-08: new registrations wait for the study team's approval

- At the study lead's request, a new sign-up (specialist or student) no longer starts annotating straight away. They can sign in, but see only a page saying the study team is reviewing their registration, with the images they asked for. Every other page sends them back there, and saves, study images and the image count are refused.
- The team's registration email is now titled "Approval needed: …". It shows how many images the person's choice covers, split by modality (for example "710 (X-ray 578, CT 132)"), and links to their admin page. If the team has already decided by the time the email goes out, it says so.
- The participant's admin page has an **Access** card. The team unticks any modality, speciality or body region the person shouldn't annotate, watches the count change, then chooses **Approve with these images** or **Reject registration**. "Email them about your decision" is ticked by default. A rejected person can still be approved later. For someone already approved, **Save image access** changes their images, and any image they hold outside the new choice goes back to the pool.
- The approved choice is a ceiling. It becomes the person's filters, and their Filters page offers only those options: they can narrow it but never widen it, and the server refuses anything outside it.
- Emails to the person: "Your access is ready" (listing their images) or "Your registration" (not accepted), sent one at a time within the email limits. A test site sends them to the study team instead, marked with whom they were meant for.
- The Participants menu shows how many registrations are waiting, the Overview shows a notice, and the Participants page has an Access filter. The Overview's counts of people with nothing left or out of reach leave out anyone without access.
- Everyone registered before this change keeps access, unchanged and with no limit (shown as "approved automatically"). Accounts made with `create-participants`, and admin accounts, are approved when they are created.

Commits `98bd356` and `7ec9300`. Database script: `deployment/release-2026-12-07-migrations.sql` (adds columns to `AspNetUsers` and `Notifications`; no new tables, nothing is removed).

## 2026-11-26: one comment box with a Save button

- The two boxes in the Comments panel ("On this term" and "On the whole image") were replaced, at the study lead's request, by one box with a small **Save** button. It's laid out like the technical-problem panel's Send now.
- The box holds the specialist's comment on the image. Save stores it at once and shows "Saved."; while there is unsaved text it says "Not saved yet." and Save is available. It can be written and changed at any time until Next Image, including after every term is saved, and it comes back after a reload. Clearing it and pressing Save removes it.
- Nothing typed is lost: text not yet saved is saved before Next Image or Log Out, Next Image stays on the image if that fails, and leaving the page asks first.
- Comments are no longer saved with each term. Saving a term sends no comment, and changing a saved term keeps the comment it was saved with. Comments saved with terms until now stay in the answers and in `specialist_responses`. New ones are in `ImageComments` (admin image page, "Comments"; export, `image_comments`; emails "Comment from … on image …").
- No database change: the `ImageComments` table went live earlier the same day.

## 2026-11-26: a comment on the whole image, and comments after the last term

- A specialist reported "unable to save comments" (problem report #19). He was right. Comments were saved only with a term's answer, so once every term of an image was saved, the comment box was switched off, with no explanation. The only way to add one was to reopen a term, which nothing pointed to. He had saved all three terms and wanted to comment before moving on.
- The Comments panel now has two boxes:
  - **On this term:** as before, saved with the term's answer. Once every term is saved, it explains how to comment on one of them: select it in the text or in Saved terms.
  - **On the whole image:** saved on its own when the specialist leaves the box, and before Next Image or Log Out. It can be written at any point until Next Image, including after the last term. It comes back after a reload, says "Not saved yet" or "Saved.", and leaving the page with unsaved text asks first. If it can't be saved, Next Image stays on the image and says why. Clearing it removes it.
- Opening Comments puts the cursor in the first box that can be typed in.
- Where it shows: a "Comments on the whole image" section on the admin image page, a new `image_comments` table in the export (explained in its README), and an email like other comments, sent once per saved version. Skip the case copies the comment into its copy of the discarded work.
- Server: `POST /MedData/SaveImageComment`, one comment per specialist and image, saved under the same lock as answers. It can't be changed after Next Image; sending the same text again is harmless.

Database script: `deployment/release-2026-11-26-migrations.sql` (adds one table; nothing is removed).

## 2026-11-26: time counts only while the clinician is working

- The time measured on each image now stops sooner when a clinician isn't working on it:
  - **One minute instead of three.** Counting stops after 1 minute without mouse, keyboard or touch use on the page, down from 3 minutes. A clinician called away to a patient adds at most 1 minute, not up to 3.
  - **Only while CliniMark is the window in use.** Counting stops as soon as another program is in front, even if CliniMark is still visible on screen beside it. The mouse merely passing over the page from another program doesn't count either. Switching back to the window counts as working, including with Alt-Tab.
- As before, nothing counts in a hidden tab, while the tutorial plays, or while the computer sleeps, and a break is never counted after the clinician returns.
- Time recorded before this change stays as it was. The admin time page and the README say how time is measured, and since when.

## 2026-11-26: images load through CliniMark's own address

- A specialist reported that the images never appeared on his hospital computer but did on his phone. He filed 11 automatic "Image did not load" reports on 2026-11-26, for six different images. The app and the images were fine: the images came from a separate address, the study's Azure blob storage. His hospital network or computer blocked that address, while his phone, on mobile data, was not behind it. Some hospital web filters block Azure storage as "online file storage".
- Pages now load study images through the app itself, at `/study-images/{image id}/{file}`. A network that lets CliniMark through lets its images through too. This covers the specialist and student pages, and the admin image page, image list and Full data link.
- Safety and load:
  - The route is for signed-in accounts only.
  - It fetches only the exact storage address the database holds for that image, and only when the file name matches, so it can't be used to fetch anything else. A wrong file name, an unknown image, an address outside blob storage, or a file missing in storage gives "not found". A storage error gives a gateway error, which the page reports as before.
  - Images are streamed, never held in memory. They're named by the SHA-256 of their bytes, so browsers keep them (`private, max-age=31536000, immutable`).
- Unchanged: the database still holds the storage addresses; exports and the image archive read from storage directly; images at any other address (such as the local samples) are shown as before.
- The images are the same files, and saved coordinates use the same pixel sizes (checked in a browser against the image straight from storage).

## 2026-11-24: the label check always shows in full, and a shorter sign-up page

- "Please confirm for this image" never scrolls now, whatever the window size. Before, it was capped at 45% of the column's height (72% while a label search was open). On laptop screens that cut it off, and images with sex, age or skin tone made it scroll. It now always takes its full height; the Saved terms and custom-annotation lists below it give way instead. Shorter screens get slightly tighter spacing, and the label search list is a little shorter there. Checked at 1920×1080, 1536×864, 1440×900, 1366×768, 1280×720, 1366×768 at 125% zoom and 1280×600, with the search closed and open.
  - With the search open on a window 614 px tall or less, the right column itself scrolls a little; the box is never cut.
  - The column also keeps 64 px clear at the bottom, up from 48, so Skip the case no longer covers the bottom of the lists.
- Sign-up page:
  - The two sentences under the title are gone ("Register with your institutional or workplace email address…" and "Your account password is personal…").
  - So is the line naming personal email services under the email field. A personal address is still refused, with that explanation in the error message.
  - Position and Workplace now say "(required)". Both were already required by the browser and the server.

## 2026-11-24: specialists can change a term they already answered

- Clinicians asked to be able to go back to a term after Save and Next Term. Selecting a saved term in the description now opens it to be changed, not just to look at. Its shapes and comment come back and can be edited. The answer can also change, between a drawing, Uncertain/Skip and Not Visible/Abstract; to make a drawn term Uncertain or Not visible, its shapes are deleted first. **Save changes** keeps the change and returns to the term they were on (or to Next Image when all are saved). **Cancel**, a new button that only shows then, leaves the term as it was. Leaving with unsaved changes asks first. The open term is outlined in the text, and saved terms say on hover that they can be changed.
- Saved terms are easy to find again:
  - Terms that can be selected (saved terms, and the current term while another is open) grow slightly and light up in their own colour under the pointer. Terms not reached yet stay as they are, because selecting them does nothing.
  - A **Saved terms** list under the Comments and Report buttons fills in as the specialist goes. It shows each saved term in the order of the text, with its answer (Outlined, Uncertain or Not visible), an Edit mark, and a count such as "3 of 5". Selecting a row opens that term, like selecting it in the text, and the open row says "Editing".
  - The open term is shown with a red tint and a thick underline.
  - Selecting the term already being drawn now does nothing. Before, it offered to throw the drawing away.
- Changes are possible until Next Image. After that the image is finished, and a change is refused as "no longer assigned".
- Nothing is lost. The answer row takes the new version, so every count, table and export uses the corrected answer. The version it replaced goes to a new table, `AnswerRevisions`, with when it was saved and when it was changed. The answer keeps its first save time, drawing timings and technical note. A repeated request (a retry) changes nothing.
- Admin image page: an answer that was changed shows "Changed n times by the specialist", which opens the earlier versions. Export: a new `answer_revisions` table, explained in the archive's README. Skip the case also copies earlier versions into its copy of the discarded work.
- Email notifications: a comment added or changed while changing an answer is announced like any other comment. A comment is never announced twice.
- Server: `POST /MedData/CorrectAnnotatedMedData` (`CorrectProfessionalAsync`) runs the same checks as a new answer, under the same lock.

Database script: `deployment/release-2026-11-24-migrations.sql` (adds one table; nothing is removed).

## 2026-11-24: Previous and Next through one participant's images

- An image opened from a participant's Images worked on list now has a bar above and below it: "Images worked on by <name> · Image 3 of 577", with Previous image and Next image buttons. They follow the same order as the list (current locks first, then the most recent saves), so all of one annotator's work can be checked without going back each time. The left and right arrow keys do the same, except while typing, in a dropdown or on the "Colour by" switch. The participant's name links back to their page.
- The bar stays after Remove from study or Restore. Images opened from All images look as before. An image that isn't in the participant's list says so.
- The previous and next image come from a light query that reads only that participant's answers and locks, so each step is quick. The participant page's list now breaks ties by image number, so both always agree.

## 2026-11-24: no false "Page error" reports from the end-of-series page

- Leaving the specialist page while it had no image (the end-of-series page, or "No images are available in your filters right now") logged a "Page error": "Cannot access 'custom' before initialization". The check that warns about unsaved work read the custom annotations, which are only set up when there is an image. Participants saw nothing and lost nothing, because there was no image to save and the browser went on to the next page. But each exit added a problem report and a notification email. The first 7 reports came on 2026-11-23, from two specialists choosing new filters. The check now works on pages without an image. The fault had been there since custom annotations were added on 2026-11-02. It surfaced now because participants were reaching the end of their filters.

## 2026-11-23: Progress by category tooltip shows the right row

- On the admin Overview, hovering over a bar in Progress by category showed the figures of another category. The chart lists categories one under the other, but the chart library looked for the bar nearest the pointer from left to right, so it picked whichever row's bar ended closest sideways. It now follows the row under the pointer. Checked in a browser on every row of all three lists, for specialists and students.

## 2026-11-23: sign-up asks for a workplace email, and speciality is required

- Sign-up accepts only institutional or workplace email addresses. Addresses at personal email services such as Gmail, Outlook, Hotmail, Yahoo, iCloud, GMX, web.de, ukr.net, mail.ru or Yandex are refused, both on the page before the confirmation and by the server. A list can't cover every service, so new registrations are still worth a glance. Existing accounts and accounts the study team creates are not affected.
- The "University or institution" field is now called Workplace, on the sign-up page, in the admin panel and in the registration email. The data and the export column keep the name `University`.
- The two yellow warnings on the sign-up page (write down your password; check your email carefully) are gone. The "Is this your correct email?" confirmation stays.
- Speciality is now required, on the sign-up page and on the Filters page, like image modality. Body region stays optional. Accounts saved before this with no speciality still see every speciality until they next save their filters.
- Fixed on the way: Razor always writes `data-` attributes, so the filter script now reads which lists are required from the attribute's value.

## 2026-11-23: time spent by each participant

- The Participants page has a new Time spent column, and each participant's page a Time spent tile. Selecting the time opens their time on each image: status, time, page openings, first opened and last worked, with a total that is the sum of the rows. It can be sorted by most recent or longest.
- The annotation page measures active time only. It counts while the page is the visible browser tab and the person has used the mouse, keyboard or touch screen in the last 3 minutes, so a page left open unattended stops counting. It pauses while the tutorial plays. Specialist and student pages both measure.
- The page reports its running total after the first second, every half minute, before Next Image, Skip the case, submitting or logging out, and when it is hidden or closed. Each report repeats the whole total, so a lost or repeated report never loses or doubles time. The server only starts counting on an image assigned to that person, and a total can never run faster than the clock.
- Work saved before measuring began shows an estimate, marked ≈. For each term it is the time from the term appearing to its save, at most 10 minutes a term, as saved with the answer. Terms answered without drawing aren't included.
- Last active now also counts time on image pages, including images that were skipped or opened without saving.

Database script: `deployment/release-2026-11-23-migrations.sql` (adds one table; nothing is removed).

## 2026-11-09: email notifications

- The study team gets an email for every new registration, with everything the person entered at sign-up.
- Every technical problem and every comment is emailed within about a minute: problems reported by participants, errors their pages logged automatically, and comments or technical notes saved with a term.
- An email when specialists have finished 100, 1,000, 2,500, 5,000, 7,500 and 10,000 images. Skipped cases and student work don't count toward these targets.
- A weekly report every Monday at 08:00 Berlin time. It covers overall progress, each clinician's sign-ins, active days, answers and finished images, progress by image modality, and the images finished that week.
- Sign-ins are now recorded (account id and time only), so the weekly report can say how often each clinician came in. They are counted from the day notifications are switched on.
- Emails go out through Azure Communication Services. Nothing is announced twice, and anything waiting is merged into the next email when the hourly sending limit is reached. A failed email is tried again until it goes through.

Database script: `deployment/release-2026-11-09-migrations.sql` (adds two tables; nothing is removed).

## 2026-11-07: tutorial video

- A new 3-minute tutorial, with a calm British male voice, covers the annotation workflow from the workspace onwards. It leaves out signing up and the student page. The file is `src/CliniMark.Presentation/wwwroot/videos/clinimark-tutorial.mp4`.
- It opens by itself the first time a participant reaches their annotation page, and they watch it to the end before starting. If it can't load, they can carry on and it opens again next time.
- A new Tutorial button, between Progress and Log Out, replays it at any time.

Database script: `deployment/release-2026-11-07-migrations.sql` (adds one column; nothing is removed).

## 2026-11-07: the project is now called CliniMark

The earlier name was already a trademark, so the project took a new name and logo. It changed everywhere in the app, its pages and exports, the code and the public addresses. Nothing about how the app works changed.

## 2026-11-06: ready for clinicians

Everything below went live together on 2026-11-06, the first version clinicians use.

**Signing up and choosing images**
- Self sign-up is open again, and no longer asks for clinical experience. Accounts from earlier imports keep their value; exports leave it empty when it is unknown.
- Image modality is required on the sign-up and Filters pages. Speciality and body region stay optional. Reason: modality matches a clinician's reading skill and is the most reliable label.
- The shared research access page and its password are gone. People go straight to sign-in; per-account lockout and rate limits stay.

**Annotating**
- New button, **Skip the case**, in the page's bottom right corner, level with the other buttons. A case outside the specialist's field reopens fresh for the next person and is never offered to them again. Anything they had saved on it moves out of the results into a kept copy (`ImageSkips.DiscardedWork`), so no annotation is destroyed.
- The three filter values in the top right box are bold red.
- When every term is saved but the labels aren't confirmed, the box turns yellow and the status line says so in bold red, because Next Image gave no clue why it was locked.
- Confirmed that an image is only ever held by one specialist at a time, with a test of 20 specialists asking at the same instant.

**Research data**
- Every drawn annotation is now also stored as a pixel mask (1 inside the shape, 0 outside), so segmentation models can be scored with Dice and IoU. Coordinates stay the original record. The mask is computed on the server: a pixel is inside when its centre is, shapes of one term are merged, and a contour that crosses itself is filled throughout. Masks are stored as COCO run-length encoding and download as PNG files from the Export page.
- New admin page, **Full data**: one row per image-text pair with everything known and collected, downloadable as CSV or JSON. Each label has its original value, the verdict and the submitted value in separate columns.

**Project**
- This changelog and the requests log.
- The image workflow moves the `latest` tag from master only, so a test image can be built from a branch.

Commits `8cfb5bc` and the commit adding this file. Database script: `deployment/release-2026-11-06-migrations.sql` (adds a table and columns; nothing is removed). For annotations older than masks, run the operator command `backfill-masks`.

## 2026-11-05: label check (`e1a7a47`)

Specialists confirm or correct each image's modality, speciality and body region (Yes, No, Can't tell). No opens a search of the study's labels, and a missing value can be added. Next Image waits until all three are answered. The dataset's own labels are never overwritten: `MetadataChecks` records what was shown and what the specialist said. Reason: the researcher wants this metadata to be reliable, and the labels were machine-predicted.

## 2026-11-03: series flow and first deployment

- `b1a2d61`: image modality comes first in the filters; clinicians are thanked at the end of a series and invited to choose new filters; the Filters page shows how many images a selection offers.
- `af7e60a`: filters use the dataset's display labels; each image shows its source and licence; saves retry automatically during a restart; the study team can create accounts from a CSV; sign-up can be closed. First version deployed on Azure.

## 2026-11-02: custom annotations (`b78a770`)

- New tool, Custom annotation: a specialist outlines a finding that isn't among the highlighted terms and names it, as many as they like.
- Every filter list became optional, so "microscopy" alone is enough. (Modality became required again on 2026-11-06.)
- Hovering on a button for two seconds shows a longer description.

## 2026-11-01: comments, problem reports and new look

- `46e5779`: Comments and Report a technical problem became panels that slide open beside the image. Problems can be sent at any time, even when the image or tools fail, and failed loads and saves are logged automatically. Session time limits were removed, so nobody is timed out while annotating. Each term is highlighted once, so no term is answered twice.
- `9642828`: drawing instructions moved into the term prompt; the original logo was added.
- `ccc08c4`: the app's look was refreshed, the sign-in pages rebuilt, and a show-password toggle added.
- `ba06ba1`: tests run before any image is built.

## 2026-10-31: first round of researcher changes

- `516ad06`: logo in the header, larger description box, wider side boxes, more visible rounded corners, a clearer delete mark, and a rotate cursor on the rotation handle.
- `f46f78c`: Filters gained search, Select all and Cancel and Return. Progress and Log Out moved to the top right, the drawing tools were renamed Boundary Box and Freehand Contour, tool names slide out on hover, and the magnifier was removed.

## 2026-10: admin panel and Azure readiness

Admin panel with progress charts, lock management and result export (`500528e`, `f634def`, `0721655`). Zoom to area and description reader (`b316022`). Export with every image file (`868b3dc`). Sign-up warnings and removal of stuck images (`2d71f24`). Images copied to storage at launch (`cc49960`). Upgrade to .NET 10 (`d530a5e`) and security updates (`9c77027`). Password reset command (`b1d67d6`). Azure fixes and container image build (`f54f1a8`, `ce4307e`). Sign-in rate limits (`8b76153`, `cbc119b`, `98418a0`). Faster annotation loading (`a930b79`, `61d2e3f`, `41ee4e3`, `c6fbf62`).

## 2026-07: tidying and documentation

Code clean-up and refactoring (`b8eb001`, `b27edf5`). README documentation and demo video (`743777f` to `333bb3c`).

## 2024-10 to 2025-03: the original app

Sign-in and registration with ASP.NET Identity, image and keyword data, the annotation page, cropping and the magnifier tool (`205c805` to `7529864`). Docker setup and the Excel data loader (`e29f102`, `134f5cb`). Shared access page (`6c8412c`). ORCID iD on accounts (`6072d11`). Student workspace (`3e9afe2`, `cf53aed`).
