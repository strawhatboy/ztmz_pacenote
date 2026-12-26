const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const vm = require('node:vm');

const window = {};
const source = path.join(__dirname, '../../src/ZTMZ.PacenoteTool.ScriptEditor/Assets/Monaco/roadbook-edit.js');
vm.runInNewContext(fs.readFileSync(source, 'utf8'), { window });
vm.runInNewContext(fs.readFileSync(path.join(path.dirname(source), 'token-edits.js'), 'utf8'), { window });
const { planTokenEdit, MODIFIER_FLAG, hasModifierFlag, modifierGroups, canModify } = window.ztmzTokenEdits;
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

function applyTokenEdit(lines, action, selected, enabled = false) {
    const plan = planTokenEdit(lines, action, enabled);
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

test('Monaco splits prefixes only when opted in and exposes matching source ranges', () => {
    const raw = '  120: caution \\ 5_left / dont_cut > raw\\text # read/only';
    assert.deepEqual(Array.from(parse(raw, 1).tokens, token => token.value), ['caution \\ 5_left', 'dont_cut']);
    const { tokens } = parse(raw, 1, true);
    assert.deepEqual(Array.from(tokens, token => raw.slice(token.start, token.end)), ['caution', '5_left', 'dont_cut']);
    assert.deepEqual(Array.from(tokens, token => token.separator), [':', '\\', '/']);
    assert.equal(tokens[modifierGroups(raw, true)[0].base].value, '5_left');
});

test('only the standalone flag enables grouping and only opted-in rows accept prefixes', () => {
    assert.equal(MODIFIER_FLAG, '@modifiers');
    assert.ok(hasModifierFlag(['@author Andy', '@modifiers', '1,go']));
    assert.ok(hasModifierFlag(['1,go', '  @modifiers \t# badges']));
    assert.equal(hasModifierFlag(['@modifiers 0', '@modifiersExtra', '# @modifiers', '1,go > @modifiers']), false);
    assert.ok(hasModifierFlag(['@author', '  # ztmz:modifiers=1 \t', '1,go']));
    assert.equal(hasModifierFlag(['1,go # ztmz:modifiers=1', '# ztmz:modifiers=10', '# ztmz:modifiers=1 extra']), false);
    const raw = '120:caution\\slow\\5_left/dont_cut/long,into,5_right/short > x\\y # /more';
    assert.equal(modifierGroups(raw).length, 0);
    assert.equal(modifierGroups('120,5_left/long', false).length, 0);
    assert.deepEqual(JSON.parse(JSON.stringify(modifierGroups(raw, true))), [
        { base: 2, prefixes: [0, 1], suffixes: [3, 4] },
        { base: 6, prefixes: [], suffixes: [7] }
    ]);
    assert.equal(planTokenEdit([raw], { type: 'deleteToken', line: 0, index: 1 }), null);
    for (const type of ['MODIFIER', 'ADJECTIVES', 'CAUTIONS', 'LINE', 'DRIVING', 'SURFACE', 'ROAD', 'PREPOSITIONS']) {
        assert.ok(canModify(type));
    }
    for (const type of ['CORNERS', 'LINKS', 'NUMBERS', 'SYSTEM', 'modifier', undefined]) assert.equal(canModify(type), false);
    assert.equal(canModify('CORNERS', 'tightens_to_2'), true);
    assert.equal(canModify('CORNERS', 'opens_to_flat'), true);
    assert.equal(canModify('CORNERS', '5_left'), false);
});

test('the first attachment works without the flag and subsequent attachments append on either side', () => {
    const action = { type: 'attachModifier', toLine: 0, base: 0, side: 'prefix', name: 'caution' };
    const initial = [' 120: 5_left/dont_cut  > 中文 # 5_left', '200,crest/30'];
    const flagged = applyTokenEdit(initial, action, 'caution');
    assert.deepEqual(flagged, [' 120: caution\\5_left/dont_cut  > 中文 # 5_left', '200,crest/30']);
    const more = applyTokenEdit(flagged, { ...action, name: 'slow', base: 1 }, 'slow', true);
    const result = applyTokenEdit(more, { ...action, name: 'long', base: 2, side: 'suffix' }, 'long', true);
    assert.deepEqual(result, [' 120: caution\\slow\\5_left/dont_cut/long  > 中文 # 5_left', '200,crest/30']);
});

test('move an existing call into a badge, change sides, reassign it, or detach to a plain call', () => {
    const action = { type: 'attachModifier', line: 0, index: 0, toLine: 0, base: 1, side: 'prefix' };
    assert.deepEqual(applyTokenEdit(['1: caution , 5_left'], action, 'caution'), ['1: caution \\ 5_left']);
    assert.deepEqual(applyTokenEdit(['1: 5_left , long'], { ...action, base: 0, side: 'suffix', index: 1 }, 'long'),
        ['1: 5_left / long']);
    const rows = applyTokenEdit(['1,caution,5_left,turn', '2,3_right/long'], action, 'caution');
    assert.deepEqual(rows, ['1,caution\\5_left,turn', '2,3_right/long']);
    assert.equal(planTokenEdit(rows, action, true).edits.length, 0);
    const flipped = applyTokenEdit(rows, { ...action, side: 'suffix' }, 'caution', true);
    assert.deepEqual(flipped, ['1,5_left/caution,turn', '2,3_right/long']);
    const moved = applyTokenEdit(flipped, { ...action, index: 1, base: 0, toLine: 1, side: 'suffix' }, 'caution', true);
    assert.deepEqual(moved, ['1,5_left,turn', '2,3_right/long/caution']);
    const detach = { type: 'moveToken', line: 1, index: 2, toLine: 1, slot: 3 };
    assert.deepEqual(applyTokenEdit(moved, detach, 'caution', true), ['1,5_left,turn', '2,3_right/long,caution']);
    assert.deepEqual(applyTokenEdit(moved, { ...detach, index: 1, toLine: 0, slot: 1 }, 'long', true),
        ['1,5_left,long,turn', '2,3_right/caution']);
});

test('owner moves carry all badges, deletion ungroups each one, and badge removal touches only itself', () => {
    const line = '1: go, care\\slow\\🟠/long/early, finish # check';
    const move = { type: 'moveToken', line: 0, index: 3, toLine: 1, slot: 0 };
    assert.deepEqual(applyTokenEdit([line, '2 > bare'], move, '🟠', true),
        ['1: go, finish # check', '2,care\\slow\\🟠/long/early > bare']);
    const remove = { type: 'deleteToken', line: 0, index: 3 };
    assert.deepEqual(applyTokenEdit([line], remove, '', true), ['1: go, care,slow,long,early, finish # check']);
    assert.deepEqual(applyTokenEdit([line], { ...remove, index: 2 }, '', true),
        ['1: go, care\\🟠/long/early, finish # check']);
    assert.deepEqual(applyTokenEdit([line], { ...remove, index: 4 }, '', true),
        ['1: go, care\\slow\\🟠/early, finish # check']);
});

test('plain insertions cannot split a group and malformed or nested modifiers cannot be attached', () => {
    const line = '1,care\\5_left/long,finish';
    const insert = { type: 'insertToken', line: 0, slot: 3, name: 'into' };
    assert.deepEqual(applyTokenEdit([line], insert, 'into', true), ['1,care\\5_left/long,into,finish']);
    for (const slot of [1, 2]) assert.equal(planTokenEdit([line], { ...insert, slot }, true), null);
    const attach = { type: 'attachModifier', toLine: 0, base: 1, side: 'prefix', name: 'bad' };
    for (const change of [{ base: 0 }, { base: 2 }, { base: 5 }, { side: 'before' }, { name: 'a\\b' }, { name: 'x,y' }]) {
        assert.equal(planTokenEdit([line], { ...attach, ...change }, true), null);
    }
    assert.equal(planTokenEdit([line], { ...attach, name: undefined, line: 0, index: 1, base: 3 }, true), null);
    for (const bad of ['1\\a', '1,a/b\\c', '1,a\\', '1,a\\\\b', '1,a,\\b', '1,a/\\b', '1,a\\/b']) {
        assert.equal(modifierGroups(bad, true).length, 0);
        assert.equal(planTokenEdit([bad], { ...attach, base: 0 }, true), null);
    }
});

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
