using System;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Protocols;

public interface IGamepadProtocol : IAsyncDisposable
{
    DeviceDescriptor Descriptor { get; }
    string DevicePath { get; }
    bool IsConnected { get; }
    bool SupportsHardwareConfig { get; }

    event Action<GamepadLiveState>? StateUpdated;
    event Action<string>? PacketLogged;

    Task<bool> ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync();

    Task SendHeartbeatAsync(bool isTestMode = false);
    Task<string> ReadFirmwareVersionAsync();
    Task SwitchProfileAsync(int profileIndex);
    Task<bool> SaveProfileAsync(GamepadProfile profile);
    int FailedWriteCount => 0;
    Task ResetProfileAsync(int profileIndex);

    Task ApplySticksAsync(GamepadProfile profile);
    Task ApplyTriggersAsync(GamepadProfile profile);
    Task ApplyMotorsAsync(GamepadProfile profile);
    Task TestVibrationAsync(byte leftMotor, byte rightMotor, int durationMs = 600);
    Task ApplyLightingAsync(GamepadProfile profile);
    Task ApplyKeyMappingsAsync(GamepadProfile profile);
    Task ApplyMotionAsync(GamepadProfile profile);
    Task ApplyReportRateAsync(int reportRateHz);
    Task ApplyMacroAsync(MacroDefinition macro);

    Task SetCalibrationAsync(bool start, string mode = "StickTrigger");
    Task SetMacroRecordingAsync(string triggerKey, bool start);
    Task EnterDfuModeAsync();
}
