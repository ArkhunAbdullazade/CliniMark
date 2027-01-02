"use strict";

// The Progress window: the light blue Progress button under the image opens it and loads its body from the server
// each time, so the figures are always current (Home/Progress, _Progress.cshtml). Two charts are drawn from the data
// block in that body, styled like the admin Overview's "Annotation activity" and "Progress by category" (dashboard.js),
// with the same data shaping (adminCharts.js). The image timer (imageTimer.js) pauses while the window is open. A
// failed load shows a short message with a way to try again; the annotation page underneath is never affected.
(() => {
  const dialog = document.getElementById("progress-dialog");
  const button = document.getElementById("progress-button");
  if (!dialog || !button) return;
  const body = dialog.querySelector("[data-progress-body]");
  const closeButton = dialog.querySelector("[data-progress-close]");
  let loading = 0;
  let charts = [];

  // The clinician's own chart in their block's green-teal; the project's chart in the admin Overview's blues (admin.css,
  // which annotation pages don't load). Keep in step with annotationWorkspace.css (.pw-you, .pw-study).
  const COLORS = {
    series: "#0f7a64", done: "#213e4f", active: "#5d8ca6", open: "#d3dee4",
    ink: "#1b252b", muted: "#5a6972", line: "#d6dcdf", lineSoft: "#e7ebed"
  };

  function clearCharts() {
    charts.forEach(chart => chart.destroy());
    charts = [];
  }

  function message(text, retry) {
    clearCharts();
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

  function drawCharts() {
    const source = body.querySelector("#pw-data");
    if (!source || !window.Chart || !window.AdminCharts) return;
    const data = JSON.parse(source.textContent);
    const font = getComputedStyle(document.documentElement).getPropertyValue("--font").trim();
    if (font) Chart.defaults.font.family = font;
    Chart.defaults.font.size = 12;
    Chart.defaults.color = COLORS.muted;
    Chart.defaults.borderColor = COLORS.lineSoft;
    Chart.defaults.plugins.tooltip.backgroundColor = COLORS.ink;
    Chart.defaults.plugins.tooltip.padding = 10;
    Chart.defaults.plugins.tooltip.cornerRadius = 4;
    Chart.defaults.maintainAspectRatio = false;
    if (window.matchMedia?.("(prefers-reduced-motion: reduce)").matches) Chart.defaults.animation = false;

    const bar = (label, values, background, extra) => ({
      label, data: values, backgroundColor: background, borderRadius: 1, borderSkipped: "start",
      maxBarThickness: 28, borderWidth: 0, ...extra
    });
    const integerAxis = { beginAtZero: true, ticks: { precision: 0 }, grid: { color: COLORS.lineSoft }, border: { display: false } };
    const plainAxis = { grid: { display: false }, border: { color: COLORS.line } };

    const activityCanvas = body.querySelector("#pw-activity-chart");
    if (activityCanvas) {
      const days = AdminCharts.daily(data.activity || [], new Date());
      charts.push(new Chart(activityCanvas, {
        type: "bar",
        data: { labels: days.labels, datasets: [bar("Medical terms answered", days.specialist, COLORS.series)] },
        options: {
          interaction: { mode: "index", intersect: false },
          plugins: { legend: { display: false } },
          scales: { x: { ...plainAxis, ticks: { autoSkip: true, maxRotation: 0 } }, y: integerAxis }
        }
      }));
    }

    const categoryCanvas = body.querySelector("#pw-category-chart");
    const categoryBox = body.querySelector("#pw-category-box");
    const dimension = body.querySelector("#pw-category-dimension");
    if (categoryCanvas && dimension) {
      const categoryChart = new Chart(categoryCanvas, {
        type: "bar",
        data: { labels: [], datasets: [] },
        options: {
          indexAxis: "y",
          interaction: { mode: "index", axis: "y", intersect: false },
          plugins: { legend: { display: false } },
          scales: { x: { ...integerAxis, stacked: true }, y: { ...plainAxis, stacked: true, ticks: { color: COLORS.ink, autoSkip: false } } }
        }
      });
      charts.push(categoryChart);
      const segment = (label, values, fill) => bar(label, values, fill, { borderWidth: { right: 2 }, borderColor: "#ffffff", borderSkipped: false, borderRadius: 0, maxBarThickness: 20 });
      const showCategories = () => {
        const shaped = AdminCharts.categorySeries((data.categories || {})[dimension.value], "specialist");
        categoryBox.style.height = `${Math.max(220, shaped.labels.length * 30 + 60)}px`;
        categoryChart.data.labels = shaped.labels;
        categoryChart.data.datasets = [segment("Done", shaped.done, COLORS.done), segment("In progress", shaped.active, COLORS.active), segment("Open", shaped.open, COLORS.open)];
        categoryChart.resize();
        categoryChart.update();
      };
      dimension.addEventListener("change", showCategories);
      showCategories();
    }
  }

  async function load() {
    const attempt = ++loading;
    message("Loading your progress…", false);
    try {
      const response = await fetch("/Home/Progress", {cache: "no-store", credentials: "same-origin", headers: {Accept: "text/html"}});
      if (attempt !== loading) return;
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      const html = await response.text();
      if (attempt !== loading) return;
      clearCharts();
      // The server renders this part of the page (Razor encodes every value in it).
      body.innerHTML = html;
      drawCharts();
    } catch {
      if (attempt === loading) message("Your progress could not load. Please check your connection and try again.", true);
    }
  }

  button.addEventListener("click", () => {
    if (!dialog.open) dialog.showModal();
    load();
  });
  closeButton?.addEventListener("click", () => dialog.close());
  // A click on the dimmed backdrop (outside the window's box) closes it too.
  dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
  dialog.addEventListener("close", () => { loading++; clearCharts(); });
})();
