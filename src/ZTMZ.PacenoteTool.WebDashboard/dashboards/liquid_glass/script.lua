local resources = {};

local function number(value)
    local n = tonumber(value);
    if n == nil or n - n ~= 0 then return nil end
    return n;
end

local function fraction(value)
    return math.max(0, math.min(1, number(value) or 0));
end

-- Eighteen independent LEDs across the car's shift-light range. When the
-- provider has no range, use the configured green-to-red RPM thresholds.
local function shiftLightState(data, config)
    local rpm=number(data.RPM);
    if rpm == nil or rpm <= 0 then return 0,false end
    local start,finish=number(data.ShiftLightsRPMStart),number(data.ShiftLightsRPMEnd);
    if not (data.ShiftLightsRPMValid and start ~= nil and finish ~= nil and start >= 0 and finish > start) then
        local maximum=number(data.MaxRPM);
        local green,red=number(config.HudShiftGreenZone),number(config.HudShiftRedZone);
        if maximum == nil or maximum <= 0 or green == nil or red == nil
            or green < 0 or red <= green then return 0,false end
        start,finish=maximum*green,maximum*red;
    end
    if rpm < start then return 0,false end
    if rpm >= finish then return 18,true end
    return math.min(18,math.floor((rpm-start)/(finish-start)*18)+1),false;
end

local function refreshLabels(args)
    local culture=args.I18NLoader.CurrentCultureName;
    if resources.labels ~= nil and resources.labelCulture == culture then return end
    resources.labelCulture=culture;
    resources.labels = {};
    for key, fallback in pairs({coolant="COOLANT",oil="OIL",oilPressure="OIL PRESSURE",delta="DELTA",
        turbo="TURBO / bar",absolute="INTAKE / bar abs",pressure="PRESSURE / bar",engine="ENGINE",
        cooling="COOLING",gearbox="GEARBOX",boost="BOOST",ready="READY",regen="REGEN",standby="STANDBY",hybrid="HYBRID",
        body="BODY",damageTurbo="TURBO",differential="DIFF",brakes="BRAKES",suspension="SUSPENSION",
        steering="STEERING",tyres="TYRES",wheels="WHEELS",frontBumper="F BUMPER",rearBumper="R BUMPER",
        leftDoor="L DOOR",rightDoor="R DOOR",
        throttle="T",brake="B",clutch="C",map="M"}) do
        local id="dashboards.liquidGlass.labels."..key;
        local label=args.I18NLoader.ResolveByKey(id);
        resources.labels[key]=(label ~= nil and label ~= "" and label ~= id) and label or fallback;
    end
end

function onInit(args)
    local gfx = args.Graphics;
    local colors = {
        glass={14,23,34,112}, rim={235,247,255,72}, white={247,251,255,255},
        muted={151,169,185,255}, track={185,210,230,32}, green={164,236,172,255},
        amber={255,204,115,255}, red={255,69,86,255}, cyan={141,229,236,255},
        clear={0,0,0,0}, shadow={2,8,15,190}, blue={165,190,255,255}, line={216,234,248,35}
    };
    resources.brushes = {};
    for name, c in pairs(colors) do
        resources.brushes[name] = gfx.CreateSolidBrush(c[1],c[2],c[3],c[4]);
    end
    refreshLabels(args);
    resources.font = gfx.CreateFont("Segoe UI", 16);
    resources.bold = gfx.CreateFont("Segoe UI", 16, true);
end

local function bolt(gfx, helper, brush, x, y, s)
    local shape = gfx.CreateGeometry();
    shape.BeginFigure(helper.getPoint(x+s*.2,y-s*.65),true);
    for _,p in ipairs({{-.4,.08},{-.07,.08},{-.2,.65},{.4,-.1},{.07,-.1}}) do
        shape.AddPoint(helper.getPoint(x+s*p[1],y+s*p[2]));
    end
    shape.EndFigure(); shape.Close(); gfx.FillGeometry(shape,brush); shape.Dispose();
end

local function ring(gfx, helper, brush, x, y, r, value, width)
    local start, span = 4*math.pi/3, 5*math.pi/3;
    drawGeo(gfx,helper,x,y,start,start-span,r,r-width,ARCSIZE_LARGE,resources.brushes.track);
    if value ~= nil and value > 0 then
        local sweep = span*fraction(value);
        drawGeo(gfx,helper,x,y,start,start-sweep,r,r-width,
            sweep > math.pi and ARCSIZE_LARGE or ARCSIZE_SMALL,brush);
    end
end

-- Fixed, user-configured scales: never rescale from the current pressure.
-- Gauge pressure fills away from zero in either direction; absolute pressure
-- fills from zero. Keep unknown-reference values numeric instead of guessing.
local function pressureGauge(gfx,helper,brushes,cx,cy,radius,scale,pressure,reference,maximum)
    local minimum=reference=="gauge" and -1 or 0;
    local start,span=4*math.pi/3,5*math.pi/3;
    local function angle(value) return start-span*(value-minimum)/(maximum-minimum) end
    drawGeo(gfx,helper,cx,cy,start,start-span,radius,radius-2*scale,ARCSIZE_LARGE,brushes.track);
    local zero=angle(0);
    local value=angle(math.max(minimum,math.min(maximum,pressure)));
    local sweep=math.abs(value-zero);
    if sweep>0.000001 then
        drawGeo(gfx,helper,cx,cy,math.max(zero,value),math.min(zero,value),radius,radius-2.5*scale,
            sweep>math.pi and ARCSIZE_LARGE or ARCSIZE_SMALL,brushes.white);
    end
    -- The zero tick separates vacuum from boost; the remaining ticks give scale.
    for tick=math.ceil(minimum),math.floor(maximum) do
        local a=angle(tick);
        local inside=radius-(tick==0 and 5 or 3)*scale;
        gfx.DrawLine(tick==0 and brushes.white or brushes.muted,
            cx+inside*math.cos(a),cy-inside*math.sin(a),
            cx+(radius+2*scale)*math.cos(a),cy-(radius+2*scale)*math.sin(a),math.max(1,scale));
    end
end

-- Outline symbols remain readable at dashboard scale without external assets.
local function damageIcon(gfx, brush, kind, cx, cy, s)
    local function line(x1,y1,x2,y2)
        gfx.DrawLine(brush,cx+x1*s,cy+y1*s,cx+x2*s,cy+y2*s,1.7*s);
    end
    if kind == "engine" then
        for _,p in ipairs({{-15,-7,-10,-7},{-10,-7,-7,-12},{-7,-12,7,-12},{7,-12,10,-7},
            {10,-7,14,-7},{14,-7,14,10},{14,10,-10,10},{-10,10,-15,5},{-15,5,-15,-7},
            {-6,-16,6,-16},{0,-16,0,-12},{-19,-5,-19,5},{-19,0,-15,0},{14,-3,19,-6},{19,-6,19,8},{19,8,14,5}}) do
            line(p[1],p[2],p[3],p[4]);
        end
    elseif kind == "cooling" then
        gfx.DrawRoundedRectangle(brush,cx-15*s,cy-12*s,cx+15*s,cy+12*s,3*s,1.7*s);
        for i=-2,2 do line(i*5,-8,i*5,8) end
        line(-20,-5,-15,-5); line(15,6,20,6); line(-5,-16,5,-16);
    elseif kind == "oil" then
        for _,p in ipairs({{-15,-7,5,-7},{5,-7,15,-14},{15,-14,19,-10},{19,-10,7,1},
            {7,1,7,10},{7,10,-15,10},{-15,10,-15,-7},{-8,-11,0,-11},{-4,-11,-4,-7},
            {-15,-4,-21,-4},{-21,-4,-21,5},{-21,5,-15,5}}) do line(p[1],p[2],p[3],p[4]) end
        gfx.FillCircle(brush,cx+19*s,cy+4*s,2*s);
    elseif kind == "gearbox" then
        line(-12,-10,-12,10);line(0,-10,0,10);line(12,-10,12,0);line(-12,0,12,0);
        for _,p in ipairs({{-12,-13},{0,-13},{12,-13},{-12,13},{0,13}}) do
            gfx.DrawCircle(brush,cx+p[1]*s,cy+p[2]*s,3*s,1.5*s);
        end
    elseif kind == "damageTurbo" then
        gfx.DrawCircle(brush,cx-3*s,cy,13*s,1.8*s);
        gfx.DrawCircle(brush,cx-3*s,cy,6*s,1.8*s);
        line(-3,-13,17,-13);line(17,-13,17,-5);line(17,-5,10,-5);
    elseif kind == "hybrid" then
        gfx.DrawRoundedRectangle(brush,cx-16*s,cy-10*s,cx+14*s,cy+10*s,3*s,1.7*s);
        line(17,-4,17,4);line(1,-7,-5,1);line(-5,1,3,1);line(3,1,-3,7);
    elseif kind == "differential" then
        gfx.DrawCircle(brush,cx,cy,8*s,1.7*s);
        line(-16,0,-8,0);line(8,0,16,0);line(-16,-7,-16,7);line(16,-7,16,7);line(0,-8,0,-15);
    else
        -- Body, bumper and door labels share the car outline.
        gfx.DrawRoundedRectangle(brush,cx-17*s,cy-3*s,cx+17*s,cy+8*s,3*s,1.7*s);
        line(-13,-3,-8,-12);line(-8,-12,8,-12);line(8,-12,13,-3);
        line(-12,8,-12,13);line(12,8,12,13);line(-13,2,-8,2);line(8,2,13,2);
    end
end

-- Small, independent symbols for the four corners. The thin strokes need
-- at least one pixel at the default overlay size.
local function cornerIcon(gfx, brush, kind, x, y, s, left)
    local stroke=math.max(1,s)
    local function line(x1,y1,x2,y2)
        gfx.DrawLine(brush,x+x1*s,y+y1*s,x+x2*s,y+y2*s,stroke)
    end
    if kind=="tyres" then
        -- A round sidewall with an open centre at small overlay sizes.
        gfx.DrawCircle(brush,x,y,3*s,2*s)
    elseif kind=="wheels" then
        gfx.DrawCircle(brush,x,y,3.5*s,stroke)
        for i=0,4 do
            local a=2*math.pi*i/5
            line(0,0,3.5*math.sin(a),-3.5*math.cos(a))
        end
    elseif kind=="brakes" then
        gfx.DrawCircle(brush,x-.5*s,y,3.4*s,stroke)
        gfx.FillCircle(brush,x-.5*s,y,1.1*s)
        gfx.FillRoundedRectangle(brush,x+1.5*s,y-2.6*s,x+4.4*s,y+2.6*s,.9*s)
    elseif kind=="suspension" then
        -- Mirror the struts so their top mounts lean towards the car.
        local tilt=left and .31 or -.31
        local function coil(x1,y1,x2,y2)
            line(.95*x1-tilt*y1,.95*y1+tilt*x1,.95*x2-tilt*y2,.95*y2+tilt*x2)
        end
        coil(-2.6,-3.4,2.6,-3.4)
        coil(0,-3.4,-2.5,-2.3)
        coil(-2.5,-2.3,2.5,-.8)
        coil(2.5,-.8,-2.5,.8)
        coil(-2.5,.8,2.5,2.3)
        coil(2.5,2.3,0,3.4)
        coil(-2.6,3.4,2.6,3.4)
    end
end

-- One steering wheel. Each reported side colours its own section of the rim.
local function steeringIcon(gfx,helper,b,group,status,x,y,s)
    gfx.DrawCircle(b.track,x,y,7*s,1.5*s)
    gfx.DrawLine(b.muted,x-6.5*s,y-1.6*s,x,y+.5*s,1.4*s)
    gfx.DrawLine(b.muted,x+6.5*s,y-1.6*s,x,y+.5*s,1.4*s)
    gfx.DrawLine(b.muted,x,y+.5*s,x,y+7*s,1.4*s)
    gfx.FillCircle(b.muted,x,y+.5*s,2*s)
    local rear=group[4]~=nil or group[5]~=nil
    local half=math.pi*(rear and .25 or .5)
    for i=1,4 do
        local level=group[i+1]
        if level~=nil and level>=0 then
            local angle=i%2==1 and math.pi or 0
            if rear then
                local offset=i<=2 and half or -half
                angle=angle+(i%2==1 and -offset or offset)
            end
            drawGeo(gfx,helper,x,y,angle+half-.04,angle-half+.04,7.9*s,6.1*s,ARCSIZE_SMALL,status(level))
        end
    end
end

-- Normalized component IDs carry details beyond the summary (turbo, hybrid
-- and steering). The summary is also used by senders without component arrays.
local function damageStrip(snapshot, hybridPresent)
    local items,groups={},{}
    local d=snapshot and snapshot.Dashboard
    if d==nil or not d.IsAvailable then return items,groups end
    local parts={}
    local list=snapshot.Components
    if list~=nil then
        -- CLR arrays and the native/browser bridges expose zero-based arrays.
        local count=number(list.Length) or number(list.Count) or number(list.length) or 0
        for i=0,count-1 do
            local part=list[i]
            if part~=nil and part.IsAvailable and part.Id~=nil then parts[part.Id]=part end
        end
    end
    local function reading(id,available,severity)
        local part=parts[id]
        if part~=nil then return number(part.Severity) end
        if available then return number(severity) end
    end
    local function add(key,id,available,severity)
        local level=reading(id,available,severity)
        if level==nil or level<0 then return end
        table.insert(items,{key,level})
    end
    add("engine","engine",d.EngineAvailable,d.EngineSeverity)
    add("cooling","radiator",d.RadiatorAvailable,d.RadiatorSeverity)
    add("gearbox","gearbox",d.GearboxAvailable,d.GearboxSeverity)
    add("damageTurbo","turbo")
    -- Some non-hybrid cars have an unused zero-loss hybrid slot. A real loss
    -- must still be visible if the separate hybrid gauge is unavailable.
    local battery=parts.hybrid
    if battery and (hybridPresent or (number(battery.Magnitude) or 0)>0 or battery.IsActive) then
        add("hybrid","hybrid")
    end
    add("body","bodywork",d.BodyworkAvailable,d.BodyworkSeverity)
    add("differential","differential",d.DifferentialAvailable,d.DifferentialSeverity)
    add("frontBumper","front-bumper",d.FrontBumperAvailable,d.FrontBumperSeverity)
    add("rearBumper","rear-bumper",d.RearBumperAvailable,d.RearBumperSeverity)
    add("leftDoor","left-door",d.LeftDoorAvailable,d.LeftDoorSeverity)
    add("rightDoor","right-door",d.RightDoorAvailable,d.RightDoorSeverity)
    local function corners(key,fl,fr,rl,rr)
        if fl or fr or rl or rr then table.insert(groups,{key,fl,fr,rl,rr}) end
    end
    corners("tyres",reading("tyre:front-left",d.FrontLeftTyreAvailable,d.FrontLeftTyreSeverity),
        reading("tyre:front-right",d.FrontRightTyreAvailable,d.FrontRightTyreSeverity),
        reading("tyre:rear-left",d.RearLeftTyreAvailable,d.RearLeftTyreSeverity),
        reading("tyre:rear-right",d.RearRightTyreAvailable,d.RearRightTyreSeverity))
    corners("wheels",reading("wheel:front-left",d.FrontLeftWheelAvailable,d.FrontLeftWheelSeverity),
        reading("wheel:front-right",d.FrontRightWheelAvailable,d.FrontRightWheelSeverity),
        reading("wheel:rear-left",d.RearLeftWheelAvailable,d.RearLeftWheelSeverity),
        reading("wheel:rear-right",d.RearRightWheelAvailable,d.RearRightWheelSeverity))
    corners("brakes",reading("brake:front-left",d.FrontLeftBrakeAvailable,d.FrontLeftBrakeSeverity),
        reading("brake:front-right",d.FrontRightBrakeAvailable,d.FrontRightBrakeSeverity),
        reading("brake:rear-left",d.RearLeftBrakeAvailable,d.RearLeftBrakeSeverity),
        reading("brake:rear-right",d.RearRightBrakeAvailable,d.RearRightBrakeSeverity))
    corners("suspension",reading("suspension:front-left",d.FrontLeftSuspensionAvailable,d.FrontLeftSuspensionSeverity),
        reading("suspension:front-right",d.FrontRightSuspensionAvailable,d.FrontRightSuspensionSeverity),
        reading("suspension:rear-left",d.RearLeftSuspensionAvailable,d.RearLeftSuspensionSeverity),
        reading("suspension:rear-right",d.RearRightSuspensionAvailable,d.RearRightSuspensionSeverity))
    corners("steering",reading("steering:front-left"),reading("steering:front-right"),
        reading("steering:rear-left"),reading("steering:rear-right"))
    return items,groups
end

function onUpdate(args)
    refreshLabels(args);
    local gfx, data, self, helper = args.Graphics,args.GameData,args.Self,args.GameOverlayDrawingHelper;
    local b = resources.brushes;
    local function setting(key) return self.GetConfigByKey("dashboards.settings."..key) end
    -- Resolve availability before layout. Unsupported telemetry occupies no slot.
    local hybrid = setting("showHybrid") ~= false and getHybridDisplayState(data) or nil;
    local turbo = setting("showTurbo") ~= false and data.Turbo or nil;
    local pressure = turbo ~= nil and number(turbo.PressureBar) or nil;
    local readings = {};
    local engine = data.Engine;
    if setting("showTemperatures") ~= false and engine ~= nil then
        local coolant, oil = number(engine.CoolantTemperatureCelsius), number(engine.OilTemperatureCelsius);
        if coolant ~= nil then
            table.insert(readings,{string.format("%.0f °C",coolant),resources.labels.coolant,
                engine.CoolantTemperatureWarning == true and b.red or b.white});
        elseif engine.CoolantTemperatureWarning == true then
            table.insert(readings,{"!",resources.labels.coolant,b.red,"cooling"});
        end
        if engine.OilPressureWarning == true then
            table.insert(readings,{"!",resources.labels.oilPressure,b.red,"oil"});
        elseif oil ~= nil then
            table.insert(readings,{string.format("%.0f °C",oil),resources.labels.oil,b.white});
        end
        if engine.EngineWarning == true then
            table.insert(readings,{"!",resources.labels.engine,b.red,"engine"});
        end
    end
    local ctx=args.GameContext;
    if setting("showLocalBest") ~= false and ctx ~= nil and ctx.LocalReplayValid == true
        and ctx.GameState == GAMESTATE_Racing then
        local comparison=ctx.LocalReplayComparison;
        local delta=comparison ~= nil and comparison.Valid == true and number(comparison.DeltaAtCurrentProgress) or nil;
        if delta ~= nil then table.insert(readings,{string.format("%+.2f",delta),resources.labels.delta,delta<=0 and b.green or b.red}) end
    end
    local damageItems,cornerGroups=damageStrip(setting("showDamage") ~= false and data.CarDamage or nil,data.Hybrid~=nil)
    local columns=#damageItems+#cornerGroups
    local stripWidth=columns>0 and 16+columns*54 or 0
    local instrumentsWidth=370+(hybrid ~= nil and 96 or 0)+(pressure ~= nil and 110 or 0);
    local width=math.max(instrumentsWidth,stripWidth)
    local inset=(width-instrumentsWidth)/2
    local coreHeight, readingHeight = 146, 28;
    local panelHeight=coreHeight+math.ceil(#readings/3)*readingHeight;
    local height=panelHeight+(columns>0 and 40 or 0);
    -- Keep instrument sizes stable as optional columns/rows appear or disappear.
    local s=gfx.Height*(number(setting("size")) or .32)/272;
    s=math.min(s,gfx.Width*.96/width,gfx.Height*.96/height);
    local w,h=width*s,height*s;
    local x,y=(gfx.Width-w)/2,(gfx.Height-h)/2;
    local mh=(number(setting("marginH")) or 0)*gfx.Width;
    local mv=(number(setting("marginV")) or 0)*gfx.Height;
    if setting("positionH")==-1 then x=mh elseif setting("positionH")==1 then x=gfx.Width-w-mh end
    if setting("positionV")==-1 then y=mv elseif setting("positionV")==1 then y=gfx.Height-h-mv end
    x=math.max(0,math.min(x,gfx.Width-w)); y=math.max(0,math.min(y,gfx.Height-h));
    local function tx(px) return x+px*s end
    local function ty(py) return y+py*s end
    local function text(value,px,py,size,brush,bold)
        local font=bold and resources.bold or resources.font;
        gfx.drawTextWithBackgroundCentered(font,size*s,b.shadow,b.clear,tx(px+.7),ty(py+.9),value);
        gfx.drawTextWithBackgroundCentered(font,size*s,brush or b.white,b.clear,tx(px),ty(py),value);
    end
    local function line(px,py,qx,qy,brush,thickness)
        gfx.DrawLine(brush,tx(px),ty(py),tx(qx),ty(qy),(thickness or 1)*s);
    end
    local opacity=math.floor(fraction(number(setting("glassOpacity")) or .44)*255+.5);
    if resources.glassOpacity ~= opacity then
        b.glass.Color=helper.getColor(14,23,34,opacity);
        resources.glassOpacity=opacity;
    end
    local function glass(px,py,pw,ph,r)
        -- An off switch emits ordinary geometry: no glass command, capture or shader.
        if setting("glassEnabled") ~= false and args.IsWebDashboard then
            gfx.DrawGlassPanel(b.glass,tx(px),ty(py),tx(px+pw),ty(py+ph),r*s,
                math.max(0,math.min(24,number(setting("glassRefraction")) or 8))*s,
                math.max(0,math.min(8,number(setting("glassBlur")) or 4))*s);
        else
            gfx.FillRoundedRectangle(b.glass,tx(px),ty(py),tx(px+pw),ty(py+ph),r*s);
        end
        gfx.DrawRoundedRectangle(b.rim,tx(px),ty(py),tx(px+pw),ty(py+ph),r*s,s);
    end
    glass(0,0,width,panelHeight,24);
    -- The main instruments share a centerline, independently of the pedals
    -- and optional hybrid/turbo columns. Keep paired readings symmetric.
    local instrumentCenter=230+inset;
    local gearCenter,speedCenter=instrumentCenter-60,instrumentCenter+60;
    local steeringHalfWidth=102.5;
    local steeringLeft=instrumentCenter-steeringHalfWidth;
    local steeringRight=instrumentCenter+steeringHalfWidth;
    local lightCount,atShiftPoint=shiftLightState(data,args.Config);
    local blink=not atShiftPoint or math.floor((number(data.Time) or 0)*8)%2==0;
    for i=0,17 do
        local brush=b.track;
        if i<lightCount and blink then
            brush=atShiftPoint and b.red or (i<6 and b.green or (i<12 and b.amber or b.red));
        end
        gfx.FillRoundedRectangle(brush,tx(instrumentCenter-124+i*14),ty(12),tx(instrumentCenter-114+i*14),ty(18),2*s);
    end
    text(string.format("%.0f RPM",number(data.RPM) or 0),instrumentCenter,29,10,b.muted);
    text(getGear(number(data.Gear) or 0, data.MaxGears),gearCenter,80,80,b.white,true);
    text(string.format("%.0f",number(data.Speed) or 0),speedCenter,72,57,b.white,true);
    text("km/h",speedCenter,112,12,b.muted);
    line(instrumentCenter,45,instrumentCenter,113,b.line);
    for i,p in ipairs({{resources.labels.throttle,data.Throttle,b.green},{resources.labels.brake,data.Brake,b.red},{resources.labels.clutch,data.Clutch,b.blue}}) do
        local px=inset+26+(i-1)*20;
        gfx.FillRoundedRectangle(b.track,tx(px),ty(38),tx(px+8),ty(100),4*s);
        local amount=fraction(p[2]);
        if amount>0 then gfx.FillRoundedRectangle(p[3],tx(px),ty(100-62*amount),tx(px+8),ty(100),4*s) end
        text(p[1],px+4,112,9,b.muted,true);
    end
    local feedback=getForceFeedbackDisplayState(data);
    if feedback ~= nil then
        drawForceFeedbackRail(gfx, feedback, resources.font,
            b.line, b.white, b.amber, b.clear, tx(steeringLeft), ty(132), 2*steeringHalfWidth*s, 7*s);
    else
        line(steeringLeft,132,steeringRight,132,b.line,2);
        line(instrumentCenter,128,instrumentCenter,136,b.muted);
    end
    -- Draw steering last so its red marker stays distinct over the FFB fill.
    local steeringX=tx(instrumentCenter+steeringHalfWidth*math.max(-1,math.min(1,number(data.Steering) or 0)));
    gfx.FillCircle(b.track,steeringX,ty(132),3.5*s);
    gfx.FillCircle(b.red,steeringX,ty(132),2.5*s);
    if data.HandBrakeValid == true then
        local brush=(number(data.HandBrake) or 0)>0 and b.red or b.muted;
        local px=inset+50
        gfx.DrawCircle(brush,tx(px),ty(131),9*s,1.4*s);
        text("P",px,131,13,brush,true);
        drawGeo(gfx,helper,tx(px),ty(131),5*math.pi/4,3*math.pi/4,13*s,11.5*s,ARCSIZE_SMALL,brush);
        drawGeo(gfx,helper,tx(px),ty(131),math.pi/4,-math.pi/4,13*s,11.5*s,ARCSIZE_SMALL,brush);
    end
    local nextColumn=inset+370;
    if hybrid ~= nil then
        local px=nextColumn+42;
        line(nextColumn-8,36,nextColumn-8,137,b.line);
        local active=({boost=b.cyan,ready=b.cyan,regen=b.cyan,standby=b.muted,hybrid=b.muted})[hybrid.state];
        ring(gfx,helper,b.white,tx(px),ty(72),29*s,hybrid.battery,2.5*s);
        ring(gfx,helper,active,tx(px),ty(72),22*s,hybrid.progress,2.5*s);
        bolt(gfx,helper,active,tx(px),ty(72),17*s);
        if hybrid.battery ~= nil then text(string.format("%.0f%%",hybrid.battery*100),px,112,18,b.white,true) end
        local label=resources.labels[hybrid.state];
        if hybrid.map ~= nil then label=label.."  "..resources.labels.map..string.format("%.0f",hybrid.map) end
        text(label,px,132,9,active);
        nextColumn=nextColumn+96;
    end
    if pressure ~= nil then
        local px=nextColumn+48;
        line(nextColumn-8,36,nextColumn-8,137,b.line);
        local label=resources.labels.pressure;
        if turbo.PressureReference=="gauge" then label=resources.labels.turbo
        elseif turbo.PressureReference=="absolute" then label=resources.labels.absolute end
        local reference=turbo.PressureReference;
        if reference=="gauge" or reference=="absolute" then
            local configured=number(setting(reference=="gauge" and "turboGaugeMaxBar" or "turboAbsoluteMaxBar"));
            local maximum=reference=="gauge" and 4 or 5;
            if configured ~= nil and configured>=1 and configured<=10 then maximum=configured end
            pressureGauge(gfx,helper,b,tx(px),ty(72),32*s,s,pressure,reference,maximum);
            text(reference=="gauge" and "-1" or "0",px-21,108,8,b.muted);
            text(string.format("%g",maximum),px+21,108,8,b.muted);
            if reference=="gauge" then
                local zeroAngle=4*math.pi/3-5*math.pi/3/(maximum+1);
                text("0",px+40*math.cos(zeroAngle),72-40*math.sin(zeroAngle),8,b.muted);
            end
        else
            gfx.DrawCircle(b.track,tx(px),ty(72),32*s,1.5*s);
        end
        text(string.format("%.2f",pressure),px,72,24,b.white,true);
        text(label,px,124,9,b.muted);
    end
    if #readings>0 then
        line(18,coreHeight,width-18,coreHeight,b.line);
        for i,item in ipairs(readings) do
            local row=math.floor((i-1)/3);
            local count=math.min(3,#readings-row*3);
            local px=((i-1)%3+.5)*width/count;
            local py=coreHeight+readingHeight/2+row*readingHeight;
            if item[4] ~= nil then
                damageIcon(gfx,item[3],item[4],tx(px+26),ty(py),.45*s);
            else
                -- Bound long race deltas to their cell without clipping the panel.
                local valueSize=item[2]==resources.labels.delta and math.min(16,64/(math.max(1,#item[1])*.62)) or 16;
                text(item[1],px+26,py,valueSize,item[3],true);
            end
            text(item[2],px-34,py,8,item[4] ~= nil and b.red or b.muted);
        end
    end
    if columns>0 then
        local function status(level)
            return level>=3 and b.red or (level>0 and b.amber or b.muted)
        end
        local labels=resources.labels
        local fw=math.min(width,columns*72+16)
        local left,top=(width-fw)/2,panelHeight+4
        glass(left,top,fw,36,16)
        local cell=(fw-16)/columns
        local function center(index)
            local edge=left+8+(index-1)*cell
            if index>1 then line(edge,top+7,edge,top+29,b.line) end
            return edge+cell/2
        end
        for i,item in ipairs(damageItems) do
            local px=center(i)
            local brush=status(item[2])
            damageIcon(gfx,brush,item[1],tx(px),ty(top+12),.48*s)
            text(labels[item[1]],px,top+27,8,brush,true)
        end
        -- Front above rear, with each side of steering on one shared rim.
        for i,group in ipairs(cornerGroups) do
            local px=center(#damageItems+i)
            local worst=0
            local steering=group[1]=="steering"
            if steering then steeringIcon(gfx,helper,b,group,status,tx(px),ty(top+12),s) end
            for corner=1,4 do
                local level=group[corner+1]
                if level~=nil and level>=0 then
                    if not steering then
                        local leftSide=corner%2==1
                        local cx=px+(leftSide and -6.5 or 6.5)
                        local cy=top+12+(corner<=2 and -4.8 or 4.8)
                        cornerIcon(gfx,status(level),group[1],tx(cx),ty(cy),s,leftSide)
                    end
                    worst=math.max(worst,level)
                end
            end
            text(labels[group[1]],px,top+27,8,status(worst),true)
        end
    end
end

function onExit()
    for _,brush in pairs(resources.brushes) do brush.Dispose() end
    resources.font.Dispose();resources.bold.Dispose();
end
