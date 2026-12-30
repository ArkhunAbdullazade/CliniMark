// progressPanel.js: the header button opens "Your progress" and loads it fresh each time; a failed load offers a retry.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '../../src/CliniMark.Presentation/wwwroot/js/progressPanel.js'), 'utf8');
const flush = () => new Promise(setImmediate);

class Element_ {
  constructor(tag = 'div') { this.tagName = tag; this.listeners = {}; this.children = []; this.textContent = ''; this.innerHTML = ''; }
  addEventListener(name, callback) { (this.listeners[name] ||= []).push(callback); }
  fire(name, event = {}) { for (const callback of this.listeners[name] || []) callback(event); }
  click() { this.fire('click', {target: this}); }
  appendChild(child) { this.children.push(child); return child; }
  replaceChildren() { this.children = []; this.innerHTML = ''; }
}

function page(responses) {
  const body = new Element_(), close = new Element_('button'), button = new Element_('button');
  const dialog = Object.assign(new Element_('dialog'), {open: false, opened: 0,
    showModal() { this.open = true; this.opened++; }, close() { this.open = false; },
    querySelector: selector => ({'[data-progress-body]': body, '[data-progress-close]': close})[selector]});
  const calls = [];
  const context = {
    fetch: async (url, options) => {
      calls.push({url, ...options});
      const next = responses.shift();
      if (next instanceof Error) throw next;
      return next;
    },
    document: {
      getElementById: id => ({'progress-dialog': dialog, 'progress-button': button})[id],
      createElement: tag => new Element_(tag)
    }
  };
  vm.runInNewContext(source, context, {filename: 'progressPanel.js'});
  const shown = () => body.innerHTML || body.children.map(child => child.textContent).join(' | ');
  return {dialog, body, close, button, calls, shown};
}

const html = text => ({ok: true, status: 200, text: async () => text});

test('the button opens the panel and loads the figures without caching', async () => {
  const p = page([html('<section>Your work</section>')]);
  assert.equal(p.dialog.open, false, 'Nothing opens by itself');
  p.button.click();
  assert.equal(p.dialog.open, true);
  assert.match(p.shown(), /Loading your progress/);
  await flush();
  assert.equal(p.shown(), '<section>Your work</section>');
  assert.equal(p.calls.length, 1);
  assert.equal(p.calls[0].url, '/Home/MyProgress');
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
  assert.doesNotMatch(p.shown(), /error page/, 'A server error page is never shown inside the panel');
  const retry = p.body.children.find(child => child.textContent === 'Try again');
  assert.ok(retry);
  retry.click();
  await flush();
  assert.match(p.shown(), /could not load/);
  p.body.children.find(child => child.textContent === 'Try again').click();
  await flush();
  assert.equal(p.shown(), 'loaded');
});

test('a slow first load never replaces a newer one', async () => {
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
});

test('a click on the dimmed backdrop closes it', () => {
  const p = page([html('x')]);
  p.button.click();
  p.dialog.fire('click', {target: p.dialog});
  assert.equal(p.dialog.open, false);
});
