using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Protocols;

public sealed class GsPc3HidProtocol : IGamepadProtocol
{
    public enum GsCmd : byte
    {
        GetDeviceInfo = 1,
        GetMacAddress = 2,
        GetVersion = 3,
        SetCustomCalibration = 4,
        GetCustomCalibration = 5,
        SetDPadParam = 6,
        GetDPadParam = 7,
        SetABXYRotationTest = 8,
        SetKeyMapping = 9,
        GetKeyMapping = 10,
        SetLightColorTest = 11,
        SetLightParam = 12,
        GetLightParam = 13,
        SetLightColor = 14,
        GetLightColor = 15,
        RecordMacro = 16,
        SetMacroStep = 17,
        GetMacroStep = 18,
        SetStickCurve = 19,
        GetStickCurve = 20,
        SetStickMapping = 21,
        GetStickMapping = 22,
        SetTriggerParam = 23,
        GetTriggerParam = 24,
        SetVibrateTest = 25,
        SetVibrateLevel = 26,
        GetVibrateLevel = 27,
        SetGamepadStateReport = 28,
        SetMotionCurve = 29,
        GetMotionCurve = 30,
        SetMotionMapping = 31,
        GetMotionMapping = 32,
        SetConfigPage = 33,
        GetConfigPage = 34,
        SaveConfigPage = 35,
        ResetConfigPage = 36,
        SetDeviceType = 37,
        GetDeviceType = 38,
        SetStickTriggerCalibration = 39,
        GetStickTriggerCalibration = 40,
        SetGyroscopeCalibration = 41,
        GetGyroscopeCalibration = 42,
        SetISPMode = 43,
        SetPairMode = 44,
        SetGamepadParam = 45,
        GetGamepadParam = 46,
        SetReportRate = 47,
        GetReportRate = 48
    }

    private readonly Win32HidTransport _transport;
    private readonly GamepadLiveState _state = new();
    private byte _seq;

    public DeviceDescriptor Descriptor { get; }
    public string DevicePath => _transport.Info.DevicePath;
    public bool IsConnected => _transport.IsOpen;
    public bool SupportsHardwareConfig => true;
    public int FailedWriteCount => _transport.FailedWriteCount;

    public event Action<GamepadLiveState>? StateUpdated;
    public event Action<string>? PacketLogged;

    public GsPc3HidProtocol(DeviceDescriptor descriptor, HidDeviceInfo hidInfo)
    {
        Descriptor = descriptor;
        _transport = new Win32HidTransport(hidInfo);
        _transport.ReportReceived += OnReportReceived;
        _transport.Disconnected += OnDisconnected;
        _transport.TransportError += ex => Log($"[ERR] GS-PC3 HID 异常: {ex.Message}");
    }

    public byte[] BuildPacket(GsCmd cmd, byte[]? payload = null)
    {
        payload ??= Array.Empty<byte>();
        int len = Math.Min(payload.Length, 56);
        byte[] pkt = new byte[65];
        pkt[0] = 0x00;
        pkt[1] = 0xA5;
        pkt[2] = unchecked(++_seq);
        pkt[3] = (byte)cmd;
        pkt[4] = (byte)len;
        if (len > 0)
            Buffer.BlockCopy(payload, 0, pkt, 5, len);

        byte checksum = 0;
        for (int i = 1; i < 5 + len; i++)
            checksum = (byte)((checksum + pkt[i]) & 0xFF);
        pkt[5 + len] = checksum;
        return pkt;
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

        await SendCmdAsync(GsCmd.GetDeviceInfo);
        await SendCmdAsync(GsCmd.GetVersion);
        await SendCmdAsync(GsCmd.GetMacAddress);
        await SendCmdAsync(GsCmd.GetReportRate);
        StateUpdated?.Invoke(_state);
        return IsConnected;
    }

    public async Task DisconnectAsync()
    {
        if (_transport.IsOpen)
            await SendCmdAsync(GsCmd.SetGamepadStateReport, new byte[] { 0 });
        _transport.Close();
        _state.IsConnected = false;
        StateUpdated?.Invoke(_state);
    }

    public Task SendHeartbeatAsync(bool isTestMode = false) =>
        SendCmdAsync(GsCmd.SetGamepadStateReport, new byte[] { (byte)(isTestMode ? 1 : 0) });

    public async Task<string> ReadFirmwareVersionAsync()
    {
        await SendCmdAsync(GsCmd.GetVersion);
        return _state.FirmwareVersion;
    }

    public async Task SwitchProfileAsync(int profileIndex)
    {
        int failures = FailedWriteCount;
        await SendCmdAsync(GsCmd.SetConfigPage, new byte[] { (byte)profileIndex });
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
        await SendCmdAsync(GsCmd.SetABXYRotationTest, new byte[] { (byte)(profile.SwitchLayoutABXY ? 1 : 0) });
        await SendCmdAsync(GsCmd.SetGamepadParam, new byte[]
        {
            (byte)Math.Clamp(profile.SleepTimeMinutes, 0, 120),
            (byte)(profile.SmartStartStop ? 1 : 0),
            (byte)Math.Clamp(profile.Screen.Brightness, 10, 100),
            (byte)(profile.Screen.ScreenTimeoutSeconds & 0xFF),
            (byte)((profile.Screen.ScreenTimeoutSeconds >> 8) & 0xFF)
        });
        await SendCmdAsync(GsCmd.SaveConfigPage);
        return IsConnected && failures == _transport.FailedWriteCount;
    }

    public Task ResetProfileAsync(int profileIndex) =>
        SendCmdAsync(GsCmd.ResetConfigPage, new byte[] { (byte)profileIndex });

    public async Task ApplySticksAsync(GamepadProfile profile)
    {
        await SendCmdAsync(GsCmd.SetStickCurve, EncodeStick(0, profile.LeftStick));
        await SendCmdAsync(GsCmd.SetStickCurve, EncodeStick(1, profile.RightStick));
    }

    private static byte[] EncodeStick(byte stickId, StickSettings s) => new byte[]
    {
        stickId,
        (byte)Math.Clamp(s.InnerDeadzone, 0, 50),
        (byte)Math.Clamp(s.OuterDeadzone, 50, 100),
        (byte)Math.Clamp(s.AntiDeadzone, 0, 30),
        (byte)(s.RawSquareMode ? 1 : 0),
        (byte)(s.InvertX ? 1 : 0),
        (byte)(s.InvertY ? 1 : 0),
        (byte)Math.Clamp(s.CurveP1X, 0, 100),
        (byte)Math.Clamp(s.CurveP1Y, 0, 100),
        (byte)Math.Clamp(s.CurveP2X, 0, 100),
        (byte)Math.Clamp(s.CurveP2Y, 0, 100)
    };

    public async Task ApplyTriggersAsync(GamepadProfile profile)
    {
        await SendCmdAsync(GsCmd.SetTriggerParam, new byte[]
        {
            0, (byte)profile.LeftTrigger.MinDeadzone, (byte)profile.LeftTrigger.MaxDeadzone,
            (byte)(profile.LeftTrigger.HairTrigger ? 1 : 0), (byte)profile.LeftTrigger.TriggerVibrationMode
        });
        await SendCmdAsync(GsCmd.SetTriggerParam, new byte[]
        {
            1, (byte)profile.RightTrigger.MinDeadzone, (byte)profile.RightTrigger.MaxDeadzone,
            (byte)(profile.RightTrigger.HairTrigger ? 1 : 0), (byte)profile.RightTrigger.TriggerVibrationMode
        });
    }

    public Task ApplyMotorsAsync(GamepadProfile profile) =>
        SendCmdAsync(GsCmd.SetVibrateLevel, new byte[]
        {
            (byte)Math.Clamp(profile.Motors.LeftGripLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.RightGripLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.LeftTriggerLevel, 0, 4),
            (byte)Math.Clamp(profile.Motors.RightTriggerLevel, 0, 4)
        });

    public async Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600)
    {
        await SendCmdAsync(GsCmd.SetVibrateTest, new byte[] { leftMotor, rightMotor, 0, 0 });
        if (durationMs > 0)
        {
            await Task.Delay(durationMs);
            await SendCmdAsync(GsCmd.SetVibrateTest, new byte[] { 0, 0, 0, 0 });
        }
    }

    public async Task ApplyLightingAsync(GamepadProfile profile)
    {
        byte en = (byte)(profile.Lighting.Enabled && profile.Lighting.Mode != LightEffectMode.Disabled ? 1 : 0);
        byte mode = en == 0 ? (byte)0 : (byte)profile.Lighting.Mode;
        await SendCmdAsync(GsCmd.SetLightParam, new byte[]
        {
            mode,
            (byte)Math.Clamp(profile.Lighting.Brightness, 0, 100),
            (byte)Math.Clamp(profile.Lighting.Speed, 0, 100),
            en
        });
        await SendCmdAsync(GsCmd.SetLightColor, new byte[]
        {
            0, profile.Lighting.ColorR, profile.Lighting.ColorG, profile.Lighting.ColorB
        });
        if (Descriptor.HasScreen)
        {
            await SendCmdAsync(GsCmd.SetGamepadParam, new byte[]
            {
                (byte)Math.Clamp(profile.SleepTimeMinutes, 0, 120),
                (byte)(profile.SmartStartStop ? 1 : 0),
                (byte)Math.Clamp(profile.Screen.Brightness, 10, 100),
                (byte)(profile.Screen.ScreenTimeoutSeconds & 0xFF),
                (byte)((profile.Screen.ScreenTimeoutSeconds >> 8) & 0xFF)
            });
        }
    }

    public async Task ApplyKeyMappingsAsync(GamepadProfile profile)
    {
        await SendCmdAsync(GsCmd.SetDPadParam, new byte[]
        {
            (byte)(profile.DpadDiagonalLock ? 1 : 0),
            (byte)(profile.SwapDpadToLeftStick ? 1 : 0)
        });

        byte[] batch = new byte[Math.Min(54, profile.KeyMappings.Count * 3)];
        for (int i = 0; i < profile.KeyMappings.Count && (i * 3 + 2) < batch.Length; i++)
        {
            var m = profile.KeyMappings[i];
            byte srcCode = HidKeyCodes.Resolve(m.SourceKey, (byte)i);
            batch[i * 3 + 0] = srcCode;
            batch[i * 3 + 1] = m.TargetType == "Disabled" ? (byte)0xFF : HidKeyCodes.Resolve(m.TargetKey, srcCode);
            batch[i * 3 + 2] = (byte)Math.Clamp(m.TurboHz, 0, 30);
        }
        await SendCmdAsync(GsCmd.SetKeyMapping, batch);
    }

    public Task ApplyMotionAsync(GamepadProfile profile) =>
        SendCmdAsync(GsCmd.SetMotionMapping, new byte[]
        {
            (byte)profile.Motion.Target,
            (byte)Math.Clamp(profile.Motion.Sensitivity, 1, 100),
            (byte)Math.Clamp(profile.Motion.Deadzone, 0, 30),
            (byte)(profile.Motion.InvertHorizontal ? 1 : 0),
            (byte)(profile.Motion.InvertVertical ? 1 : 0)
        });

    public Task ApplyReportRateAsync(int reportRateHz) =>
        SendCmdAsync(GsCmd.SetReportRate, new byte[]
        {
            (byte)(reportRateHz & 0xFF),
            (byte)((reportRateHz >> 8) & 0xFF)
        });

    public Task ApplyMacroAsync(MacroDefinition macro)
    {
        byte[] payload = new byte[Math.Min(54, 2 + macro.Steps.Count * 3)];
        payload[0] = (byte)macro.LoopMode;
        payload[1] = (byte)Math.Min(17, macro.Steps.Count);
        for (int i = 0; i < macro.Steps.Count && (2 + i * 3 + 2) < payload.Length; i++)
        {
            payload[2 + i * 3 + 0] = HidKeyCodes.Resolve(macro.Steps[i].KeyName, (byte)i);
            payload[2 + i * 3 + 1] = (byte)Math.Clamp(macro.Steps[i].PressDurationMs / 10, 1, 255);
            payload[2 + i * 3 + 2] = (byte)Math.Clamp(macro.Steps[i].DelayAfterMs / 10, 0, 255);
        }
        return SendCmdAsync(GsCmd.SetMacroStep, payload);
    }

    public Task SetCalibrationAsync(bool start, string mode = "StickTrigger") =>
        SendCmdAsync(mode == "Gyro" ? GsCmd.SetGyroscopeCalibration : GsCmd.SetStickTriggerCalibration,
            new byte[] { (byte)(start ? 1 : 0) });

    public Task SetMacroRecordingAsync(string triggerKey, bool start) =>
        SendCmdAsync(GsCmd.RecordMacro, new byte[]
        {
            (byte)(triggerKey.Contains("M1") ? 0 : 1),
            (byte)(start ? 1 : 0)
        });

    public async Task EnterDfuModeAsync()
    {
        await SendCmdAsync(GsCmd.SetISPMode);
        await _transport.WriteReportAsync(new byte[] { 0x00, 0xF2, 0x00, 0x04, 0xF6 });
        Log("[TX GS-PC3] UDisk DFU Trigger: 00-F2-00-04-F6");
    }

    private async Task SendCmdAsync(GsCmd cmd, byte[]? payload = null)
    {
        byte[] pkt = BuildPacket(cmd, payload);
        int showLen = Math.Min(5 + pkt[4] + 1, 20);
        Log($"[TX GS-PC3] {cmd} ({pkt[4]}B): {BitConverter.ToString(pkt, 1, showLen)}");
        bool ok = await _transport.WriteReportAsync(pkt);
        if (!ok)
            Log($"[ERR GS-PC3] {cmd} 写入失败: {_transport.LastError ?? "设备未打开"}");
    }

    private void OnReportReceived(byte[] raw)
    {
        if (raw.Length < 6) return;
        int off = raw[0] == 0x00 ? 1 : 0;
        if (raw[off] != 0xA5) return;

        byte cmd = raw[off + 2];
        byte len = raw[off + 3];
        if (off + 4 + len >= raw.Length) return;

        byte sum = 0;
        for (int i = off; i < off + 4 + len; i++)
            sum = (byte)((sum + raw[i]) & 0xFF);
        if (sum != raw[off + 4 + len]) return;

        if (cmd == (byte)GsCmd.GetVersion && len >= 3)
        {
            _state.FirmwareVersion = $"v{raw[off + 4]}.{raw[off + 5]}.{raw[off + 6]}";
            StateUpdated?.Invoke(_state.Clone());
        }
        else if (cmd == (byte)GsCmd.GetMacAddress && len >= 6)
        {
            _state.MacAddress = string.Join(":", raw[(off + 4)..(off + 10)].Select(b => b.ToString("X2")));
            StateUpdated?.Invoke(_state.Clone());
        }
        else if (cmd == (byte)GsCmd.SetGamepadStateReport && len >= 10)
        {
            _state.LeftStickX = Math.Clamp((raw[off + 4] - 128) / 128.0, -1.0, 1.0);
            _state.LeftStickY = Math.Clamp((raw[off + 5] - 128) / 128.0, -1.0, 1.0);
            _state.RightStickX = Math.Clamp((raw[off + 6] - 128) / 128.0, -1.0, 1.0);
            _state.RightStickY = Math.Clamp((raw[off + 7] - 128) / 128.0, -1.0, 1.0);
            _state.LeftTrigger = raw[off + 8] / 255.0;
            _state.RightTrigger = raw[off + 9] / 255.0;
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
