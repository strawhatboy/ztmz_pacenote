/* global window */
// Shared by the desktop Monaco editor and VS Code. All offsets are zero-based
// UTF-16, before the change for edits and after the change for the selection.
(() => {
    const MODIFIER_FLAG = '@modifiers';
    const LEGACY_MODIFIER_FLAG = '# ztmz:modifiers=1';
    const modifierTypes = new Set(['MODIFIER', 'ADJECTIVES', 'CAUTIONS', 'LINE', 'DRIVING',
        'SURFACE', 'ROAD', 'PREPOSITIONS']);

    function hasModifierFlag(lines) {
        return Array.isArray(lines) && lines.some(line => {
            if (typeof line !== 'string') return false;
            const trimmed = line.trim();
            return trimmed === LEGACY_MODIFIER_FLAG ||
                (trimmed.startsWith('@') && trimmed.split('#', 1)[0].trimEnd() === MODIFIER_FLAG);
        });
    }

    function canModify(type, name = '') {
        // The catalog files corner transitions under CORNERS, along with the
        // actual turns. Only the transitions can qualify another turn.
        return modifierTypes.has(type) || (type === 'CORNERS' && /^(?:tightens|opens)_to(?:_|$)/.test(name));
    }

    function isDistance(value) {
        return /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(value) &&
            Number.isFinite(Math.fround(Number(value)));
    }

    function validName(name) {
        return typeof name === 'string' && name && name.trim() === name && !/[,/:\\>#\r\n]/.test(name);
    }

    // Read only affected rows. A field records the separator on its left.
    // Prefixes lead into the base with backslashes, suffixes follow with
    // slashes. Empty comma fields are not tokens and still remain in the text.
    function readRow(lines, line, enabled) {
        if (!Number.isInteger(line) || line < 0 || line >= lines.length) return null;
        const raw = lines[line];
        if (typeof raw !== 'string' || /[\r\n]/.test(raw)) return null;
        const code = raw.split(/[>#]/, 1)[0];
        if (!enabled && code.includes('\\')) return null;
        const tokens = [];
        let distance;
        let offset = 0;
        for (const match of code.matchAll(/[,/:\\]|$/g)) {
            const value = code.slice(offset, match.index).trim();
            const start = value ? code.indexOf(value, offset) : match.index;
            const field = { start, end: start + value.length, separator: offset - 1,
                prefixed: code[offset - 1] === '\\', suffix: code[offset - 1] === '/' };
            if (!offset) {
                if (!isDistance(value)) return null;
                distance = field;
            } else {
                if ((field.prefixed || field.suffix) && (!value || !tokens.length)) return null;
                if (!value && /[/\\]/.test(match[0])) return null;
                if (field.prefixed && tokens.at(-1).suffix) return null;
                if (value) tokens.push(field);
            }
            offset = match.index + 1;
        }
        return { line, code, tokens, distance };
    }

    function isBadge(tokens, index) {
        return tokens[index].suffix || tokens[index + 1]?.prefixed;
    }

    function span(tokens, index) {
        let first = index;
        let last = index;
        if (!isBadge(tokens, index)) {
            while (tokens[first].prefixed) first--;
            while (tokens[last + 1]?.suffix) last++;
        }
        return { first, last };
    }

    function modifierGroups(raw, enabled = false) {
        if (!enabled) return [];
        const row = readRow([raw], 0, true);
        if (!row) return [];
        const groups = [];
        const { tokens } = row;
        for (let base = 0; base < tokens.length; base++) {
            const { first, last } = span(tokens, base);
            if (first === last) continue;
            const prefixes = [];
            const suffixes = [];
            for (let i = first; i < base; i++) prefixes.push(i);
            for (let i = base + 1; i <= last; i++) suffixes.push(i);
            groups.push({ base, prefixes, suffixes });
        }
        return groups;
    }

    function removal(row, first, last) {
        const { code, tokens, distance, line } = row;
        const token = tokens[first];
        const next = tokens[last + 1];
        // Keep the distance separator and the separator of the next owner.
        if (next && (!first || next.prefixed || (!token.suffix && next.suffix))) {
            const end = tokens[last].end;
            const separator = code.slice(end, next.start).match(/^\s*[,/:\\]\s*/)[0];
            return { line, start: token.start, end: end + separator.length, text: '' };
        }
        const left = tokens[first - 1] || distance;
        const start = code.slice(left.end, token.separator).trim() ? token.separator : left.end;
        return { line, start, end: tokens[last].end, text: '' };
    }

    function deleteToken(row, index, enabled) {
        const edit = removal(row, index, index);
        const edits = [edit];
        if (enabled) {
            // Deleting an owner keeps *all* former badges as ordinary calls.
            const { first, last } = span(row.tokens, index);
            for (let i = first + 1; i <= last; i++) {
                const start = row.tokens[i].separator;
                if (start < edit.start || start >= edit.end) {
                    edits.push({ line: row.line, start, end: start + 1, text: ',' });
                }
            }
            edits.sort((a, b) => b.start - a.start);
        }
        return { edits, line: row.line, start: edit.start, end: edit.start };
    }

    function unchanged(row, token) {
        return { edits: [], line: row.line, start: token.start, end: token.end };
    }

    // Return edits in reverse source order. Merge touching operations so
    // repositioning a badge adjacent to its owner is one unambiguous edit.
    function place(target, position, text, offset, length, remove) {
        const { line, code } = target;
        const insert = { line, start: position, end: position, text };
        const edits = [insert];
        let start = position + offset;
        if (remove) {
            if (remove.line === line && remove.end <= position) start -= remove.end - remove.start;
            if (remove.line === line && (position === remove.start || position === remove.end)) {
                insert.start = remove.start;
                insert.end = remove.end;
            } else {
                edits.push(remove);
                edits.sort((a, b) => b.line - a.line || b.start - a.start);
            }
            if (remove.line === line) {
                let result = code;
                for (const edit of edits) result = result.slice(0, edit.start) + edit.text + result.slice(edit.end);
                if (result === code) edits.length = 0;
            }
        }
        return { edits, line, start, end: start + length };
    }

    function attach(target, base, side, name, row, index) {
        const owner = target.tokens[base];
        if (!Number.isInteger(base) || !owner || isBadge(target.tokens, base)) return null;
        if (side !== 'prefix' && side !== 'suffix') return null;
        const { last } = span(target.tokens, base);
        let remove;
        if (row) {
            if (row === target && index === base) return null;
            const range = span(row.tokens, index);
            if (range.first !== range.last) return null; // Never nest an owner and its badges.
            const token = row.tokens[index];
            if (row === target && (side === 'prefix' ? owner.prefixed && index === base - 1 : index === last)) {
                return unchanged(row, token);
            }
            // If the call is already next to its owner, change only the
            // punctuation. Retain indentation and spaces on both sides.
            if (row === target && !isBadge(row.tokens, index) &&
                (side === 'prefix' ? index === base - 1 : index === last + 1)) {
                const right = side === 'prefix' ? base : index;
                const gap = row.code.slice(row.tokens[right - 1].end, row.tokens[right].start);
                if (/^\s*[,:]\s*$/.test(gap)) {
                    const start = row.tokens[right].separator;
                    const text = side === 'prefix' ? '\\' : '/';
                    return { ...unchanged(row, token), edits: [{ line: row.line, start, end: start + 1, text }] };
                }
            }
            name = row.code.slice(token.start, token.end);
            remove = removal(row, index, index);
        }
        if (!validName(name)) return null;
        if (side === 'prefix') return place(target, owner.start, name + '\\', 0, name.length, remove);
        return place(target, target.tokens[last].end, '/' + name, 1, name.length, remove);
    }

    function insert(target, slot, name, row, index, enabled) {
        const { tokens, code } = target;
        if (!Number.isInteger(slot) || slot < 0 || slot > tokens.length) return null;
        const right = tokens[slot];
        const legacyModifier = row && !enabled && row.tokens[index].suffix;
        let offset = 0;
        let length;
        let remove;
        let separator = legacyModifier ? '/' : ',';
        if (row) {
            const { first, last } = span(row.tokens, index);
            const token = row.tokens[index];
            const badge = enabled && isBadge(row.tokens, index);
            if (!badge && row === target && slot >= first && slot <= last + 1) return unchanged(row, token);
            const start = row.tokens[first].start;
            const end = row.tokens[last].end;
            name = row.code.slice(start, end);
            offset = token.start - start;
            length = token.end - token.start;
            remove = removal(row, first, last);
            if (row === target) {
                separator = remove.start < start ? code.slice(remove.start, start) : code.slice(end, remove.end);
                if (badge) separator = separator.replace(/[/\\]/, ',');
            }
        } else {
            if (!validName(name)) return null;
            length = name.length;
        }
        if (legacyModifier ? !slot : right?.prefixed || right?.suffix) return null;

        const left = tokens[slot - 1] || target.distance;
        const gap = code.slice(left.end, right?.start);
        const pending = gap.search(/[,:]/);
        let position = left.end;
        let prefix = '';
        let suffix = '';
        if (!legacyModifier && pending >= 0 && (!right || left.end + pending < right.separator)) {
            position += pending + 1; // Reuse a trailing delimiter or an empty field.
        } else {
            if (row !== target && slot && right && right.suffix === !!legacyModifier) separator = gap;
            if (!slot && right) {
                position = right.start;
                suffix = separator;
            } else {
                prefix = separator;
            }
        }
        return place(target, position, prefix + name + suffix, prefix.length + offset, length, remove);
    }

    function planTokenEdit(lines, action, enabled = false) {
        if (!Array.isArray(lines) || !action) return null;
        const { type, line, index, toLine, slot, value, base, side, name } = action;
        const palette = type === 'attachModifier' && name !== undefined;
        if (palette && (line !== undefined || index !== undefined)) return null;
        const row = palette ? null : readRow(lines, line, enabled);
        if (!palette && !row) return null;
        if (type === 'editDistance') {
            if (typeof value !== 'string' || /[\r\n]/.test(value)) return null;
            const text = value.trim();
            if (!isDistance(text)) return null;
            const { start, end } = row.distance;
            const edits = text === row.code.slice(start, end) ? [] : [{ line, start, end, text }];
            return { edits, line, start, end: start + text.length };
        }
        if (type === 'insertToken') return insert(row, slot, name);
        if (row && (!Number.isInteger(index) || index < 0 || index >= row.tokens.length)) return null;
        if (type === 'deleteToken') return deleteToken(row, index, enabled);
        if (type !== 'moveToken' && type !== 'attachModifier') return null;
        const target = row && line === toLine ? row : readRow(lines, toLine, enabled);
        if (!target) return null;
        return type === 'attachModifier' ? attach(target, base, side, name, row, index) :
            insert(target, slot, name, row, index, enabled);
    }

    const api = { planTokenEdit, MODIFIER_FLAG, hasModifierFlag, modifierGroups, canModify };
    if (typeof module !== 'undefined' && module.exports) module.exports = api;
    else window.ztmzTokenEdits = api;
})();
