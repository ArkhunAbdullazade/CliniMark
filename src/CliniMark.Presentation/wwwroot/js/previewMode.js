"use strict";

// The study team's read-only preview of a specialist's annotation page (Admin/Participants/Preview). The page and its
// scripts are the participant's own; this script, loaded before all of them, only changes where requests go:
// - the page's reads come from the admin's copies for that participant (their saved answers, their Progress window);
// - the check that the image is still theirs always answers yes, so nothing is claimed or refreshed;
// - anything that would save (answers, comments, label checks, time, skips, log out) is never sent, and a note says so.
// The annotation endpoints refuse admins as well, so a request that slipped through could not save for the participant.
// Log Out and Filters lead back to the participant's admin page instead.
(() => {
  const preview = window.cliniMarkPreview;
  if (!preview) return;
  const realFetch = window.fetch.bind(window);
  const json = (status, body) => new Response(JSON.stringify(body), {status, headers: {"Content-Type": "application/json"}});
  const BLOCKED = "Preview only: nothing is saved.";
  let noteTimer = 0;

  function note() {
    let box = document.getElementById("preview-note");
    if (!box) {
      box = document.createElement("div");
      box.id = "preview-note";
      box.className = "preview-note";
      box.setAttribute("role", "status");
      box.textContent = BLOCKED;
      document.body.appendChild(box);
    }
    box.classList.add("show");
    clearTimeout(noteTimer);
    noteTimer = setTimeout(() => box.classList.remove("show"), 2600);
  }

  function route(input, init) {
    const url = new URL(typeof input === "string" ? input : input.url, location.origin);
    const method = String(init?.method || (typeof input === "string" ? "GET" : input.method) || "GET").toUpperCase();
    if (url.origin !== location.origin) return {kind: "pass"};
    if (method === "GET" || method === "HEAD") {
      if (url.pathname === "/MedData/CurrentAnnotations") {
        const target = new URL(preview.annotations, location.origin);
        target.searchParams.set("medDataId", url.searchParams.get("medDataId") || "");
        return {kind: "fetch", url: target.pathname + target.search};
      }
      if (url.pathname === "/MedData/AssignmentStatus") return {kind: "answer", status: 200, body: {success: true, assigned: true}};
      if (url.pathname === "/Home/Progress") return {kind: "fetch", url: preview.progress};
      return {kind: "pass"};
    }
    return {kind: "answer", status: 403, body: {success: false, message: BLOCKED}, blocked: true};
  }

  window.fetch = (input, init) => {
    const decision = route(input, init);
    if (decision.kind === "fetch") return realFetch(decision.url, {...(init || {}), credentials: "same-origin"});
    if (decision.kind === "answer") {
      if (decision.blocked) note();
      return Promise.resolve(json(decision.status, decision.body));
    }
    return realFetch(input, init);
  };
  if (navigator.sendBeacon) navigator.sendBeacon = () => { note(); return true; };

  // Log Out and Filters belong to the participant: here they lead back to the participant's admin page.
  document.addEventListener("click", event => {
    const target = event.target instanceof Element ? event.target.closest("#end-button, .filters-button") : null;
    if (!target) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    location.href = preview.back;
  }, true);

  window.CliniMarkPreview = {route};
})();
