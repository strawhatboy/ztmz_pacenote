local resources = {};
local maxSpeed = 0;

-- This function is called when the script is loaded
-- args: dotnet object
--     args.Graphics: GameOverlay.Drawing.Graphics
--     args.Config: ZTMZ.PacenoteTool.Base.Config
--     args.I18NLoader: ZTMZ.PacenoteTool.Base.I18NLoader
--     args.GameData: ZTMZ.PacenoteTool.Base.Game.GameData
--     args.GameOverlayDrawingHelper: ZTMZ.PacenoteTool.GameOverlayDrawingHelper
--     args.GameContext: 
--         args.GameContext.TrackName: string
--         args.GameContext.AudioPackage: string
--         args.GameContext.ScriptAuthor: string
--         args.GameContext.PacenoteType: string

function onInit(args)
    local gfx = args.Graphics;
    local conf = args.Config;
    local _brushes = {};
    _brushes["black"] = gfx.CreateSolidBrush(0, 0, 0);
    _brushes["white"] = gfx.CreateSolidBrush(255, 255, 255);
    _brushes["red"] = gfx.CreateSolidBrush(255, 0, 0);
    _brushes["yellow"] = gfx.CreateSolidBrush(255, 255, 0);
    _brushes["grey"] = gfx.CreateSolidBrush(64, 64, 64);
    _brushes["ffbLimit"] = gfx.CreateSolidBrush(255, 204, 115);
    if (conf.HudChromaKeyMode) then
        _brushes["green"] = gfx.CreateSolidBrush(0, 0, 255);
        _brushes["blue"] = gfx.CreateSolidBrush(255, 0, 255);
        _brushes["clear"] = gfx.CreateSolidBrush(0, 255, 0);
    else
        _brushes["green"] = gfx.CreateSolidBrush(0, 255, 0);
        _brushes["blue"] = gfx.CreateSolidBrush(0, 0, 255);
        _brushes["clear"] = gfx.CreateSolidBrush(0x33, 0x36, 0x3F, 0);
    end

    _brushes["grid"] = gfx.CreateSolidBrush(255, 255, 255, 0.2);
    _brushes["background"] = gfx.CreateSolidBrush(0x33, 0x36, 0x3F, 100);
    _brushes["telemetryBackground"] = gfx.CreateSolidBrush(0x3, 0x6, 0xF, 255);
    
    local _fonts = {};
    _fonts["consolas"] = gfx.CreateFont("Consolas", 14);
    _fonts["wrc"] = gfx.CreateCustomFont("WRC Clean Roman", 14);
    _fonts["wrcGear"] = gfx.CreateCustomFont("WRC Clean Roman", 32);
    _fonts["telemetryGear"] = gfx.CreateFont("Consolas", 32);
    
    resources["brushes"] = _brushes;
    resources["fonts"] = _fonts;
end

function drawGBall(gfx, conf, self, data, helper, x, y, width, height)
    local _brushes = resources["brushes"];
    local _fonts = resources["fonts"];
    local centerX = x + 0.5 * width;
    local centerY = y + 0.5 * height;
    local radius = math.min(width, height) * 0.5;
    gfx.FillCircle(_brushes["grey"], centerX, centerY, radius);
    gfx.DrawLine(_brushes["grid"], centerX - radius, centerY, centerX + radius, centerY, 1);
    gfx.DrawLine(_brushes["grid"], centerX, centerY - radius, centerX, centerY + radius, 1);
    gfx.DrawCircle(_brushes["white"], centerX, centerY, radius -1 , 1);
    gfx.DrawCircle(_brushes["black"], centerX, centerY, radius , 1);
    -- the ball
    local ballX = centerX + data.G_lat * radius / MAX_G_FORCE;
    local ballY = centerY + data.G_long * radius / MAX_G_FORCE;
    gfx.FillCircle(_brushes["red"], ballX, ballY, radius * 0.1);
end

function drawSpdSector(gfx, conf, self, data, helper, x, y, width, height)
    local _brushes = resources["brushes"];
    local _fonts = resources["fonts"];
    maxSpeed = math.max(maxSpeed, data.Speed);
    helper.drawSector(gfx, "SPD (KM/h)", x, y, width, height, data.Speed, maxSpeed, _brushes["black"], _brushes["white"], _brushes["grey"], _fonts["wrc"], self.GetConfigByKey("dashboards.settings.sectorThicknessRatio"));
end

function drawPedals(gfx, conf, self, data, helper, x, y, width, height)
    -- print("drawPedals on " .. x .. ", " .. y .. ", " .. width .. ", " .. height)
    local _brushes = resources["brushes"];
    local _fonts = resources["fonts"];
    -- 3 pedals
    local pedalWidth = 1.0 / 3.6 * width;
    local spacing = 0.3 / 3.6 * width;
    gfx.FillRectangle(_brushes["grey"], x, y, x + pedalWidth, y + height);
    gfx.FillRectangle(_brushes["grey"], x + pedalWidth + spacing, y, x + 2 * pedalWidth + spacing, y + height);
    gfx.FillRectangle(_brushes["grey"], x + 2 * pedalWidth + 2 * spacing, y, x + width, y + height);
    gfx.DrawRectangle(_brushes["white"], x, y, x + pedalWidth, y + height, 1);
    gfx.DrawRectangle(_brushes["white"], x + pedalWidth + spacing, y, x + 2 * pedalWidth + spacing, y + height, 1);
    gfx.DrawRectangle(_brushes["white"], x + 2 * pedalWidth + 2 * spacing, y, x + width, y + height, 1);
    gfx.DrawRectangle(_brushes["black"], x-1, y-1, x + pedalWidth+1, y + height+1, 1);
    gfx.DrawRectangle(_brushes["black"], x + pedalWidth + spacing-1, y-1, x + 2 * pedalWidth + spacing+1, y + height+1, 1);
    gfx.DrawRectangle(_brushes["black"], x + 2 * pedalWidth + 2 * spacing-1, y-1, x + width+1, y + height+1, 1);

    gfx.FillRectangle(_brushes["blue"], 1 + x, 1 + y + height * (1-data.Clutch), x + pedalWidth - 1, y + height - 1);
    if (data.HandBrakeValid) then
        -- Independent red fills: handbrake left, service brake right. The
        -- divider keeps them distinguishable without assigning a warning color.
        local split=x+1.5*pedalWidth+spacing;
        gfx.FillRectangle(_brushes["red"], split+1, 1+y+height*(1-data.Brake), x+2*pedalWidth+spacing-1, y+height-1);
        gfx.FillRectangle(_brushes["red"], 1+x+pedalWidth+spacing, 1+y+height*(1-data.HandBrake), split-1, y+height-1);
        gfx.DrawLine(_brushes["black"],split,y,split,y+height,1);
    else
        gfx.FillRectangle(_brushes["red"], 1 + x + pedalWidth + spacing, 1 + y + height * (1-data.Brake), x + 2 * pedalWidth + spacing - 1, y + height - 1);
    end
    gfx.FillRectangle(_brushes["green"], 1 + x + 2 * pedalWidth + 2 * spacing, 1 + y + height * (1-data.Throttle), x + width - 1, y + height - 1);
end

function drawGear(gfx, conf, self, data, helper, x, y, width, height)
    local _brushes = resources["brushes"];
    local _fonts = resources["fonts"];
    -- var font = gfx.CreateFont("consolas", width);
    -- var actualSize = MathF.Min(width, height);
    -- gfx.DrawText(_fonts["wrc"], actualSize, _brushes["white"], x, y, getGearText(Convert.ToInt32(UdpMessage.Gear)));
    -- Limit drawing work independently of the number printed for the gear.
    local reportedMaxGear = tonumber(data.MaxGears) or 0;
    local maxGear = reportedMaxGear;
    if not (maxGear >= 1 and maxGear <= 20) then maxGear = 0; end
    local columns = math.ceil(maxGear * 0.5) + 1;

    local hudSectorThicknessRatio = self.GetConfigByKey("dashboards.settings.sectorThicknessRatio");
    local barWidth = width / (columns + (columns-1) * hudSectorThicknessRatio);
    local spacingH = hudSectorThicknessRatio * barWidth;
    local barHeight = height / (2 + hudSectorThicknessRatio);
    local spacingV = barHeight * hudSectorThicknessRatio;

    local rectangles = {
        -- R
        helper.getRectangle(x, y, x + barWidth, y + barHeight),
    };

    for i = 1,maxGear do
        local row = math.floor((i + 1) % 2);
        local column = math.floor((i + 1) / 2);
        table.insert(rectangles, helper.getRectangle(
            x + column * (spacingH + barWidth),
            y + row * (spacingV + barHeight),
            x + barWidth + column * (spacingH + barWidth),
            y + barHeight + row * (spacingV + barHeight)
        ));
    end

    for k,v in ipairs(rectangles) do
        gfx.FillRectangle(_brushes["white"], v);
        gfx.DrawRectangle(_brushes["black"], v, 1);
    end

    local gear = math.floor(data.Gear);
    local gearText = "";
    local isNGear = false;
    local rect;
    if (gear == -1 or (gear == 10 and reportedMaxGear < 10)) then
        rect = rectangles[1];
        gearText = "R";
    end
    if (gear == 0) then
        rect = rectangles[1];
        isNGear = true;
        gearText = "N";
    end
    if (gear > 0 and gearText == "") then
        rect = rectangles[gear+1];
        gearText = tostring(gear);
    end

    if (rect and not isNGear) then
        gfx.FillRectangle(_brushes["red"], rect.Left + 1, rect.Top + 1, rect.Right - 1, rect.Bottom - 1);
    end
    gfx.drawTextWithBackgroundCentered(_fonts["wrc"],
        barWidth * 1.5,
        _brushes["white"],
        _brushes["black"],
        x + 0.5 * barWidth,
        y + spacingV + 1.5 * barHeight,
        gearText);
end

function drawSteering(gfx, conf, self, data, helper, x, y, width, height)
    local _brushes = resources["brushes"];
    local _fonts = resources["fonts"];
    local feedback = getForceFeedbackDisplayState(data);
    local centerX = x + 0.5 * width;
    local centerY = y + 0.5 * height;
    local radiusOuter = math.min(width, height) * 0.5;
    if feedback ~= nil then
        drawForceFeedbackArc(gfx, feedback, _fonts.wrc, _brushes.grey, _brushes.white,
            _brushes.ffbLimit, _brushes.clear, centerX, centerY, radiusOuter*.94, radiusOuter*.16);
        radiusOuter = radiusOuter * .80;
    end
    local radiusInner = radiusOuter * (1 - self.GetConfigByKey("dashboards.settings.sectorThicknessRatio"));
    local radiusWidth = radiusOuter - radiusInner;

    local rawSteeringAngle = data.Steering * self.GetConfigByKey("dashboards.settings.steeringDegree") * 0.5;
    -- bg
    local pathBrush;
    local bgBrush;
    if (math.abs(rawSteeringAngle) >= 360) then
        pathBrush = _brushes["blue"];
        bgBrush = _brushes["white"];
    else
        pathBrush = _brushes["white"];
        bgBrush = _brushes["grey"];
    end
    gfx.FillCircle(bgBrush, centerX, centerY, radiusOuter);
    
    
    local steeringAngle = 90 - rawSteeringAngle;
    steeringAngle = steeringAngle / 180.0 * math.pi; -- to radian
    local middle = 0.5 * (radiusInner + radiusOuter);

    
    
    gfx.FillCircle(_brushes["black"], centerX, centerY, radiusInner);
    gfx.DrawCircle(_brushes["black"], centerX, centerY, radiusOuter, 1);

    local anchorLeft = helper.getPoint(centerX + middle * math.cos(steeringAngle + math.pi * 0.5),
        centerY - middle * math.sin(steeringAngle + math.pi * 0.5));
    local anchorRight = helper.getPoint(centerX + middle * math.cos(steeringAngle - math.pi * 0.5),
        centerY - middle * math.sin(steeringAngle - math.pi * 0.5));
    local anchorBottom = helper.getPoint(centerX + middle * math.cos(steeringAngle + math.pi),
        centerY - middle * math.sin(steeringAngle + math.pi));
    
    -- cross
    gfx.DrawLine(bgBrush, anchorLeft, anchorRight, radiusWidth);
    gfx.DrawLine(bgBrush, centerX, centerY, anchorBottom.X, anchorBottom.Y, radiusWidth);

    -- cursor
    local alpha = math.pi / 30.0;
    radiusOuter = radiusOuter - 1;
    
    -- path
    local arcSize;
    if (math.fmod(math.abs(rawSteeringAngle), 360) >= 180) then
        arcSize = ARCSIZE_LARGE;
    else 
        arcSize = ARCSIZE_SMALL;
    end
    local sweepDirection = rawSteeringAngle > 0 and SWEEPDIRECTION_CLOCKWISE or SWEEPDIRECTION_COUNTERCLOCKWISE;
    local backsDirection = rawSteeringAngle < 0 and SWEEPDIRECTION_CLOCKWISE or SWEEPDIRECTION_COUNTERCLOCKWISE;
    local geo_path = gfx.CreateGeometry();
    geo_path.BeginFigure(helper.getPoint(centerX,
        centerY - radiusOuter), true);
    geo_path.AddCurveWithArcSegmentArgs(helper.getPoint(centerX + radiusOuter * math.cos(steeringAngle),
        centerY - radiusOuter * math.sin(steeringAngle)), radiusOuter, arcSize, sweepDirection);
    geo_path.AddPoint(helper.getPoint(centerX + radiusInner * math.cos(steeringAngle),
        centerY - radiusInner * math.sin(steeringAngle)));
    geo_path.AddCurveWithArcSegmentArgs(helper.getPoint(centerX,
        centerY - radiusInner), radiusInner, arcSize, backsDirection);
    geo_path.EndFigure();
    geo_path.Close();

    gfx.FillGeometry(geo_path, pathBrush);
    geo_path.Dispose();
    
    local geo_cur = gfx.CreateGeometry();
    geo_cur.BeginFigure(helper.getPoint(centerX + radiusOuter * math.cos(steeringAngle + alpha),
        centerY - radiusOuter * math.sin(steeringAngle + alpha)), true);
    geo_cur.AddCurveWithArcSegmentArgs(helper.getPoint(centerX + radiusOuter * math.cos(steeringAngle - alpha),
        centerY - radiusOuter * math.sin(steeringAngle - alpha)), radiusOuter, ARCSIZE_SMALL, SWEEPDIRECTION_CLOCKWISE);
    geo_cur.AddPoint(helper.getPoint(centerX + radiusInner * math.cos(steeringAngle - alpha),
        centerY - radiusInner * math.sin(steeringAngle - alpha)));
    geo_cur.AddCurveWithArcSegmentArgs(helper.getPoint(centerX + radiusInner * math.cos(steeringAngle + alpha),
        centerY - radiusInner * math.sin(steeringAngle + alpha)), radiusInner, ARCSIZE_SMALL, SWEEPDIRECTION_COUNTERCLOCKWISE);
    geo_cur.EndFigure();
    geo_cur.Close();
    
    gfx.FillGeometry(geo_cur, _brushes["red"]);
    geo_cur.Dispose();
end

function drawRPMSector(gfx, conf, self, data, helper, x, y, width, height)
    local _brushes = resources["brushes"];
    local _fonts = resources["fonts"];
    helper.drawSector(gfx, "RPM", x, y, width, height, data.RPM, data.MaxRPM, _brushes["black"], _brushes["white"], _brushes["grey"], _fonts["wrc"], self.GetConfigByKey("dashboards.settings.sectorThicknessRatio"));
end


function onUpdate(args)
    local data = args.GameData;
    local gfx = args.Graphics;
    local conf = args.Config;
    local ctx = args.GameContext;
    local i18n = args.I18NLoader;
    local helper = args.GameOverlayDrawingHelper;
    local self = args.Self

    local _brushes = resources["brushes"];
    local _fonts = resources["fonts"];
    
    local drawFuncs = {};
    if (self.GetConfigByKey("dashboards.settings.showGBall")) then table.insert(drawFuncs, drawGBall); end
    if (self.GetConfigByKey("dashboards.settings.showSpdSector")) then table.insert(drawFuncs, drawSpdSector); end
    if (self.GetConfigByKey("dashboards.settings.showRpmSector")) then table.insert(drawFuncs, drawRPMSector); end
    if (self.GetConfigByKey("dashboards.settings.showPedals")) then table.insert(drawFuncs, drawPedals); end
    if (self.GetConfigByKey("dashboards.settings.showGear")) then table.insert(drawFuncs, drawGear); end
    if (self.GetConfigByKey("dashboards.settings.showSteering")) then table.insert(drawFuncs, drawSteering); end
    
    -- calculate the margin, padding, pos of each element
    --print("calculating the margin, padding, pos of each element");
    local telemetryHeight = gfx.Height * self.GetConfigByKey("dashboards.settings.size");
    local telemetryWidth = telemetryHeight * #drawFuncs; -- elements are squre?
    -- local telemetryStartPosX = 0.5 * (gfx.Width - telemetryWidth);
    -- local telemetryStartPosY = gfx.Height - telemetryHeight;

    local telemetryPaddingH = telemetryHeight * self.GetConfigByKey("dashboards.settings.paddingH");
    local telemetryPaddingV = telemetryHeight * self.GetConfigByKey("dashboards.settings.paddingV");

    local telemetrySpacing = telemetryHeight * self.GetConfigByKey("dashboards.settings.elementSpacing");
    
    local positionH = self.GetConfigByKey("dashboards.settings.positionH");
    local positionV = self.GetConfigByKey("dashboards.settings.positionV");
    local marginH = self.GetConfigByKey("dashboards.settings.marginH") * gfx.Width;
    local marginV = self.GetConfigByKey("dashboards.settings.marginV") * gfx.Height;

    local telemetryStartPosX = 0;
    if (positionH == -1) then
        -- -1 means left
        telemetryStartPosX = 0 + marginH;
    else
        if (positionH == 1) then
            -- 1 means right
            telemetryStartPosX = gfx.Width - telemetryWidth - marginH;
        else
            -- 0 means center
            telemetryStartPosX = gfx.Width / 2 - telemetryWidth / 2;
        end
    end

    local telemetryStartPosY = 0;
    if (positionV == -1) then
        -- -1 means top
        telemetryStartPosY = 0 + marginV;
    else
        if (positionV == 1) then
            -- 1 means bottom
            telemetryStartPosY = gfx.Height - telemetryHeight - marginV;
        else
            -- 0 means center
            telemetryStartPosY = gfx.Height / 2 - telemetryHeight / 2;
        end
    end
    
    -- drawBackground
    --print("drawBackground");
    _brushes["telemetryBackground"].Color = helper.getColor(
        _brushes["telemetryBackground"].Color.R,
        _brushes["telemetryBackground"].Color.G,
        _brushes["telemetryBackground"].Color.B,
        255 * self.GetConfigByKey("dashboards.settings.backgroundOpacity"));
    gfx.FillRectangle(_brushes["telemetryBackground"], 
        telemetryStartPosX,
        telemetryStartPosY,
        telemetryStartPosX + telemetryWidth,
        telemetryStartPosY + telemetryHeight);

    local elementStartX = telemetryStartPosX + telemetryPaddingH;
    local elementStartY = telemetryStartPosY + telemetryPaddingV;
    local elementHeight = telemetryHeight - telemetryPaddingV * 2.0;
    local elementWidth = ((telemetryWidth - telemetryPaddingH * 2.0) - (#drawFuncs-1) * telemetrySpacing) /
                    #drawFuncs;

    -- print("drawFuncs start, in total there are " .. #drawFuncs .. " functions");
    for k,t in ipairs(drawFuncs) do
        -- print("drawFuncs...")
        --try catch
        t(gfx, conf, self, data, helper, elementStartX, elementStartY, elementWidth, elementHeight);

        elementStartX = elementStartX + elementWidth + telemetrySpacing;
    end
end

function onExit()
    for k,v in ipairs(resources["brushes"]) do
        v.Dispose();
    end
    for k,v in ipairs(resources["fonts"]) do
        v.Dispose();
    end
end
