using System;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal static class DirtTelemetry
{
    internal static GameData Convert(DirtRawData data, float rpmScale, float shiftFraction, Dr2VehicleTelemetry? vehicle = null)
    {
        GameData gameData = new();
        gameData.TimeStamp = data.TimeStamp;
        gameData.Time = data.Time;
        gameData.LapTime = data.LapTime;
        gameData.LapDistance = data.LapDistance;
        gameData.CompletionRate = data.CompletionRate;
        gameData.Speed = data.Speed;
        gameData.TrackLength = data.TrackLength;
        gameData.CarPos = data.CarPos;
        gameData.SpeedFrontLeft = data.SpeedFrontLeft;
        gameData.SpeedFrontRight = data.SpeedFrontRight;
        gameData.SpeedRearLeft = data.SpeedRearLeft;
        gameData.SpeedRearRight = data.SpeedRearRight;

        gameData.Clutch = data.Clutch;
        gameData.Brake = data.Brake;
        gameData.Throttle = data.Throttle;

        gameData.Steering = data.Steering;
        gameData.Gear = data.Gear;
        gameData.MaxGears = data.MaxGears;
        gameData.RPM = data.RPM;
        gameData.MaxRPM = data.MaxRPM;
        gameData.IdleRPM = data.IdleRPM;
        gameData.RPM *= rpmScale;
        gameData.MaxRPM *= rpmScale;
        gameData.IdleRPM *= rpmScale;
        gameData.G_lat = data.G_lat;
        gameData.G_long = data.G_long;

        gameData.BrakeTempRearLeft = data.BrakeTempRearLeft;
        gameData.BrakeTempRearRight = data.BrakeTempRearRight;
        gameData.BrakeTempFrontLeft = data.BrakeTempFrontLeft;
        gameData.BrakeTempFrontRight = data.BrakeTempFrontRight;

        gameData.SuspensionRearLeft = data.SuspensionRearLeft;
        gameData.SuspensionRearRight = data.SuspensionRearRight;
        gameData.SuspensionFrontLeft = data.SuspensionFrontLeft;
        gameData.SuspensionFrontRight = data.SuspensionFrontRight;

        gameData.SuspensionSpeedRearLeft = data.SuspensionSpeedRearLeft;
        gameData.SuspensionSpeedRearRight = data.SuspensionSpeedRearRight;
        gameData.SuspensionSpeedFrontLeft = data.SuspensionSpeedFrontLeft;
        gameData.SuspensionSpeedFrontRight = data.SuspensionSpeedFrontRight;

        gameData.PosX = data.PosX;
        gameData.PosY = data.PosY;
        gameData.PosZ = data.PosZ;
        gameData.HandBrakeValid = false;

        gameData.ShiftLightsRPMValid = float.IsFinite(gameData.MaxRPM) && gameData.MaxRPM > 1000;
        gameData.ShiftLightsRPMEnd = gameData.MaxRPM * shiftFraction;
        if (vehicle is { } native)
        {
            gameData.HandBrake = native.HandBrake;
            gameData.HandBrakeValid = true;
            gameData.ShiftLightsRPMEnd = native.ShiftRPM;
            gameData.CarDamage = native.Damage;
            gameData.Turbo = native.Turbo;
        }
        gameData.ShiftLightsRPMStart = Math.Max(0, gameData.ShiftLightsRPMEnd - 1000);
        gameData.ShiftLightsFraction = gameData.ShiftLightsRPMValid && float.IsFinite(gameData.RPM)
            ? Math.Clamp((gameData.RPM - gameData.ShiftLightsRPMStart) /
                (gameData.ShiftLightsRPMEnd - gameData.ShiftLightsRPMStart), 0f, 1f) : 0f;

        gameData.GameSpecificData = data;

        return gameData;
    }
}
