// Monaco columns are 1-based. All offsets below are 0-based UTF-16 indices
// into the original line, including whitespace, up to the annotation boundary.
window.ztmzRoadbook = (() => {
    function isDistance(text) {
        return /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(text) &&
            Number.isFinite(Math.fround(Number(text)));
    }

    function parse(line, lineNumber, modifiersEnabled = false) {
        const code = line.split(/[>#]/, 1)[0];
        if (!code.trim() || /^\s*@/.test(code)) return null;
        const fields = [];
        let offset = 0;
        for (const match of code.matchAll(modifiersEnabled ? /[,/:\\]|$/g : /[,/:]|$/g)) {
            const value = code.slice(offset, match.index).trim();
            const start = value ? code.indexOf(value, offset) : match.index;
            fields.push({ value, start, end: start + value.length, separator: code[offset - 1] });
            offset = match.index + 1;
        }
        const distance = isDistance(fields[0].value) ? fields.shift() : null;
        const tokens = fields.filter(field => field.value);
        if (!distance && !tokens.length) return null;
        return { lineNumber, distance, tokens, code };
    }

    function boundaryAt(row, offset) {
        if (!row?.distance || offset > row.code.length) return -1;
        // Clicking in a word chooses its nearer edge. Never split the word itself.
        const next = row.tokens.findIndex(token => offset < (token.start + token.end) / 2);
        return next < 0 ? row.tokens.length : next;
    }

    function insertion(row, boundary, name, modifier, cursor) {
        if (!row?.distance || !Number.isInteger(boundary) || boundary < 0 || boundary > row.tokens.length) return null;
        if (!name || name.trim() !== name || /[,:/\\#>\r\n]/.test(name) || (modifier && !boundary)) return null;
        const tail = row.code.slice(row.distance.end).trimStart();
        if (tail.startsWith('/') || tail.includes('\\')) return null;
        const left = row.tokens[boundary - 1];
        const right = row.tokens[boundary];
        const start = (left || row.distance).end;
        const between = row.code.slice(start, right?.start);
        const separators = Array.from(between.matchAll(/[,/:]/g), match => start + match.index);
        // Reuse a trailing delimiter or a blank field between existing calls.
        const emptyCount = separators.length - (right ? 1 : 0);
        if (emptyCount > 0) {
            let i = 0;
            // A modifier must attach to the previous call, never an empty field.
            while (!modifier && i + 1 < emptyCount && separators[i + 1] < cursor) i++;
            const sep = separators[i];
            if (modifier && row.code[sep] !== '/') return { start: sep, end: sep + 1, text: '/' + name };
            const end = separators[i + 1] ?? row.code.length;
            return { start: cursor > sep && cursor <= end ? cursor : sep + 1, text: name };
        }
        if (!left && right) return { start: right.start, text: name + ',', caret: name.length };
        // Keep the original modifier attached when inserting inside a slash group.
        const separator = left && (modifier || right?.separator === '/') ? '/' : ',';
        return { start, text: separator + name };
    }

    // Insert one row without serializing or reordering the surrounding script.
    // Monaco always provides at least one line, including a final empty line after an EOL.
    function distanceInsertion(lines, eol, input) {
        const value = input.trim();
        if (!isDistance(value)) return null;
        let index = -1;
        for (let i = 0; i < lines.length; i++) {
            const distance = parse(lines[i], i + 1)?.distance;
            if (!distance) continue;
            if (Number(distance.value) > Number(value)) {
                index = i;
                break;
            }
            index = i + 1;
        }

        const last = lines[lines.length - 1];
        if (index < 0) {
            if (last === '' && lines.length > 1) index = lines.length - 1;
            else if (!last.trim()) return { lineNumber: lines.length, start: last.length, text: value };
            else index = lines.length;
        }
        if (index < lines.length) {
            return { lineNumber: index + 1, start: 0, text: value + eol, caret: value.length };
        }
        return { lineNumber: lines.length, start: last.length, text: eol + value,
            targetLine: lines.length + 1, caret: value.length };
    }

    // Use the same distance grammar as the graphical editor, including bare
    // rows and rows whose only other content is a comment or spoken text.
    function distanceAdjustments(lines, adjustment) {
        if (!Number.isFinite(adjustment) || !adjustment) return [];
        const edits = [];
        for (let i = 0; i < lines.length; i++) {
            const distance = parse(lines[i], i + 1)?.distance;
            if (!distance) continue;
            const value = Number(distance.value);
            // Drop binary rounding noise (e.g. 0.1 + 0.2) without rounding
            // fractional rows to a fixed number of decimal places.
            const shifted = Number((value + adjustment).toPrecision(15));
            if (!Number.isFinite(Math.fround(shifted))) return [];
            if (shifted !== value) edits.push({ lineNumber: i + 1, start: distance.start,
                end: distance.end, text: String(shifted) });
        }
        return edits;
    }

    return { isDistance, parse, boundaryAt, insertion, distanceInsertion, distanceAdjustments };
})();
