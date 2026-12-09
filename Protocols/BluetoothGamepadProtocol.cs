using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Services;
using Windows.Gaming.Input;

namespace OpenPeripheralHub.Protocols;

public sealed class BluetoothGamepadProtocol : IGamepadProtocol
{
    private readonly BluetoothGamepadInfo? _btInfo;
    private readonly HidDeviceInfo? _hidInfo;
    private readonly GamepadLiveState _state = new();
    private Gamepad? _winRtGamepad;
    private RawGameController? _rawController;
    private Timer? _pollTimer;
    private bool _connected;
    private int _tickCount;

    public DeviceDescriptor Descriptor { get; }
    public string DevicePath { get; }
    public bool IsConnected => _connected;
    public bool SupportsHardwareConfig => false;
    public BluetoothGamepadInfo? BluetoothInfo => _btInfo;

    public event Action<GamepadLiveState>? StateUpdated;
    public event Action<string>? PacketLogged;

    public BluetoothGamepadProtocol(
        BluetoothGamepadInfo btInfo,
        Gamepad? winRtGamepad = null,
        RawGameController? rawController = null,
        HidDeviceInfo? hidInfo = null)
    {
        _btInfo = btInfo;
        _winRtGamepad = winRtGamepad;
        _rawController = rawController;
        _hidInfo = hidInfo;

        ushort vid = hidInfo?.VendorId ?? rawController?.HardwareVendorId ?? btInfo.VendorId;
        ushort pid = hidInfo?.ProductId ?? rawController?.HardwareProductId ?? btInfo.ProductId;

        Descriptor = DeviceCatalog.CreateBluetoothDescriptor(
            btInfo.Name,
            vid,
            pid,
            hasTriggerMotors: winRtGamepad != null,
            isBle: btInfo.IsBle);

        DevicePath = $"bt://{(string.IsNullOrEmpty(btInfo.MacAddress) ? btInfo.DeviceId : btInfo.MacAddress)}";
        _state.FirmwareVersion = btInfo.IsBle ? "Bluetooth LE (HOGP)" : "Bluetooth Classic (HID)";
        _state.MacAddress = string.IsNullOrEmpty(btInfo.MacAddress) ? "BT-GAMEPAD" : btInfo.MacAddress;
        _state.BatteryLevel = btInfo.BatteryLevel ?? 100;
    }

    public BluetoothGamepadProtocol(HidDeviceInfo hidInfo, RawGameController? rawController = null, Gamepad? winRtGamepad = null)
    {
        _hidInfo = hidInfo;
        _rawController = rawController;
        _winRtGamepad = winRtGamepad;

        string name = !string.IsNullOrWhiteSpace(hidInfo.ProductName)
            ? hidInfo.ProductName
            : !string.IsNullOrWhiteSpace(rawController?.DisplayName)
                ? rawController.DisplayName
                : $"蓝牙 HID 手柄 (0x{hidInfo.VendorId:X4}:0x{hidInfo.ProductId:X4})";

        bool isBle = hidInfo.DevicePath.Contains("BTHLE", StringComparison.OrdinalIgnoreCase);

        Descriptor = DeviceCatalog.CreateBluetoothDescriptor(
            name,
            hidInfo.VendorId,
            hidInfo.ProductId,
            hasTriggerMotors: winRtGamepad != null,
            isBle: isBle);

        DevicePath = hidInfo.DevicePath;
        _state.FirmwareVersion = isBle ? "Bluetooth LE (HID)" : "Bluetooth Classic (HID)";
        _state.MacAddress = $"BT-{hidInfo.VendorId:X4}-{hidInfo.ProductId:X4}";
        _state.BatteryLevel = 100;
    }

    public Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        BindWinRtInputSources();
        _connected = true;
        _state.IsConnected = true;
        RefreshBatteryFromWinRt();

        _pollTimer?.Dispose();
        _pollTimer = new Timer(PollState, null, 16, 16);

        string sourceLabel = _winRtGamepad != null
            ? "Windows.Gaming.Input.Gamepad"
            : _rawController != null
                ? $"RawGameController ({_rawController.AxisCount} 轴 / {_rawController.ButtonCount} 键)"
                : "Bluetooth HID 待机监听";

        Log($"[Bluetooth] 已连接 {Descriptor.DisplayName} ({_state.MacAddress}) · 输入通道: {sourceLabel}");
        StateUpdated?.Invoke(_state.Clone());
        return Task.FromResult(true);
    }

    public Task DisconnectAsync()
    {
        _pollTimer?.Dispose();
        _pollTimer = null;
        _connected = false;
        _state.IsConnected = false;
        StateUpdated?.Invoke(_state.Clone());
        return Task.CompletedTask;
    }

    private void BindWinRtInputSources()
    {
        try
        {
            if (_rawController == null)
            {
                var raws = RawGameController.RawGameControllers;
                if (_hidInfo != null)
                {
                    _rawController = raws.FirstOrDefault(r =>
                        r.HardwareVendorId == _hidInfo.VendorId &&
                        r.HardwareProductId == _hidInfo.ProductId);
                }
                if (_rawController == null && _btInfo != null)
                {
                    _rawController = raws.FirstOrDefault(r =>
                        !string.IsNullOrWhiteSpace(r.DisplayName) &&
                        (r.DisplayName.Contains(_btInfo.Name, StringComparison.OrdinalIgnoreCase) ||
                         _btInfo.Name.Contains(r.DisplayName, StringComparison.OrdinalIgnoreCase)));
                }
                if (_rawController == null && raws.Count == 1)
                    _rawController = raws[0];
            }

            if (_winRtGamepad == null && _rawController != null)
            {
                _winRtGamepad = Gamepad.FromGameController(_rawController);
            }

            if (_winRtGamepad == null && Gamepad.Gamepads.Count == 1)
            {
                _winRtGamepad = Gamepad.Gamepads[0];
            }
        }
        catch { }
    }

    private void PollState(object? _)
    {
        if (!_connected) return;
        _tickCount++;

        if (_winRtGamepad == null && _rawController == null && _tickCount % 60 == 0)
        {
            BindWinRtInputSources();
        }

        try
        {
            if (_winRtGamepad != null)
            {
                var r = _winRtGamepad.GetCurrentReading();
                _state.LeftStickX = Math.Clamp(r.LeftThumbstickX, -1.0, 1.0);
                _state.LeftStickY = Math.Clamp(r.LeftThumbstickY, -1.0, 1.0);
                _state.RightStickX = Math.Clamp(r.RightThumbstickX, -1.0, 1.0);
                _state.RightStickY = Math.Clamp(r.RightThumbstickY, -1.0, 1.0);
                _state.LeftTrigger = Math.Clamp(r.LeftTrigger, 0.0, 1.0);
                _state.RightTrigger = Math.Clamp(r.RightTrigger, 0.0, 1.0);

                _state.PressedButtons.Clear();
                var b = r.Buttons;
                if (b.HasFlag(GamepadButtons.DPadUp)) _state.PressedButtons.Add("D-Pad Up");
                if (b.HasFlag(GamepadButtons.DPadDown)) _state.PressedButtons.Add("D-Pad Down");
                if (b.HasFlag(GamepadButtons.DPadLeft)) _state.PressedButtons.Add("D-Pad Left");
                if (b.HasFlag(GamepadButtons.DPadRight)) _state.PressedButtons.Add("D-Pad Right");
                if (b.HasFlag(GamepadButtons.Menu)) _state.PressedButtons.Add("Start");
                if (b.HasFlag(GamepadButtons.View)) _state.PressedButtons.Add("Back");
                if (b.HasFlag(GamepadButtons.LeftThumbstick)) _state.PressedButtons.Add("LS");
                if (b.HasFlag(GamepadButtons.RightThumbstick)) _state.PressedButtons.Add("RS");
                if (b.HasFlag(GamepadButtons.LeftShoulder)) _state.PressedButtons.Add("LB");
                if (b.HasFlag(GamepadButtons.RightShoulder)) _state.PressedButtons.Add("RB");
                if (b.HasFlag(GamepadButtons.A)) _state.PressedButtons.Add("A");
                if (b.HasFlag(GamepadButtons.B)) _state.PressedButtons.Add("B");
                if (b.HasFlag(GamepadButtons.X)) _state.PressedButtons.Add("X");
                if (b.HasFlag(GamepadButtons.Y)) _state.PressedButtons.Add("Y");
                if (b.HasFlag(GamepadButtons.Paddle1)) _state.PressedButtons.Add("M1");
                if (b.HasFlag(GamepadButtons.Paddle2)) _state.PressedButtons.Add("M2");
                if (b.HasFlag(GamepadButtons.Paddle3)) _state.PressedButtons.Add("M3");
                if (b.HasFlag(GamepadButtons.Paddle4)) _state.PressedButtons.Add("M4");

                if (_tickCount % 300 == 0)
                    RefreshBatteryFromWinRt();

                StateUpdated?.Invoke(_state.Clone());
            }
            else if (_rawController != null)
            {
                bool[] buttons = new bool[_rawController.ButtonCount];
                var switches = new GameControllerSwitchPosition[_rawController.SwitchCount];
                double[] axes = new double[_rawController.AxisCount];

                _rawController.GetCurrentReading(buttons, switches, axes);

                if (axes.Length >= 2)
                {
                    _state.LeftStickX = Math.Clamp(axes[0] * 2.0 - 1.0, -1.0, 1.0);
                    _state.LeftStickY = Math.Clamp(-(axes[1] * 2.0 - 1.0), -1.0, 1.0);
                }
                if (axes.Length >= 4)
                {
                    _state.RightStickX = Math.Clamp(axes[2] * 2.0 - 1.0, -1.0, 1.0);
                    _state.RightStickY = Math.Clamp(-(axes[3] * 2.0 - 1.0), -1.0, 1.0);
                }
                if (axes.Length >= 6)
                {
                    _state.LeftTrigger = Math.Clamp(axes[4], 0.0, 1.0);
                    _state.RightTrigger = Math.Clamp(axes[5], 0.0, 1.0);
                }

                _state.PressedButtons.Clear();
                if (switches.Length > 0)
                {
                    switch (switches[0])
                    {
                        case GameControllerSwitchPosition.Up: _state.PressedButtons.Add("D-Pad Up"); break;
                        case GameControllerSwitchPosition.UpRight: _state.PressedButtons.Add("D-Pad Up"); _state.PressedButtons.Add("D-Pad Right"); break;
                        case GameControllerSwitchPosition.Right: _state.PressedButtons.Add("D-Pad Right"); break;
                        case GameControllerSwitchPosition.DownRight: _state.PressedButtons.Add("D-Pad Down"); _state.PressedButtons.Add("D-Pad Right"); break;
                        case GameControllerSwitchPosition.Down: _state.PressedButtons.Add("D-Pad Down"); break;
                        case GameControllerSwitchPosition.DownLeft: _state.PressedButtons.Add("D-Pad Down"); _state.PressedButtons.Add("D-Pad Left"); break;
                        case GameControllerSwitchPosition.Left: _state.PressedButtons.Add("D-Pad Left"); break;
                        case GameControllerSwitchPosition.UpLeft: _state.PressedButtons.Add("D-Pad Up"); _state.PressedButtons.Add("D-Pad Left"); break;
                    }
                }

                string[] stdNames = { "A", "B", "X", "Y", "LB", "RB", "Back", "Start", "LS", "RS" };
                for (int i = 0; i < buttons.Length; i++)
                {
                    if (!buttons[i]) continue;
                    _state.PressedButtons.Add(i < stdNames.Length ? stdNames[i] : $"Btn {i + 1}");
                }

                StateUpdated?.Invoke(_state.Clone());
            }
        }
        catch { }
    }

    private void RefreshBatteryFromWinRt()
    {
        try
        {
            var report = _winRtGamepad?.TryGetBatteryReport();
            if (report?.RemainingCapacityInMilliwattHours is int rem &&
                report.FullChargeCapacityInMilliwattHours is int full &&
                full > 0)
            {
                _state.BatteryLevel = Math.Clamp((int)Math.Round(rem * 100.0 / full), 0, 100);
                _state.ChargeState = report.Status == Windows.System.Power.BatteryStatus.Charging ? 1 : 0;
            }
        }
        catch { }
    }

    public async Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600)
    {
        if (_winRtGamepad == null)
        {
            Log("[Bluetooth] 当前蓝牙 HID 通道未暴露标准震动接口。");
            return;
        }

        _winRtGamepad.Vibration = new GamepadVibration
        {
            LeftMotor = leftMotor / 255.0,
            RightMotor = rightMotor / 255.0,
            LeftTrigger = (leftMotor / 255.0) * 0.5,
            RightTrigger = (rightMotor / 255.0) * 0.5
        };
        Log($"[Bluetooth] GamepadVibration(L={leftMotor}, R={rightMotor})");

        if (durationMs > 0)
        {
            await Task.Delay(durationMs);
            _winRtGamepad.Vibration = new GamepadVibration();
        }
    }

    public Task SendHeartbeatAsync(bool isTestMode = false) => Task.CompletedTask;
    public Task<string> ReadFirmwareVersionAsync() => Task.FromResult(_state.FirmwareVersion);
    public Task SwitchProfileAsync(int profileIndex) { _state.ActiveProfileIndex = profileIndex; return Task.CompletedTask; }
    public Task SaveProfileAsync(GamepadProfile profile)
    {
        Log("[Bluetooth] 标准蓝牙手柄不支持私有板载配置写入，当前方案已保存在本地。");
        return Task.CompletedTask;
    }
    public Task ResetProfileAsync(int profileIndex) => Task.CompletedTask;
    public Task ApplySticksAsync(GamepadProfile profile) => Task.CompletedTask;
    public Task ApplyTriggersAsync(GamepadProfile profile) => Task.CompletedTask;
    public Task ApplyMotorsAsync(GamepadProfile profile) => Task.CompletedTask;
    public Task ApplyLightingAsync(GamepadProfile profile) => Task.CompletedTask;
    public Task ApplyKeyMappingsAsync(GamepadProfile profile) => Task.CompletedTask;
    public Task ApplyMotionAsync(GamepadProfile profile) => Task.CompletedTask;
    public Task ApplyReportRateAsync(int reportRateHz) => Task.CompletedTask;
    public Task ApplyMacroAsync(MacroDefinition macro) => Task.CompletedTask;
    public Task SetCalibrationAsync(bool start, string mode = "StickTrigger") => Task.CompletedTask;
    public Task SetMacroRecordingAsync(string triggerKey, bool start) => Task.CompletedTask;
    public Task EnterDfuModeAsync()
    {
        Log("[Bluetooth] 固件升级请先使用 USB 有线连接手柄。");
        return Task.CompletedTask;
    }

    private void Log(string msg) => PacketLogged?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
