"use strict";

// One outline for several terms on the specialist page (the researcher's request, 2026-12-10).
// - "Select from existing": a button just right of the drawing tools. On hover or click it lists the terms already
//   outlined on this image; choosing one puts that outline on the term in hand, to adjust and save as usual.
// - "Same outline also fits": while the current term has shapes, the other unsaved terms can be ticked. They are saved
//   with it, each as its own answer, and can still be changed one by one like any saved term.
// professionalPage.js owns the terms and the saving; this file shows the choices and reports what was chosen.
(() => {
  const DRAWN = "Save and Next Term";

  // Saved terms with an outline that the term in hand could reuse, in the order of the text.
  function copyChoices(records, inHand) {
    return records.map((record, index) => ({index, record}))
      .filter(item => item.index !== inHand && item.record?.pressedButton === DRAWN && !!item.record.boxCoordinates)
      .map(item => item.index);
  }

  // Unsaved terms besides the current one: the same outline may fit them too.
  function alsoChoices(records, current) {
    if (current < 0) return [];
    return records.map((record, index) => ({index, record}))
      .filter(item => item.index !== current && !item.record).map(item => item.index);
  }

  function shapeCount(coordinates) {
    try {
      const shapes = JSON.parse(coordinates).annotations;
      return Array.isArray(shapes) ? shapes.length : 0;
    } catch { return 0; }
  }

  // "a", "a and b", "a, b and c".
  const joinNames = names => names.length < 2 ? names.join("") : `${names.slice(0, -1).join(", ")} and ${names[names.length - 1]}`;

  const saveLabel = others => others > 0 ? `Save for ${others + 1} terms` : DRAWN;

  function setupSharedOutlines({copyWrap, copyButton, section, list, labels, onPick, onChange}) {
    // records: each term's saved answer or null; inHand: the term being drawn or changed (-1: none); current: the
    // unsaved term being drawn (-1 while a saved term is open); drawn: it has shapes; enabled: shapes can change now.
    let state = {records: labels.map(() => null), inHand: -1, current: -1, drawn: false, enabled: false};
    const ticked = new Set();
    let alsoVisible = false;

    const element = (tag, className, text) => {
      const node = document.createElement(tag);
      if (className) node.className = className;
      if (text !== undefined) node.textContent = text;
      return node;
    };

    // Same outline also fits: one row per term, made once and only shown or hidden, so focus stays put.
    const rows = !list ? [] : labels.map((label, index) => {
      const item = element("li");
      const row = element("label", "also-term");
      const box = element("input");
      box.type = "checkbox";
      row.append(box, element("span", "also-term-name", label));
      item.append(row);
      item.hidden = true;
      box.addEventListener("change", () => {
        if (box.checked) ticked.add(index); else ticked.delete(index);
        onChange?.();
      });
      list.append(item);
      return {item, box};
    });

    function renderAlso() {
      const unsaved = alsoChoices(state.records, state.current);
      // A tick stays while the shapes are briefly gone, but never on a term that is saved or now in hand.
      for (const index of [...ticked]) if (!unsaved.includes(index)) ticked.delete(index);
      alsoVisible = !!section && state.enabled && state.drawn && unsaved.length > 0;
      if (section) section.hidden = !alsoVisible;
      rows.forEach((row, index) => {
        row.item.hidden = !alsoVisible || !unsaved.includes(index);
        row.box.checked = ticked.has(index);
        row.box.disabled = !alsoVisible;
      });
    }

    // Select from existing.
    let menu = null, open = false, pinned = false, closeTimer = 0;
    const choices = () => state.enabled && state.inHand >= 0 ? copyChoices(state.records, state.inHand) : [];
    const items = () => menu ? [...menu.querySelectorAll(".copy-outline-item")] : [];

    function renderMenu() {
      if (!menu) return;
      const available = choices();
      const note = element("p", "copy-outline-note");
      if (!state.enabled) note.textContent = state.inHand < 0 && state.records.some(Boolean)
        ? "Every term is saved. To give a saved term another term's outline, select it first (in the text or in Saved terms)."
        : "Not available right now.";
      else if (!available.length) note.textContent = "No term on this image has an outline yet. Once you have outlined one, its outline can be reused here.";
      else note.append("Put a saved outline on ", element("strong", "", labels[state.inHand]), ", then adjust it if needed and save as usual.");
      const list = element("ul", "copy-outline-items");
      list.setAttribute("role", "none");
      for (const index of available) {
        const item = element("li");
        item.setAttribute("role", "none");
        const button = element("button", "copy-outline-item");
        button.type = "button";
        button.setAttribute("role", "menuitem");
        const icon = element("i", "bi bi-check-circle-fill");
        icon.setAttribute("aria-hidden", "true");
        const shapes = shapeCount(state.records[index].boxCoordinates);
        button.append(icon, element("span", "copy-outline-item-name", labels[index]),
          element("span", "copy-outline-item-meta", shapes === 1 ? "1 shape" : `${shapes} shapes`));
        button.addEventListener("click", () => {
          hide();
          copyButton.focus();
          onPick?.(index);
        });
        item.append(button);
        list.append(item);
      }
      menu.replaceChildren(element("p", "copy-outline-title", "Select from existing"), note, ...(available.length ? [list] : []));
    }

    function renderButton() {
      copyButton?.setAttribute("aria-disabled", String(!choices().length));
    }

    function show(pin) {
      if (!menu) return;
      clearTimeout(closeTimer);
      pinned = pinned || pin;
      renderMenu();
      menu.hidden = false;
      open = true;
      copyButton.setAttribute("aria-expanded", "true");
      // Opens towards the image when the window ends first.
      menu.classList.remove("align-end");
      if (menu.getBoundingClientRect().right > window.innerWidth - 6) menu.classList.add("align-end");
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
      menu = element("div", "copy-outline-menu");
      menu.id = "copy-outline-menu";
      menu.hidden = true;
      menu.setAttribute("role", "menu");
      menu.setAttribute("aria-label", "Select from existing");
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
    }

    return {
      update(next) {
        state = {...state, ...next};
        renderAlso();
        renderButton();
        if (open) renderMenu();
      },
      // The ticked terms (indexes, in the order of the text) while the list is shown.
      alsoFor: () => alsoVisible ? [...ticked].sort((first, second) => first - second) : [],
      isTicked: index => alsoVisible && ticked.has(index),
      // Whether other unsaved terms exist, so the outline could be ticked for them once drawn.
      othersOpen: () => alsoChoices(state.records, state.current).length > 0,
      clear() {
        ticked.clear();
        hide();
        renderAlso();
      },
      close: hide
    };
  }

  window.SharedOutlines = {copyChoices, alsoChoices, shapeCount, joinNames, saveLabel};
  window.setupSharedOutlines = setupSharedOutlines;
})();
