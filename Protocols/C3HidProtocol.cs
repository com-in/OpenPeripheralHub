using System;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Protocols;

public sealed class C3HidProtocol : IGamepadProtocol
{
    public const int FrameLength = 64;

    public enum C3Command : byte
    {
        BaseInfo = 32,
        Heartbeat = 33,
        EnterUpgrade = 34,
        RawReport = 35,
        ChargeSleep = 36,
        Calibration = 37,
        ReportRate = 38,
        Light = 39,
        Vibration = 40,
        DpadDiagonalLock = 41,
        FineCalibration = 42,
        KeyMapping = 43,
        Motion = 44,
        Stick = 45,
        StickCenter = 46,
        Macro = 47,
        Trigger = 48,
        DpadStickSwap = 49,
        ProfileSwitch = 50,
        ProfileName = 51,
        ComboKeyTurbo = 52,
        KeyMappingBatch = 53,
        DongleVersion = 54,
        PrivateInputReport = 244,
        KeyMappingBatchReport = 245,
        RgbColorReport = 246
    }

    public enum C3Action : byte
    {
        Query = 0,
        Write = 1,
        Reset = 2,
        Test = 3,
        StartRecording = 3,
        StopRecording = 4,
        RecordingCompleted = 5
    }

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

    public C3HidProtocol(DeviceDescriptor descriptor, HidDeviceInfo hidInfo)
    {
        Descriptor = descriptor;
        _transport = new Win32HidTransport(hidInfo);
        _transport.ReportReceived += OnReportReceived;
        _transport.Disconnected += OnDisconnected;
        _transport.TransportError += ex => Log($"[ERR] C3 HID 异常: {ex.Message}");
    }

    public static byte[] EncodeFrame(C3Command cmd, C3Action action, byte[]? payload = null)
    {
        payload ??= Array.Empty<byte>();
        int frameLen = payload.Length + 4;
        if (frameLen > FrameLength)
            throw new ArgumentOutOfRangeException(nameof(payload), "C3 frame exceeds 64 bytes.");

        byte[] frame = new byte[FrameLength + 1];
        frame[0] = 0x00;
        frame[1] = (byte)cmd;
        frame[2] = (byte)action;
        frame[3] = (byte)frameLen;
        if (payload.Length > 0)
            Buffer.BlockCopy(payload, 0, frame, 4, payload.Length);

        byte checksum = 0;
        for (int i = 1; i < frameLen; i++)
            checksum = (byte)((checksum + frame[i]) & 0xFF);
        frame[frameLen] = checksum;
        return frame;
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

        await SendFrameAsync(C3Command.BaseInfo, C3Action.Query);
        await SendFrameAsync(C3Command.ReportRate, C3Action.Query);
        await SendFrameAsync(C3Command.RawReport, C3Action.Write, new byte[] { 1 });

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
            await SendFrameAsync(C3Command.RawReport, C3Action.Write, new byte[] { 0 });
        _transport.Close();
        _state.IsConnected = false;
        StateUpdated?.Invoke(_state);
    }

    public Task SendHeartbeatAsync(bool isTestMode = false) =>
        SendFrameAsync(C3Command.Heartbeat, C3Action.Write, new byte[] { (byte)(isTestMode ? 1 : 0) });

    public async Task<string> ReadFirmwareVersionAsync()
    {
        await SendFrameAsync(C3Command.BaseInfo, C3Action.Query);
        return _state.FirmwareVersion;
    }

    public async Task SwitchProfileAsync(int profileIndex)
    {
        int failures = FailedWriteCount;
        await SendFrameAsync(C3Command.ProfileSwitch, C3Action.Write, new byte[] { (byte)profileIndex });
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
        await SendFrameAsync(C3Command.ChargeSleep, C3Action.Write, new byte[]
        {
            (byte)Math.Clamp(profile.SleepTimeMinutes, 0, 255),
            (byte)(profile.SmartStartStop ? 1 : 0)
        });
        await SendFrameAsync(C3Command.DpadDiagonalLock, C3Action.Write, new byte[] { (byte)(profile.DpadDiagonalLock ? 1 : 0) });
        await SendFrameAsync(C3Command.DpadStickSwap, C3Action.Write, new byte[] { (byte)(profile.SwapDpadToLeftStick ? 1 : 0) });
        return IsConnected && failures == _transport.FailedWriteCount;
    }

    public Task ResetProfileAsync(int profileIndex) =>
        SendFrameAsync(C3Command.ProfileSwitch, C3Action.Reset, new byte[] { (byte)profileIndex });

    public async Task ApplySticksAsync(GamepadProfile profile)
    {
        await SendFrameAsync(C3Command.Stick, C3Action.Write, new byte[]
        {
            0, (byte)profile.LeftStick.InnerDeadzone, (byte)profile.LeftStick.OuterDeadzone,
            (byte)profile.LeftStick.AntiDeadzone, (byte)(profile.LeftStick.RawSquareMode ? 1 : 0),
            (byte)profile.LeftStick.CurveP1X, (byte)profile.LeftStick.CurveP1Y,
            (byte)profile.LeftStick.CurveP2X, (byte)profile.LeftStick.CurveP2Y
        });
        await SendFrameAsync(C3Command.Stick, C3Action.Write, new byte[]
        {
            1, (byte)profile.RightStick.InnerDeadzone, (byte)profile.RightStick.OuterDeadzone,
            (byte)profile.RightStick.AntiDeadzone, (byte)(profile.RightStick.RawSquareMode ? 1 : 0),
            (byte)profile.RightStick.CurveP1X, (byte)profile.RightStick.CurveP1Y,
            (byte)profile.RightStick.CurveP2X, (byte)profile.RightStick.CurveP2Y
        });
    }

    public Task ApplyTriggersAsync(GamepadProfile profile) =>
        SendFrameAsync(C3Command.Trigger, C3Action.Write, new byte[]
        {
            (byte)profile.LeftTrigger.MinDeadzone, (byte)profile.LeftTrigger.MaxDeadzone, (byte)(profile.LeftTrigger.HairTrigger ? 1 : 0),
            (byte)profile.RightTrigger.MinDeadzone, (byte)profile.RightTrigger.MaxDeadzone, (byte)(profile.RightTrigger.HairTrigger ? 1 : 0)
        });

    public Task ApplyMotorsAsync(GamepadProfile profile) =>
        SendFrameAsync(C3Command.Vibration, C3Action.Write, new byte[]
        {
            (byte)Math.Clamp(profile.Motors.LeftGripLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.RightGripLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.LeftTriggerLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.RightTriggerLevel, 0, 4),
            (byte)profile.LeftTrigger.TriggerVibrationMode,
            (byte)profile.RightTrigger.TriggerVibrationMode
        });

    public async Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600)
    {
        await SendFrameAsync(C3Command.Vibration, C3Action.Test, new byte[] { leftMotor, rightMotor, 0, 0 });
        if (durationMs > 0)
        {
            await Task.Delay(durationMs);
            await SendFrameAsync(C3Command.Vibration, C3Action.Test, new byte[] { 0, 0, 0, 0 });
        }
    }

    public Task ApplyLightingAsync(GamepadProfile profile)
    {
        byte mode = profile.Lighting.Enabled ? (byte)profile.Lighting.Mode : (byte)0;
        return SendFrameAsync(C3Command.Light, C3Action.Write, new byte[]
        {
            mode,
            (byte)Math.Clamp(profile.Lighting.Brightness, 0, 100),
            (byte)Math.Clamp(profile.Lighting.Speed, 0, 100),
            profile.Lighting.ColorR, profile.Lighting.ColorG, profile.Lighting.ColorB
        });
    }

    public async Task ApplyKeyMappingsAsync(GamepadProfile profile)
    {
        await SendFrameAsync(C3Command.DpadDiagonalLock, C3Action.Write, new byte[] { (byte)(profile.DpadDiagonalLock ? 1 : 0) });
        await SendFrameAsync(C3Command.DpadStickSwap, C3Action.Write, new byte[] { (byte)(profile.SwapDpadToLeftStick ? 1 : 0) });

        for (int i = 0; i < profile.KeyMappings.Count && i < 24; i++)
        {
            var m = profile.KeyMappings[i];
            byte srcCode = HidKeyCodes.Resolve(m.SourceKey, (byte)i);
            byte dstCode = m.TargetType == "Disabled" ? (byte)0xFF : HidKeyCodes.Resolve(m.TargetKey, srcCode);
            await SendFrameAsync(C3Command.KeyMapping, C3Action.Write, new byte[]
            {
                srcCode, dstCode, (byte)Math.Clamp(m.TurboHz, 0, 30), (byte)(m.ToggleOnPress ? 1 : 0)
            });
        }
    }

    public Task ApplyMotionAsync(GamepadProfile profile) =>
        SendFrameAsync(C3Command.Motion, C3Action.Write, new byte[]
        {
            (byte)profile.Motion.Target,
            (byte)Math.Clamp(profile.Motion.Sensitivity, 1, 100),
            (byte)Math.Clamp(profile.Motion.Deadzone, 0, 30),
            (byte)(profile.Motion.InvertHorizontal ? 1 : 0),
            (byte)(profile.Motion.InvertVertical ? 1 : 0)
        });

    public Task ApplyReportRateAsync(int reportRateHz) =>
        SendFrameAsync(C3Command.ReportRate, C3Action.Write, new byte[]
        {
            (byte)(reportRateHz & 0xFF),
            (byte)((reportRateHz >> 8) & 0xFF)
        });

    public Task ApplyMacroAsync(MacroDefinition macro)
    {
        byte[] payload = new byte[Math.Min(56, 2 + macro.Steps.Count * 3)];
        payload[0] = (byte)macro.LoopMode;
        payload[1] = (byte)Math.Min(18, macro.Steps.Count);
        for (int i = 0; i < macro.Steps.Count && (2 + i * 3 + 2) < payload.Length; i++)
        {
            payload[2 + i * 3 + 0] = HidKeyCodes.Resolve(macro.Steps[i].KeyName, (byte)i);
            payload[2 + i * 3 + 1] = (byte)Math.Clamp(macro.Steps[i].PressDurationMs / 10, 1, 255);
            payload[2 + i * 3 + 2] = (byte)Math.Clamp(macro.Steps[i].DelayAfterMs / 10, 0, 255);
        }
        return SendFrameAsync(C3Command.Macro, C3Action.Write, payload);
    }

    public Task SetCalibrationAsync(bool start, string mode = "StickTrigger") =>
        SendFrameAsync(mode == "Fine" ? C3Command.FineCalibration : C3Command.Calibration,
            C3Action.Write, new byte[] { (byte)(start ? 1 : 0) });

    public Task SetMacroRecordingAsync(string triggerKey, bool start) =>
        SendFrameAsync(C3Command.Macro, start ? C3Action.StartRecording : C3Action.StopRecording,
            new byte[] { (byte)(triggerKey.Contains("M1") ? 36 : 37) });

    public Task EnterDfuModeAsync() =>
        SendFrameAsync(C3Command.EnterUpgrade, C3Action.Write);

    private async Task SendFrameAsync(C3Command cmd, C3Action action, byte[]? payload = null)
    {
        byte[] frame = EncodeFrame(cmd, action, payload);
        bool quietHeartbeat = cmd == C3Command.Heartbeat && (payload == null || payload.Length == 0 || payload[0] == 0);
        if (!quietHeartbeat)
            Log($"[TX C3] {cmd}.{action} ({frame[3]}B): {BitConverter.ToString(frame, 1, Math.Min((int)frame[3], 16))}");
        bool ok = await _transport.WriteReportAsync(frame);
        if (!ok)
            Log($"[ERR C3] {cmd}.{action} 写入失败: {_transport.LastError ?? "设备未打开"}");
    }

    private void OnReportReceived(byte[] raw)
    {
        if (raw.Length < 4) return;
        int offset = raw[0] == 0x00 ? 1 : 0;
        byte cmd = raw[offset];
        byte len = raw[offset + 2];
        if (len < 4 || offset + len > raw.Length) return;

        byte sum = 0;
        for (int i = 0; i < len - 1; i++) sum = (byte)((sum + raw[offset + i]) & 0xFF);
        if (sum != raw[offset + len - 1]) return;

        if (cmd == (byte)C3Command.PrivateInputReport && len >= 38)
        {
            _state.LeftStickX = Math.Clamp((raw[offset + 5] - 128) / 128.0, -1.0, 1.0);
            _state.LeftStickY = Math.Clamp((raw[offset + 6] - 128) / 128.0, -1.0, 1.0);
            _state.RightStickX = Math.Clamp((raw[offset + 7] - 128) / 128.0, -1.0, 1.0);
            _state.RightStickY = Math.Clamp((raw[offset + 8] - 128) / 128.0, -1.0, 1.0);
            _state.LeftTrigger = raw[offset + 9] / 255.0;
            _state.RightTrigger = raw[offset + 10] / 255.0;
            StateUpdated?.Invoke(_state.Clone());
        }
        else if (cmd == (byte)C3Command.BaseInfo && len >= 8)
        {
            _state.FirmwareVersion = $"v{raw[offset + 3]}.{raw[offset + 4]}.{raw[offset + 5]}";
            Log($"[RX C3] BaseInfo FW={_state.FirmwareVersion}");
            StateUpdated?.Invoke(_state.Clone());
        }
        else
        {
            Log($"[RX C3] Cmd=0x{cmd:X2} Len={len}: {BitConverter.ToString(raw, offset, Math.Min((int)len, 16))}");
        }
    }

    private void Log(string msg) => PacketLogged?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _transport.Dispose();
    }
}
