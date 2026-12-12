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
    private volatile bool _connected;
    private int _polling;
    private int _readFailures;
    private int _tickCount;
    private int _vibrationSequence;
    private bool _vibrating;

    public DeviceDescriptor Descriptor { get; }
    public string DevicePath { get; }
    public bool IsConnected => _connected;
    public bool SupportsHardwareConfig => false;
    public BluetoothGamepadInfo? BluetoothInfo => _btInfo;
    internal bool HasInput => _rawController != null || _winRtGamepad != null;
    internal string? Address => !string.IsNullOrWhiteSpace(_btInfo?.MacAddress)
        ? _btInfo.MacAddress : _hidInfo?.BluetoothMac;
    internal bool SameInputAs(IGamepadProtocol other) => other is BluetoothGamepadProtocol bt &&
        ReferenceEquals(_rawController, bt._rawController) && ReferenceEquals(_winRtGamepad, bt._winRtGamepad);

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
            isBle: btInfo.IsBle,
            isBluetooth: true) with { ContainerId = hidInfo?.ContainerId ?? Guid.Empty };

        DevicePath = $"bt://{(string.IsNullOrEmpty(btInfo.MacAddress) ? btInfo.DeviceId : btInfo.MacAddress)}";
        _state.FirmwareVersion = btInfo.IsBle ? "Bluetooth LE (HOGP)" : "Bluetooth Classic (HID)";
        _state.MacAddress = string.IsNullOrEmpty(btInfo.MacAddress) ? "BT-GAMEPAD" : btInfo.MacAddress;
        _state.BatteryLevel = btInfo.BatteryLevel ?? -1;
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
                : hidInfo.IsBluetooth
                    ? $"蓝牙 HID 手柄 (0x{hidInfo.VendorId:X4}:0x{hidInfo.ProductId:X4})"
                    : $"USB HID 手柄 (0x{hidInfo.VendorId:X4}:0x{hidInfo.ProductId:X4})";

        Descriptor = DeviceCatalog.CreateBluetoothDescriptor(
            name,
            hidInfo.VendorId,
            hidInfo.ProductId,
            hasTriggerMotors: winRtGamepad != null,
            isBle: hidInfo.IsBluetoothLe,
            isBluetooth: hidInfo.IsBluetooth) with { ContainerId = hidInfo.ContainerId };

        DevicePath = hidInfo.DevicePath;
        _state.FirmwareVersion = hidInfo.IsBluetooth
            ? (hidInfo.IsBluetoothLe ? "Bluetooth LE (HID)" : "Bluetooth Classic (HID)")
            : "Standard USB HID";
        _state.MacAddress = hidInfo.IsBluetooth
            ? $"BT-{hidInfo.VendorId:X4}-{hidInfo.ProductId:X4}"
            : $"USB-{hidInfo.VendorId:X4}-{hidInfo.ProductId:X4}";
    }

    public Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        BindInputSources();

        if (_winRtGamepad == null && _rawController == null)
        {
            _connected = false;
            _state.IsConnected = false;
            Log($"[Bluetooth] {Descriptor.DisplayName} 未找到与该手柄匹配的 Windows 输入通道。");
            StateUpdated?.Invoke(_state.Clone());
            return Task.FromResult(false);
        }

        Gamepad.GamepadAdded += OnWinRtGamepadAdded;
        Gamepad.GamepadRemoved += OnWinRtGamepadRemoved;
        RawGameController.RawGameControllerAdded += OnRawControllerAdded;
        RawGameController.RawGameControllerRemoved += OnRawControllerRemoved;

        _readFailures = 0;
        _connected = true;
        _state.IsConnected = true;
        RefreshBattery();

        _pollTimer?.Dispose();
        _pollTimer = new Timer(PollState, null, 16, 16);

        string sourceLabel = _winRtGamepad != null
            ? "Windows.Gaming.Input.Gamepad"
            : _rawController != null
                ? $"RawGameController ({_rawController.AxisCount} 轴 / {_rawController.ButtonCount} 键)"
                : "等待系统输入通道就绪";

        Log($"[{(Descriptor.Mode == ConnectionMode.Bluetooth ? "Bluetooth" : "USB-HID")}] 已连接 {Descriptor.DisplayName} ({_state.MacAddress}) · 输入通道: {sourceLabel}");
        StateUpdated?.Invoke(_state.Clone());
        return Task.FromResult(true);
    }

    public async Task DisconnectAsync()
    {
        Gamepad.GamepadAdded -= OnWinRtGamepadAdded;
        Gamepad.GamepadRemoved -= OnWinRtGamepadRemoved;
        RawGameController.RawGameControllerAdded -= OnRawControllerAdded;
        RawGameController.RawGameControllerRemoved -= OnRawControllerRemoved;

        _connected = false;
        Interlocked.Increment(ref _vibrationSequence);
        if (_vibrating && _winRtGamepad is { } vibrating)
        {
            try { vibrating.Vibration = new GamepadVibration(); }
            catch (Exception ex) { Log(ex.Message); }
        }
        _vibrating = false;
        if (Interlocked.Exchange(ref _pollTimer, null) is { } timer)
            await timer.DisposeAsync();
        _rawController = null;
        _winRtGamepad = null;
        _state.IsConnected = false;
        StateUpdated?.Invoke(_state.Clone());
    }

    private void OnWinRtGamepadAdded(object? sender, Gamepad gp)
    {
        if (_connected && _winRtGamepad == null)
        {
            BindInputSources();
            if (_winRtGamepad != null)
                Log($"[Input] 已自动绑定 Windows.Gaming.Input.Gamepad ({Descriptor.DisplayName})");
        }
    }

    private void OnWinRtGamepadRemoved(object? sender, Gamepad gp)
    {
        if (ReferenceEquals(_winRtGamepad, gp))
        {
            _winRtGamepad = null;
            Log($"[Input] Gamepad 输入通道已断开 ({Descriptor.DisplayName})");
        }
    }

    private void OnRawControllerAdded(object? sender, RawGameController raw)
    {
        if (_connected && _rawController == null)
        {
            BindInputSources();
            if (_rawController != null)
                Log($"[Input] 已自动绑定 RawGameController ({raw.DisplayName})");
        }
    }

    private void OnRawControllerRemoved(object? sender, RawGameController raw)
    {
        if (ReferenceEquals(_rawController, raw))
        {
            _rawController = null;
            _winRtGamepad = null;
            _connected = false;
            StateUpdated?.Invoke(new GamepadLiveState());
            Log($"[Input] RawGameController 已断开 ({Descriptor.DisplayName})");
        }
    }

    internal static RawGameController? MatchRaw(IEnumerable<RawGameController> sources,
        HidDeviceInfo? hid, BluetoothGamepadInfo? paired)
    {
        var matches = sources.Where(r => hid != null
            ? r.HardwareVendorId == hid.VendorId && r.HardwareProductId == hid.ProductId
            : paired != null && !string.IsNullOrWhiteSpace(paired.Name) &&
              !string.IsNullOrWhiteSpace(r.DisplayName) &&
              (r.DisplayName.Contains(paired.Name, StringComparison.OrdinalIgnoreCase) ||
               paired.Name.Contains(r.DisplayName, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (matches.Length == 1) return matches[0];
        // Never send input or vibration to the first of several indistinguishable devices.
        var routes = matches.Where(r => r.IsWireless == (hid?.IsBluetooth ?? true)).Take(2).ToArray();
        return routes.Length == 1 ? routes[0] : null;
    }

    private void BindInputSources()
    {
        try
        {
            _rawController ??= MatchRaw(RawGameController.RawGameControllers, _hidInfo, _btInfo);

            if (_winRtGamepad == null && _rawController != null)
            {
                _winRtGamepad = Gamepad.FromGameController(_rawController);
            }
        }
        catch { }
    }

    private void PollState(object? _)
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try { ReadInput(); }
        finally { Volatile.Write(ref _polling, 0); }
    }

    private void ReadInput()
    {
        if (!_connected) return;
        _tickCount++;

        if (_winRtGamepad == null && _rawController == null)
        {
            BindInputSources();
            if (_winRtGamepad == null && _rawController == null)
            {
                _connected = false;
                StateUpdated?.Invoke(new GamepadLiveState());
                return;
            }
        }

        try
        {
            if (_winRtGamepad is { } gamepad)
            {
                var r = gamepad.GetCurrentReading();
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
                    RefreshBattery();

                StateUpdated?.Invoke(_state.Clone());
            }
            else if (_rawController is { } controller)
            {
                bool[] buttons = new bool[controller.ButtonCount];
                var switches = new GameControllerSwitchPosition[controller.SwitchCount];
                double[] axes = new double[controller.AxisCount];

                controller.GetCurrentReading(buttons, switches, axes);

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
            _readFailures = 0;
        }
        catch (Exception ex)
        {
            if (!_connected || ++_readFailures < 3) return;
            _connected = false;
            _state.IsConnected = false;
            _winRtGamepad = null;
            _rawController = null;
            Log($"[Input] 读取手柄失败：{ex.Message}");
            StateUpdated?.Invoke(new GamepadLiveState());
        }
    }

    private void RefreshBattery()
        => RefreshBattery(_winRtGamepad, _state);

    internal Gamepad? WinRtGamepad => _winRtGamepad;

    internal static void RefreshBattery(Gamepad? gamepad, GamepadLiveState state)
    {
        try
        {
            var report = gamepad?.TryGetBatteryReport();
            if (report?.RemainingCapacityInMilliwattHours is int rem &&
                report.FullChargeCapacityInMilliwattHours is int full &&
                full > 0 && rem >= 0 && rem <= full)
            {
                state.BatteryLevel = (int)Math.Round(rem * 100.0 / full);
                state.ChargeState = report.Status == Windows.System.Power.BatteryStatus.Charging ? 1 : 0;
            }
        }
        catch { }
    }

    public async Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600)
    {
        if (!_connected) return;
        if (_winRtGamepad == null)
            BindInputSources();

        if (_winRtGamepad is { } gamepad)
        {
            int sequence = Interlocked.Increment(ref _vibrationSequence);
            gamepad.Vibration = new GamepadVibration
            {
                LeftMotor = leftMotor / 255.0,
                RightMotor = rightMotor / 255.0,
                LeftTrigger = (leftMotor / 255.0) * 0.5,
                RightTrigger = (rightMotor / 255.0) * 0.5
            };
            _vibrating = true;
            Log($"[Bluetooth] GamepadVibration(L={leftMotor}, R={rightMotor})");

            if (durationMs > 0)
            {
                await Task.Delay(durationMs);
                if (sequence == _vibrationSequence && ReferenceEquals(_winRtGamepad, gamepad))
                {
                    gamepad.Vibration = new GamepadVibration();
                    _vibrating = false;
                }
            }
            return;
        }

        Log("[Bluetooth] 当前蓝牙 HID 通道未暴露标准震动接口。");
    }

    public Task SendHeartbeatAsync(bool isTestMode = false) => Task.CompletedTask;
    public Task<string> ReadFirmwareVersionAsync() => Task.FromResult(_state.FirmwareVersion);
    public Task SwitchProfileAsync(int profileIndex) { _state.ActiveProfileIndex = profileIndex; return Task.CompletedTask; }
    public Task<bool> SaveProfileAsync(GamepadProfile profile)
    {
        Log("[Bluetooth] 标准蓝牙手柄不支持私有板载配置写入，当前方案已保存在本地。");
        return Task.FromResult(false);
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
