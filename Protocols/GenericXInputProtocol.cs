using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Protocols;

public sealed class GenericXInputProtocol : IGamepadProtocol
{
    private readonly uint _userIndex;
    private readonly GamepadLiveState _state = new();
    private Timer? _pollTimer;
    private bool _connected;

    public DeviceDescriptor Descriptor { get; }
    public string DevicePath => $"xinput://slot/{_userIndex}";
    public bool IsConnected => _connected;
    public bool SupportsHardwareConfig => false;

    public event Action<GamepadLiveState>? StateUpdated;
    public event Action<string>? PacketLogged;

    public GenericXInputProtocol(uint userIndex)
    {
        _userIndex = userIndex;
        Descriptor = DeviceCatalog.CreateXInputDescriptor(userIndex);
        _state.FirmwareVersion = "XInput 1.4 (Windows OS)";
        _state.MacAddress = $"XINPUT-SLOT-{userIndex + 1}";
    }

    public static List<uint> EnumerateConnectedSlots()
    {
        var slots = new List<uint>();
        for (uint i = 0; i < 4; i++)
        {
            if (XInputGetState(i, out _) == 0)
                slots.Add(i);
        }
        return slots;
    }

    public Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        if (XInputGetState(_userIndex, out _) != 0)
            return Task.FromResult(false);

        _connected = true;
        _state.IsConnected = true;
        ReadBattery();
        _pollTimer = new Timer(PollState, null, 16, 16);
        Log($"[XInput] 已连接 Windows 原生 XInput 槽位 #{_userIndex + 1}");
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

    private void ReadBattery()
    {
        if (XInputGetBatteryInformation(_userIndex, 0, out var bat) == 0)
        {
            _state.BatteryLevel = bat.BatteryLevel switch
            {
                0 => 10,
                1 => 35,
                2 => 70,
                3 => 100,
                _ => 100
            };
            _state.ChargeState = bat.BatteryType == 1 ? 1 : 0;
        }
    }

    private void PollState(object? _)
    {
        if (!_connected) return;
        if (XInputGetState(_userIndex, out var xs) != 0) return;

        var gp = xs.Gamepad;
        _state.LeftStickX = Math.Clamp(gp.sThumbLX / 32767.0, -1.0, 1.0);
        _state.LeftStickY = Math.Clamp(gp.sThumbLY / 32767.0, -1.0, 1.0);
        _state.RightStickX = Math.Clamp(gp.sThumbRX / 32767.0, -1.0, 1.0);
        _state.RightStickY = Math.Clamp(gp.sThumbRY / 32767.0, -1.0, 1.0);
        _state.LeftTrigger = gp.bLeftTrigger / 255.0;
        _state.RightTrigger = gp.bRightTrigger / 255.0;

        _state.PressedButtons.Clear();
        ushort b = gp.wButtons;
        if ((b & 0x0001) != 0) _state.PressedButtons.Add("D-Pad Up");
        if ((b & 0x0002) != 0) _state.PressedButtons.Add("D-Pad Down");
        if ((b & 0x0004) != 0) _state.PressedButtons.Add("D-Pad Left");
        if ((b & 0x0008) != 0) _state.PressedButtons.Add("D-Pad Right");
        if ((b & 0x0010) != 0) _state.PressedButtons.Add("Start");
        if ((b & 0x0020) != 0) _state.PressedButtons.Add("Back");
        if ((b & 0x0040) != 0) _state.PressedButtons.Add("LS");
        if ((b & 0x0080) != 0) _state.PressedButtons.Add("RS");
        if ((b & 0x0100) != 0) _state.PressedButtons.Add("LB");
        if ((b & 0x0200) != 0) _state.PressedButtons.Add("RB");
        if ((b & 0x1000) != 0) _state.PressedButtons.Add("A");
        if ((b & 0x2000) != 0) _state.PressedButtons.Add("B");
        if ((b & 0x4000) != 0) _state.PressedButtons.Add("X");
        if ((b & 0x8000) != 0) _state.PressedButtons.Add("Y");

        StateUpdated?.Invoke(_state.Clone());
    }

    public async Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600)
    {
        var vib = new XINPUT_VIBRATION
        {
            wLeftMotorSpeed = (ushort)(leftMotor * 257),
            wRightMotorSpeed = (ushort)(rightMotor * 257)
        };
        XInputSetState(_userIndex, ref vib);
        Log($"[XInput] XInputSetState(L={vib.wLeftMotorSpeed}, R={vib.wRightMotorSpeed})");
        if (durationMs > 0)
        {
            await Task.Delay(durationMs);
            var stop = new XINPUT_VIBRATION();
            XInputSetState(_userIndex, ref stop);
        }
    }

    public Task SendHeartbeatAsync(bool isTestMode = false) => Task.CompletedTask;
    public Task<string> ReadFirmwareVersionAsync() => Task.FromResult(_state.FirmwareVersion);
    public Task SwitchProfileAsync(int profileIndex) { _state.ActiveProfileIndex = profileIndex; return Task.CompletedTask; }
    public Task SaveProfileAsync(GamepadProfile profile) { Log("[XInput] 通用 XInput 设备不支持板载配置写入，配置已保存在本地。"); return Task.CompletedTask; }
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
    public Task EnterDfuModeAsync() { Log("[XInput] 请通过厂商 HID 配置接口进入 DFU 模式。"); return Task.CompletedTask; }

    private void Log(string msg) => PacketLogged?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_VIBRATION
    {
        public ushort wLeftMotorSpeed;
        public ushort wRightMotorSpeed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_BATTERY_INFORMATION
    {
        public byte BatteryType;
        public byte BatteryLevel;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint dwUserIndex, out XINPUT_STATE pState);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputSetState(uint dwUserIndex, ref XINPUT_VIBRATION pVibration);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(uint dwUserIndex, byte devType, out XINPUT_BATTERY_INFORMATION pBatteryInformation);
}
