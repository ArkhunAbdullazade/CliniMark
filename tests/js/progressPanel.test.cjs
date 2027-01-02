// progressPanel.js: the light blue Progress button opens the Progress window and loads it fresh each time; a failed
// load offers a retry; the two charts are drawn like the admin Overview's from the data block the server sends.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '../../src/CliniMark.Presentation/wwwroot/js/progressPanel.js'), 'utf8');
const AdminCharts = require('../../src/CliniMark.Presentation/wwwroot/js/admin/adminCharts.js');
const flush = () => new Promise(setImmediate);

class Element_ {
  constructor(tag = 'div') { this.tagName = tag; this.listeners = {}; this.children = []; this.textContent = ''; this.innerHTML = ''; this.style = {}; this.nodes = {}; }
  addEventListener(name, callback) { (this.listeners[name] ||= []).push(callback); }
  fire(name, event = {}) { for (const callback of this.listeners[name] || []) callback(event); }
  click() { this.fire('click', {target: this}); }
  appendChild(child) { this.children.push(child); return child; }
  replaceChildren() { this.children = []; this.innerHTML = ''; this.nodes = {}; }
  querySelector(selector) { return this.nodes[selector] || null; }
}

function page(responses, {withCharts = false} = {}) {
  const body = new Element_(), close = new Element_('button'), button = new Element_('button');
  const dialog = Object.assign(new Element_('dialog'), {open: false, opened: 0,
    showModal() { this.open = true; this.opened++; }, close() { this.open = false; this.fire('close'); },
    querySelector: selector => ({'[data-progress-body]': body, '[data-progress-close]': close})[selector]});
  const calls = [], charts = [];
  class Chart {
    constructor(canvas, config) { this.canvas = canvas; this.config = config; this.data = config.data; this.options = config.options; this.destroyed = false; this.updates = 0; charts.push(this); }
    update() { this.updates++; }
    resize() {}
    destroy() { this.destroyed = true; }
  }
  Chart.defaults = {font: {}, plugins: {tooltip: {}}};
  const context = {
    fetch: async (url, options) => {
      calls.push({url, ...options});
      const next = responses.shift();
      if (next instanceof Error) throw next;
      return next;
    },
    document: {
      documentElement: {},
      getElementById: id => ({'progress-dialog': dialog, 'progress-button': button})[id],
      createElement: tag => new Element_(tag)
    },
    getComputedStyle: () => ({getPropertyValue: () => ''}),
    matchMedia: () => ({matches: false})
  };
  if (withCharts) Object.assign(context, {Chart, AdminCharts});
  vm.createContext(context);
  context.window = context;
  vm.runInContext(source, context, {filename: 'progressPanel.js'});
  const shown = () => body.innerHTML || body.children.map(child => child.textContent).join(' | ');
  return {dialog, body, close, button, calls, charts, shown};
}

const html = (text, nodes) => ({ok: true, status: 200, text: async () => text, nodes});

test('the button opens the window and loads the figures without caching', async () => {
  const p = page([html('<section>Your annotations</section>')]);
  assert.equal(p.dialog.open, false, 'Nothing opens by itself');
  p.button.click();
  assert.equal(p.dialog.open, true);
  assert.match(p.shown(), /Loading your progress/);
  await flush();
  assert.equal(p.shown(), '<section>Your annotations</section>');
  assert.equal(p.calls.length, 1);
  assert.equal(p.calls[0].url, '/Home/Progress');
  assert.equal(p.calls[0].cache, 'no-store');
});

test('opening it again loads the figures again, so they are current', async () => {
  const p = page([html('first'), html('second')]);
  p.button.click();
  await flush();
  p.close.click();
  assert.equal(p.dialog.open, false);
  p.button.click();
  await flush();
  assert.equal(p.shown(), 'second');
  assert.equal(p.dialog.opened, 2);
});

test('a failed load says so and offers to try again', async () => {
  const p = page([{ok: false, status: 500, text: async () => 'error page'}, new Error('offline'), html('loaded')]);
  p.button.click();
  await flush();
  assert.match(p.shown(), /could not load/);
  assert.doesNotMatch(p.shown(), /error page/, 'A server error page is never shown inside the window');
  const retry = p.body.children.find(child => child.textContent === 'Try again');
  assert.ok(retry);
  retry.click();
  await flush();
  assert.match(p.shown(), /could not load/);
  p.body.children.find(child => child.textContent === 'Try again').click();
  await flush();
  assert.equal(p.shown(), 'loaded');
});

test('a slow first load never replaces a newer one, and closing drops a load still on its way', async () => {
  let release;
  const slow = new Promise(resolve => { release = () => resolve(html('old')); });
  const p = page([slow, html('new')]);
  p.button.click();
  p.button.click();
  await flush();
  assert.equal(p.shown(), 'new');
  release();
  await flush();
  assert.equal(p.shown(), 'new');

  let late;
  const q = page([new Promise(resolve => { late = () => resolve(html('too late')); })]);
  q.button.click();
  q.close.click();
  late();
  await flush();
  assert.doesNotMatch(q.shown(), /too late/);
});

test('a click on the dimmed backdrop closes it', () => {
  const p = page([html('x')]);
  p.button.click();
  p.dialog.fire('click', {target: p.dialog});
  assert.equal(p.dialog.open, false);
});

test('draws the daily chart and the category chart like the Overview, and the category list switches the chart', async () => {
  const data = {
    activity: [{hour: new Date().toISOString(), specialist: 4, student: 0}],
    categories: {
      Speciality: [{value: 'neurology', label: 'Neurology', specialist: {done: 1, active: 0, open: 2}}, {value: 'cardiology', label: 'Cardiology', specialist: {done: 3, active: 1, open: 0}}],
      Modality: [{value: 'mri', label: 'MRI', specialist: {done: 2, active: 0, open: 5}}]
    }
  };
  const p = page([html('<section>figures</section>'), html('<section>again</section>')], {withCharts: true});
  const dimension = Object.assign(new Element_('select'), {value: 'Speciality'});
  const box = new Element_();
  // The server's HTML would create these nodes; the fake body hands them out once the HTML is in.
  const nodes = () => ({'#pw-data': {textContent: JSON.stringify(data)}, '#pw-activity-chart': new Element_('canvas'),
    '#pw-category-chart': new Element_('canvas'), '#pw-category-box': box, '#pw-category-dimension': dimension});
  const originalSet = Object.getOwnPropertyDescriptor(Element_.prototype, 'innerHTML');
  let html_ = '';
  Object.defineProperty(p.body, 'innerHTML', {get: () => html_, set: value => { html_ = value; p.body.nodes = value ? nodes() : {}; }});
  assert.equal(originalSet, undefined);

  p.button.click();
  await flush();
  assert.equal(p.charts.length, 2);
  const [daily, categories] = p.charts;
  assert.equal(daily.data.datasets.length, 1);
  assert.equal(daily.data.datasets[0].data.at(-1), 4, "Today's answers are the last bar");
  assert.deepEqual([...categories.data.labels], ['Cardiology', 'Neurology'], 'A to Z, as on the Overview');
  assert.deepEqual([...categories.data.datasets.map(set => set.label)], ['Done', 'In progress', 'Open']);
  assert.deepEqual([...categories.data.datasets[0].data], [3, 1]);
  assert.equal(categories.options.indexAxis, 'y');

  dimension.value = 'Modality';
  dimension.fire('change');
  assert.deepEqual([...categories.data.labels], ['MRI']);
  assert.deepEqual([...categories.data.datasets[2].data], [5]);

  // Opening again draws fresh charts and removes the old ones.
  p.close.click();
  assert.ok(daily.destroyed && categories.destroyed);
  p.button.click();
  await flush();
  assert.equal(p.charts.length, 4);
});

test('someone with no answers yet gets no daily chart, and the rest still draws', async () => {
  const p = page([html('x')], {withCharts: true});
  const data = {activity: [], categories: {Modality: []}};
  let html_ = '';
  Object.defineProperty(p.body, 'innerHTML', {get: () => html_, set: value => { html_ = value; p.body.nodes = value ? {
    '#pw-data': {textContent: JSON.stringify(data)}, '#pw-category-chart': new Element_('canvas'), '#pw-category-box': new Element_(),
    '#pw-category-dimension': Object.assign(new Element_('select'), {value: 'Modality'})} : {}; }});
  p.button.click();
  await flush();
  assert.equal(p.charts.length, 1);
  assert.equal(p.charts[0].options.indexAxis, 'y');
});
