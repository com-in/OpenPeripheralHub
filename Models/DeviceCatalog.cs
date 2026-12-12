using OpenPeripheralHub.Protocols;

namespace OpenPeripheralHub.Models;

public enum ProtocolFamily
{
    StandardHid0F,
    C3HidFF7A,
    GsPc3Hid,
    GenericXInput,
    BluetoothGamepad
}

public enum ConnectionMode
{
    Wired,
    Wireless,
    Bluetooth,
    XInput,
    SystemAudio
}

public sealed record DeviceDescriptor(
    string ModelCode,
    string DisplayName,
    ushort VendorId,
    ushort ProductId,
    ushort UsagePage,
    ConnectionMode Mode,
    ProtocolFamily Protocol,
    bool HasRgb = true,
    bool HasScreen = false,
    bool HasMotion = true,
    bool HasTriggerMotors = false,
    bool HasBackButtons = true,
    int MaxReportRateHz = 1000,
    System.Guid ContainerId = default
);

public static class DeviceCatalog
{
    public static DeviceDescriptor? MatchHid(HidDeviceInfo hid)
    {
        // A vendor configuration interface must support output reports to be controllable
        if (hid.OutputReportByteLength == 0) return null;

        ProtocolFamily? family = hid.UsagePage switch
        {
            0xFFF0 => ProtocolFamily.StandardHid0F,
            0xFF7A => ProtocolFamily.C3HidFF7A,
            0xFFFF => ProtocolFamily.GsPc3Hid,
            _ => null
        };

        if (family == null) return null;

        string displayName = !string.IsNullOrWhiteSpace(hid.ProductName)
            ? hid.ProductName
            : !string.IsNullOrWhiteSpace(hid.ManufacturerName)
                ? $"{hid.ManufacturerName} HID 外设 (0x{hid.ProductId:X4})"
                : $"HID 手柄 (0x{hid.VendorId:X4}:0x{hid.ProductId:X4})";

        var mode = hid.IsBluetooth ? ConnectionMode.Bluetooth : ConnectionMode.Wired;
        string code = $"HID-{hid.ProductId:X4}";

        return new DeviceDescriptor(
            code,
            displayName,
            hid.VendorId,
            hid.ProductId,
            hid.UsagePage,
            mode,
            family.Value,
            HasRgb: true,
            HasScreen: family == ProtocolFamily.GsPc3Hid,
            HasMotion: true,
            HasTriggerMotors: family == ProtocolFamily.C3HidFF7A,
            HasBackButtons: true,
            MaxReportRateHz: family == ProtocolFamily.C3HidFF7A ? 2000 : 1000);
    }

    public static DeviceDescriptor CreateXInputDescriptor(uint userIndex) =>
        new("XInput", $"通用 XInput 手柄 (槽位 #{userIndex + 1})", 0x0000, (ushort)userIndex, 0x0001, ConnectionMode.XInput, ProtocolFamily.GenericXInput,
            HasRgb: false, HasMotion: false, HasBackButtons: false);

    public static DeviceDescriptor CreateBluetoothDescriptor(
        string displayName,
        ushort vid = 0x0000,
        ushort pid = 0x0000,
        bool hasTriggerMotors = false,
        bool isBle = false,
        bool isBluetooth = true) =>
        new(
            isBluetooth ? (isBle ? "BT-LE" : "BT-HID") : "USB-HID",
            string.IsNullOrWhiteSpace(displayName) ? (isBluetooth ? "蓝牙手柄" : "HID 手柄") : displayName,
            vid,
            pid,
            0x0001,
            isBluetooth ? ConnectionMode.Bluetooth : ConnectionMode.Wired,
            ProtocolFamily.BluetoothGamepad,
            HasRgb: false,
            HasScreen: false,
            HasMotion: false,
            HasTriggerMotors: hasTriggerMotors,
            HasBackButtons: false,
            MaxReportRateHz: isBluetooth ? (isBle ? 125 : 250) : 500);
}
