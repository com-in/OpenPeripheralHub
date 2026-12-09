using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace OpenPeripheralHub.Models;

public sealed class GamepadProfile
{
    public int ProfileIndex { get; set; } = 0;
    public string Name { get; set; } = "默认配置 1";
    public int ReportRateHz { get; set; } = 1000;
    public int SleepTimeMinutes { get; set; } = 10;
    public bool SmartStartStop { get; set; } = true;
    public bool DpadDiagonalLock { get; set; } = false;
    public bool SwapDpadToLeftStick { get; set; } = false;
    public bool SwitchLayoutABXY { get; set; } = false;

    public StickSettings LeftStick { get; set; } = new();
    public StickSettings RightStick { get; set; } = new();
    public TriggerSettings LeftTrigger { get; set; } = new();
    public TriggerSettings RightTrigger { get; set; } = new();
    public MotorSettings Motors { get; set; } = new();
    public LightingSettings Lighting { get; set; } = new();
    public MotionSettings Motion { get; set; } = new();
    public ScreenSettings Screen { get; set; } = new();

    public ObservableCollection<KeyMappingItem> KeyMappings { get; set; } = CreateDefaultMappings();
    public ObservableCollection<MacroDefinition> Macros { get; set; } = CreateDefaultMacros();

    public static ObservableCollection<KeyMappingItem> CreateDefaultMappings() => new()
    {
        new("A", "A", "Gamepad"),
        new("B", "B", "Gamepad"),
        new("X", "X", "Gamepad"),
        new("Y", "Y", "Gamepad"),
        new("LB", "LB", "Gamepad"),
        new("RB", "RB", "Gamepad"),
        new("LT", "LT", "Gamepad"),
        new("RT", "RT", "Gamepad"),
        new("LS", "LS", "Gamepad"),
        new("RS", "RS", "Gamepad"),
        new("D-Pad Up", "D-Pad Up", "Gamepad"),
        new("D-Pad Down", "D-Pad Down", "Gamepad"),
        new("D-Pad Left", "D-Pad Left", "Gamepad"),
        new("D-Pad Right", "D-Pad Right", "Gamepad"),
        new("M1 (L4)", "A", "Gamepad"),
        new("M2 (R4)", "B", "Gamepad"),
        new("M3 (FL2)", "None", "Disabled"),
        new("M4 (FR2)", "None", "Disabled"),
    };

    public static ObservableCollection<MacroDefinition> CreateDefaultMacros() => new()
    {
        new()
        {
            TriggerKey = "M1 (L4)",
            LoopMode = MacroLoopMode.Once,
            Steps = new ObservableCollection<MacroStepItem>
            {
                new("A", 50, 30),
                new("X", 60, 40),
                new("Y", 80, 20)
            }
        },
        new()
        {
            TriggerKey = "M2 (R4)",
            LoopMode = MacroLoopMode.HoldToRepeat,
            Steps = new ObservableCollection<MacroStepItem>
            {
                new("RB", 40, 40)
            }
        }
    };
}

public sealed class StickSettings
{
    public int InnerDeadzone { get; set; } = 5;
    public int OuterDeadzone { get; set; } = 100;
    public int AntiDeadzone { get; set; } = 0;
    public bool RawSquareMode { get; set; } = false;
    public bool InvertX { get; set; } = false;
    public bool InvertY { get; set; } = false;
    public string CurvePreset { get; set; } = "Default";
    public int CurveP1X { get; set; } = 33;
    public int CurveP1Y { get; set; } = 33;
    public int CurveP2X { get; set; } = 66;
    public int CurveP2Y { get; set; } = 66;
}

public sealed class TriggerSettings
{
    public int MinDeadzone { get; set; } = 2;
    public int MaxDeadzone { get; set; } = 98;
    public bool HairTrigger { get; set; } = false;
    public int TriggerVibrationMode { get; set; } = 0;
}

public sealed class MotorSettings
{
    public int LeftGripLevel { get; set; } = 3;
    public int RightGripLevel { get; set; } = 3;
    public int LeftTriggerLevel { get; set; } = 2;
    public int RightTriggerLevel { get; set; } = 2;
}

public enum LightEffectMode
{
    Disabled = 0,
    SingleColor = 1,
    Breathing = 2,
    Rainbow = 3,
    Colorful = 4,
    FollowBattery = 5
}

public sealed class LightingSettings
{
    public bool Enabled { get; set; } = true;
    public LightEffectMode Mode { get; set; } = LightEffectMode.Breathing;
    public byte ColorR { get; set; } = 0;
    public byte ColorG { get; set; } = 180;
    public byte ColorB { get; set; } = 255;
    public int Brightness { get; set; } = 80;
    public int Speed { get; set; } = 50;
}

public enum MotionTargetMode
{
    Disabled = 0,
    LeftStick = 1,
    RightStick = 2,
    Mouse = 3
}

public sealed class MotionSettings
{
    public MotionTargetMode Target { get; set; } = MotionTargetMode.Disabled;
    public int Sensitivity { get; set; } = 50;
    public int Deadzone { get; set; } = 5;
    public string ActivationKey { get; set; } = "LT";
    public bool InvertHorizontal { get; set; } = false;
    public bool InvertVertical { get; set; } = false;
}

public sealed class ScreenSettings
{
    public int Brightness { get; set; } = 80;
    public int ScreenTimeoutSeconds { get; set; } = 60;
    public string ThemeName { get; set; } = "Default";
}

public sealed class KeyMappingItem : ObservableObject
{
    private string _sourceKey;
    private string _targetKey;
    private string _targetType;
    private int _turboHz;
    private bool _toggleOnPress;

    public string SourceKey { get => _sourceKey; set => SetProperty(ref _sourceKey, value); }
    public string TargetKey { get => _targetKey; set => SetProperty(ref _targetKey, value); }
    public string TargetType { get => _targetType; set => SetProperty(ref _targetType, value); }
    public int TurboHz { get => _turboHz; set => SetProperty(ref _turboHz, value); }
    public bool ToggleOnPress { get => _toggleOnPress; set => SetProperty(ref _toggleOnPress, value); }

    public KeyMappingItem(string sourceKey, string targetKey, string targetType, int turboHz = 0, bool toggleOnPress = false)
    {
        _sourceKey = sourceKey;
        _targetKey = targetKey;
        _targetType = targetType;
        _turboHz = turboHz;
        _toggleOnPress = toggleOnPress;
    }
}

public enum MacroLoopMode
{
    Once = 0,
    HoldToRepeat = 1,
    ToggleRepeat = 2
}

public sealed class MacroDefinition
{
    public string TriggerKey { get; set; } = "M1 (L4)";
    public MacroLoopMode LoopMode { get; set; } = MacroLoopMode.Once;
    public ObservableCollection<MacroStepItem> Steps { get; set; } = new();
}

public sealed class MacroStepItem
{
    public string KeyName { get; set; }
    public int PressDurationMs { get; set; }
    public int DelayAfterMs { get; set; }

    public MacroStepItem(string keyName, int pressDurationMs, int delayAfterMs)
    {
        KeyName = keyName;
        PressDurationMs = pressDurationMs;
        DelayAfterMs = delayAfterMs;
    }
}
