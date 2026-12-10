using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace OpenPeripheralHub.Services;

public sealed record BluetoothGamepadInfo(
    string DeviceId,
    string Name,
    string MacAddress,
    bool IsBle,
    bool IsConnected,
    bool IsPaired,
    int? BatteryLevel,
    ushort VendorId,
    ushort ProductId,
    bool LooksLikeGamepad
);

public sealed class BluetoothDiscoveryService
{
    private const string PropIsConnected = "System.Devices.Aep.IsConnected";
    private const string PropDeviceAddress = "System.Devices.Aep.DeviceAddress";
    private const string PropBleAppearance = "System.Devices.Aep.Bluetooth.Le.Appearance";
    private const string PropClassOfDevice = "System.Devices.Aep.Bluetooth.ClassOfDevice";
    private const string PropBatteryLevel = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    private static readonly string[] RequestedProps =
    {
        PropIsConnected,
        PropDeviceAddress,
        PropBleAppearance,
        PropClassOfDevice,
        PropBatteryLevel
    };

    private static readonly string[] GamepadKeywords =
    {
        "gamepad", "controller", "joystick", "手柄"
    };

    public async Task<List<BluetoothGamepadInfo>> GetPairedBluetoothGamepadsAsync(bool includeAllPaired = false)
    {
        var list = new List<BluetoothGamepadInfo>();

        await CollectPairedAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), isBle: false, includeAllPaired, list);
        await CollectPairedAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), isBle: true, includeAllPaired, list);

        // Deduplicate by MAC address (prefer connected entry)
        var deduped = list
            .GroupBy(d => string.IsNullOrEmpty(d.MacAddress) ? d.DeviceId : d.MacAddress.ToUpperInvariant())
            .Select(g => g.OrderByDescending(x => x.IsConnected).ThenByDescending(x => x.BatteryLevel.HasValue).First())
            .OrderByDescending(d => d.IsConnected)
            .ThenBy(d => d.Name)
            .ToList();

        return deduped;
    }

    private async Task CollectPairedAsync(string selector, bool isBle, bool includeAllPaired, List<BluetoothGamepadInfo> target)
    {
        try
        {
            var infos = await DeviceInformation.FindAllAsync(selector, RequestedProps);
            foreach (var info in infos)
            {
                var item = await BuildDeviceInfoAsync(info, isBle, tryGattBattery: true);
                if (includeAllPaired || item.LooksLikeGamepad)
                {
                    target.Add(item);
                }
            }
        }
        catch
        {
            // Bluetooth radio may be unavailable or disabled
        }
    }

    public IDisposable StartNearbyScan(Action<BluetoothGamepadInfo> onFound, Action<string>? onStatus = null)
    {
        var session = new ScanSession();
        try
        {
            var classicWatcher = DeviceInformation.CreateWatcher(
                BluetoothDevice.GetDeviceSelectorFromPairingState(false),
                RequestedProps,
                DeviceInformationKind.AssociationEndpoint);

            var bleWatcher = DeviceInformation.CreateWatcher(
                BluetoothLEDevice.GetDeviceSelectorFromPairingState(false),
                RequestedProps,
                DeviceInformationKind.AssociationEndpoint);

            AttachWatcher(classicWatcher, isBle: false, onFound);
            AttachWatcher(bleWatcher, isBle: true, onFound);

            session.Watchers.Add(classicWatcher);
            session.Watchers.Add(bleWatcher);

            classicWatcher.Start();
            bleWatcher.Start();
            onStatus?.Invoke("正在扫描附近的经典蓝牙与低功耗蓝牙 (BLE) 设备...");
        }
        catch (Exception ex)
        {
            onStatus?.Invoke($"无法启动蓝牙扫描：{ex.Message}");
        }
        return session;
    }

    private void AttachWatcher(DeviceWatcher watcher, bool isBle, Action<BluetoothGamepadInfo> onFound)
    {
        watcher.Added += async (_, info) =>
        {
            if (string.IsNullOrWhiteSpace(info.Name)) return;
            try
            {
                var item = await BuildDeviceInfoAsync(info, isBle, tryGattBattery: false);
                onFound(item);
            }
            catch { }
        };
    }

    public async Task<(bool Success, string Message)> PairDeviceAsync(string deviceId)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(deviceId);
            if (info == null)
                return (false, "找不到指定的蓝牙设备。");

            if (info.Pairing.IsPaired)
                return (true, $"{info.Name} 已处于配对状态。");

            if (!info.Pairing.CanPair)
                return (false, $"{info.Name} 当前不支持直接配对，请确认手柄已进入蓝牙配对模式。");

            var custom = info.Pairing.Custom;
            custom.PairingRequested += (_, args) =>
            {
                switch (args.PairingKind)
                {
                    case DevicePairingKinds.ConfirmOnly:
                        args.Accept();
                        break;
                    case DevicePairingKinds.ProvidePin:
                        args.Accept("0000");
                        break;
                    case DevicePairingKinds.ConfirmPinMatch:
                        args.Accept();
                        break;
                }
            };

            var result = await custom.PairAsync(
                DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ProvidePin | DevicePairingKinds.ConfirmPinMatch,
                DevicePairingProtectionLevel.Default);

            if (result.Status == DevicePairingResultStatus.Paired ||
                result.Status == DevicePairingResultStatus.AlreadyPaired)
            {
                return (true, $"已成功配对 {info.Name}！");
            }

            // Fallback to standard OS pairing prompt
            var fallback = await info.Pairing.PairAsync();
            if (fallback.Status == DevicePairingResultStatus.Paired ||
                fallback.Status == DevicePairingResultStatus.AlreadyPaired)
            {
                return (true, $"已成功配对 {info.Name}！");
            }

            return (false, $"配对未完成 ({fallback.Status})，可点击“打开 Windows 蓝牙设置”完成配对。");
        }
        catch (Exception ex)
        {
            return (false, $"配对异常：{ex.Message}");
        }
    }

    public async Task<bool> TryWakeOrConnectAsync(string deviceId, bool isBle)
    {
        try
        {
            if (isBle)
            {
                using var ble = await BluetoothLEDevice.FromIdAsync(deviceId);
                if (ble == null) return false;
                if (ble.ConnectionStatus == BluetoothConnectionStatus.Connected) return true;
                try { _ = await ble.GetGattServicesAsync(BluetoothCacheMode.Uncached); } catch { }
                return ble.ConnectionStatus == BluetoothConnectionStatus.Connected;
            }
            else
            {
                using var bt = await BluetoothDevice.FromIdAsync(deviceId);
                if (bt == null) return false;
                return bt.ConnectionStatus == BluetoothConnectionStatus.Connected;
            }
        }
        catch
        {
            return false;
        }
    }

    private static async Task<BluetoothGamepadInfo> BuildDeviceInfoAsync(DeviceInformation info, bool isBle, bool tryGattBattery)
    {
        bool isConnected = info.Properties.TryGetValue(PropIsConnected, out var connObj) && connObj is bool b && b;
        string mac = info.Properties.TryGetValue(PropDeviceAddress, out var addrObj) && addrObj is string s
            ? FormatMac(s)
            : string.Empty;

        int? battery = null;
        if (isConnected && info.Properties.TryGetValue(PropBatteryLevel, out var batObj) && batObj != null)
        {
            try
            {
                int value = Convert.ToInt32(batObj);
                if (value is >= 0 and <= 100) battery = value;
            }
            catch { }
        }

        bool looksLikeGamepad = IsGamepadByMetadata(info.Name, info.Properties);

        if (tryGattBattery && isBle && isConnected && !battery.HasValue)
        {
            battery = await TryReadBleBatteryAsync(info.Id);
        }

        return new BluetoothGamepadInfo(
            info.Id,
            string.IsNullOrWhiteSpace(info.Name) ? "未知蓝牙设备" : info.Name,
            mac,
            isBle,
            isConnected,
            info.Pairing?.IsPaired ?? false,
            battery,
            0x0000,
            0x0000,
            looksLikeGamepad);
    }

    private static bool IsGamepadByMetadata(string name, IReadOnlyDictionary<string, object> props)
    {
        // BLE Appearance: 964 = Gamepad, 963 = Joystick
        if (props.TryGetValue(PropBleAppearance, out var appObj) && appObj != null)
        {
            try
            {
                int appearance = Convert.ToInt32(appObj);
                if (appearance == 964 || appearance == 963) return true;
            }
            catch { }
        }

        // Classic Bluetooth Class of Device: Major = Peripheral (0x05), Minor = Joystick (0x01) / Gamepad (0x02)
        if (props.TryGetValue(PropClassOfDevice, out var codObj) && codObj != null)
        {
            try
            {
                uint cod = Convert.ToUInt32(codObj);
                uint major = (cod >> 8) & 0x1F;
                uint minor = (cod >> 2) & 0x3F;
                if (major == 0x05 && ((minor & 0x0F) == 0x01 || (minor & 0x0F) == 0x02))
                    return true;
            }
            catch { }
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            string lower = name.ToLowerInvariant();
            if (GamepadKeywords.Any(k => lower.Contains(k, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        return false;
    }

    private static async Task<int?> TryReadBleBatteryAsync(string deviceId)
    {
        try
        {
            using var ble = await BluetoothLEDevice.FromIdAsync(deviceId);
            if (ble == null || ble.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return null;

            var svcResult = await ble.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached);
            if (svcResult.Status != GattCommunicationStatus.Success || svcResult.Services.Count == 0)
                return null;

            using var svc = svcResult.Services[0];
            var charResult = await svc.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached);
            if (charResult.Status != GattCommunicationStatus.Success || charResult.Characteristics.Count == 0)
                return null;

            var read = await charResult.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached);
            if (read.Status == GattCommunicationStatus.Success && read.Value?.Length == 1)
            {
                using var reader = DataReader.FromBuffer(read.Value);
                byte value = reader.ReadByte();
                return value <= 100 ? value : null;
            }
        }
        catch { }
        return null;
    }

    private static string FormatMac(string raw)
    {
        string clean = raw.Replace(":", "").Replace("-", "").Trim().ToUpperInvariant();
        if (clean.Length != 12) return raw;
        return string.Join(":", Enumerable.Range(0, 6).Select(i => clean.Substring(i * 2, 2)));
    }

    private sealed class ScanSession : IDisposable
    {
        public List<DeviceWatcher> Watchers { get; } = new();

        public void Dispose()
        {
            foreach (var w in Watchers)
            {
                try
                {
                    if (w.Status == DeviceWatcherStatus.Started || w.Status == DeviceWatcherStatus.EnumerationCompleted)
                        w.Stop();
                }
                catch { }
            }
            Watchers.Clear();
        }
    }
}
