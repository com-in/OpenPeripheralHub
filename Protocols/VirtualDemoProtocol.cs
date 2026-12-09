using System;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Protocols;

public sealed class VirtualDemoProtocol : IGamepadProtocol
{
    private readonly GamepadLiveState _state = new();
    private Timer? _simTimer;
    private double _phase;
    private bool _connected;
    private bool _testMode;

    public GameSirDeviceDescriptor Descriptor { get; }
    public string DevicePath => $"virtual://openperipheralhub/{Descriptor.ModelCode.ToLowerInvariant()}";
    public bool IsConnected => _connected;

    public event Action<GamepadLiveState>? StateUpdated;
    public event Action<string>? PacketLogged;

    public VirtualDemoProtocol(GameSirDeviceDescriptor descriptor)
    {
        Descriptor = descriptor;
        _state.FirmwareVersion = "v2.4.18 (Demo)";
        _state.MacAddress = "35:37:C2:20:26:01";
        _state.BatteryLevel = 92;
        _state.ChargeState = 1;
    }

    public Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        _connected = true;
        _state.IsConnected = true;
        Log($"[DEMO] 已连接模拟设备: {Descriptor.DisplayName} (VID=0x{Descriptor.VendorId:X4}, PID=0x{Descriptor.ProductId:X4}, UsagePage=0x{Descriptor.UsagePage:X4})");
        _simTimer = new Timer(OnTick, null, 80, 80);
        StateUpdated?.Invoke(_state);
        return Task.FromResult(true);
    }

    public Task DisconnectAsync()
    {
        _simTimer?.Dispose();
        _simTimer = null;
        _connected = false;
        _state.IsConnected = false;
        StateUpdated?.Invoke(_state);
        return Task.CompletedTask;
    }

    private void OnTick(object? _)
    {
        if (!_connected) return;
        _phase += 0.12;
        if (_testMode)
        {
            _state.LeftStickX = Math.Sin(_phase) * 0.85;
            _state.LeftStickY = Math.Cos(_phase) * 0.85;
            _state.RightStickX = Math.Cos(_phase * 0.7) * 0.65;
            _state.RightStickY = Math.Sin(_phase * 1.1) * 0.65;
            _state.LeftTrigger = (Math.Sin(_phase * 0.9) + 1.0) * 0.5;
            _state.RightTrigger = (Math.Cos(_phase * 0.9) + 1.0) * 0.5;
            _state.GyroX = Math.Sin(_phase * 1.3) * 45.0;
            _state.GyroY = Math.Cos(_phase * 0.8) * 30.0;
            _state.GyroZ = Math.Sin(_phase * 0.5) * 20.0;

            _state.PressedButtons.Clear();
            int step = ((int)(_phase * 2)) % 6;
            string[] demoBtns = { "A", "B", "X", "Y", "LB", "RB" };
            _state.PressedButtons.Add(demoBtns[step]);
        }
        else
        {
            _state.LeftStickX = Math.Sin(_phase * 0.3) * 0.04;
            _state.LeftStickY = Math.Cos(_phase * 0.3) * 0.04;
            _state.RightStickX = 0;
            _state.RightStickY = 0;
            _state.LeftTrigger = 0;
            _state.RightTrigger = 0;
            _state.PressedButtons.Clear();
        }
        StateUpdated?.Invoke(_state);
    }

    public Task SendHeartbeatAsync(bool isTestMode = false)
    {
        _testMode = isTestMode;
        Log($"[TX DEMO] Heartbeat(0x0F 0xF2 {(isTestMode ? "01" : "00")})");
        return Task.CompletedTask;
    }

    public Task<string> ReadFirmwareVersionAsync()
    {
        Log($"[RX DEMO] FirmwareVersion = {_state.FirmwareVersion}");
        return Task.FromResult(_state.FirmwareVersion);
    }

    public Task SwitchProfileAsync(int profileIndex)
    {
        _state.ActiveProfileIndex = profileIndex;
        Log($"[TX DEMO] SwitchProfile(0x0F 0x07 {profileIndex:X2})");
        StateUpdated?.Invoke(_state);
        return Task.CompletedTask;
    }

    public Task SaveProfileAsync(GamepadProfile profile)
    {
        Log($"[TX DEMO] SaveProfile(Index={profile.ProfileIndex}, Name='{profile.Name}', Rate={profile.ReportRateHz}Hz)");
        return Task.CompletedTask;
    }

    public Task ResetProfileAsync(int profileIndex)
    {
        Log($"[TX DEMO] ResetProfile(Index={profileIndex})");
        return Task.CompletedTask;
    }

    public Task ApplySticksAsync(GamepadProfile profile)
    {
        Log($"[TX DEMO] ApplySticks(LS={profile.LeftStick.InnerDeadzone}-{profile.LeftStick.OuterDeadzone}% Raw={profile.LeftStick.RawSquareMode}, RS={profile.RightStick.InnerDeadzone}-{profile.RightStick.OuterDeadzone}%)");
        return Task.CompletedTask;
    }

    public Task ApplyTriggersAsync(GamepadProfile profile)
    {
        Log($"[TX DEMO] ApplyTriggers(LT={profile.LeftTrigger.MinDeadzone}-{profile.LeftTrigger.MaxDeadzone}% Hair={profile.LeftTrigger.HairTrigger}, RT={profile.RightTrigger.MinDeadzone}-{profile.RightTrigger.MaxDeadzone}% Hair={profile.RightTrigger.HairTrigger})");
        return Task.CompletedTask;
    }

    public Task ApplyMotorsAsync(GamepadProfile profile)
    {
        Log($"[TX DEMO] ApplyMotors(L={profile.Motors.LeftGripLevel}, R={profile.Motors.RightGripLevel}, LT={profile.Motors.LeftTriggerLevel}, RT={profile.Motors.RightTriggerLevel})");
        return Task.CompletedTask;
    }

    public async Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600)
    {
        Log($"[TX DEMO] VibrateTest(0x0F 0x20 0x66 0x55 {leftMotor:X2} {rightMotor:X2}) for {durationMs}ms");
        if (durationMs > 0)
        {
            await Task.Delay(durationMs);
            Log("[TX DEMO] VibrateStop(0x0F 0x20 0x66 0x55 00 00)");
        }
    }

    public Task ApplyLightingAsync(GamepadProfile profile)
    {
        Log($"[TX DEMO] ApplyLighting(En={profile.Lighting.Enabled}, Mode={profile.Lighting.Mode}, RGB=#{profile.Lighting.ColorR:X2}{profile.Lighting.ColorG:X2}{profile.Lighting.ColorB:X2}, Bri={profile.Lighting.Brightness}%, Spd={profile.Lighting.Speed}%)");
        return Task.CompletedTask;
    }

    public Task ApplyKeyMappingsAsync(GamepadProfile profile)
    {
        Log($"[TX DEMO] ApplyKeyMappings({profile.KeyMappings.Count} keys, DPadLock={profile.DpadDiagonalLock}, SwapLS={profile.SwapDpadToLeftStick})");
        return Task.CompletedTask;
    }

    public Task ApplyMotionAsync(GamepadProfile profile)
    {
        Log($"[TX DEMO] ApplyMotion(Target={profile.Motion.Target}, Sens={profile.Motion.Sensitivity}, DZ={profile.Motion.Deadzone}, Key={profile.Motion.ActivationKey})");
        return Task.CompletedTask;
    }

    public Task ApplyReportRateAsync(int reportRateHz)
    {
        Log($"[TX DEMO] ApplyReportRate({reportRateHz}Hz)");
        return Task.CompletedTask;
    }

    public Task ApplyMacroAsync(MacroDefinition macro)
    {
        Log($"[TX DEMO] ApplyMacro(Trigger={macro.TriggerKey}, Loop={macro.LoopMode}, Steps={macro.Steps.Count})");
        return Task.CompletedTask;
    }

    public Task SetCalibrationAsync(bool start, string mode = "StickTrigger")
    {
        Log($"[TX DEMO] Calibration(Mode={mode}, Start={start})");
        return Task.CompletedTask;
    }

    public Task SetMacroRecordingAsync(string triggerKey, bool start)
    {
        _state.IsMacroRecording = start;
        _state.MacroRecordKey = start ? triggerKey : "";
        Log($"[TX DEMO] MacroRecord(Key={triggerKey}, Start={start})");
        StateUpdated?.Invoke(_state);
        return Task.CompletedTask;
    }

    public Task EnterDfuModeAsync()
    {
        Log("[TX DEMO] EnterDFUMode(0x0F 0xFC)");
        return Task.CompletedTask;
    }

    private void Log(string msg) => PacketLogged?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
