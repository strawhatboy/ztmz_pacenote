// The Monaco model owns the text, selection and undo history. Keep focus on
// the cards while editing them so Delete and Undo act on the intended target.
function installRoadbookCards(editor, text) {
    const pages = document.getElementById('roadbook-pages');
    const error = document.getElementById('distance-edit-error');
    let selected = null;
    let editing = null;
    let distanceCommit = null;
    let modifiersEnabled = false;

    function refreshModifiers() {
        modifiersEnabled = ztmzTokenEdits.hasModifierFlag(editor.getModel().getLinesContent());
    }
    refreshModifiers();
    editor.onDidChangeModelContent(refreshModifiers);

    function editable() {
        return !editor.getOption(monaco.editor.EditorOption.readOnly);
    }

    function rowAt(number) {
        const model = editor.getModel();
        if (number < 1 || number > model.getLineCount()) return null;
        return ztmzRoadbook.parse(model.getLineContent(number), number, modifiersEnabled);
    }

    function syncSelection() {
        const range = editor.getSelection();
        let next = null;
        if (range && !range.isEmpty() && range.startLineNumber === range.endLineNumber) {
            const row = rowAt(range.startLineNumber);
            const index = row?.tokens.findIndex(field =>
                field.start + 1 === range.startColumn && field.end + 1 === range.endColumn);
            if (index >= 0) next = pages.querySelector('[data-line="' + range.startLineNumber + '"][data-index="' + index + '"]');
        }
        if (selected === next) return;
        for (const card of [selected, next]) {
            if (!card) continue;
            card.classList.toggle('token-selected', card === next);
            card.querySelector(':scope > .roadbook-select').setAttribute('aria-pressed', String(card === next));
        }
        selected = next;
    }

    function reveal(card) {
        (card?.querySelector(':scope > .roadbook-select') || card || pages).focus({ preventScroll: true });
        card?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        editor.revealPositionInCenterIfOutsideViewport(editor.getPosition());
    }

    function select(card) {
        if (!card?.isConnected) return;
        const line = Number(card.dataset.line);
        const token = rowAt(line)?.tokens[Number(card.dataset.index)];
        if (!token) return;
        editor.setSelection(new monaco.Selection(line, token.start + 1, line, token.end + 1));
        reveal(card);
    }

    function snapshot(card) {
        const model = editor.getModel();
        const line = Number(card.dataset.line) - 1;
        // The edit planner only needs the two affected lines. Keep their
        // original ordinals without copying the entire document on each press.
        const lines = [];
        lines[line] = model.getLineContent(line + 1);
        return { card, line, index: Number(card.dataset.index), model, version: model.getVersionId(), lines };
    }

    function current(source) {
        return editable() && source.card.isConnected && editor.getModel() === source.model &&
            source.model.getVersionId() === source.version;
    }

    function dropPlan(source, lineNumber, action) {
        if (!editable() || (source && !current(source))) return null;
        const line = lineNumber - 1;
        const lines = source?.lines || [];
        lines[line] ??= editor.getModel().getLineContent(lineNumber);
        if (action.type === 'insertToken') action.line = line;
        else action.toLine = line;
        if (source) {
            action.line = source.line;
            action.index = source.index;
        }
        const result = ztmzTokenEdits.planTokenEdit(lines, action, modifiersEnabled);
        // Dropping a legacy slash follower back onto its owner as a suffix
        // needs only the file flag to turn it into a visible badge.
        return result?.edits.length || (result && action.type === 'attachModifier' && !modifiersEnabled) ? result : null;
    }

    function appendModifierFlag(edits) {
        const model = editor.getModel();
        const last = model.getLineCount();
        const column = model.getLineMaxColumn(last);
        const eol = model.getEOL();
        const flag = ztmzTokenEdits.MODIFIER_FLAG;
        const suffix = column === 1 ? flag + eol : eol + flag;
        // A suffix on the final token can use this exact insertion point.
        const tail = edits.find(edit => edit.range.endLineNumber === last && edit.range.endColumn === column);
        if (tail) tail.text += suffix;
        else edits.push({ range: new monaco.Range(last, column, last, column), text: suffix });
    }

    function apply(source, plan, command) {
        if (!plan || !editable() || (source && !current(source))) return;
        const start = command === 'insertToken' ? plan.end : plan.start;
        const selection = new monaco.Selection(plan.line + 1, start + 1, plan.line + 1, plan.end + 1);
        const edits = plan.edits.map(({ line, start, end, text }) => ({
            range: new monaco.Range(line + 1, start + 1, line + 1, end + 1), text
        }));
        if (command === 'attachModifier' && !modifiersEnabled) appendModifierFlag(edits);
        if (!edits.length) return;
        editor.pushUndoStop();
        editor.executeEdits('ztmz.' + command, edits, [selection]);
        editor.pushUndoStop();
        if (command === 'insertToken') {
            editor.revealPositionInCenterIfOutsideViewport(editor.getPosition());
            editor.focus();
        } else if (command !== 'editDistance') reveal(selected || pages.querySelector(
            '.roadbook-distance-card[data-line="' + (plan.line + 1) + '"]'));
    }

    function remove(card) {
        if (!editable() || !card?.isConnected) return;
        const source = snapshot(card);
        const plan = ztmzTokenEdits.planTokenEdit(source.lines, {
            type: 'deleteToken', line: source.line, index: source.index
        }, modifiersEnabled);
        apply(source, plan, 'deleteToken');
    }

    function clearError() {
        error.textContent = '';
        error.hidden = true;
        editing?.input.removeAttribute('aria-invalid');
    }

    function finishDistance(reason) {
        if (!editing) return;
        const source = editing;
        const { card, input, line } = source;
        const save = current(source) && (reason === 'enter' || reason === 'blur');
        const plan = save && ztmzTokenEdits.planTokenEdit(source.lines, {
            type: 'editDistance', line, value: input.value
        }, modifiersEnabled);
        if (save && !plan && reason === 'enter') {
            input.setAttribute('aria-invalid', 'true');
            error.textContent = text('invalidDistance', 'Enter metres as a finite number, e.g. -3 or 42.5.');
            error.hidden = false;
            return;
        }
        editing = null;
        clearError();
        input.remove();
        card.classList.remove('editing-distance');
        card.setAttribute('role', 'button');
        if (plan) {
            // A blur can be the first half of clicking another card. Keep the
            // target in the DOM while just the distance label changes.
            distanceCommit = card;
            try { apply(source, plan, 'editDistance'); }
            finally { distanceCommit = null; }
        }
        if (reason === 'enter' || reason === 'escape') reveal(card);
    }

    function startDistance(card) {
        if (!editable() || editing || !card.hasAttribute('data-editable')) return;
        const number = Number(card.dataset.line);
        const field = rowAt(number)?.distance;
        if (!field) return;
        const input = document.createElement('input');
        input.className = 'roadbook-distance-input';
        input.type = 'text';
        input.autocomplete = 'off';
        input.value = field.value;
        input.setAttribute('aria-label', text('distanceLabel', 'Distance in metres'));
        input.setAttribute('aria-describedby', error.id);
        input.oninput = clearError;
        input.onblur = () => finishDistance('blur');
        input.onkeydown = event => {
            if (event.isComposing || !['Escape', 'Enter'].includes(event.key)) return;
            event.preventDefault();
            event.stopPropagation();
            finishDistance(event.key === 'Escape' ? 'escape' : 'enter');
        };
        editor.setSelection(new monaco.Selection(number, field.start + 1, number, field.end + 1));
        editor.revealLineInCenterIfOutsideViewport(number);
        editing = { ...snapshot(card), input };
        card.removeAttribute('role');
        card.classList.add('editing-distance');
        card.append(input);
        input.focus();
        input.select();
    }

    function navigate(card) {
        const lineNumber = Number(card.dataset.line);
        editor.setPosition({ lineNumber, column: (rowAt(lineNumber)?.distance?.end || 0) + 1 });
        editor.revealLineInCenterIfOutsideViewport(lineNumber);
        editor.focus();
    }

    pages.addEventListener('click', event => {
        const card = event.target.closest('[data-line]');
        if (!card || event.target.closest('input')) return;
        if (event.target.closest('.roadbook-delete')) remove(card);
        else if (card.hasAttribute('data-index')) select(card);
        else if (card.hasAttribute('data-editable') && !event.target.closest('.roadbook-line')) startDistance(card);
        else navigate(card);
    });

    pages.addEventListener('keydown', event => {
        if (event.target.closest('input') || event.isComposing || event.altKey) return;
        const card = event.target.closest('[data-line]');
        const key = event.key.toLowerCase();
        if (event.ctrlKey || event.metaKey) {
            if (!editable() || !['z', 'y'].includes(key)) return;
            event.preventDefault();
            editor.trigger('roadbook', key === 'y' || event.shiftKey ? 'redo' : 'undo');
            reveal(selected);
        } else if (card?.matches('.roadbook-distance-card') && ['Enter', ' '].includes(event.key)) {
            event.preventDefault();
            card.click();
        } else if (event.key === 'Delete' && selected && selected === card && editable()) {
            event.preventDefault();
            remove(card);
        } else if (event.key === 'Escape' && selected) {
            editor.setPosition(editor.getPosition());
        }
    });

    return {
        editable, snapshot, select, syncSelection, rowAt, dropPlan, apply,
        get modifiersEnabled() { return modifiersEnabled; },
        blurDistance() { finishDistance('blur'); },
        updatedDistance() {
            if (!distanceCommit?.isConnected) return false;
            const distance = rowAt(Number(distanceCommit.dataset.line))?.distance;
            if (!distance) return false;
            distanceCommit.querySelector('.roadbook-distance').firstChild.nodeValue = distance.value;
            return true;
        },
        reset() {
            finishDistance('reset');
            selected = null;
        }
    };
}
