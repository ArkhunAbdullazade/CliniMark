"use strict";

// One outline for several terms on the specialist page (the researcher's requests, 2026-12-10). A single green button
// heads the drawing tools, the size of the tools, with its name always shown beside it (as a tool's name shows on
// hover). It does one of two things, depending on what is on the image:
// - Nothing drawn for the term in hand: "Same as…" lists the terms already outlined on this image. Choosing
//   one puts its outline on the term in hand, to adjust and save as usual.
// - Shapes drawn: "Apply to…" lists the terms with no answer yet. Those ticked are saved with the term
//   in hand when it is saved, each as its own answer that can still be changed one by one like any saved term.
// Its name changes as soon as the first shape is drawn or the last one removed; the list opens under the name, clear of
// the tools, on hover or click.
// professionalPage.js owns the terms and the saving; this file shows the choices and reports what was chosen.
(() => {
  const DRAWN = "Save and Next Term";
  const NAMES = {copy: "Same as…", apply: "Apply to…"};
  // What each does, for screen readers (the short name is what is shown).
  const DESCRIPTIONS = {copy: "Put the annotation of a term already outlined on this image on this term.",
    apply: "Save this annotation for other terms of this image too."};

  // Saved terms with an outline that the term in hand could reuse, in the order of the text.
  function copyChoices(records, inHand) {
    if (inHand < 0) return [];
    return records.map((record, index) => ({index, record}))
      .filter(item => item.index !== inHand && item.record?.pressedButton === DRAWN && !!item.record.boxCoordinates)
      .map(item => item.index);
  }

  // Terms with no answer yet besides the one in hand: the same outline may fit them too.
  function alsoChoices(records, inHand) {
    if (inHand < 0) return [];
    return records.map((record, index) => ({index, record}))
      .filter(item => item.index !== inHand && !item.record).map(item => item.index);
  }

  function shapeCount(coordinates) {
    try {
      const shapes = JSON.parse(coordinates).annotations;
      return Array.isArray(shapes) ? shapes.length : 0;
    } catch { return 0; }
  }

  // "a", "a and b", "a, b and c".
  const joinNames = names => names.length < 2 ? names.join("") : `${names.slice(0, -1).join(", ")} and ${names[names.length - 1]}`;

  const saveLabel = (others, plain = DRAWN) => others > 0 ? `Save for ${others + 1} terms` : plain;

  // What the button offers: copying an outline onto an empty term, or applying the drawn one to other terms.
  const modeOf = drawn => drawn ? "apply" : "copy";

  function setupSharedOutlines({copyWrap, copyButton, labels, onPick, onChange}) {
    // records: each term's saved answer or null; inHand: the term being drawn or changed (-1: none); drawn: it has
    // shapes; enabled: shapes can change now.
    let state = {records: labels.map(() => null), inHand: -1, drawn: false, enabled: false};
    const ticked = new Set();

    const element = (tag, className, text) => {
      const node = document.createElement(tag);
      if (className) node.className = className;
      if (text !== undefined) node.textContent = text;
      return node;
    };

    const mode = () => modeOf(state.drawn);
    const choices = () => !state.enabled ? []
      : mode() === "apply" ? alsoChoices(state.records, state.inHand) : copyChoices(state.records, state.inHand);
    // Ticks count only while there are shapes to apply; they are kept while the shapes are briefly gone.
    const tickedNow = () => state.drawn && state.inHand >= 0 ? [...ticked].sort((first, second) => first - second) : [];

    let menu = null, open = false, pinned = false, closeTimer = 0, shownKey = "";
    let count = null, nameText = null;
    const items = () => menu ? [...menu.querySelectorAll(".copy-outline-item")] : [];

    function emptyNote() {
      if (!state.enabled) return state.inHand < 0 && state.records.some(Boolean)
        ? "Every term is saved. Select a saved term in the text to change it."
        : "Not available right now.";
      return mode() === "apply"
        ? "Every other term on this image already has an answer."
        : "No term on this image is outlined yet. Once one is, its annotation can be reused here.";
    }

    function applyNote() {
      const others = tickedNow().length;
      return others ? `They are saved with ${labels[state.inHand]} when you select ${saveLabel(others)}.`
        : `Tick every term this annotation also marks. They are saved with ${labels[state.inHand]}.`;
    }

    function renderMenu() {
      if (!menu) return;
      const available = choices(), apply = mode() === "apply";
      // Rebuilt only when the choices change, so ticking keeps the focus where it is.
      const key = [mode(), state.enabled, state.inHand, ...available.map(index =>
        `${index}:${apply ? "" : shapeCount(state.records[index].boxCoordinates)}`)].join("|");
      if (key !== shownKey) {
        shownKey = key;
        const list = element("ul", "copy-outline-items");
        list.setAttribute("role", "none");
        for (const index of available) {
          const item = element("li");
          item.setAttribute("role", "none");
          const button = element("button", "copy-outline-item");
          button.type = "button";
          button.dataset.index = String(index);
          const mark = element("i", apply ? "bi bi-square" : "bi bi-check-circle-fill");
          mark.setAttribute("aria-hidden", "true");
          button.append(mark, element("span", "copy-outline-item-name", labels[index]));
          if (apply) button.setAttribute("role", "menuitemcheckbox");
          else {
            button.setAttribute("role", "menuitem");
            const shapes = shapeCount(state.records[index].boxCoordinates);
            button.append(element("span", "copy-outline-item-meta", shapes === 1 ? "1 shape" : `${shapes} shapes`));
          }
          button.addEventListener("click", () => {
            if (mode() === "apply") {
              if (ticked.has(index)) ticked.delete(index); else ticked.add(index);
              onChange?.();
              renderButton();
              renderMenu();
              return;
            }
            hide();
            copyButton.focus();
            onPick?.(index);
          });
          item.append(button);
          list.append(item);
        }
        const note = element("p", "copy-outline-note");
        menu.replaceChildren(...(available.length ? [list] : []), note);
      }
      const note = menu.querySelector(".copy-outline-note");
      note.textContent = !available.length ? emptyNote() : apply ? applyNote() : "";
      note.hidden = !note.textContent;
      for (const button of items()) {
        if (button.getAttribute("role") !== "menuitemcheckbox") continue;
        const on = ticked.has(Number(button.dataset.index));
        button.setAttribute("aria-checked", String(on));
        button.querySelector(".bi").className = on ? "bi bi-check-square-fill" : "bi bi-square";
      }
    }

    function renderButton() {
      if (!copyButton) return;
      const name = NAMES[mode()];
      if (nameText) nameText.textContent = name;
      copyButton.setAttribute("aria-label", name);
      copyButton.setAttribute("aria-description", DESCRIPTIONS[mode()]);
      copyButton.dataset.mode = mode();
      copyButton.setAttribute("aria-disabled", String(!choices().length));
      const others = tickedNow().length;
      if (count) {
        count.textContent = others ? `+${others}` : "";
        count.hidden = !others;
      }
      menu?.setAttribute("aria-label", name);
    }

    // The list opens under the name, right of the tools; it moves left only where the window ends first.
    function place() {
      menu.style.left = "";
      const over = menu.getBoundingClientRect().right - (window.innerWidth - 6);
      if (over > 0) menu.style.left = `${menu.offsetLeft - over}px`;
    }

    function show(pin) {
      if (!menu) return;
      clearTimeout(closeTimer);
      pinned = pinned || pin;
      renderButton();
      renderMenu();
      menu.hidden = false;
      open = true;
      copyButton.setAttribute("aria-expanded", "true");
      place();
    }

    function hide() {
      clearTimeout(closeTimer);
      open = pinned = false;
      if (!menu) return;
      menu.hidden = true;
      copyButton.setAttribute("aria-expanded", "false");
    }

    function focusItem(index) {
      const all = items();
      if (all.length) all[(index + all.length) % all.length].focus();
    }

    if (copyWrap && copyButton) {
      nameText = copyButton.querySelector(".copy-outline-name-text");
      // Room is kept for the longer name, so the image doesn't move when the name changes.
      const sizer = copyButton.querySelector(".copy-outline-sizer");
      if (sizer) sizer.textContent = Object.values(NAMES).reduce((longest, name) => name.length > longest.length ? name : longest, "");
      count = element("span", "copy-outline-count");
      count.hidden = true;
      count.setAttribute("aria-hidden", "true");
      (copyButton.querySelector(".copy-outline-name:not(.copy-outline-sizer)") || copyButton).append(count);
      menu = element("div", "copy-outline-menu");
      menu.id = "copy-outline-menu";
      menu.hidden = true;
      menu.setAttribute("role", "menu");
      copyButton.setAttribute("aria-controls", menu.id);
      copyWrap.append(menu);
      copyWrap.addEventListener("mouseenter", () => show(false));
      copyWrap.addEventListener("mouseleave", () => { if (!pinned) closeTimer = setTimeout(hide, 250); });
      copyButton.addEventListener("click", () => {
        if (open && pinned) hide();
        else show(true);
      });
      copyButton.addEventListener("keydown", event => {
        if (["ArrowDown", "Enter", " "].includes(event.key)) {
          event.preventDefault();
          show(true);
          focusItem(0);
        } else if (event.key === "Escape" && open) {
          event.preventDefault();
          hide();
        }
      });
      menu.addEventListener("keydown", event => {
        const all = items(), at = all.indexOf(document.activeElement);
        if (event.key === "ArrowDown" || event.key === "ArrowUp") {
          event.preventDefault();
          focusItem(at + (event.key === "ArrowDown" ? 1 : -1));
        } else if (event.key === "Escape") {
          event.preventDefault();
          hide();
          copyButton.focus();
        } else if (event.key === "Tab") hide();
      });
      // A click anywhere else closes it.
      document.addEventListener("pointerdown", event => { if (open && !copyWrap.contains(event.target)) hide(); }, true);
      renderButton();
    }

    return {
      update(next) {
        const before = mode();
        state = {...state, ...next};
        // A tick never stays on a term that now has an answer or is the one in hand.
        for (const index of [...ticked]) if (index === state.inHand || state.records[index]) ticked.delete(index);
        renderButton();
        if (!open) return;
        // Drawing the first shape or removing the last one turns the list into the other one.
        renderMenu();
        if (before !== mode()) place();
      },
      // The ticked terms (indexes, in the order of the text) while there are shapes to apply.
      alsoFor: tickedNow,
      isTicked: index => tickedNow().includes(index),
      clear() {
        ticked.clear();
        hide();
        renderButton();
      },
      close: hide
    };
  }

  window.SharedOutlines = {copyChoices, alsoChoices, shapeCount, joinNames, saveLabel, modeOf, NAMES};
  window.setupSharedOutlines = setupSharedOutlines;
})();
