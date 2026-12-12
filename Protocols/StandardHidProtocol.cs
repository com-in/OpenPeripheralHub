using System;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Protocols;

public sealed class StandardHidProtocol : IGamepadProtocol
{
    private const byte ReportIdCmd = 0x0F;
    private const byte ReportIdGamepadState = 0x12;
    private const int ChunkPayloadSize = 58;
    private const int ShiftProfileNumber = 5;
    private const int LightProfileNumber = 32;

    private readonly Win32HidTransport _transport;
    private readonly GamepadLiveState _state = new();
    private Timer? _heartbeatTimer;

    public DeviceDescriptor Descriptor { get; }
    public string DevicePath => _transport.Info.DevicePath;
    public bool IsConnected => _transport.IsOpen;
    public bool SupportsHardwareConfig => true;
    public int FailedWriteCount => _transport.FailedWriteCount;

    public event Action<GamepadLiveState>? StateUpdated;
    public event Action<string>? PacketLogged;

    public StandardHidProtocol(DeviceDescriptor descriptor, HidDeviceInfo hidInfo)
    {
        Descriptor = descriptor;
        _transport = new Win32HidTransport(hidInfo);
        _transport.ReportReceived += OnReportReceived;
        _transport.Disconnected += OnDisconnected;
        _transport.TransportError += ex => Log($"[ERR] HID 传输异常: {ex.Message}");
    }

    private void OnDisconnected()
    {
        _state.IsConnected = false;
        StateUpdated?.Invoke(new GamepadLiveState());
    }

    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        if (!_transport.Open()) return false;
        _state.IsConnected = true;

        await SendRawAsync(new byte[] { ReportIdCmd, 0x01 }, "EnterProfileConfig");
        await SendHeartbeatAsync(false);
        await ReadFirmwareVersionAsync();
        await SendRawAsync(new byte[] { ReportIdCmd, 0x0B }, "ReadCurrentProfile");

        _heartbeatTimer?.Dispose();
        _heartbeatTimer = new Timer(_ => _ = SendHeartbeatAsync(false), null, 1500, 1500);
        StateUpdated?.Invoke(_state.Clone());
        return IsConnected;
    }

    public async Task DisconnectAsync()
    {
        _heartbeatTimer?.Dispose();
        _heartbeatTimer = null;
        if (_transport.IsOpen)
            await SendRawAsync(new byte[] { ReportIdCmd, 0x02, 0x01 }, "ExitProfileConfig");
        _transport.Close();
        _state.IsConnected = false;
        StateUpdated?.Invoke(_state);
    }

    public Task SendHeartbeatAsync(bool isTestMode = false) =>
        SendRawAsync(new byte[] { ReportIdCmd, 0xF2, (byte)(isTestMode ? 1 : 0) }, $"Heartbeat(test={isTestMode})");

    public async Task<string> ReadFirmwareVersionAsync()
    {
        await SendRawAsync(new byte[] { ReportIdCmd, 0x09 }, "ReadFWVersion");
        return _state.FirmwareVersion;
    }

    public async Task SwitchProfileAsync(int profileIndex)
    {
        byte target = GetHardwareProfileNumber(profileIndex);
        int failures = FailedWriteCount;
        await SendRawAsync(new byte[] { ReportIdCmd, 0x07, target }, $"SwitchProfile({target})");
        if (IsConnected && failures == FailedWriteCount) _state.ActiveProfileIndex = profileIndex;
    }

    public async Task<bool> SaveProfileAsync(GamepadProfile profile)
    {
        if (!IsConnected) return false;
        int failures = _transport.FailedWriteCount;
        await ApplySticksAsync(profile);
        await ApplyTriggersAsync(profile);
        await ApplyMotorsAsync(profile);
        await ApplyLightingAsync(profile);
        await ApplyKeyMappingsAsync(profile);
        await ApplyMotionAsync(profile);
        await ApplyReportRateAsync(profile.ReportRateHz);
        await SendRawAsync(new byte[]
        {
            ReportIdCmd, 0x18,
            (byte)Math.Clamp(profile.SleepTimeMinutes, 0, 120),
            (byte)(profile.SmartStartStop ? 1 : 0),
            (byte)(profile.SwitchLayoutABXY ? 1 : 0),
            (byte)(profile.DpadDiagonalLock ? 1 : 0),
            (byte)(profile.SwapDpadToLeftStick ? 1 : 0)
        }, "WriteGlobalHardwareParams");
        await SendRawAsync(new byte[] { ReportIdCmd, 0x02, 0x01 }, "SaveAndCommitProfile");
        return IsConnected && failures == _transport.FailedWriteCount;
    }

    public Task ResetProfileAsync(int profileIndex)
    {
        byte[] emptyName = new byte[32];
        return WriteProfileChunkedAsync(GetHardwareProfileNumber(profileIndex), 0, emptyName, $"ResetProfile({profileIndex})");
    }

    public async Task ApplySticksAsync(GamepadProfile profile)
    {
        byte slot = GetHardwareProfileNumber(profile.ProfileIndex);
        await WriteProfileChunkedAsync(slot, 0x0180, EncodeStickBlock(profile.LeftStick), "WriteLeftStick");
        await WriteProfileChunkedAsync(slot, 0x01A4, EncodeStickBlock(profile.RightStick), "WriteRightStick");
    }

    public async Task ApplyTriggersAsync(GamepadProfile profile)
    {
        byte[] data = new byte[32];
        data[0] = (byte)Math.Clamp(profile.LeftTrigger.MinDeadzone, 0, 50);
        data[1] = (byte)Math.Clamp(profile.LeftTrigger.MaxDeadzone, 50, 100);
        data[2] = (byte)(profile.LeftTrigger.HairTrigger ? 1 : 0);
        data[3] = (byte)profile.LeftTrigger.TriggerVibrationMode;
        data[16] = (byte)Math.Clamp(profile.RightTrigger.MinDeadzone, 0, 50);
        data[17] = (byte)Math.Clamp(profile.RightTrigger.MaxDeadzone, 50, 100);
        data[18] = (byte)(profile.RightTrigger.HairTrigger ? 1 : 0);
        data[19] = (byte)profile.RightTrigger.TriggerVibrationMode;
        await WriteProfileChunkedAsync(GetHardwareProfileNumber(profile.ProfileIndex), 0x01C8, data, "WriteTriggers");
    }

    public Task ApplyMotorsAsync(GamepadProfile profile)
    {
        byte[] data =
        {
            (byte)Math.Clamp(profile.Motors.LeftGripLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.RightGripLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.LeftTriggerLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.RightTriggerLevel, 0, 4),
            (byte)profile.LeftTrigger.TriggerVibrationMode,
            (byte)profile.RightTrigger.TriggerVibrationMode
        };
        return WriteProfileChunkedAsync(GetHardwareProfileNumber(profile.ProfileIndex), 0x01E8, data, "WriteMotors");
    }

    public async Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600)
    {
        await SendRawAsync(new byte[] { ReportIdCmd, 0x20, 0x66, 0x55, leftMotor, rightMotor },
            $"VibrateTest(L={leftMotor},R={rightMotor})");
        if (durationMs > 0)
        {
            await Task.Delay(durationMs);
            await SendRawAsync(new byte[] { ReportIdCmd, 0x20, 0x66, 0x55, 0, 0 }, "VibrateStop");
        }
    }

    public async Task ApplyLightingAsync(GamepadProfile profile)
    {
        byte en = (byte)(profile.Lighting.Enabled && profile.Lighting.Mode != LightEffectMode.Disabled ? 1 : 0);
        byte mode = en == 0 ? (byte)0 : (byte)profile.Lighting.Mode;
        await SendRawAsync(new byte[] { ReportIdCmd, 0x0D, en, mode }, $"SetLightStatus(en={en},mode={mode})");

        byte[] rgbPayload =
        {
            en, mode,
            (byte)Math.Clamp(profile.Lighting.Brightness, 0, 100),
            (byte)Math.Clamp(profile.Lighting.Speed, 0, 100),
            profile.Lighting.ColorR, profile.Lighting.ColorG, profile.Lighting.ColorB
        };
        await WriteProfileChunkedAsync(LightProfileNumber, 0, rgbPayload, "WriteLightProfile");
    }

    public Task ApplyKeyMappingsAsync(GamepadProfile profile)
    {
        byte[] buf = new byte[Math.Min(169, profile.KeyMappings.Count * 7)];
        for (int i = 0; i < profile.KeyMappings.Count && (i * 7 + 6) < buf.Length; i++)
        {
            var m = profile.KeyMappings[i];
            buf[i * 7 + 0] = HidKeyCodes.Resolve(m.SourceKey, (byte)i);
            buf[i * 7 + 1] = m.TargetType == "Disabled" ? (byte)0xFF : HidKeyCodes.Resolve(m.TargetKey, (byte)i);
            buf[i * 7 + 2] = (byte)Math.Clamp(m.TurboHz, 0, 30);
            buf[i * 7 + 3] = (byte)(m.ToggleOnPress ? 1 : 0);
        }
        return WriteProfileChunkedAsync(GetHardwareProfileNumber(profile.ProfileIndex), 0x0040, buf, "WriteKeyMappings");
    }

    public Task ApplyMotionAsync(GamepadProfile profile)
    {
        byte[] data = new byte[41];
        data[0] = (byte)profile.Motion.Target;
        data[1] = (byte)Math.Clamp(profile.Motion.Sensitivity, 1, 100);
        data[2] = (byte)Math.Clamp(profile.Motion.Deadzone, 0, 30);
        data[3] = (byte)(profile.Motion.InvertHorizontal ? 1 : 0);
        data[4] = (byte)(profile.Motion.InvertVertical ? 1 : 0);
        return WriteProfileChunkedAsync(GetHardwareProfileNumber(profile.ProfileIndex), 0x0200, data, "WriteMotionSensor");
    }

    public Task ApplyReportRateAsync(int reportRateHz)
    {
        byte hi = (byte)((reportRateHz >> 8) & 0xFF);
        byte lo = (byte)(reportRateHz & 0xFF);
        return SendRawAsync(new byte[] { ReportIdCmd, 0x17, hi, lo }, $"SetReportRate({reportRateHz}Hz)");
    }

    public Task ApplyMacroAsync(MacroDefinition macro)
    {
        byte[] payload = new byte[Math.Min(128, 2 + macro.Steps.Count * 4)];
        payload[0] = (byte)macro.LoopMode;
        payload[1] = (byte)Math.Min(32, macro.Steps.Count);
        for (int i = 0; i < macro.Steps.Count && (2 + i * 4 + 3) < payload.Length; i++)
        {
            var s = macro.Steps[i];
            payload[2 + i * 4 + 0] = HidKeyCodes.Resolve(s.KeyName, (byte)i);
            payload[2 + i * 4 + 1] = (byte)Math.Clamp(s.PressDurationMs / 10, 1, 255);
            payload[2 + i * 4 + 2] = (byte)Math.Clamp(s.DelayAfterMs / 10, 0, 255);
        }
        return WriteProfileChunkedAsync(0, 0x0300, payload, $"WriteMacro({macro.TriggerKey})");
    }

    public Task SetCalibrationAsync(bool start, string mode = "StickTrigger") =>
        SendRawAsync(new byte[] { ReportIdCmd, 0xFD, (byte)(start ? 1 : 0) }, $"Calibration({mode},start={start})");

    public Task SetMacroRecordingAsync(string triggerKey, bool start)
    {
        byte keyCode = triggerKey.Contains("M1") ? (byte)36 : (byte)37;
        return SendRawAsync(new byte[] { ReportIdCmd, 0x16, keyCode, (byte)(start ? 1 : 0) }, $"MacroRecord({triggerKey},start={start})");
    }

    public Task EnterDfuModeAsync() =>
        SendRawAsync(new byte[] { ReportIdCmd, 0xFC }, "EnterDFUMode");

    private static byte[] EncodeStickBlock(StickSettings s)
    {
        byte[] buf = new byte[36];
        buf[0] = (byte)Math.Clamp(s.InnerDeadzone, 0, 50);
        buf[1] = (byte)Math.Clamp(s.OuterDeadzone, 50, 100);
        buf[2] = (byte)Math.Clamp(s.AntiDeadzone, 0, 30);
        buf[3] = (byte)(s.RawSquareMode ? 1 : 0);
        buf[4] = (byte)(s.InvertX ? 1 : 0);
        buf[5] = (byte)(s.InvertY ? 1 : 0);
        buf[6] = (byte)Math.Clamp(s.CurveP1X, 0, 100);
        buf[7] = (byte)Math.Clamp(s.CurveP1Y, 0, 100);
        buf[8] = (byte)Math.Clamp(s.CurveP2X, 0, 100);
        buf[9] = (byte)Math.Clamp(s.CurveP2Y, 0, 100);
        return buf;
    }

    private static byte GetHardwareProfileNumber(int index) =>
        (byte)(index == 4 ? ShiftProfileNumber : index);

    private async Task WriteProfileChunkedAsync(byte profileId, int baseOffset, byte[] data, string tag)
    {
        int offset = 0;
        while (offset < data.Length)
        {
            int len = Math.Min(ChunkPayloadSize, data.Length - offset);
            int addr = baseOffset + offset;
            byte[] pkt = new byte[64];
            pkt[0] = ReportIdCmd;
            pkt[1] = 0x03;
            pkt[2] = profileId;
            pkt[3] = (byte)((addr >> 8) & 0xFF);
            pkt[4] = (byte)(addr & 0xFF);
            pkt[5] = (byte)len;
            Buffer.BlockCopy(data, offset, pkt, 6, len);
            await SendRawAsync(pkt, $"{tag}@0x{addr:X4}({len}B)");
            offset += len;
        }
    }

    private async Task SendRawAsync(byte[] packet, string label)
    {
        if (!label.StartsWith("Heartbeat(test=False)", StringComparison.Ordinal))
            Log($"[TX 0x0F] {label}: {BitConverter.ToString(packet, 0, Math.Min(packet.Length, 16))}");
        bool ok = await _transport.WriteReportAsync(packet);
        if (!ok)
            Log($"[ERR 0x0F] {label} 写入失败: {_transport.LastError ?? "设备未打开"}");
    }

    private void OnReportReceived(byte[] data)
    {
        if (data.Length == 0) return;

        if (data[0] == ReportIdGamepadState && data.Length >= 54)
        {
            _state.ChargeState = data[35];
            _state.BatteryLevel = data[36] <= 100 ? data[36] : -1;
            _state.ActiveProfileIndex = data[37];
            _state.IsMacroRecording = (data[53] & 0x03) != 0;
            _state.MacroRecordKey = (data[53] & 0x10) != 0 ? "M1 (L4)" : (data[53] & 0x20) != 0 ? "M2 (R4)" : "";

            if (data.Length >= 20)
            {
                _state.LeftStickX = Math.Clamp((data[5] - 128) / 128.0, -1.0, 1.0);
                _state.LeftStickY = Math.Clamp((data[6] - 128) / 128.0, -1.0, 1.0);
                _state.RightStickX = Math.Clamp((data[7] - 128) / 128.0, -1.0, 1.0);
                _state.RightStickY = Math.Clamp((data[8] - 128) / 128.0, -1.0, 1.0);
                _state.LeftTrigger = data[9] / 255.0;
                _state.RightTrigger = data[10] / 255.0;
            }
            StateUpdated?.Invoke(_state.Clone());
        }
        else if (data[0] == ReportIdCmd && data.Length >= 10 && data[1] == 0x09)
        {
            _state.FirmwareVersion = $"v{data[2]}.{data[3]}.{data[4]}";
            Log($"[RX 0x0F] FirmwareVersion = {_state.FirmwareVersion}");
            StateUpdated?.Invoke(_state.Clone());
        }
    }

    private void Log(string msg) => PacketLogged?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _transport.Dispose();
    }
}
