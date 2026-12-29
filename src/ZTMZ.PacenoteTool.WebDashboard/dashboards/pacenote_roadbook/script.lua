local resources = {};
local currentRow = nil;
local outgoingRow = nil;
local appendDuration = 0.15;
local history = {};
local lastDispatchSignature = nil;
local transitionStartedAt = nil;
local transitionDuration = 0.28;
local whRatio = 3.0;
local historyFadeSlices = 12;
local historyFadeTopOpacity = 0.06;
local historyFadeBottomOpacity = 0.62;
local badgeColumnWidth = 0.44;

function onInit(args)
    local gfx = args.Graphics;
    resources.font = gfx.CreateFont("Arial", 18, true, false);
    resources.currentText = gfx.CreateSolidBrush(255, 255, 255, 255);
    resources.unknownText = gfx.CreateSolidBrush(255, 214, 92, 255);
    resources.warningBackground = gfx.CreateSolidBrush(30, 24, 14, 228);
    resources.historyText = {};
    resources.historyUnknownText = {};
    resources.background = {};
    resetRoadbook();
end

function resetRoadbook()
    currentRow = nil;
    outgoingRow = nil;
    history = {};
    lastDispatchSignature = nil;
    transitionStartedAt = nil;
end

function getCollectionCount(collection)
    if collection == nil then
        return 0;
    end
    if collection.Count ~= nil then
        return collection.Count;
    end
    if collection.length ~= nil then
        return collection.length;
    end
    return 0;
end

function getCollectionItem(collection, index)
    return collection[index];
end

function appendToken(items, self, token)
    if token == nil then
        return;
    end
    local raw = tostring(token);
    if raw == "" then
        return;
    end
    local canonical = self.ResolvePacenoteIconToken(raw);
    local item = {
        token = raw,
        canonical = canonical,
        label = self.ResolvePacenoteDisplayName(raw),
        imageKey = canonical ~= "" and ("pacenote@" .. canonical) or nil
    };
    table.insert(items, item);
    return item;
end

function createRow(snapshot, self)
    local items = {};
    local grouped = snapshot.GroupedModifiers == true;
    local prefixes = {};
    local badgeColumns = 0;
    local tokens = snapshot.Tokens;
    local tokenCount = getCollectionCount(tokens);
    for tokenIndex = 0, tokenCount - 1 do
        local entry = getCollectionItem(tokens, tokenIndex);
        if entry ~= nil then
            local isPrefix = grouped and entry.IsPrefix == true;
            local item = appendToken(isPrefix and prefixes or items, self, entry.Token);
            local modifiers = entry.Modifiers;
            local modifierCount = getCollectionCount(modifiers);
            local destination = items;
            if isPrefix then
                destination = prefixes;
            elseif grouped and item ~= nil then
                if #prefixes > 0 then
                    item.prefixes = prefixes;
                    prefixes = {};
                    badgeColumns = badgeColumns + 1;
                end
                if modifierCount > 0 then
                    item.suffixes = {};
                    destination = item.suffixes;
                    badgeColumns = badgeColumns + 1;
                end
            end
            for modifierIndex = 0, modifierCount - 1 do
                appendToken(destination, self, getCollectionItem(modifiers, modifierIndex));
            end
        end
    end
    -- Never lose an unfinished prefix or let it attach to the next dispatch.
    for _, item in ipairs(prefixes) do table.insert(items, item); end
    return { items = items, groupId = snapshot.GroupId,
        hasBadges = badgeColumns > 0, units = #items + badgeColumns * badgeColumnWidth };
end

function dispatchSignature(snapshot)
    if snapshot.DispatchId ~= nil and snapshot.DispatchId ~= "" then
        return snapshot.DispatchId;
    end
    -- Compatibility with older hosts that do not supply dispatch identities.
    return tostring(snapshot.DispatchedAtUtc) .. ":" .. tostring(snapshot.Source);
end

function acceptSnapshot(args, snapshot, historyRows)
    local signature = dispatchSignature(snapshot);
    if signature == lastDispatchSignature then
        return;
    end

    if currentRow ~= nil and snapshot.GroupId ~= nil and snapshot.GroupId ~= ""
        and currentRow.groupId == snapshot.GroupId then
        local nextRow = createRow(snapshot, args.Self);
        nextRow.fromLayout = currentRow.layout;
        nextRow.appendStartedAt = getAnimationTime(args);
        currentRow = nextRow;
        lastDispatchSignature = signature;
        return;
    end

    if currentRow ~= nil and historyRows > 0 then
        table.insert(history, 1, currentRow);
    elseif currentRow ~= nil then
        outgoingRow = currentRow;
    end
    while #history > historyRows do
        table.remove(history);
    end

    currentRow = createRow(snapshot, args.Self);
    lastDispatchSignature = signature;
    transitionStartedAt = getAnimationTime(args);
end

function updateCurrentRow(args, historyRows)
    while #history > historyRows do table.remove(history); end
    if historyRows > 0 then outgoingRow = nil; end
    local context = args.GameContext;
    local recent = context ~= nil and context.RecentPacenotes or nil;
    if recent ~= nil then
        local count = getCollectionCount(recent);
        if count == 0 then
            resetRoadbook();
            return;
        end
        local first = 0;
        for index = count - 1, 0, -1 do
            if dispatchSignature(getCollectionItem(recent, index)) == lastDispatchSignature then
                first = index + 1;
                break;
            end
        end
        for index = first, count - 1 do
            acceptSnapshot(args, getCollectionItem(recent, index), historyRows);
        end
        return;
    end

    local snapshot = context ~= nil and context.CurrentPacenote or nil;
    if snapshot == nil or getCollectionCount(snapshot.Tokens) == 0 then
        resetRoadbook();
        return;
    end
    acceptSnapshot(args, snapshot, historyRows);
end

function getAnimationTime(args)
    return args.Self.AnimationTimeSeconds;
end

function getTransitionProgress(args)
    local now = getAnimationTime(args);
    if transitionStartedAt == nil or now == nil then
        return 1;
    end
    local elapsed = now - transitionStartedAt;
    if elapsed < 0 then
        transitionStartedAt = now;
        return 1;
    end
    local progress = math.max(0, math.min(1, elapsed / transitionDuration));
    return 1 - (1 - progress) * (1 - progress);
end

function getHistoryOpacityAtY(y, historyTop, historyBottom)
    if historyBottom <= historyTop then
        return historyFadeBottomOpacity;
    end
    local progress = math.max(0, math.min(1, (y - historyTop) / (historyBottom - historyTop)));
    return historyFadeTopOpacity + (historyFadeBottomOpacity - historyFadeTopOpacity) * progress;
end

function getHistoryTextBrush(gfx, opacity)
    local alpha = math.floor(math.max(0, math.min(1, opacity)) * 255 + 0.5);
    local brush = resources.historyText[alpha];
    if brush == nil then
        brush = gfx.CreateSolidBrush(235, 239, 241, alpha);
        resources.historyText[alpha] = brush;
    end
    return brush;
end

function getUnknownTextBrush(gfx, opacity)
    if opacity >= 1 then
        return resources.unknownText;
    end
    local alpha = math.floor(math.max(0, math.min(1, opacity)) * 255 + 0.5);
    local brush = resources.historyUnknownText[alpha];
    if brush == nil then
        brush = gfx.CreateSolidBrush(255, 214, 92, alpha);
        resources.historyUnknownText[alpha] = brush;
    end
    return brush;
end

function displayLabel(item)
    local label = item.label;
    if label == nil or label == "" then
        label = item.canonical ~= "" and item.canonical or item.token;
    end
    return string.gsub(label, "_", " ");
end

local function groupLabel(item)
    if item.prefixes == nil and item.suffixes == nil then return displayLabel(item); end
    if item.groupLabel == nil then
        local labels = {};
        for _, badge in ipairs(item.prefixes or {}) do labels[#labels + 1] = displayLabel(badge); end
        labels[#labels + 1] = displayLabel(item);
        for _, badge in ipairs(item.suffixes or {}) do labels[#labels + 1] = displayLabel(badge); end
        item.groupLabel = table.concat(labels, " · ");
    end
    return item.groupLabel;
end

function drawCenteredText(gfx, font, fontSize, brush, centerX, top, text, maxWidth, owner)
    local textSize = gfx.MeasureString(font, fontSize, text);
    if owner ~= nil and fontSize * maxWidth < 5 * textSize.X then
        -- Keep the owner readable when the complete phrase cannot fit even
        -- at the minimum font size. Its badges still show the modifiers.
        text = displayLabel(owner);
        textSize = gfx.MeasureString(font, fontSize, text);
    end
    if maxWidth ~= nil and maxWidth > 0 and textSize.X > maxWidth then
        fontSize = math.max(5, fontSize * maxWidth / textSize.X);
        textSize = gfx.MeasureString(font, fontSize, text);
    end
    local clip = maxWidth ~= nil and textSize.X > maxWidth + 0.5;
    if clip then
        gfx.ClipRegionStart(centerX - maxWidth * 0.5, top, centerX + maxWidth * 0.5, top + fontSize * 2);
    end
    gfx.DrawText(font, fontSize, brush, centerX - textSize.X * 0.5, top, text);
    if clip then gfx.ClipRegionEnd(); end
end

local function drawIcon(gfx, self, item, centerX, top, size, opacity, maxWidth)
    local image = item.imageKey ~= nil and self.ImageResources[item.imageKey] or nil;
    if image ~= nil then
        gfx.DrawImage(image, centerX - size * 0.5, top, centerX + size * 0.5, top + size, opacity);
    else
        local fallbackSize = math.max(10, math.min(22, size * 0.20));
        drawCenteredText(gfx, resources.font, fallbackSize, getUnknownTextBrush(gfx, opacity),
            centerX, top + size * 0.38, displayLabel(item), maxWidth);
    end
end

local function drawBadges(gfx, self, badges, centerX, top, size, opacity)
    if badges == nil or #badges == 0 then return; end
    local step = math.min(size * badgeColumnWidth, size / #badges);
    for index, badge in ipairs(badges) do
        drawIcon(gfx, self, badge, centerX, top + (index - 1) * step, step * 0.94,
            opacity, size * badgeColumnWidth);
    end
end

function drawRow(gfx, self, row, left, top, width, height, opacity, textBrush, showLabels, iconLabelGapRatio)
    if row == nil or row.items == nil or #row.items == 0 then
        return;
    end

    local units = row.units or #row.items;
    local horizontalPadding = math.max(8, height * 0.08);
    local availableWidth = math.max(1, width - horizontalPadding * 2);
    local labelHeight = showLabels and math.max(row.hasBadges and 8 or 0, height * 0.22) or 0;
    local iconLabelGap = showLabels and height * iconLabelGapRatio or 0;
    local iconAreaHeight = math.max(1, height - labelHeight - iconLabelGap);
    local labelTop = top + iconAreaHeight + iconLabelGap + labelHeight * 0.18;
    -- A negative label gap normally overlaps the transparent margin of the
    -- main icon. A full badge stack needs clear space for its bottom badge.
    if showLabels and row.hasBadges then
        iconAreaHeight = math.min(iconAreaHeight, (labelTop - top) * 1.05);
    end
    local cellWidth = math.min(iconAreaHeight, availableWidth / units);
    local contentWidth = cellWidth * units;
    local startX = left + (width - contentWidth) * 0.5;
    local iconSize = math.min(iconAreaHeight * 0.88, cellWidth * 0.86);

    local appendProgress = 1;
    if row.appendStartedAt ~= nil and self.AnimationTimeSeconds ~= nil then
        local p = math.max(0, math.min(1, (self.AnimationTimeSeconds - row.appendStartedAt) / appendDuration));
        appendProgress = 1 - (1 - p) * (1 - p);
    end
    local layout = {};

    for index, item in ipairs(row.items) do
        local prefixWidth = item.prefixes ~= nil and cellWidth * badgeColumnWidth or 0;
        local suffixWidth = item.suffixes ~= nil and cellWidth * badgeColumnWidth or 0;
        local centerX = startX + prefixWidth + cellWidth * 0.5;
        local groupWidth = prefixWidth + cellWidth + suffixWidth;
        startX = startX + groupWidth;
        local itemSize = iconSize;
        local itemOpacity = 1;
        if row.fromLayout ~= nil and appendProgress < 1 then
            local previous = row.fromLayout[index];
            if previous ~= nil then
                centerX = left + previous.x + (centerX - left - previous.x) * appendProgress;
                itemSize = previous.size + (iconSize - previous.size) * appendProgress;
                itemOpacity = previous.opacity + (1 - previous.opacity) * appendProgress;
            else
                itemOpacity = appendProgress;
            end
        end
        layout[index] = { x = centerX - left, size = itemSize, opacity = itemOpacity };
        local drawOpacity = opacity * itemOpacity;
        local itemTop = top + (iconAreaHeight - itemSize) * 0.5;
        local badgeOffset = itemSize * (0.5 + badgeColumnWidth * 0.5);
        drawBadges(gfx, self, item.prefixes, centerX - badgeOffset, itemTop, itemSize, drawOpacity);
        drawIcon(gfx, self, item, centerX, itemTop, itemSize, drawOpacity, cellWidth * 0.92);
        drawBadges(gfx, self, item.suffixes, centerX + badgeOffset, itemTop, itemSize, drawOpacity);

        if showLabels then
            local labelSize = math.max(row.hasBadges and 5 or 9, math.min(18, labelHeight * 0.52));
            drawCenteredText(
                gfx,
                resources.font,
                labelSize,
                itemOpacity < 1 and getHistoryTextBrush(gfx, drawOpacity) or textBrush,
                centerX + (suffixWidth - prefixWidth) * 0.5,
                labelTop,
                groupLabel(item),
                groupWidth * 0.92,
                row.hasBadges and item or nil);
        end
    end
    row.layout = layout;
end

function drawHistoryRow(
    gfx,
    self,
    row,
    left,
    rowTop,
    width,
    rowHeight,
    historyTop,
    historyBottom,
    transitionProgress,
    isNewest,
    showLabels,
    iconLabelGapRatio)
    for slice = 0, historyFadeSlices - 1 do
        local sliceTop = rowTop + rowHeight * slice / historyFadeSlices;
        local sliceBottom = rowTop + rowHeight * (slice + 1) / historyFadeSlices;
        local opacity = getHistoryOpacityAtY((sliceTop + sliceBottom) * 0.5, historyTop, historyBottom);
        if isNewest then
            opacity = 1 + (opacity - 1) * transitionProgress;
        end

        gfx.ClipRegionStart(left, sliceTop, left + width, sliceBottom);
        drawRow(
            gfx,
            self,
            row,
            left,
            rowTop,
            width,
            rowHeight,
            opacity,
            getHistoryTextBrush(gfx, opacity),
            showLabels,
            iconLabelGapRatio);
        gfx.ClipRegionEnd();
    end
end

local function drawSourceWarning(args)
    local warning = args.GameContext and args.GameContext.PacenoteSourceWarning;
    if warning == nil or warning == "" then return; end
    local title, hint = string.match(warning, "^([^\n]*)\n?(.*)$");

    local gfx = args.Graphics;
    local x, y, w, h = getDashboardPositionStart(args.Self, gfx, whRatio);
    local center = x + w * 0.5;
    gfx.FillRoundedRectangle(resources.warningBackground,
        x + w * 0.1, y + h * 0.31, x + w * 0.9, y + h * 0.69, h * 0.035);
    drawCenteredText(gfx, resources.font, h * 0.11, resources.unknownText,
        center, y + h * (hint == "" and 0.43 or 0.365), title, w * 0.74);
    if hint ~= "" then
        drawCenteredText(gfx, resources.font, h * 0.075, resources.currentText,
            center, y + h * 0.53, hint, w * 0.74);
    end
end

function onUpdate(args)
    local self = args.Self;
    local historyRows = math.max(0, math.min(5, math.floor((self.GetConfigByKey("dashboards.pacenoteRoadbook.historyRows") or 3) + 0.5)));
    updateCurrentRow(args, historyRows);
    if currentRow == nil or currentRow.items == nil or #currentRow.items == 0 then
        drawSourceWarning(args);
        return;
    end

    local gfx = args.Graphics;
    local showLabels = self.GetConfigByKey("dashboards.pacenoteRoadbook.showLabels") ~= false;
    local rowGapRatio = math.max(-0.30, math.min(0.08, self.GetConfigByKey("dashboards.pacenoteRoadbook.rowGap") or -0.10));
    local iconLabelGapRatio = math.max(-0.40, math.min(0.30, self.GetConfigByKey("dashboards.pacenoteRoadbook.iconLabelGap") or -0.25));
    local left, top, width, height = getDashboardPositionStart(self, gfx, whRatio);
    local visibleHistoryRows = math.min(historyRows, #history);
    local totalSlots = math.max(1, historyRows + 1);
    local rowGap = height * rowGapRatio;
    local rowHeight = (height - rowGap * historyRows) / totalSlots;
    local currentTop = top + historyRows * (rowHeight + rowGap);
    -- Negative gaps let history extend below currentTop; include that area in
    -- the fade instead of clamping several lower slices to the same opacity.
    local historyBottom = currentTop + math.max(0, -rowGap);
    local progress = getTransitionProgress(args);
    if progress >= 1 then outgoingRow = nil; end
    local backgroundOpacity = math.max(0, math.min(1, self.GetConfigByKey("dashboards.settings.backgroundOpacity") or 0.42));
    local backgroundAlpha = math.floor(backgroundOpacity * 210 + 0.5);
    local backgroundBrush = resources.background[backgroundAlpha];
    if backgroundBrush == nil then
        backgroundBrush = gfx.CreateSolidBrush(8, 13, 16, backgroundAlpha);
        resources.background[backgroundAlpha] = backgroundBrush;
    end
    gfx.FillRoundedRectangle(backgroundBrush, left, top, left + width, top + height, math.max(5, height * 0.025));

    for slot = visibleHistoryRows, 1, -1 do
        local targetTop = currentTop - slot * (rowHeight + rowGap);
        local previousTop = targetTop + rowHeight + rowGap;
        local rowTop = previousTop + (targetTop - previousTop) * progress;
        local historyHeight = rowHeight;
        local below = slot == 1 and currentRow or history[slot - 1];
        if rowGap < 0 and (history[slot].hasBadges or below.hasBadges) then
            -- Reserve the corners of the next row for its badges. Ease the
            -- outgoing row down to the actual space between adjacent rows.
            historyHeight = rowHeight + rowGap * (slot == 1 and progress or 1);
        end
        drawHistoryRow(
            gfx,
            self,
            history[slot],
            left,
            rowTop,
            width,
            historyHeight,
            top,
            historyBottom,
            progress,
            slot == 1,
            showLabels,
            iconLabelGapRatio);
    end

    if historyRows == 0 and outgoingRow ~= nil then
        gfx.ClipRegionStart(left, top, left + width, top + height);
        drawRow(gfx, self, outgoingRow, left, currentTop - progress * (rowHeight + rowGap),
            width, rowHeight, 1 - progress, getHistoryTextBrush(gfx, 1 - progress), showLabels, iconLabelGapRatio);
        gfx.ClipRegionEnd();
    end

    drawRow(
        gfx,
        self,
        currentRow,
        left,
        currentTop,
        width,
        rowHeight,
        1,
        resources.currentText,
        showLabels,
        iconLabelGapRatio);
end

function onExit()
    resetRoadbook();
end
