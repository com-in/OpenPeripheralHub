using OpenPeripheralHub.Protocols;

namespace OpenPeripheralHub.Models;

public enum PeripheralCategory
{
    Gamepad,
    Keyboard,
    Mouse,
    Other,
    Audio
}

public sealed class PeripheralItem
{
    public string Id { get; init; } = "";
    public string Name { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public PeripheralCategory Category { get; init; } = PeripheralCategory.Gamepad;
    public ConnectionMode ConnectionMode { get; init; } = ConnectionMode.Wired;
    public bool IsConnected { get; set; }
    public bool IsActive { get; set; }
    public bool IsBluetooth => ConnectionMode == ConnectionMode.Bluetooth;
    public bool IsPairedBluetoothOnly { get; set; }
    public int? BatteryPercent { get; set; }
    public BatteryBand? BatteryBand { get; set; }
    public string AddressOrIds { get; init; } = "";
    public string ProtocolBadge { get; init; } = "";
    public System.Guid ContainerId { get; init; }
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public string? BluetoothDeviceId { get; init; }
    public string? AudioEndpointId { get; init; }
    public bool IsAudioCapture { get; init; }
    public IGamepadProtocol? GamepadProtocol { get; init; }

    public string CategoryIconGlyph => Category switch
    {
        PeripheralCategory.Gamepad => "\uE7FC",
        PeripheralCategory.Keyboard => "\uE765",
        PeripheralCategory.Mouse => "\uE962",
        PeripheralCategory.Audio => "\uE7F6",
        _ => "\uE88E"
    };

    public string ConnectionBadge => ConnectionMode switch
    {
        ConnectionMode.Bluetooth => "蓝牙",
        ConnectionMode.Wireless => "无线",
        ConnectionMode.Wired => "USB 有线",
        ConnectionMode.XInput => "XInput",
        ConnectionMode.SystemAudio => "Windows 音频",
        _ => "未知"
    };

    public string StatusText => IsActive && IsConnected
        ? "当前配置中"
        : IsConnected
            ? "已连接"
            : IsPairedBluetoothOnly
                ? "已配对 · 未连接"
                : GamepadProtocol != null ? "待连接" : "离线";

    public string BatteryText => FormatBattery(BatteryPercent, BatteryBand);

    public static string FormatBattery(int? percent, BatteryBand? band) =>
        percent is >= 0 and <= 100 ? $"{percent}%" : band switch
        {
            Models.BatteryBand.Empty => "电量耗尽",
            Models.BatteryBand.Low => "电量低",
            Models.BatteryBand.Medium => "电量中等",
            Models.BatteryBand.Full => "电量充足",
            _ => "—"
        };
}
