const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const vm = require('node:vm');

const window = {};
const source = path.join(__dirname, '../../src/ZTMZ.PacenoteTool.ScriptEditor/Assets/Monaco/roadbook-edit.js');
vm.runInNewContext(fs.readFileSync(source, 'utf8'), { window });
vm.runInNewContext(fs.readFileSync(path.join(path.dirname(source), 'token-edits.js'), 'utf8'), { window });
const { planTokenEdit } = window.ztmzTokenEdits;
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

function applyTokenEdit(lines, action, selected) {
    const plan = planTokenEdit(lines, action);
    assert.ok(plan);
    const result = lines.slice();
    let previous;
    for (const { line, start, end, text } of plan.edits) {
        assert.ok(!previous || line < previous.line || line === previous.line && end <= previous.start);
        previous = { line, start };
        result[line] = result[line].slice(0, start) + text + result[line].slice(end);
    }
    assert.equal(plan.line, action.toLine ?? action.line);
    assert.equal(result[plan.line].slice(plan.start, plan.end), selected);
    return result;
}

test('reorder in either direction carries slash groups and selects the moved alias', () => {
    const line = '  -1.25 : 🟠 / long / cut , 3_left , finish  > 3_left # /long';
    const move = { type: 'moveToken', line: 0, toLine: 0, index: 0, slot: 5 };
    const [after] = applyTokenEdit([line], move, '🟠');
    assert.equal(after, '  -1.25 : 3_left , finish , 🟠 / long / cut  > 3_left # /long');
    const back = { ...move, index: 2, slot: 0 };
    assert.deepEqual(applyTokenEdit([after], back, '🟠'), [line]);
    for (const slot of [0, 1, 2, 3]) assert.equal(planTokenEdit([line], { ...move, slot }).edits.length, 0);
    assert.equal(planTokenEdit(['1,go,go'], { ...move, slot: 2 }).edits.length, 0);
});

test('cross-row moves keep annotations at their own distances and fill bare rows', () => {
    const move = { type: 'moveToken', line: 2, toLine: 0, index: 0, slot: 0 };
    const source = '  20: 3_left/dont_cut  > 🟠/ # 3_left';
    const empty = '  20  > 🟠/ # 3_left';
    const rows = ['+1e1 # keep', '@author', source];
    const moved = applyTokenEdit(rows, move, '3_left');
    assert.deepEqual(moved, ['+1e1,3_left/dont_cut # keep', '@author', empty]);
    const [filled] = applyTokenEdit(['11: > speech', , source], move, '3_left');
    assert.equal(filled, '11:3_left/dont_cut > speech');
    const [middle] = applyTokenEdit(['11,go,,finish', , source], { ...move, slot: 1 }, '3_left');
    assert.equal(middle, '11,go,3_left/dont_cut,finish');
});

test('move a single modifier only to a valid owner and never split a different group', () => {
    const rows = ['1,3_left/long/cut,finish', '2,go/early', '3'];
    const move = { type: 'moveToken', line: 0, index: 1, toLine: 1, slot: 1 };
    assert.deepEqual(applyTokenEdit(rows, move, 'long'), ['1,3_left/cut,finish', '2,go/long/early', '3']);
    assert.deepEqual(applyTokenEdit(rows, { ...move, toLine: 0, slot: 4 }, 'long'),
        ['1,3_left/cut,finish/long', '2,go/early', '3']);
    for (const change of [{ slot: 0 }, { toLine: 2, slot: 0 }, { index: 0 }, { index: 3, toLine: 0 }]) {
        assert.equal(planTokenEdit(rows, { ...move, ...change }), null);
    }
});

test('delete exactly one token, promoting the first modifier when deleting its base', () => {
    const remove = { type: 'deleteToken', line: 0 };
    const row = ' 12: go, left / long / cut, finish # left';
    for (const [index, expected] of [
        [0, ' 12: left / long / cut, finish # left'],
        [1, ' 12: go, long / cut, finish # left'],
        [2, ' 12: go, left / cut, finish # left'],
        [4, ' 12: go, left / long / cut # left']
    ]) assert.deepEqual(applyTokenEdit([row], { ...remove, index }, ''), [expected]);
    assert.deepEqual(applyTokenEdit([' 12 : go > go'], { ...remove, index: 0 }, ''), [' 12 > go']);
});

test('edit one distance in place with the script number grammar and no reordering', () => {
    const edit = { type: 'editDistance', line: 1, value: ' +.25e+2 ' };
    const rows = ['12,go', '  -10.030 : 3_left  > -10.030 # 3_left', '18,finish'];
    assert.deepEqual(applyTokenEdit(rows, edit, '+.25e+2'),
        ['12,go', '  +.25e+2 : 3_left  > -10.030 # 3_left', '18,finish']);
    assert.equal(planTokenEdit(rows, { ...edit, value: '-10.030' }).edits.length, 0);
    for (const value of ['', '0xFF', '1,2', '1e39', 'NaN', '1\n', null, 12]) {
        assert.equal(planTokenEdit(rows, { ...edit, value }), null);
    }
});

test('reject malformed source or target rows and stale coordinates', () => {
    const move = { type: 'moveToken', line: 0, toLine: 1, index: 0, slot: 0 };
    for (const bad of ['@author', '# 1,go', 'invalid,go', '1/go', '1,go//long', '1,go/', '1,go\\left', '2,,/long']) {
        assert.equal(planTokenEdit([bad, '2'], move), null);
        assert.equal(planTokenEdit(['1,go', bad], move), null);
    }
    for (const change of [{ index: -1 }, { index: 1 }, { line: '0' }, { slot: 0.5 }, { toLine: 2 },
        { slot: -1 }, { slot: 1 }, { type: 'unknown' }]) {
        assert.equal(planTokenEdit(['1,go', '2'], { ...move, ...change }), null);
    }
});
