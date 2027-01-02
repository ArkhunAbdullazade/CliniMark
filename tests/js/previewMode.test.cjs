// previewMode.js: on the study team's read-only preview of a participant's page, reads go to the admin's copies,
// the assignment check always says yes, and nothing that would save is ever sent.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '../../src/CliniMark.Presentation/wwwroot/js/previewMode.js'), 'utf8');

function page(preview) {
  const sent = [], listeners = {}, nodes = [];
  const location = {origin: 'https://clinimark.example', href: 'https://clinimark.example/Admin/Participants/Preview/p1'};
  class Response_ { constructor(body, init) { this.body = body; this.status = init.status; this.ok = init.status < 400; } async json() { return JSON.parse(this.body); } }
  const context = {
    URL, Response: Response_, setTimeout: () => 0, clearTimeout: () => {},
    location,
    navigator: {sendBeacon: () => { sent.push('beacon'); return true; }},
    fetch: async (url, init) => { sent.push({url: String(url), method: init?.method || 'GET'}); return new Response_('{}', {status: 200}); },
    document: {
      getElementById: id => nodes.find(node => node.id === id) || null,
      createElement: () => ({classList: {add() {}, remove() {}}, setAttribute() {}}),
      body: {appendChild: node => { nodes.push(node); return node; }},
      addEventListener: (name, callback) => { (listeners[name] ||= []).push(callback); }
    },
    Element: class {}
  };
  context.window = context;
  if (preview) context.cliniMarkPreview = preview;
  vm.createContext(context);
  vm.runInContext(source, context);
  return {context, sent, listeners, location, nodes};
}

const settings = {back: '/Admin/Participants/Details/p1', annotations: '/Admin/Participants/PreviewAnnotations/p1', progress: '/Admin/Participants/PreviewProgress/p1'};

test('does nothing on the participant\'s own page', async () => {
  const p = page(null);
  await p.context.fetch('/MedData/ProcessAnnotatedMedData', {method: 'POST'});
  assert.deepEqual(p.sent.map(item => item.url), ['/MedData/ProcessAnnotatedMedData']);
});

test('the saved answers and the Progress window come from the admin copies for the participant', async () => {
  const p = page(settings);
  await p.context.fetch('/MedData/CurrentAnnotations?medDataId=42');
  await p.context.fetch('/Home/Progress', {cache: 'no-store'});
  await p.context.fetch('/study-images/42/abc.png');
  assert.deepEqual(p.sent.map(item => item.url), ['/Admin/Participants/PreviewAnnotations/p1?medDataId=42', settings.progress, '/study-images/42/abc.png']);
});

test('the assignment check always says the image is theirs, without asking the server', async () => {
  const p = page(settings);
  const response = await p.context.fetch('/MedData/AssignmentStatus?medDataId=42', {cache: 'no-store'});
  assert.deepEqual(await response.json(), {success: true, assigned: true});
  assert.equal(p.sent.length, 0);
});

test('nothing that would save is ever sent, and a note says so', async () => {
  const p = page(settings);
  for (const [url, method] of [['/MedData/ProcessAnnotatedMedData', 'POST'], ['/MedData/RecordTime', 'POST'], ['/MedData/SkipImage?medDataId=42', 'PUT'],
    ['/MedData/NextImage?medDataId=42', 'PUT'], ['/Identity/Logout', 'POST'], ['/MedData/SaveMetadataChecks', 'POST'], ['/MedData/SaveImageComment', 'POST']]) {
    const response = await p.context.fetch(url, {method});
    assert.equal(response.status, 403, url);
    assert.match((await response.json()).message, /nothing is saved/);
  }
  assert.equal(p.context.navigator.sendBeacon('/x', 'y'), true);
  assert.equal(p.sent.length, 0, 'No request left the page');
  assert.equal(p.nodes.length, 1, 'One note is shown');
});

test('Log Out and Filters lead back to the participant\'s admin page', () => {
  const p = page(settings);
  let prevented = 0, stopped = 0;
  for (const selector of ['#end-button', '.filters-button']) {
    const target = Object.assign(new p.context.Element(), {closest: wanted => wanted.includes(selector) ? target : null});
    p.listeners.click[0]({target, preventDefault: () => prevented++, stopImmediatePropagation: () => stopped++});
  }
  assert.equal(prevented, 2);
  assert.equal(stopped, 2);
  assert.equal(p.location.href, settings.back);
});
