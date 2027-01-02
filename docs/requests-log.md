# Requests log

The researcher's requests for changes to the app, word for word, with the commits that delivered them. See the [changelog](../CHANGELOG.md) for what was done.

This is the researcher's side of the conversations with Claude Code, limited to requests about the app. Spelling is as typed, one email address has been removed, and the project's earlier name is replaced by CliniMark. The replies aren't here because they contain passwords and other private details; the study team keeps the complete logs privately.

## 2026-10-31: first round of changes

Delivered in `516ad06` and `f46f78c`.

**2026-10-31 16:10 UTC**

> create a new directory CliniMark_app in projects. I am a contributor to the following github repo https://github.com/ArkhunAbdullazade/CliniMark.git , and I want to be able to push and pull all the changes made to this repo from here. I also want to run and analyze this repo in all details.

**2026-10-31 19:32 UTC**

> I want the following modifications to be made to the app:
>
> 1. replace the name with the new logo which I placed in the CliniMark_app directory. Display it in the same place where the title was. Arrange the size and position nicely, naturally. 
>
> 2. increase the vertical width of the text box, so that it can fully fit on average 44 words. 
>
> 3. replace the text "Draw a rectangle or closed freehand outline around the current term. Drag a shape to move it; use its corner handles to resize, the round handle to rotate, and X to delete. Saved terms can be selected for review." with the following "Draw a rectangular boundary box or a free contour around the term in red. Zoom, move, resize, rotate, and delete as needed. "
>
> 4. Upon clicking on the zoom icon, no need to have "Enlarged area
> N× larger than on the page". 
>
> 5. Increase the horizontal length of two boxes on the right (Metadata box, and comments box) a bit, leave about 0.5 cm from the text box on the left. 
>
> 6. place Change Filter button into a red boundary, to make it more visible. 
>
> 7. all boxes must be with slightly more visible rounded corners (at the moment it is not that visible that they are rounded).
>
> Apply

**2026-10-31 19:51 UTC**

> Further modifications needed:
>
> 1. when A+ and A- are presssed, the size of the text box is changing too. It should not, only the font of the text inside should change, the size of the text box should remain fixed. 
>
> 2. For all the available text descriptions we have right now within CliniMark_app, make sure there is no empty lines between, all text must be in a single paragraph, not several paragraphs like. 
>
> Apply these

**2026-10-31 19:54 UTC**

> 1. upon drawing a boundary box or a contour, make X (delete sign) a bit larger. 
>
> 2. upon drawing a boundary box, and hovering over the top red dot for rotation, make the clockwise rotation sign appearing. Currently no icon changing happens when hovering on a red dot, which make a doctor unclear what it is for. It is for rotation, so rotation sign must apperar.

**2026-10-31 19:58 UTC**

> make the following text in red, and make it inclined (like ctrl + I): "Draw a rectangular boundary box or a free contour around the term in red. Zoom, move, resize, rotate, and delete as needed."

**2026-10-31 20:30 UTC**

> 1. place the "Draw a rectangular boundary box or a free contour around the term in red. Zoom, move, resize, rotate, and delete as needed." above the text description box. 
>
> 2. Change "Rectangle Mode" to "Boundary Box", and "Freehand Mode" to "Freehand Contour" 
>
> 3. increase a bit the size of the tools on the right of the image, at the moment they are a bit small in my opinion, must be a little bit larger
>
> 4. always make bold and in red the medical keyword coming after Annotate the current term: 
>
> 5.  upon clickin on a "Change filters" (change this to "Filters"), add Search and Select/Unselect all functionality for each of the filtering boxes, this must be according to the best practices. Also, add a button "Cancel and Return" next to "Save and Continue" (change to this). Finally, I don't want any descriptive text explaining inside the Filters, I wanna see only the filters themselves as they are now, no need for the following text "
>
>
> Image selections
> These selections apply whenever you open annotation work. Saved annotations stay available for matching images.
>
> Choose images to annotate
> Select at least one option in each list. You can select multiple options. Images must match a selection in all three lists.
>
>
> " 
>
>
>
> 6. Place "Change filters" button in the left corner, but on the same level as three bottons under the image.
>
> 7. place Log Out to the top right, instead of bottom right.

**2026-10-31 20:41 UTC**

> replace "Team progress in selected filters: 1/57" simply with "Progress: 1/57", and place it to the left of Log Out on top right, thereby releasing the bottom area it occupied earlier.

**2026-10-31 20:44 UTC**

> 1. All bottons under the image are way too below, lift them a bit. Also decrease the vertical width of the Comments box

**2026-10-31 20:59 UTC**

> 1. Now buttoms under the image are way to close to the image, leave a bit more space. 
>
> 2. move metadata box a bit down to make it start at the same level as the image text description box. 
>
> 3. add the following animation to each of the buttons on the right of the image: upon hovering on the icon, I want to see an animation which appears a text to the right of what this icon is doing (the same text which appears in grey box when hovered for 2 seconds), text being in White within Red rectangular box which now contains the text and the icon. When not hovered over the icon, only the icon is seen, as it is now. This must apply to all 4 icons next to the image. Let's try

**2026-10-31 21:12 UTC**

> 1. get rid of Magnifier tool, we don't need it any more. 
>
> 2. make the word chunk "term in red" bold and red in "Draw a rectangular boundary box or a free contour for the term in red. Zoom, move, resize, rotate, and delete as needed.". Also increase a little bit the font size of this sentences.

**2026-10-31 21:20 UTC**

> delete the following sentence on top "Draw a rectangular boundary box or a free contour for the term in red. Zoom, move, resize, rotate, and delete as needed." , then save the changes and push this final state of everything to the master branch,

## 2026-10-31 to 2026-11-01: comments, problem reports, prompts

Delivered in `46e5779` and `9642828`.

**2026-10-31 23:25 UTC**

> Change the following: 
>
> 1. currently Comments have a dedicated box which is always there in static. I want it to be more like a toggled button, upon hovering and/or clicking on which a box drops down in the animation, letting a user to type something. Similarly for the next point 2. 
>
> 2. We need a "Report a technical problem", located right next to Comments. Upon clicking on it, a user can type in an animated window what kind of problem they encountered. This window must appear in an animation similar to the Comments box, so that a user can type and see still the full page (namely, it should not open a separate window). Once done, obviously anything typed in Comments or Report a technical problem window must be saved in the database upon moving to the next medical keyword annotation. 
>
> 3. It is important that a medical term is highlighted only once in the text description, even if it appears several times. We need only one set of annotations per medical term, no duplicated work for a physician. 
>
> Now I wanna ask for your opinion on this app, both from the technical and design standpoint. I believe you understood what it is doing and why we developed it. Based on that, what critique and suggestions you have to make it better for clinicians to annotate and us to collect the data? We need to avoid any possible prblem which might prevent clinicinas from accurately doing annotations and us receiving those, alongside other data.

**2026-10-31 23:40 UTC**

> A few more changes: 
>
> 1. buttons to the right of the text box must be in red.
> 2. make text description box a bit larger, with text default font size also increased. 
> 3. "Describe a technical problem" is enough for the description within a window for Reporting a technical problem.

**2026-10-31 23:49 UTC**

> 1. Currently a problem report can't be sent if the page breaks. It can only be sent with a term answer. If the image doesn't load or the tools stop working, it's never sent. Add an image-level "report a problem" that always works, plus automatic logging of image-load and save errors to the admin dashboard.
>
> 2. we should never put any timing on any session, so no "expired session" for a clinciian, they can take their time while providing annotations.

**2026-11-01 00:20 UTC**

> A few more remarks: 
>
> 1. no need for this description "Send it now, or it is saved with your answer for this term."
> 2. change "Annotate the current term: right lateral incisor. Changes are not saved until you select Save and Next Term." to "Annotate the current term: right lateral incisor. Draw a rectangular boundary box or a free contour. Zoom, move, resize, rotate, and delete as needed."
>
> Once these changes are done, commit and push everything, including the original logo file as well

## 2026-11-01 to 2026-11-02: custom annotations and optional filters

Delivered in `b78a770`.

**2026-11-01 21:56 UTC**

> 1. bring buttons under the image a little bit down, not so close to the image, just a bit down. 
>
> 2. place Comment and Report a technical problem buttons next to each other, with the same window animation, just buttons located on the same line next to each other, not one under the other. 
>
> 3. Now an important new feature must be added: between the second and third button on the right of the image, add a new one, called "Custom annotation" with hover description "Additionally annotate and register any medical term not mentioned or nonhighlighted in the image description". Here the idea is that if a user clicks on this button, a contour anotation (like in a second button) must activated and once a user finishes drawing a contour, a small window above the contour must appear, for user to entering the text for what this annotation describes and submit it. A user must be able to register as many such custom annotations as he/she wants. We must register these new custom medical terms and their annotations alongside all other medical terms and annotations made for the image, but probably in a separate column in a database, called "Custom annotations". 
>
> Implement these

**2026-11-01 22:13 UTC**

> 1. fit the text "Report a technical problem" better inside the button, it's not visually appealing right now
>
> 2. For the sentence "Additionally annotate and register any medical term not mentioned or nonhighlighted in the image description" I meant to have it when a user hovers a cursor on a button for 2+ seconds, appearing in the similar way as all other buttons, this sentence being more like a detailed description of what this button does. The name of the button itself is only "Custom annotation"

**2026-11-02 01:48 UTC**

> a few more changes:
>
> 1. we should not make the selection of any of the options within each of three filter types we have required/compulsory, it all must be optional. Namely, a user can maybe only select "microscopy" in modalities, and all microscopy images will be ready for annotations, no need to force a user to select also a speciality and body region. Only if nothing is selected, ask to select at least one option from any of the filters. 
>
> 2. similarly how more detailed explanation appear upo hovering for 3+ seconds on a button for Custom annotation button, I want a similar thing to apply to all other buttons, based on the text we had earlier for such purposes.

**2026-11-02 02:04 UTC**

> 1. bring timing to 2 seconds for appearing box upon hovering 
>
> 2. Here are corrected text for some (keep others as they are):
>
> Zoom to Area: "Drag a box over the image to see it enlarged." 
>
> Not Visible/Abstract: "Click if you are certain that it is not possible to visually annotate the current medical term in this particular image"
>
> Uncertain/Skip: "Click if you are unsure whether you want to annotate this case, or whether the current medical term is present in the image at all, or of its exact location." 
>
> Save and Next Term: Nothing needed here 
>
> A+ / A− / expand: Nothing needed here too 
>
> Submit Annotations (student): Nothing needed here too

## 2026-11-02 to 2026-11-03: deployment

Delivered in `af7e60a` and on Azure.

**2026-11-02 20:57 UTC**

> Here is the situation: we are pretty much done with CliniMark_app and with preparing CliniMarkDatasets. Now we are left with the last stage, which is to deploy this application, load the dataset, and make everything ready for clinicians to start using the app and creating annotations. This is the big picture. Now we need to connect everything that needs to be connected and make everything work smoothly without any problems. I want to plan all of this. In particular, we have a Microsoft Azure account, and I have $200 in credits. Obviously, I want to host the application and the data, which are the medical images, the medical description, and the medical keywords. I want to understand now how to connect and link CliniMarkDatasets (in particular, the polished main data in the combined release directory within the CliniMarkDatasets directory) with the setup of the application we have at the moment.

**2026-11-02 22:47 UTC**

> 1. approved
> 2. a. I will
> b. Yes, both these emails
> c. our clinicians will join from all across the world, including USA, Germany, Austria, Azerbaijan, Turkey, etc. 
>
> 3. a. let's add this option later, not now. 
> b. let's keep the deployment scripts local for now, on my machine. We will create a private ops repo later.

**2026-11-03 00:08 UTC**

> A few remarks:
>
> Phace B: bring back 180 clinical photographs under a image modality label formatted as "Clinicinal photographs", but don't add these to the combined polished main data, keep it only inside NEJM. If we decide to add NEJM data in the future, we will add this one extra image modality to the filter as well. 
>
> Phace C: 1. apply all these changes and push to the master branch directly. I want this to be the final version of the app for now.  2, yes, I am ready. 3. yes, proceed like that

**2026-11-03 01:37 UTC**

> how is it going? 
>
> A few remarks and questions:
> 1. send me an email reminder to [email address removed] to upgrade to pay as you go before  a few days before Dec 2nd. 
> 2. I wanna understand how pricing will work every time we edit the app or data, and deploy changes? 
> 3. Do we have an option to make clinciians register and provide their info about speciality and institute they work, etc? Or we currently have only an option to provide email and password to each clinciian separately?

**2026-11-03 01:54 UTC**

> Accounts: let's keep it sign-up closed for now, we will most probably allow sign ups later, after testing the app. 
> Reminder: forget about it, no need to remind. 
>
> Question for you: 
> 1. can you just tell me what gate password is? why should I go myself into the file and delete the log file after?

## 2026-11-03: filter order and end of series

Delivered in `b1a2d61`. Point 4 is about the dataset, not the app.

**2026-11-03 01:51 UTC**

> 1. reorder filters into Image Modality first, Speciality second, and Body region third. 
> 2. Add the following feature: when a clinician completes all the images within the filters he/she selected, Congratulate - say thank you - and suggest to choose further new filters to annotate more images. Let them set up new filter values and continue annotation new series of images. Our goal is to guide clinicians to annotate as many images as they are capable of. 
> 3. Apply 1 and 2, and Update the app and push changes to master branch. 
> 4. let's further polish our polished_main_data (and importantly, register every time we polish it further, with by what principle we do that) - we will keep only those pairs which have speciality Score ≥ 0.9 (the 67.3%). Once these are filtered out, I wanna further polish it to exclude the following pairs: which fall into Body Regions being 1 and 2.
>  1. Caption has no anatomy word: we searched the article sentences that cite the figure. This is the weakest evidence: 3.9% of pairs. 
> 2. Nothing found anywhere: "Unknown": 7.6% of pairs.
>
> I believe this way we will leave only the pairs which have the highest possible accuracy across all three filters. Correct me if I am wrong and further polishing makes sense

## 2026-11-05: label check and test site

Delivered in `e1a7a47` and on the test site.

**2026-11-05 19:49 UTC**

> I'm thinking about adding the following feature to the CliniMark app. I want to give clinicians a task of evaluating whether the body region, the image modality, and the specialty are chosen correctly. If not, let them correct this so that this particular metadata that we collect is very reliable and correct. We need to think about the easiest way of doing this so that it's fast and simple, pretty much like:
> - Is this body region correct?
> - Is this specialty correct?
> - Is this modality correct? If yes, something like just click and "yes". If not, then either they have to type or have to be given a choice. Also, the second topic is that I want to brainstorm with you on all possible metadata that would be good to have about this. What we have is medical images, text, medical keywords, and hopefully annotations. In addition to these four main units, what kind of data and metadata would be the most meaningful to have in this medical context? We have specialty, body region, and image modality, but I want a full, comprehensive list of any kind of metadata that would be of any use to the doctors in the future or in the research.

**2026-11-05 19:53 UTC**

> what do you need from me, and what are the next steps?
> 1. I see your admin accounts. Create them for me and for our home, please.
> 2. I'm going to test the application now. I am working on one more feature to add, and then I'm going to test it.
> 3. Please remind me whether you have run any tests, what they were, what the results were, or exactly what tests you ran. Have a check, for example, of all the different filters, all the different images, and whether all the tools are working. Also check the logic and whether everything is registered correctly, the annotations and things.
> 4. I will upgrade the subscription closer to December 1 or 2.
> 5. I will do the housekeeping too.
> 6. I will decide about clinicians later, after I'm done with testing.

## 2026-11-06: corrections after testing

Delivered in `8cfb5bc`.

**2026-11-06 02:59 UTC**

> we have tested the test app, here are all the corrections to be made: 
>
> 1. Filter values in the top right box must be in bold RED, not black. 
> 2. currently when a user annotates all the medical keywords, but forgets to verify filter values, it's not clear why the next image is not clickable and what the problem is. We should maybe change the filling color of the filter box on top right, and also change to bold red "confirm the image modality, ...." part in the sentence under the text box, so that we kind of point the user to what is missing. 
> 3. in the logic of how CliniMark operates, one image-text pair gets assigned to a clician at once, and several clinicians can annotate pairs in parallel, but never the same pair (we need one set of annotations per pair from a single clinician). 
> 4. get rid of Research gate access page with it's password
> 5. in bottom right corner, on the same level with other buttons, we should add a new button called "Skip entire image", with description "Skip to the next image if the case is out of your speciality". Upon clicking on this button, thie current case receives on open status so that some other user can annotate it, while the next image case in the list appears for the current user. We don't expect any input (annotations and filter values) from the user on the skipped image case, it starts fresh for some other user. 
> 6. Needless to say, we must collect user inputs on whether assigned filter values for 3 filters are correct or not. We will use this later to compare with original values we had in the metadata and update accordingly if needed. 
> 7. in the admin panel, I want a new category called "Full data", which shows all the data currently collected and stored for already annotated case, like cases being in rows and columns being ALL the data we knew before plus collected from the user (e.g. text description, med keywords, annotation coordinates, submitted values for three filters separately, timing, ... ALL THE DATA WE HAD BEFORE AND ACQUIRED ALONG THE WAY ABOUT THE CASE (IMAGE-TEXT PAIR)". 
> 8. at the moment the logic for collecting annotations are via coordinates. Let's keep it this way, but I also wanna have an alternative way of saving these two: via pixel masks. Basically, as you know, the idea is that every pixel of the image gets assigned a 1 or 0 value depending whether it falls or not within and boundary of the annotation made by the clinician. The reason I need this is because later in the research I will use these anntoations to evaluate the performance of segmentation models on these images, and such evaluatiosn are typically done based on the masks and statistics such as Dice and IoU. Take this into account. 
>
> Let's work on these and I will need to test the performance on the test app again, once you're done. 
> Also, answer me in the end to one quick question: do you save in any file all of the app changes I have suggested to make since we cloned the CliniMark app from the beginning? I mean, do all changes get registered somewhere, so that we can always trace back all the changes we made to the app along the entire way?

## 2026-11-06: going live

Delivered in the release described at the top of the [changelog](../CHANGELOG.md).

**2026-11-06 14:34 UTC**

> 1. yes, add CHANGELOG.md to the repo as well, with our conversation logs. 
> 2. yes, add 3700 pairs to live, I confirm this, full data available to clinicians must be roughly 10K.
> 3. replace "Skip entire image" with "Skip the case", and place it on bottom right corner, at the same level as other buttons, just closer to the corner. 
> 4. "Image modality" filter must be (required), not (optional), others are optional. 
> 5. enable user registration/sign up page, with the following changes:
>  - no need to ask for Clinician experience, you can keep the rest. 
> - in Choose images to annotate, image modality filter must be required, others optional 
>
> make these changes, push to master branch, and we are ready to fully deploy the app. Deploy it, and again share all the credentials for me and Arhun. I will contact clinicians and share the link you provided, so that they can begin the annotation process. Obviously zero out / refresh tests I have done so far, we should start clean. 
>
> One last thing: we need two videos, one a short GIF-like one which we will share within emails, to make it look cool about our app. The second must be a full tutorial video, based on the best standards, which goes step by step over all the parts of the app, zooms in and out when needed, shows all functionality, and if possible of course, with naration with a nice voice in british english (if that's not possible, we can go without any voice, with only a demo video itself).

## 2026-11-07: tutorial video in the app

Delivered in the tutorial video and the first-visit tutorial.

**2026-11-07 UTC**

> Remarks: I like the longer 6-min video you prepared, can we change the following in it:
>  1. voice from female to male british access, with natural human voice (not robotic AI voice),
> 2. no captions needed, only audio voice
>  3. make the video a bit faster, so that it lasts 2-3 mins. Currently it is too slow and lengthy, too long pauses.
> 4. obviously, now that we have a new name for the app and project, replace it accordingly.
> Everything else in the video is really good, all functionality is illustrated clearly and pretty much I don't want anything to be changed, the entire workflow is exactly what I need. Only changes mentioned above are needed.
>
> Once you're finished, store the video both locally inside the app folder (you can push it to masters too as tutorial video), but also on my Azure cloud.
>
> Once the video is ready, add the following in the app itself:
> - the first time any clinician opens a web app after signing up, this tutorial video should appear. Upon starting a video, a user must watch it and then he/she is ready to do annotations.
> - between Progress N/M and Log Out buttons, we must place a new button called Tutorial, upon clicking on which this tutorial video starts, so that users can rewatch it if needed.

**2026-11-07 UTC, after trying the tutorial on the test site**

> 1. video is great, all good, only one correction: skip the part describing the user registration, hence after intro move directly to the app. Also, skip the last part for students. Keep the video length at 3 mins, but narrate a little bit slower such that even after skipping parts I mentioned above, we still have 3 mins but with slower more paced narration (currently it is too quick). Obviously update the video in the azure cloud and app. And push the app to master branch with all latest changes we had.
> 2. tried, everything works fine, all good
> 3. go live
> 4. once you're done with 1, make a shorter 30 second video like assembled cuts from this original video, including main points with annotation tools. This will be like a GIF which will be added to the emails sent to all annotators, integrated such that when email is openned, GIF starts playing right away.

## 2026-11-09: email notifications

**2026-11-09 UTC**

> can we add the following notification features to our CliniMark: I wanna receive email notifications on [email address removed] when 1. anyone registers (with full details), 2. any time 100- 1000- 2500 - 5000- 7500 - 10000 annotate images target is reached, 3. weekly progress report on how many and what was annotated already, including which clinicians and how often they entered the system and annotated images, 4. immideately whenever any technical problems or comments were registered

Decisions: emails are sent through Azure Communication Services; the targets count images finished by specialists.

## 2026-11-23: time spent by each participant

**2026-11-23 UTC**

> I wanna add one more important detail to the admin page: I wanna track how much time in total each annotator spent, in the Participants page when I click on the name of a annotator. Upon clicking on the amount indicated, I wanna see how much time they spent of each image case (obviously the total being the sum of these times per image). I want this to be tracked and every time I enter my admin page, I will be checking how much time each participant spent so far.

Decisions: only active time counts (the page is the visible tab and was used in the last 3 minutes); work saved before measuring began is shown as a marked estimate.

## 2026-11-23: sign-up page changes

**2026-11-23 UTC**

> We also need the following changes in the registration/ sign up page:
>
> 1. replace University or Institution to Workplace.
> 2. get rid of warnings "Write down your password. The app can't email you a reset link. Only the study team can give you a temporary one." and " Write down your password. The app can't email you a reset link. Only the study team can give you a temporary one."
> 3. for Email address, have a requirement to type only the institutional email address, not a personal (no gmail, hotmail, yahoo, or any of this kind, only institutional/workplace related email).
> 4. We must make the choice of Speciality in filters required too, not optional. Only Body Region can remain optional.

Decisions: both yellow warnings on the sign-up page were removed (the request quoted the password warning twice); personal email services are refused by a list of known providers; existing accounts keep working, and an account with no speciality still matches all specialities until its filters are next saved.

## 2026-11-23: Progress by category hover

**2026-11-23 UTC**

> in Admin page, first section of Overview, Progress by category - hovering over the statistical vertical bars doesnt' work well. Upon hovering on one bar for some reason other bar info is displayed. Give it a look

## 2026-11-24: technical problem reports

**2026-11-24 UTC**

> currently there are 7 technical problems reported, check them and explain and resolve

## 2026-11-24: Previous and Next image on the admin image page

**2026-11-24 UTC**

> one more feature we need to add to the admin page: when I click on a participant and any of the images he/she has annotated, in order to see another image and annotations, i need to return and click on another image. It would be nice to have smth like "Next Image" and "Previous Image" buttons available when I view any image annotated by a specific participant, in order to quicker check all the work done by a single annotator. Currently there is only "Source Article", Remove from study, and All images buttons. We should add next and previous image navigator somewhere on that same page. Implement and directly go live

Decisions: the order is the participant page's Images worked on list; the bar is shown above and below the image page, and the arrow keys step too; released straight to the live site as asked, without a test-site round.

## 2026-11-24: changing a term after saving it

**2026-11-24 UTC**

> several annotators asked for the following feature to be added to the main CliniMark annotation platform: clinicians want to have an option to return to any of the medical terms which needed to be annotated and correct them, after they have already annotated it. Currently once they are done with a term, they click on "Save and Next" and can't come back to any of the previous terms. I think we can resolve this by allowing to click on the medical terms that are selected for annotation in the text description, and upon clicking their earlier annotations should appear. What do you think ? Let's implement this on a testing site first

Decisions: selecting a saved term opens it for changes until Next Image; changes are saved with Save changes or dropped with Cancel; the answer row holds the current version and every replaced version is kept (AnswerRevisions); test site first.

**2026-11-24 UTC**, added to the same change:

> let's add also the following:
>
> 1. upon hovering on any medical keyword which is selected for annotation, it becomes highlighted and slightly increased in size, hence signifying that it is clickable.
> 2. in addition to 1, let's on the right side under the comments/technical reports buttons have also the annotated medical terms appearing one under another as they progress with annotation, with some way of signifying that an annotator can always click on them and come back to annotations they did before to edit them

Decisions: only terms that can be selected react to the pointer (terms not reached yet can't be opened); the list follows the order of the text and shows each answer with an Edit mark; still on the test site first.

## 2026-11-24: go live, the label check fits, and sign-up page changes

**2026-11-24 UTC**

> I like it, you can go live and apply these to the live demo too. Just please also make sure a small detail: "Please confirm for this image" metadata block on top right must not have any scrolling, all info must fit the fixed window block.

**2026-11-24 UTC**

> Also, on the registration page apply the following:
>
> 1. delete this part under the email address description sentence "Personal addresses such as Gmail, Outlook, Hotmail, Yahoo or iCloud aren't accepted."
>
> 2. make position and workplace required fields (not optional)

**2026-11-24 UTC**

> also get rid of the following description on sign up page "Register with your institutional or workplace email address. You can sign in immediately after registration.
>
> Your account password is personal. Don't share it with anyone."
>
> apply these changes directly to live platform

Decisions: the label check takes its full height and the lists below give way; Position and Workplace were already enforced, so they are now marked "(required)"; everything goes live in one release with the term-changing feature.

## 2026-11-26: images that don't open on one computer

**2026-11-26 UTC**

> currently there are a few technical reports in our live app. One of the annotators informed me that the images dont open on his computer, but open on the smartphone. What is the problem?

**2026-11-26 UTC**

> yes, serve images through CliniMark, and go live directly. Only make sure nothing breaks, and this change doesnt negatively affect anything

Decisions: images in blob storage load through `/study-images/{id}/{file}`, for signed-in accounts only, fetching only the address the database holds; nothing else changes; released straight to live as asked, after the test site.

## 2026-11-26: time should count only while the clinician is working

**2026-11-26 UTC**

> can you verify whether, currently, the way we track the time that an annotator spends on any of the images, we specifically track that the Trademark page is open and the clinician is working (versus when it might be in the browser tab, but the clinician is not particularly annotating or analyzing the image, but has the platform open)? In the latter case, we don't want the time to count. We only need the time to count while a clinician annotator is working on something, and not the time when the platform is open. Clinicians, in their free time, do those annotations, but then the patients can come, or they can go and leave the computer open. They might not be really annotating, but time Can you just verify how exactly it works at the moment?

**2026-11-26 UTC**

> yes, do both and go live directly

Decisions: the idle limit goes from 3 minutes to 1; time counts only while the CliniMark window is the one in use; switching back to it counts as working; time already recorded is unchanged.

## 2026-11-26: "unable to save comments"

**2026-11-26 UTC**

> one more technical error reported: no possibility to save the comment. Is it really true? resolve and go live

Decisions: true once every term is saved; a comment on the whole image is added beside the term comments (new table ImageComments) and the term box explains how to comment on a saved term; test site, then live; report #19 resolved after go-live.

**2026-11-26 UTC**, follow-up:

> no I don't like the way it is now, with two boxes appearing. It must be simple, one box where a annotator types a comment, and then click a small save button and that's it.

Decisions: one box with a Save button; it holds the specialist's comment on the image (ImageComments), saved at once; comments are no longer saved per term; unsaved text is still saved before Next Image or Log Out.

## 2026-12-07: new registrations wait for approval

Delivered in `98bd356` and `7ec9300`.

**2026-12-07 21:00 UTC**

> I wanna add the following change to how our CliniMark platform operate: When a new clinician/annotator registers and selects filters, I want first to receive an email and have an option to accept or reject the clinician, also to adjust his/her filters (just as an example, not to allow to annotate X-rays but leave only CT images), namely, to decide myself what images exactly I agree to let that clinician to annotate. Obviously I wanna see how many images are available to that clinician under the filters he/she selected. If I approve and adjust filters, only then platform opens to a clinician to begin annotations. Otherwise no access to the platform. Implement this, but first on a test site, simulate this scenario

**2026-12-08 02:33 UTC**

> go live

Decisions: students need approval too; everyone registered before keeps access with no limit; the approved images are a ceiling the person can narrow but not widen; the decision email is ticked by default for approval and rejection; a registration can be rejected only while it waits, and a rejected person can be approved later; test site first (39 browser checks passed), then live.

## 2026-12-10: "Photo" in the label check, and one outline for several terms

Photo delivered in the release described at the top of the [changelog](../CHANGELOG.md).

**2026-12-10 17:38 UTC**

> We need to add two more new features: 
>
> 1. We need to add "Photo" as a new category under Image Modality, but not in the filters (annotators should not be able to select it in filters to display photo images), but only in the top right section's No button under Image Modality, so that when clinicians confirm the metadata and have a photo case, they be able to select it. We should register all the images which clinicians selected as Photo, and in the very end when we are done with the project, we count Photo as a new Image Modality added to our existing list of modalities. 
>
> 2. Several clinicians mentioned that oftentimes different medical terms relate to the same annotation mask, hence would be nice to have an option to apply already annotated mask to several related medical terms. We need to make this process as simple, quick and straightforward as possible. I wanna hear your suggestions on how this could be done in the best way possible, before we implement anything

**2026-12-10 17:47 UTC**

> 1. yes, implement this right away on the live app, with "Photo" label added. 
> 2. apply both tick-before-saving only, and "Select from existing" button to the right of first two buttons (Boundary box and contour), leveled in between those, with a dropdown list openning upon hovering and clicking, with already annotated terms. Once alaready annotated term is selected, its annotation appears and ready to be adjusted and saved, as usual. Apply this to test version first, I wanna try it myself before we go live.

Decisions for Photo: the label "Photo"; offered only in the label check's image modality search (No, or Choose when no modality is set), never as a filter; the image's own modality is unchanged; the admin Overview counts the images marked Photo; released straight to live as asked.

Decisions for one outline for several terms: both ways, as the researcher chose: tick other unsaved terms while drawing ("Same outline also fits", in the right column because the button row has no room) and "Select from existing" beside the drawing tools, opening on hover or click; every term keeps its own answer and can be changed on its own; each answer records the term its outline came from; only outlines, never Not Visible or Uncertain; test site first.

**2026-12-10 20:33 UTC** (after trying the first version on the test site)

> No, I don't like this option. Instead, let's do it this way: we only keep a new button on the right of first two buttons, but it will serve two functions: if the annotation is already drawn, it right away automatically opens up with the name "Apply same annotation to...", with the list of unannotated medical terms, and upon multiple selection, and proceed with save next, all of them are saved. In case annotation is not drawn yet, the same button opens up by the name "Same annotation as..." with the list of already annotated terms, allowing to select one and its annotation mask appears. I want the name of a button to appear the same way as other buttons appear, like extending the button with red color and full name, not with the name appearing in the drop down, like you did now. Also, make that button a bit larger, and make it green.

Decisions for the second version: the tick box in the right column is gone; one green button beside the tools, a little larger than the others, whose name slides out like theirs (in green, matching the button) and whose list opens below the name on hover or click; with nothing drawn it is "Same annotation as…" (outlined terms), with shapes drawn "Apply same annotation to…" (terms with no answer yet, several can be ticked, saved with the next save); it also works on a saved term opened to change it, even when that term itself is left as it was; test site first.

**2026-12-10 21:28 UTC** (after trying the second version on the test site)

> all good, but one thing must be corrected: this new green button must always be full with text, not sliding animated, but also not too long with the text as it is now, it must be half shorted, maybe text stacked into two lines. Namely, it must be clearly visible what this button is for. Only its name must change right away depending whether the annotation is already drawn or not. And let's place this button on top of all others, in the same vertical line, not to the right.

Decisions for the third version: the button heads the tool strip, the tools centred under it; its name is always shown, in two lines ("Same / annotation as…", "Apply same / annotation to…"), about half the length of the slide-out name; the name switches the moment the first shape is drawn or the last removed; while there is nothing to choose it is pale green with green text rather than faded; its list opens beside it (over the image where the window ends first); test site first.

**2026-12-10 21:39 UTC** (after trying the third version on the test site)

> 1. no this is not good. Make the button the same size as others, leave only the icon, with full text description always being extended fully with title depending on whether the annotation is drawn or not.
>
> 2. a question for you: do you automatically push all the accepted additions that go live to the following github repo: https://github.com/ArkhunAbdullazade/CliniMark
>
> If not, which repo you are updating with all our CliniMark work?

Decisions for the fourth version: the button is the size of the other tools, icon only, at the top of the strip; its full name is always shown beside it in the style of a tool's name on hover (green), changing with whether something is drawn; room is kept for the longer name, so the image moves left rather than the name covering the right-hand column, and shrinks only on windows narrower than about 1,100 px; the list opens under the name, clear of the tools; test site first. (The second point was a question, answered in the conversation: this repository.)

**2026-12-10 21:59 UTC** (after trying the fourth version on the test site)

> all good, but button is too long, make it shorted (replace text to "Same as...", and "Apply to...", and make the drop down list appear upon hovering and clickin on the entire green area (button icon + text), not only the icon itself. Implement these and go live directly, no testing needed.

Decisions for the released version: the names "Same as…" and "Apply to…" (screen readers also hear what each does); the whole green area, icon and name, opens the list on hover or click; released straight to live as asked, without a test-site round (the automated tests still ran).

**2026-12-25** (participants' names replaced with [participant A] to [participant D], as this repository is public)

> We need to add a few more features to our CliniMark: 
>
> 1. on Images section in admin page, currently there is no multselect option available for filters, and the total number of images is shown at the very bottom. I wanna be able to select several options from each filter and also I need the total number of images satisfying selected combinations of filters to be displayed at the very top of that page. 
>
> 2. create a new section in admin page, called "Analysis", and in there, I wanna see a. combinations of 3 filters (Modality, Speciality and Body Region) with the most lacking / unannotated number of images, in other words, priority combinations which are behind the others which I need to find clinicians for more annotations. Our goal is to have a balanced (and of course, ideally maximal number of anntotations), but primarily balanced set of annotations where we have acceptable number of annotated images per each of the filter categories, with nothing missing or significanly less than others. 
>
> 3. delete [participant A] and [participant B] from the participants list (and assign/add their already completed images to [participant C]). Also, delete [participant D] from the participants list, she hasn't done any annotations. 
>
> 4. when I go to a specific participants page to see what they annotated, I wanna be able to see the count of how many images per filter categories combinations selected by me are annotated already and are remaning to be annotated. 
>
> 5. on the same page for each participant, I see that I can Change their images, but I also want to be able to assign combinations of filters in the order of priority, so that images for clinicians open following that exact order. For example, if I want a particular clinician to do first Brain MRIs in Neurology, and then do Chest CTs in Cardiology, I wanna be able to setup those priorities, making sure that clinicians are annotating exactly what I want them to, but of course, based on the filters they have selected.

Decisions: every Images filter takes several values, applied when its list closes, with the matching count and its specialist split at the top; Analysis ranks combinations of modality, speciality and body region by how far they are from a goal the team sets (10 by default, capped at a combination's images), shows the balance of each single category and which approved specialists cover each combination ("Nobody" = clinicians to find); the participant page counts their completed and still-waiting images per combination for the categories picked (their own selection by default); the image order is a list of steps within the participant's selection, after which their selection continues as usual, and an image already open stays theirs; removal closes and hides the account without erasing it (so others' export codes don't change) and can first move all saved work to another participant of the same role, refusing if both worked on the same image. The three removals in point 3 are done on the live panel with this action once it is live. Test site first.

**2026-12-25, later** (after the first five additions above)

> add the following features too and go live directly with all the new features applied: 
>
> 1. similar to Images page, I wanna have a new page called "Medical Terms", with similar style of how many unique medical terms (no duplicates) are already annotated, and are remained to be annotated, per selected filters (also multiselection being available).  
> 2. move everything related to Students cases to a separate new page called "Students", and don't display anything students related on other pages. I want all other pages to be solely focused on Specialists cases as it is now, and all student related material to be in a single separate page. 
>
> The following is not a feature, but a very important issue I wanna discuss: 
> do we currently anyhow back up all the created annotations on Azure itself, making sure nothing is lost in any possible case? Can we do such backups every week, adding newly annotated cases? How much would that cost me, storing all the backups and annotated data on Azure, so that I can be 100% sure that nothing can be lost?

Decisions: a term is the keyword text with case and surrounding spaces ignored, taken from images in the study with a link; it counts as annotated on an image once any specialist answered it there (complete set or not), and as annotated overall once that happened on at least one of its images; the page's filters work like the Images page's, plus a status filter, search and three orders. Students: one Students page holds students' progress, the students, their activity, locks, saved groups (with download) and each image's student side; every other page shows specialists only; the results archive keeps every table. Released straight to live with the earlier five additions, as asked. (The backup question was answered in the conversation; no app change.)

**2026-12-25, evening** (after the Medical terms and Students pages above)

> in the prioritization section, Image Order, within each participants page, add "Count" for typing the number of images I want a participant to annotate for selected filters (there is requirement to select something in all 3 filter categories, any selection combination must be accepted, also with a multiple choice option available for each filter category). 
>
> Here the idea is, again, that I state in Steps how many and what kind of images I want a clinician to annotate first, then second, then third, etc. E.g. begin with 200 MRI of Brain, then 200 CTs in Gastroentology, then 300 Ultrasound images in Thorax in Histopathology, etc. 
>
> Go live directly with this

Decisions: read as "no requirement to select something in all 3 categories" (the examples name one, two or three), so any combination of at least one value is accepted, with several values per category; Count is optional (blank keeps a step until nothing is left in it) and can be changed on each step later; a step's count is met by images the participant completes after the step was added, each image counting once towards the first step it fits that hasn't reached its count; released directly to the live site as asked.

**2026-12-30**

> 1. delete Whole Body as an option in Body Region category, and all images related to this category. 
> 2. delete this part from the main Overview page "Things to check
> Gaps that would leave images or people without work
>
> 4578 open specialist images match no specialist's selections, so nobody will be offered them"
>
> 3. on the Overview page, enlist all category terms in the alphabetic order. In general, in all the pages on Admin portal, wherever terms are enlisted in the selected, always enlist them in the alphabetic order, so that it is quick to find what I want. Tell me all the places where exactly you modified this, once you do. 
> 4. place Participants page right after Overview, the second in the left menu. The rest follow as it is now. 
> 5. on Images and Medical Terms pages, when I select filters and then click on any of the images, I don't have an option to move to the next or previous image in the list. Currently I have to exit, reselect same filters, and click on another image. I wanna have an option similar to one we have for participant annotated images- move to next or previous image. 
> 6. delete entire Obstetrics/Gynecology category from Specialties, including still Open images in this category. We will not consider it for our research. 
> 7. I want you to do thorough analysis of our current list of subcategories within categories of Speciality, Modality and Body Region, with the following question addressed: based on our images, do we have comprehensive list of subcategories, or should we expand it to more specific subcategories? If latter, then what kind of subcategories could we add, and why those? 
> 8. I also wanna brainstorm with you on what kind of statistics and information in general makes sense or would be useful or interesting to share with clinicians who are already working on the project? I don't wanna give them access to my Admin page, but I am open to sharing statistics and some useful info with them about the progress and plans. 
> 9. for every participant, I always wanna see on their page how many medical terms they successfully annotated, how many "Not Visible/Abstract", how many "Uncertain", how many "Skip the case" skipped. Also , for all the images a participant worked on, I also wanna have filters to select what I exactly want analyze further, similar to how it is on Images page. 
> 10. on the Medical Terms page, we must add an option "Not Visible/Abstract", and "Uncertain", as it is in our annotation platform. Participants select these options at times, and I wanna be able to see what medical terms fell under these categories.

Decisions: "delete" images = take them out of the study as "Remove from study" does (saved answers kept, reversible per image), by a reviewed data script; participants' selections left as they are; the whole "Things to check" card removed; A to Z by the name shown for every list of category values and the Medical terms table by default, while the Analysis page keeps its ranking (its purpose); the image page's Previous/Next follow the list it was opened from, with that list's filters; a participant's answer counts are their current saved answers by button plus the cases they skipped, and skipped cases join Images worked on; items 7 and 8 answered in writing, not built. Test site first.

**2026-12-30, evening** (after the release above went live)

> go live 
>
> regarding still waiting from before: 
> 1. i already removed all whom needed
> 2. keep backing up principle as it is now, no need to change anything
> 3. dont delete pelvis images. Let's test "Your progress" panel inside the annotation app. No monthly emailing needed. And regarding point 7 with subcategories - I will analyze these and if any changed needed, will let you know later

Decisions: the participant removals were done by the study lead; backups stay as they are; Pelvis images with gynaecological anatomy stay in the study; "Your progress" is for specialists (students have their own page and no work on the live site yet), on the test site first, with the specialist's own figures, eight weeks of completed images, the parts of their filters most in need, and the whole study's progress, never naming or comparing another participant, and the clinician count hidden below three; the subcategory analysis waits for the study lead.

> I read your report on subcategories. I don't wanna make any changes now, but once the entire annotation process is completed, I would like to come back to this report of yours and possibly follow your suggestions and introduce new categories and subcategories. i want you to save this report somewhere inside MedAnnotate_app, maybe not pushing it to the repo, but definitely to save it in the long term memory so that you remind me once all annotations are complete and we begin paper drafting process. We must then reanalize your suggestions

Decisions: the report is kept in a local folder of the app that git ignores (not in the repo), and a reminder to re-analyse it when annotation ends and paper drafting begins is kept outside the repo.


**2026-12-30, late evening**

> I see that we lost 6 annotated images as a result of our latest changes, why?

> 1. add those 6 annotated images back into studies, but assign them to the speciality the most closely related to Obstetrics/Gynecology, under also the most closely related filters for modality and body region. 
>
> 2. now, let's further brainstoorm on the Progress panel for clinicians, I think at the moment it is very raw and with minimal info. First we need a big picture of what makes sense to show clinicians, out of everything we are tracking on Admins page, plus anything additional which might make sense for them, and also, anything to encourage, motivate them to work more or faster or more frequently

Decisions: the 6 images (263, 264, 302, 364, 665, 666) had been finished by one specialist before Obstetrics/Gynecology was retired. They are back in the study through `deployment/data-2026-12-30b-restore-finished-obgyn.sql`, applied to live after a backup. Modality and body region stay as they were, because the specialist confirmed both in the label check and both are still offered. The new speciality was chosen from word counts on each image's own text, without reading the text: Oncology for 263, 264, 302, 665 and 666 (uterine or ovarian masses, ovarian teratoma), and Emergency/Critical Care for 364 (CT in pregnancy, no disease words). Their saved answers carry the new speciality too, and the admin log records the old and new value.

**2026-12-31**

> I decided that for now we don't need any progress report or to share anything with clinicians, so forget about it all

Decisions: the "Your progress" panel is dropped and never went live; the test site is back on the live version. Nothing about progress is shared with clinicians.

**2027-01-02**

> I wanna have the following changes and additions to our platform: 
>
> 1. Place "Skip the case" button right next to "Save and Next term", and in the place of "Skip the case", where it is now, place a new button in light blue color, called "Progress". 
>
> 2. This new progress button is very important and it must lead to a pop up window which will contain all the following details: 
> a. annotator's daily progress bar chart, similar to one we have on the Overview page on Admin's panel, just this time only progress of the specific annotator
> b. How many images, terms, unique terms have the annotator already annotated, and how many remains to annotate
> c. stats about how many images are already annotated, exactly how it is in our main Overview page, the vertical barchart with 3 filter selections, plus info about how many images, medterms, and unique medical terms are already annotated and how many still remaining 
>
> Implement these for now on test site

Decisions: specialists only (students annotate on a different page). The daily chart counts the medical terms the annotator answered per day, as the Overview's activity chart counts answers. "Remaining" for the annotator means within their current filters: the images they can still be given, the terms on them nobody has answered yet, and the distinct terms among those. The study part reuses the Overview's and the Medical terms page's own figures, so the numbers always agree with the admin pages. This reverses the 2026-12-31 decision not to share progress with clinicians.

> 1. no need for these descriptive texts, such as "An image counts once you have answered all its terms. Each medical term counts once per image; unique medical terms count each term once, whichever images it is on. Remaining: the images you can still be given with your current filters, and the terms on them nobody has answered yet" or "Medical terms you answered each day, in your local time". Leave only the one under Progress, and delete the rest 
>
> 2. these two must be clearly separated "Clinicians Progress" and "Oerall Project Progress". Choose different colors for these two. 
>
> 3. replace "Unique" with "DIstinct" medical terms. 
>
> 4. Add one more thing: for each participant I typically prepare Image order. Place in this progress page the same Image order as we have it on participant's page within Admin panel. Only the Image Order part, without filter selections or any possibility to change/modify anything. This is only for illustrative purposes, the goal is to let a participant know what ordering is assigned to them.

Decisions: the titles are written "Clinician's Progress" and "Overall Project Progress"; the clinician's block is green-teal and the project's block the Overview's blue. The image order is the participant page's own list (same query), worded for the participant ("left for you here", "Your next new image comes from here"), with no controls.

> All good, with the following changes too you can go directly live now. 
>
> 1. Replace "Please confirm for this image" in the top right window to "Please confirm". 
> 2. in the "full credit" clickable text in the bottom, delete "text shortened by MedAnnotate (figure references, panel labels and near-duplicate sentences removed, paragraphs joined); image not modified by MedAnnotate.", there is no need to mention MedAnnotate and such last two sentences at all, for any of the images. 
> 3. Instead of Progress button in the bottom right corner, I want this exact button to be placed on top right, where currently Progress: M/N is located. But also, I wanna rename this button to Progress: M/N, where M is how many images a participant has already annotated, and N being the total number of images available to them under filters they selected (not the total number I assigned them in the IMage Order, but rather a total number calculated by the system). This button obviosuly must remain clickable and display the progress page as we agreed so far. 
> 3. Fill in Tutorial buton in red color, with text being white. Keep Progress: M/N as it is now, light blue. 
> 4. I don't like the color chosen for selected medical terms, it is like a dark yellow/orange/mustard color right now, make it light sky blue, light blue instead. 
> 5. Comments and Report a technical problem toggle down windows are too wide, make them at half width, keep the same length though.

Decisions: asked about item 2 because the note is the only notice that the texts were shortened, which the Creative Commons licences require; the study lead chose the short neutral note "Text shortened; image unchanged." (shown on the page only; stored credit lines unchanged). M/N: M = images the specialist completed (as in the Progress window), N = M + images still open to them in their current filters, so M/N matches the window's Images row. The light sky blue applies to the terms still to answer and to those answered Not visible or Uncertain (they shared the mustard colour); the current term stays red. The half-width boxes apply from 851 px up; the narrower tablet column keeps full width.

> 1. no need to hghlight yet to be annotated medical terms into blue, it is enought to just color them into light blue. And mak eit light blue, not dark blue, more like a sky blue. Keep only the current term highlighted in red. 
>
> 2. make filter toggle list also blue in Overall Project Progress part of the progress window.
>
> 3. Chnage colors inside the progress page from green and blue to warm green and warm blue, more like pastel colors. 
>
> 4. I wanna be able to view the page of every participants annotation page. If I need their passwords for this, and If we register them, then give me the list of username and passwords. If possible to view it without knowing the password, I wanna have that option. My point is that even tho i can on a test site see how things look, I also wanna see how live for any participant things look too.

Decisions: no password list. Passwords are stored one-way and can't be read, and resetting them would lock participants out. Instead the admin gets a read-only "View their annotation page" that needs no password and changes nothing (no lock, no time, no saves). It shows the image they hold, or the one they would get next. Specialists only. The sky blue (#2f9ad8) is the lightest blue that stays readable as bold text on white. The pastel colours are warm green (#9ccc83) and periwinkle blue (#8098d9), with dark text on the title bars. Test site first; go-live on the study lead's word.

> 1. when the annotation is drawn, make Skip the case button also disabled in the same fahsion as Not Visible/Abstract and Uncertan/Skip buttons are made disabled. 
>
> 2. currently overall project progress color inside Progress window is more purple pastel color, rather than light blue. I want it to be light pastel blue. 
>
> 3. you halved the legth of the Comments and Report a technical problem toggle down windows, instead of a width, the opposite of what I asked. Halve vertical legth of those windwos, not horizontal length. 
>
> 4. I like the View their annotation page option very much, keep it. 
>
> With all these changes also made, go directly live

Decisions: Skip the case follows the same rule as the two answer buttons (disabled while any shape is drawn), and stays available when the image fails to load. The project block is light pastel blue (#d7ebf9 title, #7db8e4 bars). The note boxes are full width again, with textarea height clamp(55px, 11vh, 100px), half the former clamp(110px, 22vh, 200px).
