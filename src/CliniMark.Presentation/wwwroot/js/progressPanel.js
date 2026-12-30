"use strict";

// "Your progress": the header button opens the dialog and loads its figures from the server each time, so they are
// always current (Home/MyProgress, _MyProgress.cshtml). The image timer (imageTimer.js) pauses while it is open. A
// failed load shows a short message with a way to try again; the annotation page underneath is never affected.
(() => {
  const dialog = document.getElementById("progress-dialog");
  const button = document.getElementById("progress-button");
  if (!dialog || !button) return;
  const body = dialog.querySelector("[data-progress-body]");
  const closeButton = dialog.querySelector("[data-progress-close]");
  let loading = 0;

  function message(text, retry) {
    body.replaceChildren();
    const line = document.createElement("p");
    line.className = "progress-message";
    line.textContent = text;
    body.appendChild(line);
    if (retry) {
      const again = document.createElement("button");
      again.type = "button";
      again.className = "button btn progress-retry";
      again.textContent = "Try again";
      again.addEventListener("click", load);
      body.appendChild(again);
    }
  }

  async function load() {
    const attempt = ++loading;
    message("Loading your progress…", false);
    try {
      const response = await fetch("/Home/MyProgress", {cache: "no-store", credentials: "same-origin", headers: {Accept: "text/html"}});
      if (attempt !== loading) return;
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      // The server renders this part of the page (Razor encodes every value in it).
      body.innerHTML = await response.text();
    } catch {
      if (attempt === loading) message("Your progress could not load. Please check your connection and try again.", true);
    }
  }

  button.addEventListener("click", () => {
    if (!dialog.open) dialog.showModal();
    load();
  });
  closeButton?.addEventListener("click", () => dialog.close());
  // A click on the dimmed backdrop (outside the dialog's box) closes it too.
  dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
})();
