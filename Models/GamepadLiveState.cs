using System.Collections.Generic;

namespace OpenPeripheralHub.Models;

public enum BatteryBand { Empty, Low, Medium, Full }

public sealed class GamepadLiveState
{
    public bool IsConnected { get; set; }
    public int BatteryLevel { get; set; } = -1;
    public BatteryBand? BatteryBand { get; set; }
    public int ChargeState { get; set; } = 0;
    public int ActiveProfileIndex { get; set; } = 0;
    public string FirmwareVersion { get; set; } = "";
    public string MacAddress { get; set; } = "00:00:00:00:00:00";

    public double LeftStickX { get; set; }
    public double LeftStickY { get; set; }
    public double RightStickX { get; set; }
    public double RightStickY { get; set; }
    public double LeftTrigger { get; set; }
    public double RightTrigger { get; set; }

    public double GyroX { get; set; }
    public double GyroY { get; set; }
    public double GyroZ { get; set; }

    public HashSet<string> PressedButtons { get; set; } = new();

    public bool IsMacroRecording { get; set; }
    public string MacroRecordKey { get; set; } = "";

    public GamepadLiveState Clone() => new()
    {
        IsConnected = IsConnected,
        BatteryLevel = BatteryLevel,
        BatteryBand = BatteryBand,
        ChargeState = ChargeState,
        ActiveProfileIndex = ActiveProfileIndex,
        FirmwareVersion = FirmwareVersion,
        MacAddress = MacAddress,
        LeftStickX = LeftStickX,
        LeftStickY = LeftStickY,
        RightStickX = RightStickX,
        RightStickY = RightStickY,
        LeftTrigger = LeftTrigger,
        RightTrigger = RightTrigger,
        GyroX = GyroX,
        GyroY = GyroY,
        GyroZ = GyroZ,
        PressedButtons = new HashSet<string>(PressedButtons),
        IsMacroRecording = IsMacroRecording,
        MacroRecordKey = MacroRecordKey
    };
}
