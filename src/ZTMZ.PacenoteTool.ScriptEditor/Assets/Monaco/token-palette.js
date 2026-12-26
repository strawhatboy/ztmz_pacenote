// Keep pointer gestures inside the shared WebView. WPF and Avalonia use
// different native controls, but both host this page and Monaco together.
function installTokenPalette(editor, renderTokenIcon, text, typeLabel, cards, findToken) {
    const get = id => document.getElementById(id);
    const tools = get('token-tools');
    const panel = get('token-palette');
    const toggle = get('tokens-toggle');
    const distanceToggle = get('distance-toggle');
    const distanceForm = get('distance-form');
    const distanceInput = get('distance-value');
    const distanceError = get('distance-error');
    const search = get('token-search');
    const category = get('token-category');
    const list = get('token-list');
    const hint = get('token-hint');
    const pages = get('roadbook-pages');
    const marker = document.createElement('div');
    marker.id = 'token-drop-marker';
    marker.hidden = true;
    document.body.append(marker);
    let instructions;
    let choices = [];
    let drag = null;

    function filter() {
        cancel();
        if (panel.hidden) return;
        const query = search.value.trim().toLowerCase();
        const buttons = document.createDocumentFragment();
        for (const token of choices) {
            if (category.value && token.type !== category.value) continue;
            const name = token.primaryFilename;
            const label = token.description || name;
            if (query && !(name + ' ' + label + ' ' + token.filenames).toLowerCase().includes(query)) continue;
            const button = document.createElement('button');
            button.type = 'button';
            button.dataset.token = name;
            button.title = label + '\n' + token.filenames;
            const image = document.createElement('span');
            image.className = 'palette-icon';
            image.innerHTML = renderTokenIcon(name);
            const title = document.createElement('strong');
            title.textContent = name;
            const description = document.createElement('span');
            description.textContent = label;
            button.append(image, title, description);
            buttons.append(button);
        }
        list.replaceChildren(buttons);
        list.scrollTop = 0;
        hint.textContent = list.childElementCount ? instructions : text('noMatches', 'No matching tokens.');
    }

    toggle.onclick = () => {
        cancel();
        panel.hidden = !panel.hidden;
        toggle.setAttribute('aria-expanded', String(!panel.hidden));
        if (!panel.hidden) {
            filter();
            search.focus();
        }
    };
    search.oninput = category.onchange = filter;

    function editable() {
        return !tools.hidden && !editor.getOption(monaco.editor.EditorOption.readOnly);
    }

    function showDistanceForm(open) {
        distanceForm.hidden = !open;
        distanceToggle.setAttribute('aria-expanded', String(open));
        distanceInput.value = '';
        distanceInput.removeAttribute('aria-invalid');
        distanceError.textContent = '';
        if (open) distanceInput.focus();
    }

    distanceToggle.onclick = () => showDistanceForm(distanceForm.hidden);
    get('distance-cancel').onclick = () => {
        showDistanceForm(false);
        distanceToggle.focus();
    };
    distanceForm.onkeydown = event => {
        if (event.key === 'Escape') {
            event.preventDefault();
            get('distance-cancel').click();
        }
    };
    distanceInput.oninput = () => {
        distanceInput.removeAttribute('aria-invalid');
        distanceError.textContent = '';
    };
    function showDistanceError() {
        distanceError.textContent = text('invalidDistance', 'Enter metres as a finite number, e.g. -3 or 42.5.');
        distanceInput.setAttribute('aria-invalid', 'true');
    }

    distanceForm.onsubmit = event => {
        event.preventDefault();
        if (!editable() || distanceForm.hidden) return;
        const model = editor.getModel();
        const change = ztmzRoadbook.distanceInsertion(model.getLinesContent(), model.getEOL(), distanceInput.value);
        if (!change) {
            showDistanceError();
            distanceInput.focus();
            return;
        }
        showDistanceForm(false);
        insert(change, 'ztmz.insertDistance');
        const line = change.targetLine ?? change.lineNumber;
        pages.querySelector('.roadbook-distance-card[data-line="' + line + '"]')?.scrollIntoView({ block: 'nearest' });
    };

    function editAt(position, name) {
        if (!position) return null;
        const row = cards.rowAt(position.lineNumber);
        let index = ztmzRoadbook.boundaryAt(row, position.column - 1);
        // A code drop or palette click must never split a folded token.
        if (index >= 0 && cards.modifiersEnabled) {
            for (const { base, prefixes, suffixes } of ztmzTokenEdits.modifierGroups(row.code, true)) {
                const first = prefixes[0] ?? base;
                const last = suffixes.at(-1) ?? base;
                if (index > first && index <= last) {
                    index = index <= base ? first : last + 1;
                    break;
                }
            }
        }
        return makeEdit(row, index, name, position.column - 1);
    }

    function makeEdit(row, index, name, cursor) {
        if (!row?.distance || index < 0) return null;
        if (cards.modifiersEnabled) {
            const plan = cards.dropPlan(null, row.lineNumber, { type: 'insertToken', slot: index, name });
            if (!plan) return null;
            const start = index ? row.tokens[index - 1].end : row.tokens[0]?.start ?? row.distance.end;
            return { plan, lineNumber: row.lineNumber, start };
        }
        const change = ztmzRoadbook.insertion(row, index, name, false, cursor);
        if (!change) return null;
        return { ...change, lineNumber: row.lineNumber };
    }

    function insert(change, source = 'ztmz.insertToken') {
        if (!editable()) return;
        if (!change) {
            hint.textContent = text('invalidTarget', 'Choose a call or a line with a distance, before any > or #.');
            return;
        }
        if (change.plan) {
            cards.apply(null, change.plan, 'insertToken');
            hint.textContent = instructions;
            return;
        }
        const { lineNumber, start, end = start, caret = change.text.length, targetLine = lineNumber } = change;
        const range = new monaco.Range(lineNumber, start + 1, lineNumber, end + 1);
        const column = (targetLine === lineNumber ? start : 0) + caret + 1;
        const position = new monaco.Selection(targetLine, column, targetLine, column);
        editor.pushUndoStop();
        editor.executeEdits(source, [{ range, text: change.text }], [position]);
        editor.pushUndoStop();
        editor.revealPositionInCenterIfOutsideViewport(editor.getPosition());
        editor.focus();
        hint.textContent = instructions;
    }

    function targetAt(x, y, { name, source, canModify }) {
        const element = document.elementFromPoint(x, y);
        if (!element) return null;
        if (pages.contains(element)) {
            let card = element.closest('.roadbook-token-card') || element.closest('[data-line]');
            if (!card) return null;
            const row = cards.rowAt(Number(card.dataset.line));
            if (!row?.distance) return null;
            let after = true;
            let index = 0;
            if (card.classList.contains('roadbook-line-gap')) {
                card = card.previousElementSibling;
                index = row.tokens.length;
            } else if (card.hasAttribute('data-index')) {
                const rect = card.getBoundingClientRect();
                const fraction = (x - rect.left) / rect.width;
                after = fraction >= .5;
                if (canModify && fraction >= .2 && fraction <= .8) {
                    const side = after ? 'suffix' : 'prefix';
                    const action = { type: 'attachModifier', base: Number(card.dataset.index), side };
                    if (!source) action.name = name;
                    const edit = cards.dropPlan(source, row.lineNumber, action);
                    return edit && { edit, side, card, lineNumber: row.lineNumber };
                }
                index = Number(after ? card.dataset.after : card.dataset.before);
            }
            const edit = source ? cards.dropPlan(source, row.lineNumber, { type: 'moveToken', slot: index })
                : makeEdit(row, index, name);
            if (!edit) return null;
            const rect = card.getBoundingClientRect();
            return { edit, lineNumber: row.lineNumber, left: after ? rect.right : rect.left,
                top: rect.top, height: rect.height };
        }
        if (source) return null;
        const root = editor.getDomNode();
        if (!root.contains(element)) return null;
        const target = editor.getTargetAtClientPoint(x, y);
        const types = monaco.editor.MouseTargetType;
        if (!target || ![types.CONTENT_TEXT, types.CONTENT_EMPTY].includes(target.type) || target.detail?.isAfterLines) return null;
        const edit = editAt(target.position, name);
        if (!edit) return null;
        const point = editor.getScrolledVisiblePosition({ lineNumber: edit.lineNumber, column: edit.start + 1 });
        if (!point) return null;
        const bounds = root.getBoundingClientRect();
        return { edit, lineNumber: edit.lineNumber, left: bounds.left + point.left, top: bounds.top + point.top, height: point.height };
    }

    function preview(name) {
        const ghost = document.createElement('span');
        ghost.className = 'token-ghost';
        ghost.setAttribute('aria-hidden', 'true');
        const icon = document.createElement('span');
        icon.className = 'palette-icon';
        icon.innerHTML = renderTokenIcon(name);
        const label = document.createElement('strong');
        label.textContent = name;
        const role = document.createElement('small');
        role.hidden = true;
        const details = document.createElement('span');
        details.append(label, role);
        ghost.append(icon, details);
        document.body.append(ghost);
        return ghost;
    }

    function positionPreview(ghost, x, y) {
        const width = ghost.offsetWidth, height = ghost.offsetHeight;
        const left = x + width + 16 <= window.innerWidth ? x + 12 : x - width - 12;
        const top = y >= height + 16 ? y - height - 12 : y + 16;
        ghost.style.transform = `translate(${Math.max(4, left)}px, ${Math.max(4, Math.min(top, window.innerHeight - height - 4))}px)`;
    }

    function cancel() {
        if (!drag) return;
        const { id, owner, source, ghost, targetCard } = drag;
        drag = null;
        targetCard?.removeAttribute('data-attach');
        ghost?.remove();
        source?.card.classList.remove('token-moving');
        if (owner.hasPointerCapture(id)) owner.releasePointerCapture(id);
        marker.hidden = true;
        document.body.classList.remove('token-dragging', 'token-reordering');
        hint.style.height = '';
        hint.textContent = instructions;
    }

    function beginDrag(event) {
        if (drag || !editable() || event.button !== 0 || !event.isPrimary) return;
        const owner = event.currentTarget;
        const card = event.target.closest('[data-index]');
        const button = event.target.closest('[data-token]');
        if ((!button && !card) || event.target.closest('.roadbook-delete')) return;
        event.preventDefault();
        cards.blurDistance();
        const name = button?.dataset.token ?? card.dataset.name;
        const token = findToken(name);
        const canModify = !!card?.dataset.side || ztmzTokenEdits.canModify(token?.type?.toUpperCase(), token?.primaryFilename);
        drag = { id: event.pointerId, name, owner, canModify, source: card && cards.snapshot(card),
            x: event.clientX, y: event.clientY };
        owner.setPointerCapture(drag.id);
    }

    function moveDrag(event) {
        if (event.pointerId !== drag?.id) return;
        const { clientX: x, clientY: y } = event;
        if (!drag.ghost) {
            if (Math.hypot(x - drag.x, y - drag.y) < 5) return;
            drag.ghost = preview(drag.name);
            // Keep the roadbook still when the localized hint changes length.
            hint.style.height = hint.offsetHeight + 'px';
            document.body.classList.add('token-dragging');
            if (drag.source) {
                drag.source.card.classList.add('token-moving');
                document.body.classList.add('token-reordering');
            }
        }
        const target = targetAt(x, y, drag);
        if (drag.targetCard !== target?.card) {
            drag.targetCard?.removeAttribute('data-attach');
            drag.targetCard = target?.card;
        }
        drag.ghost.classList.toggle('valid', !!target);
        marker.hidden = !target || !!target.side;
        const role = drag.ghost.querySelector('small');
        role.hidden = !target?.side;
        if (target?.side) {
            target.card.dataset.attach = target.side;
            const prefix = target.side === 'prefix';
            role.textContent = prefix ? text('prefixModifier', 'Prefix modifier') : text('suffixModifier', 'Suffix modifier');
            const base = target.card.dataset.name;
            hint.textContent = prefix ? text('attachPrefix', 'Attach {0} before {1}', drag.name, base)
                : text('attachSuffix', 'Attach {0} after {1}', drag.name, base);
        } else if (drag.source) {
            hint.textContent = target ? text('moveAtLine', 'Move {0} · Line {1}', drag.name, target.lineNumber) :
                text('moveTarget', 'Drag to a token or distance.');
        } else {
            hint.textContent = target ? text('insertAtLine', 'Insert {0} · Line {1}', drag.name, target.lineNumber) :
                text('dragTarget', 'Drag to a token, distance or code.');
        }
        positionPreview(drag.ghost, x, y);
        if (!marker.hidden) {
            marker.style.left = target.left + 'px';
            marker.style.top = target.top + 'px';
            marker.style.height = target.height + 'px';
        }
    }

    function endDrag(event) {
        if (event.pointerId !== drag?.id) return;
        const { ghost, source, name } = drag;
        const target = ghost && targetAt(event.clientX, event.clientY, drag);
        cancel();
        if (target?.side) cards.apply(source, target.edit, 'attachModifier');
        else if (!source) insert(ghost ? target?.edit : editAt(editor.getPosition(), name));
        else if (ghost) cards.apply(source, target?.edit, 'moveToken');
        else cards.select(source.card);
    }

    for (const owner of [list, pages]) {
        owner.addEventListener('pointerdown', beginDrag);
        owner.addEventListener('pointermove', moveDrag);
        owner.addEventListener('pointerup', endDrag);
        owner.addEventListener('pointercancel', cancel);
        owner.addEventListener('lostpointercapture', cancel);
    }
    // Native keyboard activation from Enter, Space or assistive technology.
    list.addEventListener('click', event => {
        const name = event.target.closest('[data-token]')?.dataset.token;
        if (name && event.detail === 0) insert(editAt(editor.getPosition(), name));
    });
    window.addEventListener('blur', cancel);
    document.addEventListener('keydown', event => { if (event.key === 'Escape') cancel(); });
    editor.onDidChangeModelContent(cancel);

    return {
        setTokens(tokens) {
            cancel();
            toggle.querySelector('span').textContent = text('tokens', 'Tokens');
            distanceToggle.querySelector('span').textContent = text('distance', 'Distance');
            distanceInput.placeholder = text('distancePlaceholder', 'Distance (m)');
            distanceInput.setAttribute('aria-label', text('distanceLabel', 'Distance in metres'));
            get('distance-add').textContent = text('add', 'Add');
            get('distance-cancel').textContent = text('cancel', 'Cancel');
            if (distanceInput.hasAttribute('aria-invalid')) showDistanceError();
            search.placeholder = text('searchPlaceholder', 'Name or alias');
            search.setAttribute('aria-label', text('findTokens', 'Find tokens'));
            category.setAttribute('aria-label', text('categoryLabel', 'Token category'));
            instructions = text('instructions', 'Click to insert at the cursor or drag to a card or code. Drag modifiers to the left or right half of a card to attach them.');
            choices = tokens.filter(token => token.primaryFilename && !/[,/\\#:>\r\n]/.test(token.primaryFilename));
            const previous = category.value;
            const types = [...new Set(choices.map(t => t.type).filter(Boolean))].sort();
            category.replaceChildren(new Option(text('allCategories', 'All categories'), ''),
                ...types.map(type => new Option(typeLabel(type), type)));
            if (types.includes(previous)) category.value = previous;
            filter();
        },
        setReadOnly(readOnly) {
            cancel();
            showDistanceForm(false);
            tools.hidden = readOnly;
        }
    };
}
