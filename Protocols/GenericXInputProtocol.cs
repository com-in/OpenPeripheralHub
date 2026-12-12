using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Services;
using Windows.Gaming.Input;

namespace OpenPeripheralHub.Protocols;

public sealed class GenericXInputProtocol : IGamepadProtocol
{
    private readonly uint _userIndex;
    private readonly GamepadLiveState _state = new();
    private Timer? _pollTimer;
    private volatile bool _connected;
    private long _nextBatteryRead;
    private int _vibrationSequence;
    private bool _vibrating;

    private bool SlotMatches()
    {
        var ids = ReadIdentity(_userIndex);
        return ids.VendorId == 0 || ids.ProductId == 0 || Descriptor.VendorId == 0 ||
            (ids.VendorId == Descriptor.VendorId && ids.ProductId == Descriptor.ProductId);
    }
    private readonly Gamepad? _gamepad;

    public DeviceDescriptor Descriptor { get; }
    public string DevicePath => $"xinput://slot/{_userIndex}";
    public bool IsConnected => _connected;
    public bool SupportsHardwareConfig => false;
    internal BluetoothGamepadInfo? BluetoothInfo { get; }
    internal string? Address { get; }
    internal uint SlotIndex => _userIndex;

    public event Action<GamepadLiveState>? StateUpdated;
    public event Action<string>? PacketLogged;

    public GenericXInputProtocol(uint userIndex, DeviceDescriptor? device = null, BluetoothGamepadInfo? bluetoothInfo = null, Gamepad? gamepad = null, string? address = null)
    {
        _userIndex = userIndex;
        BluetoothInfo = bluetoothInfo;
        Address = address ?? bluetoothInfo?.MacAddress;
        _gamepad = gamepad;
        Descriptor = device == null
            ? DeviceCatalog.CreateXInputDescriptor(userIndex)
            : device with { Protocol = ProtocolFamily.GenericXInput };
        _state.FirmwareVersion = "XInput 1.4 (Windows OS)";
        _state.MacAddress = string.IsNullOrEmpty(bluetoothInfo?.MacAddress)
            ? $"XINPUT-SLOT-{userIndex + 1}"
            : bluetoothInfo.MacAddress;
        _state.BatteryLevel = bluetoothInfo?.BatteryLevel ?? -1;
    }

    internal static List<XInputSlot> EnumerateConnectedSlots()
    {
        var slots = new List<XInputSlot>();
        for (uint i = 0; i < 4; i++)
        {
            if (XInputGetState(i, out _) == 0)
            {
                var ids = ReadIdentity(i);
                slots.Add(new XInputSlot(i, ids.VendorId, ids.ProductId));
            }
        }
        return slots;
    }

    private static (ushort VendorId, ushort ProductId) ReadIdentity(uint index)
    {
        // The extended entry point is optional. Slot polling works through the public API.
        try
        {
            if (XInputGetCapabilitiesEx(1, index, 0, out var caps) == 0)
                return (caps.VendorId, caps.ProductId);
        }
        catch (EntryPointNotFoundException) { }
        return default;
    }

    public Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        if (XInputGetState(_userIndex, out _) != 0 || !SlotMatches())
            return Task.FromResult(false);

        _connected = true;
        _state.IsConnected = true;
        ReadBattery();
        _pollTimer = new Timer(PollState, null, 16, 16);
        Log($"[XInput] 已连接 Windows 原生 XInput 槽位 #{_userIndex + 1}");
        StateUpdated?.Invoke(_state.Clone());
        return Task.FromResult(true);
    }

    public async Task DisconnectAsync()
    {
        Interlocked.Increment(ref _vibrationSequence);
        if (_vibrating && _connected && SlotMatches())
        {
            var stop = new XINPUT_VIBRATION();
            XInputSetState(_userIndex, ref stop);
        }
        _vibrating = false;
        _connected = false;
        if (Interlocked.Exchange(ref _pollTimer, null) is { } timer)
            await timer.DisposeAsync();
        _state.IsConnected = false;
        StateUpdated?.Invoke(_state.Clone());
    }

    private void ReadBattery()
    {
        _nextBatteryRead = Environment.TickCount64 + 5_000;
        _state.BatteryLevel = BluetoothInfo?.BatteryLevel ?? -1;
        _state.ChargeState = 0;
        BluetoothGamepadProtocol.RefreshBattery(_gamepad, _state);
        _state.BatteryBand = XInputGetBatteryInformation(_userIndex, 0, out var bat) == 0 &&
            bat.BatteryType is 2 or 3 && bat.BatteryLevel <= 3
            ? (BatteryBand)bat.BatteryLevel
            : null;
        // XInput reports four battery bands, not percentages. Keep a verified Bluetooth percentage separately.
    }

    private void PollState(object? _)
    {
        if (!_connected) return;
        if (XInputGetState(_userIndex, out var xs) != 0 ||
            (Environment.TickCount64 >= _nextBatteryRead && !SlotMatches()))
        {
            _connected = false;
            StateUpdated?.Invoke(new GamepadLiveState());
            return;
        }

        if (Environment.TickCount64 >= _nextBatteryRead)
            ReadBattery();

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
        if (!_connected || !SlotMatches()) return;
        int sequence = Interlocked.Increment(ref _vibrationSequence);
        var vib = new XINPUT_VIBRATION
        {
            wLeftMotorSpeed = (ushort)(leftMotor * 257),
            wRightMotorSpeed = (ushort)(rightMotor * 257)
        };
        _vibrating = XInputSetState(_userIndex, ref vib) == 0;
        Log($"[XInput] XInputSetState(L={vib.wLeftMotorSpeed}, R={vib.wRightMotorSpeed})");
        if (durationMs > 0)
        {
            await Task.Delay(durationMs);
            if (!_connected || sequence != _vibrationSequence || !SlotMatches()) return;
            _vibrating = false;
            var stop = new XINPUT_VIBRATION();
            XInputSetState(_userIndex, ref stop);
        }
    }

    public Task SendHeartbeatAsync(bool isTestMode = false) => Task.CompletedTask;
    public Task<string> ReadFirmwareVersionAsync() => Task.FromResult(_state.FirmwareVersion);
    public Task SwitchProfileAsync(int profileIndex) { _state.ActiveProfileIndex = profileIndex; return Task.CompletedTask; }
    public Task<bool> SaveProfileAsync(GamepadProfile profile) { Log("[XInput] 通用 XInput 设备不支持板载配置写入，配置已保存在本地。"); return Task.FromResult(false); }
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

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_CAPABILITIES_EX
    {
        public byte Type;
        public byte SubType;
        public ushort Flags;
        public XINPUT_GAMEPAD Gamepad;
        public XINPUT_VIBRATION Vibration;
        public ushort VendorId;
        public ushort ProductId;
        public ushort ProductVersion;
        public ushort Reserved;
        public uint Reserved2;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "#108")]
    private static extern uint XInputGetCapabilitiesEx(uint reserved, uint userIndex, uint flags, out XINPUT_CAPABILITIES_EX capabilities);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint dwUserIndex, out XINPUT_STATE pState);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputSetState(uint dwUserIndex, ref XINPUT_VIBRATION pVibration);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(uint dwUserIndex, byte devType, out XINPUT_BATTERY_INFORMATION pBatteryInformation);
}

internal readonly record struct XInputSlot(uint Index, ushort VendorId, ushort ProductId)
{
    public bool HasIdentity => VendorId != 0 && ProductId != 0;
}
