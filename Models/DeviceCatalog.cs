using System.Collections.Generic;
using System.Linq;

namespace OpenPeripheralHub.Models;

public enum ProtocolFamily
{
    StandardHid0F,
    C3HidFF7A,
    GsPc3Hid,
    GenericXInput,
    VirtualDemo
}

public enum ConnectionMode
{
    Wired,
    Wireless,
    XInput,
    Virtual
}

public sealed record GameSirDeviceDescriptor(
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
    int MaxReportRateHz = 1000
);

public static class DeviceCatalog
{
    public const ushort GameSirVid = 0x3537;

    public static readonly IReadOnlyList<GameSirDeviceDescriptor> KnownDevices = new List<GameSirDeviceDescriptor>
    {
        new("C2", "GameSir Cyclone 2", GameSirVid, 0x101D, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasTriggerMotors: false, MaxReportRateHz: 1000),
        new("C2", "GameSir Cyclone 2 (2.4G)", GameSirVid, 0x102A, 0xFFF0, ConnectionMode.Wireless, ProtocolFamily.StandardHid0F, HasTriggerMotors: false, MaxReportRateHz: 1000),
        new("C2", "GameSir Cyclone 2 (Dongle)", GameSirVid, 0x100B, 0xFFF0, ConnectionMode.Wireless, ProtocolFamily.StandardHid0F, HasTriggerMotors: false, MaxReportRateHz: 1000),

        new("G7ProCE", "GameSir G7 Pro CE", GameSirVid, 0x10B7, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),
        new("G7ProCE", "GameSir G7 Pro CE (Wireless)", GameSirVid, 0x10B9, 0xFFF0, ConnectionMode.Wireless, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),
        new("G7ProCE", "GameSir G7 Pro CE (Aimlabs)", GameSirVid, 0x10C5, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),
        new("G7ProCE", "GameSir G7 Pro CE (Aimlabs 2.4G)", GameSirVid, 0x10C6, 0xFFF0, ConnectionMode.Wireless, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),
        new("G7ProCE", "GameSir G7 Pro CE (Black)", GameSirVid, 0x1034, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),

        new("G7ProS", "GameSir G7 Pro S", GameSirVid, 0x0908, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),
        new("G7ProS", "GameSir G7 Pro S (Wireless)", GameSirVid, 0x0909, 0xFFF0, ConnectionMode.Wireless, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),

        new("K2_8K", "GameSir Kaleid 2 8K", GameSirVid, 0x108E, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 8000),
        new("K2_8K", "GameSir Kaleid 2 8K (Wireless)", GameSirVid, 0x109F, 0xFFF0, ConnectionMode.Wireless, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 8000),

        new("T3Lite", "GameSir Tegenaria Lite (T3 Lite)", GameSirVid, 0x1093, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasRgb: false, HasMotion: false, MaxReportRateHz: 1000),
        new("T3CE", "GameSir T3 CE", GameSirVid, 0x103D, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasMotion: true, MaxReportRateHz: 1000),
        new("T3CE", "GameSir T3 CE (MenaRD)", GameSirVid, 0x10FF, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasMotion: true, MaxReportRateHz: 1000),
        new("X7", "GameSir X7", GameSirVid, 0x10D5, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasTriggerMotors: true, MaxReportRateHz: 1000),
        new("RedMagic", "GameSir RedMagic", GameSirVid, 0x090D, 0xFFF0, ConnectionMode.Wired, ProtocolFamily.StandardHid0F, HasMotion: true, MaxReportRateHz: 1000),

        new("C3", "GameSir Cyclone 3 (C3)", GameSirVid, 0x10E0, 0xFF7A, ConnectionMode.Wired, ProtocolFamily.C3HidFF7A, HasTriggerMotors: true, MaxReportRateHz: 2000),
        new("C3", "GameSir Cyclone 3 (C3 Wireless)", GameSirVid, 0x10E1, 0xFF7A, ConnectionMode.Wireless, ProtocolFamily.C3HidFF7A, HasTriggerMotors: true, MaxReportRateHz: 2000),

        new("T3Pro", "GameSir Tarantula Pro (T3 Pro)", GameSirVid, 0x1050, 0xFFFF, ConnectionMode.Wired, ProtocolFamily.GsPc3Hid, HasMotion: true, MaxReportRateHz: 1000),
        new("T3Pro", "GameSir Tarantula Pro (2.4G)", GameSirVid, 0x103E, 0xFFF0, ConnectionMode.Wireless, ProtocolFamily.GsPc3Hid, HasMotion: true, MaxReportRateHz: 1000),
        new("T4NPro", "GameSir Nova Pro (T4N Pro)", GameSirVid, 0x100E, 0xFFFF, ConnectionMode.Wired, ProtocolFamily.GsPc3Hid, HasMotion: true, MaxReportRateHz: 1000),
        new("T4N2", "GameSir Super Nova (T4N2)", GameSirVid, 0x100F, 0xFFFF, ConnectionMode.Wired, ProtocolFamily.GsPc3Hid, HasMotion: true, MaxReportRateHz: 1000),
        new("T4N2", "GameSir Super Nova (2.4G)", GameSirVid, 0x1098, 0xFFFF, ConnectionMode.Wireless, ProtocolFamily.GsPc3Hid, HasMotion: true, MaxReportRateHz: 1000),
        new("N2S", "GameSir N2S (带屏版)", GameSirVid, 0x1141, 0xFFFF, ConnectionMode.Wired, ProtocolFamily.GsPc3Hid, HasRgb: false, HasScreen: true, HasMotion: true, MaxReportRateHz: 1000),
        new("N2S", "GameSir N2S (2.4G)", GameSirVid, 0x10BD, 0xFFFF, ConnectionMode.Wireless, ProtocolFamily.GsPc3Hid, HasRgb: false, HasScreen: true, HasMotion: true, MaxReportRateHz: 1000),
        new("T3XS", "GameSir T3XS", GameSirVid, 0x105A, 0xFFFF, ConnectionMode.Wired, ProtocolFamily.GsPc3Hid, HasMotion: true, MaxReportRateHz: 1000),
        new("T3XS", "GameSir T3XS (2.4G)", GameSirVid, 0x10BE, 0xFFFF, ConnectionMode.Wireless, ProtocolFamily.GsPc3Hid, HasMotion: true, MaxReportRateHz: 1000),
    };

    public static GameSirDeviceDescriptor? Match(ushort vid, ushort pid, ushort usagePage)
    {
        if (vid != GameSirVid) return null;

        var exact = KnownDevices.FirstOrDefault(d => d.ProductId == pid && d.UsagePage == usagePage);
        if (exact != null) return exact;

        var byPid = KnownDevices.FirstOrDefault(d => d.ProductId == pid);
        if (byPid != null) return byPid;

        return usagePage switch
        {
            0xFF7A => new("C3", $"OpenHID C3-Compatible (PID 0x{pid:X4})", vid, pid, usagePage, ConnectionMode.Wired, ProtocolFamily.C3HidFF7A),
            0xFFFF => new("GS3", $"OpenHID GS-PC3 Device (PID 0x{pid:X4})", vid, pid, usagePage, ConnectionMode.Wired, ProtocolFamily.GsPc3Hid),
            0xFFF0 => new("C2", $"OpenHID Standard Device (PID 0x{pid:X4})", vid, pid, usagePage, ConnectionMode.Wired, ProtocolFamily.StandardHid0F),
            _ => null
        };
    }

    public static GameSirDeviceDescriptor CreateXInputDescriptor(uint userIndex) =>
        new("XInput", $"通用 XInput 手柄 (槽位 #{userIndex + 1})", 0x0000, (ushort)userIndex, 0x0001, ConnectionMode.XInput, ProtocolFamily.GenericXInput,
            HasRgb: false, HasMotion: false, HasBackButtons: false);

    public static GameSirDeviceDescriptor CreateDemoDescriptor(string modelCode = "C2")
    {
        var template = KnownDevices.FirstOrDefault(d => d.ModelCode == modelCode) ?? KnownDevices[0];
        return template with
        {
            DisplayName = $"{template.DisplayName} [离线演示]",
            Mode = ConnectionMode.Virtual,
            Protocol = ProtocolFamily.VirtualDemo
        };
    }
}
