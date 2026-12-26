/* global window */
// Shared by the desktop Monaco editor and VS Code. All offsets are zero-based
// UTF-16, before the change for edits and after the change for the selection.
(() => {
    function isDistance(value) {
        return /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(value) &&
            Number.isFinite(Math.fround(Number(value)));
    }

    // Read just the affected rows. Match the graphical parsers' token ordinals,
    // including blank fields, without interpreting or rewriting token aliases.
    function readRow(lines, line) {
        if (!Number.isInteger(line) || line < 0 || line >= lines.length) return null;
        const raw = lines[line];
        if (typeof raw !== 'string' || /[\r\n]/.test(raw)) return null;
        const code = raw.split(/[>#]/, 1)[0];
        if (code.includes('\\')) return null;
        const tokens = [];
        let distance;
        let offset = 0;
        for (const match of code.matchAll(/[,/:]|$/g)) {
            const value = code.slice(offset, match.index).trim();
            const start = value ? code.indexOf(value, offset) : match.index;
            const field = { start, end: start + value.length, separator: offset - 1, modifier: code[offset - 1] === '/' };
            if (!offset) {
                if (!isDistance(value)) return null;
                distance = field;
            } else if (field.modifier && !tokens.length || !value && (field.modifier || match[0] === '/')) {
                // A slash requires a token on each side.
                return null;
            } else if (value) {
                tokens.push(field);
            }
            offset = match.index + 1;
        }
        return { line, code, tokens, distance };
    }

    function removal(row, index, last) {
        const { code, tokens, distance, line } = row;
        const first = tokens[index];
        const next = tokens[last + 1];
        // Keep the distance separator. Deleting a base alone promotes its next
        // modifier to a regular call instead of deleting or reattaching it.
        if (next && (!index || (!first.modifier && next.modifier))) {
            const end = tokens[last].end;
            const separator = code.slice(end, next.start).match(/^\s*[,/:]\s*/)[0];
            return { line, start: first.start, end: end + separator.length, text: '' };
        }
        const left = tokens[index - 1] || distance;
        const start = code.slice(left.end, first.separator).trim() ? first.separator : left.end;
        return { line, start, end: tokens[last].end, text: '' };
    }

    function move(row, index, target, slot) {
        const first = row.tokens[index];
        let last = index;
        if (!first.modifier) {
            while (row.tokens[last + 1]?.modifier) last++;
        }
        const { tokens, code, line } = target;
        if (!Number.isInteger(slot) || slot < 0 || slot > tokens.length) return null;
        if (row === target && slot >= index && slot <= last + 1) {
            return { edits: [], line, start: first.start, end: first.end };
        }
        const right = tokens[slot];
        if (first.modifier ? !slot : right?.modifier) return null;

        const remove = removal(row, index, last);
        const group = row.code.slice(first.start, row.tokens[last].end);
        const left = tokens[slot - 1] || target.distance;
        const gap = code.slice(left.end, right?.start);
        const pending = gap.search(/[,:]/);
        let position = left.end;
        let prefix = '';
        let suffix = '';
        if (!first.modifier && pending >= 0 && (!right || left.end + pending < right.separator)) {
            position += pending + 1; // Reuse a trailing delimiter or an empty field.
        } else {
            let separator = first.modifier ? '/' : ',';
            if (row === target) {
                // Reuse the exact removed punctuation and spacing on a reorder.
                separator = remove.start < first.start
                    ? code.slice(remove.start, first.start)
                    : code.slice(row.tokens[last].end, remove.end);
            } else if (slot && right && right.modifier === first.modifier) {
                separator = gap;
            }
            if (!slot && right) {
                position = right.start;
                suffix = separator;
            } else {
                prefix = separator;
            }
        }
        const insert = { line, start: position, end: position, text: prefix + group + suffix };
        const edits = [remove, insert].sort((a, b) => b.line - a.line || b.start - a.start);
        let start = position + prefix.length;
        if (row === target) {
            if (remove.end <= position) start -= remove.end - remove.start;
            let result = code;
            for (const edit of edits) result = result.slice(0, edit.start) + edit.text + result.slice(edit.end);
            if (result === code) edits.length = 0;
        }
        return { edits, line, start, end: start + first.end - first.start };
    }

    function planTokenEdit(lines, action) {
        if (!Array.isArray(lines) || !action) return null;
        const { type, line, index, toLine, slot, value } = action;
        const row = readRow(lines, line);
        if (!row) return null;
        if (type === 'editDistance') {
            if (typeof value !== 'string' || /[\r\n]/.test(value)) return null;
            const text = value.trim();
            if (!isDistance(text)) return null;
            const { start, end } = row.distance;
            const edits = text === row.code.slice(start, end) ? [] : [{ line, start, end, text }];
            return { edits, line, start, end: start + text.length };
        }
        if (!Number.isInteger(index) || index < 0 || index >= row.tokens.length) return null;
        if (type === 'deleteToken') {
            const edit = removal(row, index, index);
            return { edits: [edit], line, start: edit.start, end: edit.start };
        }
        if (type !== 'moveToken') return null;
        const target = line === toLine ? row : readRow(lines, toLine);
        return target && move(row, index, target, slot);
    }

    const api = { planTokenEdit };
    if (typeof module !== 'undefined' && module.exports) module.exports = api;
    else window.ztmzTokenEdits = api;
})();
