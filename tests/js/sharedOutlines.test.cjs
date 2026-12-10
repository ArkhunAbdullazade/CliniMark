const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname,
  '../../src/CliniMark.Presentation/wwwroot/js/sharedOutlines.js'), 'utf8');
const context = {window: {}};
vm.runInNewContext(source, context, {filename: 'sharedOutlines.js'});
const {copyChoices, alsoChoices, shapeCount, joinNames, saveLabel, modeOf, NAMES, LINES} = context.window.SharedOutlines;

const outline = '{"version":1,"annotations":[{"type":"rectangle"},{"type":"freehand"}]}';
const records = [
  {pressedButton: 'Save and Next Term', boxCoordinates: outline},
  null,
  {pressedButton: 'Not Visible/Abstract', boxCoordinates: ''},
  {pressedButton: 'Save and Next Term', boxCoordinates: outline},
  null
];

test('only saved outlines are offered to copy, never the term in hand', () => {
  assert.deepEqual(Array.from(copyChoices(records, 1)), [0, 3]);
  assert.deepEqual(Array.from(copyChoices(records, 3)), [0], 'A saved term open to change is not offered to itself');
  assert.deepEqual(Array.from(copyChoices([null, null], 0)), []);
});

test('the terms to apply an outline to are those with no answer yet, besides the term in hand', () => {
  assert.deepEqual(Array.from(alsoChoices(records, 1)), [4]);
  assert.deepEqual(Array.from(alsoChoices([null, null, null], 0)), [1, 2]);
  assert.deepEqual(Array.from(alsoChoices(records, 3)), [1, 4], 'Also while a saved term is open to change');
  assert.deepEqual(Array.from(alsoChoices([null, null], -1)), [], 'Nothing to apply to with no term in hand');
});

test('the one button copies onto an empty term and applies a drawn outline to other terms', () => {
  assert.equal(modeOf(false), 'copy');
  assert.equal(modeOf(true), 'apply');
  assert.equal(NAMES.copy, 'Same annotation as…');
  assert.equal(NAMES.apply, 'Apply same annotation to…');
  for (const mode of ['copy', 'apply'])
    assert.equal(Array.from(LINES[mode]).join(' '), NAMES[mode], 'The two lines on the button spell the full name');
  assert.deepEqual(Array.from(copyChoices(records, -1)), [], 'Nothing to copy onto with no term in hand');
});

test('shapes are counted from the saved outline, and broken text counts none', () => {
  assert.equal(shapeCount(outline), 2);
  assert.equal(shapeCount('not json'), 0);
  assert.equal(shapeCount('{"annotations":"x"}'), 0);
});

test('names and the save button read naturally', () => {
  assert.equal(joinNames(['mass']), 'mass');
  assert.equal(joinNames(['mass', 'rim']), 'mass and rim');
  assert.equal(joinNames(['mass', 'rim', 'cyst']), 'mass, rim and cyst');
  assert.equal(saveLabel(0), 'Save and Next Term');
  assert.equal(saveLabel(2), 'Save for 3 terms');
  assert.equal(saveLabel(0, 'Save changes'), 'Save changes');
  assert.equal(saveLabel(1, 'Save changes'), 'Save for 2 terms');
});
