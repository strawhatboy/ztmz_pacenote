-- Read-only bridge for BeamNG.drive's built-in Rally Mode.
-- This core module is registered by modScript.lua, so it starts when BeamNG loads
-- the enabled mod. The desktop application validates the marker and version.

local M = {}

local MAGIC = "ZTMZ_BNG_RALLY"
local PROTOCOL_VERSION = 1
local HOST = "127.0.0.1"
local PORT = 44445
local SEND_INTERVAL_SECONDS = 0.10
local STATUS_INTERVAL_SECONDS = 2.0
local VEHICLE_TELEMETRY_INTERVAL_SECONDS = 0.5
local TELEMETRY_SEND_INTERVAL_SECONDS = 1 / 60

local socketOk, socket = pcall(require, "socket")
local udp = nil
local elapsed = SEND_INTERVAL_SECONDS
local statusElapsed = STATUS_INTERVAL_SECONDS
local vehicleTelemetryElapsed = VEHICLE_TELEMETRY_INTERVAL_SECONDS
local telemetrySendElapsed = TELEMETRY_SEND_INTERVAL_SECONDS
local lastExportedStageId = nil
local vehicleTelemetry = {
  vehicleId = 0,
  maxRPM = 0,
  idleRPM = 0,
  hasDetailedTelemetry = false,
  steering = 0,
  handBrake = 0,
  maxGears = 0,
  gLong = 0,
  gLat = 0
}
local damageReporterVehicleId = 0
local telemetryReporterVehicleId = 0
local rallyRuntime = {activeState = "", countdownNumber = 0}
local stageManager = nil
local stageMissionId = nil
local terminalStage = nil

local function asString(value)
  local valueType = type(value)
  if valueType == "string" then
    return value
  end
  if valueType == "number" or valueType == "boolean" then
    return tostring(value)
  end
  return ""
end

local function asNumber(value)
  if type(value) == "number" then
    return value
  end
  return tonumber(value) or 0
end

local function isFiniteNumber(value)
  return type(value) == "number" and value == value and value ~= math.huge and value ~= -math.huge
end

local function resetVehicleTelemetry(vehicleId)
  vehicleTelemetry = {
    vehicleId = vehicleId,
    maxRPM = 0,
    idleRPM = 0,
    hasDetailedTelemetry = false,
    steering = 0,
    handBrake = 0,
    maxGears = 0,
    gLong = 0,
    gLat = 0
  }
end

local function asBoolean(value)
  if type(value) == "boolean" then
    return value
  end
  if type(value) == "number" then
    return value ~= 0
  end
  return false
end

local function readMember(target, names)
  if target == nil then
    return nil
  end

  for _, name in ipairs(names) do
    local ok, member = pcall(function() return target[name] end)
    if ok and member ~= nil then
      if type(member) == "function" then
        local called, result = pcall(member, target)
        if called and result ~= nil then
          return result
        end
      else
        return member
      end
    end
  end

  return nil
end

local function getRallyManager()
  local rallyExtension = rawget(_G, "gameplay_rally")
  return readMember(rallyExtension, { "getRallyManager" })
end

local function getActiveStageData(manager)
  return readMember(manager, { "getActiveStageData" })
end

local function getPlayerVehicleObject()
  local getPlayerVehicle = rawget(_G, "getPlayerVehicle")
  if type(getPlayerVehicle) ~= "function" then
    return nil
  end

  local ok, vehicle = pcall(getPlayerVehicle, 0)
  return ok and vehicle or nil
end

local function getVehicleId(vehicle)
  return math.floor(asNumber(readMember(vehicle, { "getId", "getID" })))
end

local function updateVehicleTelemetry(vehicleId, fieldName, response, allowSignedValue)
  if vehicleTelemetry.vehicleId ~= vehicleId then
    return
  end

  local value = asNumber(readMember(response, { "result" }))
  if not isFiniteNumber(value) then
    return
  end
  if not allowSignedValue and value <= 0 then
    return
  end

  if allowSignedValue then
    value = math.max(-1, math.min(1, value))
  end
  vehicleTelemetry[fieldName] = value
end

local function updateDetailedVehicleTelemetry(vehicleId, telemetry)
  if vehicleTelemetry.vehicleId ~= vehicleId or type(telemetry) ~= "table" then
    return
  end

  local maxRPM = asNumber(telemetry.maxRPM)
  if isFiniteNumber(maxRPM) and maxRPM > 0 then
    vehicleTelemetry.maxRPM = maxRPM
  end

  local idleRPM = asNumber(telemetry.idleRPM)
  if isFiniteNumber(idleRPM) and idleRPM > 0 then
    vehicleTelemetry.idleRPM = idleRPM
  end

  local steering = asNumber(telemetry.steering)
  if isFiniteNumber(steering) then
    vehicleTelemetry.steering = math.max(-1, math.min(1, steering))
  end

  local handBrake = asNumber(telemetry.handBrake)
  if isFiniteNumber(handBrake) then
    vehicleTelemetry.handBrake = math.max(0, math.min(1, handBrake))
  end

  local maxGears = asNumber(telemetry.maxGears)
  if isFiniteNumber(maxGears) then
    vehicleTelemetry.maxGears = math.max(0, maxGears)
  end

  local gLong = asNumber(telemetry.gLong)
  if isFiniteNumber(gLong) then
    vehicleTelemetry.gLong = gLong
  end

  local gLat = asNumber(telemetry.gLat)
  if isFiniteNumber(gLat) then
    vehicleTelemetry.gLat = gLat
  end

  vehicleTelemetry.hasDetailedTelemetry = true
end

local function ensureDamageReporter(vehicle, vehicleId)
  if damageReporterVehicleId == vehicleId then
    return
  end

  local queued = pcall(function()
    vehicle:queueLuaCommand('extensions.load("ztmz/pacenote/rally/bridge/damage")')
  end)
  if queued then
    damageReporterVehicleId = vehicleId
  end
end

local function ensureTelemetryReporter(vehicle, vehicleId)
  if telemetryReporterVehicleId == vehicleId then
    return
  end

  local queued = pcall(function()
    vehicle:queueLuaCommand('extensions.load("ztmz/pacenote/rally/bridge/telemetry")')
  end)
  if queued then
    telemetryReporterVehicleId = vehicleId
  end
end

local function requestVehicleTelemetry()
  local vehicle = getPlayerVehicleObject()
  local vehicleId = getVehicleId(vehicle)
  if vehicle == nil or vehicleId <= 0 then
    resetVehicleTelemetry(0)
    damageReporterVehicleId = 0
    telemetryReporterVehicleId = 0
    return
  end

  if vehicleTelemetry.vehicleId ~= vehicleId then
    resetVehicleTelemetry(vehicleId)
  end
  ensureDamageReporter(vehicle, vehicleId)
  ensureTelemetryReporter(vehicle, vehicleId)

  local vehicleBridge = rawget(_G, "core_vehicleBridge")
  if type(vehicleBridge) ~= "table" or type(vehicleBridge.requestValue) ~= "function" then
    return
  end

  pcall(vehicleBridge.requestValue, vehicle, function(response)
    updateVehicleTelemetry(vehicleId, "maxRPM", response)
  end, "electricsValue", "maxrpm")
  pcall(vehicleBridge.requestValue, vehicle, function(response)
    updateVehicleTelemetry(vehicleId, "idleRPM", response)
  end, "electricsValue", "idlerpm")
end

local function normalizePacenote(pacenote)
  if pacenote == nil then
    return nil
  end

  local compiled = readMember(pacenote, { "asCompiled" })
  local visualEvent = compiled and readMember(compiled, { "visualPacenoteEvent" }) or nil
  local audioMode = asString(readMember(pacenote, { "getAudioModeString", "audioMode" }))
  local isFreeform = audioMode == "freeform" or audioMode == "2" or asBoolean(readMember(pacenote, { "isAudioModeFreeform" }))
  -- Freeform output already includes the interpolated before/after calls.
  local structured = nil
  if not isFreeform then
    structured = readMember(pacenote, { "structuredForProjection" })
  end
  if type(structured) ~= "table" or type(readMember(structured, { "items" })) ~= "table" then
    structured = nil
  end

  -- The measured gap alone cannot distinguish "into", "and" and a suppressed link.
  local before, after = nil, nil
  if structured then
    local compositor = readMember(readMember(pacenote, { "notebook" }), { "getTextCompositor" })
    if readMember(compositor, { "distanceCallsEnabled" }) == false then
      before, after = "", ""
    else
      before = asString(readMember(pacenote, { "getNoteFieldBefore" }) or readMember(compiled, { "distanceBefore" }))
      after = asString(readMember(pacenote, { "getNoteFieldAfter" }) or readMember(compiled, { "distanceAfter" }))
    end
  end

  return {
    id = asString(readMember(pacenote, { "id", "getId" }) or readMember(compiled, { "id" })),
    name = asString(readMember(pacenote, { "name", "getName" }) or readMember(compiled, { "name" })),
    text = asString(readMember(compiled, { "noteText" }) or readMember(pacenote, { "noteOutputFreeform", "name" })),
    sourceText = isFreeform and asString(readMember(pacenote, { "noteOutputFreeform" })) or "",
    sourceLanguage = asString(readMember(pacenote, { "selectedCodriverLanguage" })),
    audioMode = audioMode,
    structured = structured,
    visual = asString(readMember(visualEvent, { "visualPacenotes" })),
    distanceBefore = before,
    distanceAfter = after,
    distanceBeforeModifier = readMember(pacenote, { "distanceBeforeModifier" }) == true or nil,
    distanceBeforeMeters = asNumber(readMember(pacenote, { "getNoteFieldBeforeMeters", "distanceBeforeMeters" })),
    distanceAfterMeters = asNumber(readMember(pacenote, { "getNoteFieldAfterMeters", "distanceAfterMeters" })),
    distanceToMeters = 0
  }
end

local function getCurrentPacenote(manager)
  return readMember(manager, { "getLastPlayedPacenote", "getCurrentPacenote", "getNextPacenote" })
end

local function getStagePacenotes(manager)
  local notebook = readMember(manager, { "notebook", "getNotebookPath" })
  local pacenoteCollection = readMember(notebook, { "pacenotes" })
  local pacenotes = readMember(pacenoteCollection, { "sorted" })
  if type(pacenotes) ~= "table" then
    return nil
  end

  local normalized = {}
  for _, pacenote in ipairs(pacenotes) do
    local item = normalizePacenote(pacenote)
    if item ~= nil then
      table.insert(normalized, item)
    end
  end

  return #normalized > 0 and normalized or nil
end

local function buildStage(manager, stageData)
  local completion = stageData and readMember(stageData, { "completion" }) or nil
  local observerState = readMember(manager, { "getStageObserverState" })
  local tracker = readMember(manager, { "vehicleTracker" })
  local drivelineRoute = readMember(manager, { "getDrivelineRoute", "drivelineRoute" })

  return {
    id = asString(readMember(manager, { "getMissionId", "missionId" })),
    name = asString(readMember(manager, { "getMissionName", "missionName" })),
    isActive = asBoolean(readMember(stageData, { "isActive" })),
    isCountingDown = rallyRuntime.activeState == "countdown",
    countdownNumber = rallyRuntime.activeState == "countdown" and rallyRuntime.countdownNumber or 0,
    isFinished = asBoolean(readMember(stageData, { "isComplete" })) or
      asBoolean(readMember(observerState, { "stageComplete" })),
    stageTimeSeconds = asNumber(readMember(stageData, { "currentSSTime" }) or
      readMember(manager, { "getStageRuntimeTime" })),
    distanceMeters = asNumber(readMember(tracker, { "distFromStart" })),
    totalDistanceMeters = asNumber(readMember(completion, { "totalDistM" }) or
      readMember(drivelineRoute, { "getDistanceMeters" })),
    completion = asNumber(readMember(completion, { "distPct" }))
  }
end

local function ensureUdp()
  if not socketOk or socket == nil then
    return false, "LuaSocket is unavailable"
  end

  if udp ~= nil then
    return true, nil
  end

  local client, errorMessage = socket.udp()
  if client == nil then
    return false, errorMessage or "Cannot create UDP socket"
  end

  client:settimeout(0)
  local connected, connectError = client:setpeername(HOST, PORT)
  if not connected then
    client:close()
    return false, connectError or "Cannot configure UDP socket"
  end

  udp = client
  return true, nil
end

local function sendPacket(packet)
  local ready, socketError = ensureUdp()
  if not ready then
    return false, socketError
  end

  packet.magic = MAGIC
  packet.protocolVersion = PROTOCOL_VERSION
  local encoder = rawget(_G, "jsonEncode")
  if type(encoder) ~= "function" then
    return false, "jsonEncode is unavailable"
  end

  local encodedOk, encoded = pcall(encoder, packet)
  if not encodedOk then
    return false, encoded
  end

  local sent, sendError = udp:send(encoded)
  if not sent then
    return false, sendError or "UDP send failed"
  end

  return true, nil
end

local function sendStatus(status, errorMessage)
  sendPacket({
    type = "status",
    status = status,
    error = errorMessage or ""
  })
end

local function currentStage()
  local manager = getRallyManager()
  local missionId = manager and asString(readMember(manager, { "getMissionId", "missionId" })) or nil
  if manager ~= stageManager or missionId ~= stageMissionId then
    stageManager = manager
    stageMissionId = missionId
    terminalStage = nil
    lastExportedStageId = nil
    rallyRuntime = {activeState = "", countdownNumber = 0}
  end
  if manager == nil then return nil end
  return terminalStage or buildStage(manager, getActiveStageData(manager))
end

local function getLoopManager()
  return readMember(rawget(_G, "gameplay_rallyLoop"), {"getManager"})
end

local function matchesStageMission(stage, mission)
  local missionId = asString(readMember(mission, {"id"}))
  if stage == nil or stage.id == "" or missionId == "" then return false end
  local loop = getLoopManager()
  if loop ~= nil and readMember(loop, {"getCurrentMissionId"}) == "serviceOut" then
    return false
  end
  return missionId == stage.id or (loop ~= nil and
    readMember(loop, {"getCurrentMissionId"}) == stage.id and
    readMember(loop, {"getRallyLoopMissionId"}) == missionId)
end

local function endStage(stage, result)
  if terminalStage ~= nil then return end
  -- Completion is authoritative even if the player leaves the result screen.
  stage.result = stage.isFinished and "finished" or result
  stage.isActive = false
  stage.isCountingDown = false
  stage.countdownNumber = 0
  terminalStage = stage
  sendPacket({type = "stage", status = "active", stage = stage})
end

function M.onAnyMissionWillChange(state, mission, abandoned)
  if state ~= "stopped" then return end
  local stage = currentStage()
  if not matchesStageMission(stage, mission) then return end
  -- A stop without the explicit abandon flag can be a restart or a mission
  -- transfer. End the session silently; never infer retirement from this alone.
  endStage(stage, abandoned == true and "retired" or "interrupted")
end

function M.onMissionAttemptAggregated(attempt, mission)
  if type(attempt) ~= "table" or attempt.dnf ~= true or type(attempt.data) ~= "table" then return end
  local stage = currentStage()
  if not matchesStageMission(stage, mission) or attempt.data.dnfMissionId ~= stage.id then return end
  if attempt.data.dnfType == "abandon" then
    endStage(stage, "retired")
  elseif attempt.data.dnfType == "restart" then
    endStage(stage, "restart")
  end
end

function M.onAnyMissionChanged(state, mission)
  if state ~= "started" then return end
  local stage = currentStage()
  if matchesStageMission(stage, mission) then
    terminalStage = nil
    lastExportedStageId = nil
    rallyRuntime = {activeState = "", countdownNumber = 0}
  end
end

function M.onRallyDataUpdated(data)
  if type(data) ~= "table" then
    return
  end

  currentStage() -- Synchronize manager ownership before accepting its countdown.
  local activeState = asString(data.activeState)
  if activeState == "countdown" and rallyRuntime.activeState ~= "countdown" then
    terminalStage = nil
    lastExportedStageId = nil
  end
  rallyRuntime.activeState = activeState
  local countdownData = data.countdownData
  rallyRuntime.countdownNumber = type(countdownData) == "table" and
    math.floor(asNumber(countdownData.countdown)) or 0
end

local function resetSession()
  elapsed = SEND_INTERVAL_SECONDS
  statusElapsed = STATUS_INTERVAL_SECONDS
  vehicleTelemetryElapsed = VEHICLE_TELEMETRY_INTERVAL_SECONDS
  telemetrySendElapsed = TELEMETRY_SEND_INTERVAL_SECONDS
  lastExportedStageId = nil
  resetVehicleTelemetry(0)
  damageReporterVehicleId = 0
  telemetryReporterVehicleId = 0
  rallyRuntime = {activeState = "", countdownNumber = 0}
  stageManager = nil
  stageMissionId = nil
  terminalStage = nil
end

function M.onExtensionLoaded()
  -- BeamNG assigns __extensionName__ after requiring this module. Registering
  -- at file scope fails and leaves the bridge subject to automatic map unload.
  setExtensionUnloadMode(M, "manual")
  resetSession()
  sendStatus("started", "")
end

function M.onClientEndMission()
  -- Persist the bridge/socket, not objects or vehicle IDs from the old map.
  resetSession()
  sendStatus("waiting", "Rally stage is unavailable")
end

function M.onExtensionUnloaded()
  if udp ~= nil then
    udp:close()
    udp = nil
  end
end

function M.onVehicleDamage(vehicleId, currentDamage, changedDamage)
  vehicleId = math.floor(asNumber(vehicleId))
  if vehicleId <= 0 or vehicleId ~= vehicleTelemetry.vehicleId then
    return
  end

  if type(currentDamage) ~= "table" or type(changedDamage) ~= "table" then
    return
  end

  sendPacket({
    type = "damage",
    status = "active",
    telemetry = vehicleTelemetry,
    damage = {
      vehicleId = vehicleId,
      current = currentDamage,
      changed = changedDamage
    }
  })
end

function M.onVehicleTelemetry(vehicleId, telemetry)
  vehicleId = math.floor(asNumber(vehicleId))
  if vehicleId <= 0 then
    return
  end

  updateDetailedVehicleTelemetry(vehicleId, telemetry)
end

function M.onUpdate(dtReal)
  elapsed = elapsed + (dtReal or 0)
  statusElapsed = statusElapsed + (dtReal or 0)
  vehicleTelemetryElapsed = vehicleTelemetryElapsed + (dtReal or 0)
  telemetrySendElapsed = telemetrySendElapsed + (dtReal or 0)
  if vehicleTelemetryElapsed >= VEHICLE_TELEMETRY_INTERVAL_SECONDS then
    vehicleTelemetryElapsed = 0
    requestVehicleTelemetry()
  end

  if telemetrySendElapsed >= TELEMETRY_SEND_INTERVAL_SECONDS then
    telemetrySendElapsed = telemetrySendElapsed - TELEMETRY_SEND_INTERVAL_SECONDS
    if vehicleTelemetry.hasDetailedTelemetry then
      sendPacket({
        type = "telemetry",
        status = "active",
        telemetry = vehicleTelemetry
      })
    end
  end

  if elapsed < SEND_INTERVAL_SECONDS then
    return
  end
  elapsed = 0

  local stage = currentStage()
  local manager = stageManager
  if manager == nil then
    lastExportedStageId = nil
    if statusElapsed >= STATUS_INTERVAL_SECONDS then
      statusElapsed = 0
      sendStatus("waiting", "Rally manager is unavailable")
    end
    return
  end

  if stage.id == "" then
    if statusElapsed >= STATUS_INTERVAL_SECONDS then
      statusElapsed = 0
      sendStatus("waiting", "Rally stage is unavailable")
    end
    return
  end

  sendPacket({
    type = "stage",
    status = "active",
    telemetry = vehicleTelemetry,
    stage = stage,
    pacenote = terminalStage == nil and normalizePacenote(getCurrentPacenote(manager)) or nil
  })

  if stage.id ~= lastExportedStageId then
    local pacenotes = getStagePacenotes(manager)
    if pacenotes ~= nil then
      sendPacket({
        type = "stagePacenotes",
        status = "active",
        stage = stage,
        pacenotes = pacenotes
      })
      lastExportedStageId = stage.id
    end
  end
end

return M
