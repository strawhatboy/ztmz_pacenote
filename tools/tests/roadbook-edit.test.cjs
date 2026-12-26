const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const vm = require('node:vm');

const window = {};
const source = path.join(__dirname, '../../src/ZTMZ.PacenoteTool.ScriptEditor/Assets/Monaco/roadbook-edit.js');
vm.runInNewContext(fs.readFileSync(source, 'utf8'), { window });
const { parse, insertion, boundaryAt, distanceInsertion, distanceAdjustments } = window.ztmzRoadbook;

function apply(line, boundary, modifier = false, cursor) {
    const row = parse(line, 1);
    if (cursor !== undefined) boundary = boundaryAt(row, cursor);
    const change = insertion(row, boundary, 'long', modifier, cursor);
    return change && line.slice(0, change.start) + change.text + line.slice(change.end ?? change.start);
}

test('card gaps preserve exact distances, whitespace, raw text and comments', () => {
    const line = '  -12.50 : 3_left/dont_cut, 3_left > 左三 # 3_left';
    assert.equal(apply(line, 0), '  -12.50 : long,3_left/dont_cut, 3_left > 左三 # 3_left');
    assert.equal(apply(line, 1), '  -12.50 : 3_left/long/dont_cut, 3_left > 左三 # 3_left');
    assert.equal(apply(line, 2), '  -12.50 : 3_left/dont_cut,long, 3_left > 左三 # 3_left');
    assert.equal(apply(line, 3), '  -12.50 : 3_left/dont_cut, 3_left,long > 左三 # 3_left');
});

test('empty calls use existing delimiters and modifier mode needs a base', () => {
    assert.equal(apply('42 # note', 0), '42,long # note');
    assert.equal(apply('42: > note', 0), '42:long > note');
    assert.equal(apply('42,3_left,,right', 1), '42,3_left,long,right');
    assert.equal(apply('42,3_left/,right', 1), '42,3_left/long,right');
    assert.equal(apply('42:3_left, # note', 1, true), '42:3_left/long # note');
    assert.equal(apply('42,3_left,6_right', 1, true), '42,3_left/long,6_right');
    assert.equal(apply('42,', 0, true), null);
    assert.equal(apply('42,3_left', 0, true), null);
});

test('modifiers stay attached to the call before a run of empty fields', () => {
    assert.equal(apply('120,go,,', null, true, 8), '120,go/long,');
    assert.equal(apply('120,go/,,,80', null, true, 9), '120,go/long,,,80');
    assert.equal(apply('120,go,,', null, false, 8), '120,go,,long');
});

test('cursor insertions snap to token edges and respect raw text boundaries', () => {
    const line = '12,3_left,3_left # note';
    assert.equal(apply(line, null, false, 4), '12,long,3_left,3_left # note');
    assert.equal(apply(line, null, false, 8), '12,3_left,long,3_left # note');
    assert.equal(apply(line, null, false, 15), '12,3_left,3_left,long # note');
    assert.equal(apply(line, null, false, 20), null);
    assert.equal(apply('12,3_left > test', null, false, 14), null);
    assert.equal(apply('12,3_left,  ', null, false, 12), '12,3_left,  long');
});

test('headers, malformed records and invalid token names cannot be edited', () => {
    for (const line of ['@author Test', '# note', '> raw', '', 'bad,3_left', '12/3_left', '12,3_left\\long']) {
        assert.equal(apply(line, 0), null);
    }
    for (const name of ['a,b', 'foo/bar', '#', '>', 'a\nb', ' foo']) {
        assert.equal(insertion(parse('12,3_left', 1), 0, name), null);
    }
});

function addRow(text, input) {
    const eol = text.includes('\r\n') ? '\r\n' : '\n';
    const lines = text.split(eol);
    const change = distanceInsertion(lines, eol, input);
    if (!change) return null;
    const i = change.lineNumber - 1;
    lines[i] = lines[i].slice(0, change.start) + change.text + lines[i].slice(change.start);
    const result = lines.join(eol);
    const target = (change.targetLine ?? change.lineNumber) - 1;
    const offset = (target === i ? change.start : 0) + (change.caret ?? change.text.length);
    assert.equal(result.split(eol)[target].slice(0, offset).trim(), input.trim());
    return result;
}

test('new distances use the first larger call, preserve equals and never reorder the source', () => {
    const prefix = '@author Bob\r\n# start\r\n\r\n-3.5:go\r\n0,3_left # note\r\n0,3_right > 20\r\n';
    const suffix = '  25.50 ,right\r\n20,left\r\n# end\r\n';
    assert.equal(addRow(prefix + suffix, ' 0 '), prefix + '0\r\n' + suffix);
    assert.equal(addRow(prefix + suffix, '+10.25'), prefix + '+10.25\r\n' + suffix);
    assert.equal(addRow('10,3_left\n# end\n', '15'), '10,3_left\n15\n# end\n');
    assert.equal(addRow('10,3_left\n', '15'), '10,3_left\n15\n');
    assert.equal(addRow('10,3_left', '15'), '10,3_left\n15');
    assert.equal(addRow('# head\n10\n', '-0.125'), '# head\n-0.125\n10\n');
});

test('new documents, whitespace, metadata and final EOL are preserved', () => {
    assert.equal(addRow('', '0'), '0');
    assert.equal(addRow('  ', '0'), '  0');
    assert.equal(addRow('@dynamic\n# note', '-1'), '@dynamic\n# note\n-1');
    assert.equal(addRow('@dynamic\r\n# note\r\n', '-1'), '@dynamic\r\n# note\r\n-1\r\n');
    assert.equal(addRow('# intro\n\n', '.5'), '# intro\n\n.5\n');
});

test('invalid distance input yields no edit', () => {
    for (const value of ['', ' ', '-', 'NaN', 'Infinity', '0x10', '1e40', '3,5', '3_left', '9\n2']) {
        assert.equal(addRow('1,go', value), null);
    }
});

test('shift distances includes bare rows, signs, decimals, raw text and comments', () => {
    const lines = ['@author 123', '# 40,turn', '', ' -5.5', '+.5 # previous', '100,3_left/long,20', '20 > raw',
        '0.1:go', '.0025', '12e1,5_left', 'not_a_distance,20'];
    const edits = distanceAdjustments(lines, 0.2);
    for (const { lineNumber, start, end, text } of edits) {
        const line = lines[lineNumber - 1];
        lines[lineNumber - 1] = line.slice(0, start) + text + line.slice(end);
    }
    assert.deepEqual(lines, ['@author 123', '# 40,turn', '', ' -5.3', '0.7 # previous', '100.2,3_left/long,20', '20.2 > raw',
        '0.3:go', '0.2025', '120.2,5_left', 'not_a_distance,20']);
});

test('shift distances ignores no-op input and never partially applies out-of-range shifts', () => {
    for (const value of [0, NaN, Infinity, 2e38])
        assert.equal(distanceAdjustments(['1,go', '2e38,finish'], value).length, 0);
    assert.equal(distanceAdjustments(['# no rows', '@dynamic'], -1).length, 0);
    assert.equal(distanceAdjustments(['0'], -1.5)[0].text, '-1.5');
});
