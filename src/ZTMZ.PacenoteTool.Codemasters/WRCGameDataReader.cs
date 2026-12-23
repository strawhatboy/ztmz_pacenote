// should listen several udp ports when available

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

public class WRCGameDataReader : UdpGameDataReader
{
    // private GameData LastGameData;
    
    // private GameData CurrentGameData;

    private static readonly int PacketSize = System.Runtime.InteropServices.Marshal.SizeOf<WRCDataStructure>();

    private WRCDataStructure _currentPacket;
    public override string TrackName => 
        WRCHelper.Instance.GetItinerary(_game, _currentPacket.location_id, _currentPacket.route_id);

    public override string CarName => WRCHelper.Instance.GetCarName(_currentPacket.vehicle_id);
    
    public override string CarClass => WRCHelper.Instance.GetCarClass(_currentPacket.vehicle_id);

    public GameState _gameState;
    private GameData _lastGameData;
    private GameData _currentGameData;
    public override GameState GameState
    {
        set
        {
            var lastGameState = this._gameState;
            this._gameState = value;
            if (value == GameState.AdHocRaceBegin || value == GameState.RaceBegin)
            {
            }
            if (value != GameState.RaceEnd) {
                this._onGameStateChanged?.Invoke(new GameStateChangeEvent { LastGameState = lastGameState, NewGameState = this._gameState });
            }
        }
        get => this._gameState;
    }

    // add parameters like "retired", "finish_time", "retired_reason"
    private void onGameStateRaceEnd(Dictionary<string, object> Parameters)
    {
        var lastGameState = this._gameState;
        this._gameState = GameState.RaceEnd;
        this._onGameStateChanged?.Invoke(new GameStateChangeEvent { LastGameState = lastGameState, NewGameState = GameState.RaceEnd, Parameters = Parameters });
    }

    internal static GameStateRaceEnd GetFinishState(WRCStageResultStatus status) => status switch
    {
        WRCStageResultStatus.FINISHED => GameStateRaceEnd.Normal,
        WRCStageResultStatus.TIME_OUT_STAGE => GameStateRaceEnd.TimeOut,
        WRCStageResultStatus.TERMINALLY_DAMAGED => GameStateRaceEnd.Crashed,
        WRCStageResultStatus.RETIRED => GameStateRaceEnd.Retired,
        WRCStageResultStatus.DISQUALIFIED => GameStateRaceEnd.Disqualified,
        _ => GameStateRaceEnd.Unknown
    };

    public override GameData LastGameData { get => _lastGameData; set => _lastGameData = value; }
    public override GameData CurrentGameData { get => _currentGameData; set => _currentGameData = value; }


    private event Action<GameStateChangeEvent> _onGameStateChanged;
    public override event Action<GameStateChangeEvent> onGameStateChanged
    {
        add { _onGameStateChanged += value; }
        remove { _onGameStateChanged -= value; }
    }
    private event Action<CarDamageEvent> _onCarDamaged;
    public override event Action<CarDamageEvent> onCarDamaged
    {
        add { _onCarDamaged += value; }
        remove { _onCarDamaged -= value; }
    }
    private event Action<GameData, GameData> _onNewGameData;
    public override event Action<GameData, GameData> onNewGameData
    {
        add 
        {
            _onNewGameData += value;
        }
        remove { _onNewGameData -= value; }
    }
    private event Action _onCarReset;
    public override event Action onCarReset
    {
        add { _onCarReset += value; }
        remove { _onCarReset -= value; }
    }

    public override void onNewUdpMessage(byte[] lastMsg, byte[] newMsg)
    {
        // Decode only this datagram. A short previous packet cannot invalidate it.
        if (newMsg == null || newMsg.Length < PacketSize) return;
        this._timerCount = 0;
        var packet = newMsg.CastToStruct<WRCDataStructure>();
        _currentPacket = packet;

        var newGameData = this.RawData2GameData(packet);
        _onNewGameData?.Invoke(LastGameData, newGameData);
        CurrentGameData = newGameData;

        if (!newMsg.AsSpan().SequenceEqual(lastMsg))
        {
            if (Config.Instance.PlayCollisionSound && CurrentGameData.Speed != 0)
            {
                CollisionSeverity severity = CarEventDetector.DetectCollision(LastGameData, CurrentGameData);
                    
                if (severity != CollisionSeverity.None) 
                {
                    _onCarDamaged?.Invoke(new CarDamageEvent
                    {
                        DamageType = CarDamage.Collision,
                        Parameters = new Dictionary<string, object> { { CarDamageConstants.SEVERITY, severity } }
                    });
                }
            }
            
            if (CarEventDetector.IsCarReset(LastGameData, CurrentGameData))
            {
                _onCarReset?.Invoke();
            }

            // Explicit results take precedence over distance/timer values, which may
            // already be reset on retirement or be just below 100% at the finish.
            var finishState = GetFinishState((WRCStageResultStatus)_currentPacket.stage_result_status);
            if (finishState != GameStateRaceEnd.Unknown)
            {
                if (this.GameState != GameState.RaceEnd)
                    this.onGameStateRaceEnd(new Dictionary<string, object>
                    {
                        [GameStateRaceEndProperty.FINISH_STATE] = finishState,
                        [GameStateRaceEndProperty.FINISH_TIME] = _currentPacket.stage_result_time,
                        [GameStateRaceEndProperty.FINISH_TIME_PANALTY] = _currentPacket.stage_result_time_penalty
                    });
            }
            else if (CurrentGameData.CompletionRate <= 0.0f && CurrentGameData.LapTime <= 0.0f) {
                if (this.GameState != GameState.RaceBegin)
                {
                    this.GameState = GameState.RaceBegin;
                }
            } else if (CurrentGameData.CompletionRate >= 1.0f) {
                // Wait for the actual result; distance alone is not a finish reason.
            } else {
                if (this.GameState == GameState.Unknown)
                {
                    this.GameState = GameState.AdHocRaceBegin;
                } else if (this.GameState != GameState.Racing)
                {
                    this.GameState = GameState.Racing;
                }
            }
            
            this.LastGameData = this.CurrentGameData;
        }
        else
        {
            if (this.GameState == GameState.Racing || this.GameState == GameState.RaceBegin ||
                this.GameState == GameState.CountingDown)
            {
                this.GameState = GameState.Paused;
            }
        }
    }

    private GameData RawData2GameData(WRCDataStructure wrcData) {
        var message = new GameData();
        message.TimeStamp = DateTime.UtcNow;
        message.Time = wrcData.game_total_time;
        message.LapTime = wrcData.stage_current_time;
        message.Speed = wrcData.vehicle_speed * 3.6f; // m/s -> km/h
        message.TrackLength = (float)wrcData.stage_length;
        message.CompletionRate = wrcData.stage_progress;
        message.LapDistance = message.TrackLength * message.CompletionRate;
        message.PosX = wrcData.vehicle_position_x;
        message.PosY = wrcData.vehicle_position_y;
        message.PosZ = wrcData.vehicle_position_z;
        // message.CarPos = BitConverter.ToSingle(rawData, 39 << 2);
        message.SpeedFrontLeft = wrcData.vehicle_cp_forward_speed_fl * 3.6f; // m/s -> km/h
        message.SpeedFrontRight = wrcData.vehicle_cp_forward_speed_fr * 3.6f; // m/s -> km/h
        message.SpeedRearLeft = wrcData.vehicle_cp_forward_speed_bl * 3.6f; // m/s -> km/h
        message.SpeedRearRight = wrcData.vehicle_cp_forward_speed_br * 3.6f; // m/s -> km/h

        message.Clutch = wrcData.vehicle_clutch;
        message.Brake = wrcData.vehicle_brake;
        message.Throttle = wrcData.vehicle_throttle;
        message.HandBrake = wrcData.vehicle_handbrake;
        message.HandBrakeValid = true;

        message.Steering = wrcData.vehicle_steering;
        var gear = wrcData.vehicle_gear_index;
        var neutral = wrcData.vehicle_gear_index_neutral;
        var reverse = wrcData.vehicle_gear_index_reverse;
        // Older senders can omit both indices. Preserve the legacy reverse code
        // only when the packet does not identify it or report a tenth gear.
        message.Gear = neutral != reverse
            ? (gear == reverse ? -1 : gear == neutral ? 0 : gear)
            : (gear == 10 && wrcData.vehicle_gear_maximum < 10 ? -1 : gear);
        message.MaxGears = wrcData.vehicle_gear_maximum;
        message.RPM = wrcData.vehicle_engine_rpm_current;
        message.MaxRPM = wrcData.vehicle_engine_rpm_max;
        message.IdleRPM = wrcData.vehicle_engine_rpm_idle;

        message.ShiftLightsFraction = wrcData.shiftlights_fraction;
        message.ShiftLightsRPMStart = wrcData.shiftlights_rpm_start;
        message.ShiftLightsRPMEnd = wrcData.shiftlights_rpm_end;
        message.ShiftLightsRPMValid = wrcData.shiftlights_rpm_valid;
        
        message.BrakeTempRearLeft = wrcData.vehicle_brake_temperature_bl;
        message.BrakeTempRearRight = wrcData.vehicle_brake_temperature_br;
        message.BrakeTempFrontLeft = wrcData.vehicle_brake_temperature_fl;
        message.BrakeTempFrontRight = wrcData.vehicle_brake_temperature_fr;
        
        message.SuspensionRearLeft = wrcData.vehicle_hub_position_bl;
        message.SuspensionRearRight = wrcData.vehicle_hub_position_br;
        message.SuspensionFrontLeft = wrcData.vehicle_hub_position_fl;
        message.SuspensionFrontRight = wrcData.vehicle_hub_position_fr;
        
        message.SuspensionSpeedRearLeft = wrcData.vehicle_hub_velocity_bl;
        message.SuspensionSpeedRearRight = wrcData.vehicle_hub_velocity_br;
        message.SuspensionSpeedFrontLeft = wrcData.vehicle_hub_velocity_fl;
        message.SuspensionSpeedFrontRight = wrcData.vehicle_hub_velocity_fr;

        

        // calculate G long and G lat according to the vehicle's direction and acceleration
        var forward = new Vector3(wrcData.vehicle_forward_direction_x, wrcData.vehicle_forward_direction_y, wrcData.vehicle_forward_direction_z);
        var acceleration = new Vector3(wrcData.vehicle_acceleration_x, wrcData.vehicle_acceleration_y, wrcData.vehicle_acceleration_z);
        var gLong = Vector3.Dot(acceleration, forward);
        var gLat = Vector3.Dot(acceleration, Vector3.Cross(forward, new Vector3(0, 1, 0)));
        message.G_long = gLong / 9.8f;
        message.G_lat = -gLat / 9.8f;

        message.GameSpecificData = wrcData;

        return message;
    }
}

