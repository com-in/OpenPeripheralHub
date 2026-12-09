using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Protocols;
using Windows.Gaming.Input;

namespace OpenPeripheralHub.Services;

public sealed class DeviceManagerService
{
    public ObservableCollection<IGamepadProtocol> DiscoveredDevices { get; } = new();
    public ObservableCollection<PeripheralItem> AllPeripherals { get; } = new();
    public ObservableCollection<string> PacketLogs { get; } = new();
    public ObservableCollection<GamepadProfile> Profiles { get; } = new();

    public IGamepadProtocol? ActiveDevice { get; private set; }
    public GamepadProfile ActiveProfile { get; private set; }
    public GamepadLiveState LatestState { get; private set; } = new();
    public DfuUpgradeService DfuService { get; } = new();
    public BluetoothDiscoveryService BluetoothDiscovery { get; } = new();

    public event Action? ActiveDeviceChanged;
    public event Action? ActiveProfileChanged;
    public event Action? PeripheralsChanged;
    public event Action<GamepadLiveState>? LiveStateUpdated;

    public DeviceManagerService()
    {
        var saved = App.ProfileStorage.LoadAllProfiles();
        if (saved != null && saved.Count == 5)
        {
            foreach (var p in saved)
                Profiles.Add(p);
        }
        else
        {
            for (int i = 0; i < 4; i++)
            {
                Profiles.Add(new GamepadProfile
                {
                    ProfileIndex = i,
                    Name = $"配置方案 {i + 1}"
                });
            }
            Profiles.Add(new GamepadProfile
            {
                ProfileIndex = 4,
                Name = "Shift 扩展层"
            });
        }
        ActiveProfile = Profiles[0];
    }

    public Task SaveLocalProfilesAsync() => App.ProfileStorage.SaveAllProfilesAsync(Profiles);

    public async Task ScanAndConnectAsync()
    {
        var matchedGamepads = new List<IGamepadProtocol>();
        var allHid = await Task.Run(() => Win32HidTransport.EnumerateDevices(null));

        // 1. Vendor-defined HID Configuration Interfaces (Wired / Wireless / Bluetooth)
        foreach (var hid in allHid)
        {
            var desc = DeviceCatalog.MatchHid(hid);
            if (desc == null) continue;

            if (matchedGamepads.Any(m => m.Descriptor.VendorId == desc.VendorId && m.Descriptor.ProductId == desc.ProductId && m.Descriptor.UsagePage == desc.UsagePage))
                continue;

            IGamepadProtocol? proto = desc.Protocol switch
            {
                ProtocolFamily.StandardHid0F => new StandardHidProtocol(desc, hid),
                ProtocolFamily.C3HidFF7A => new C3HidProtocol(desc, hid),
                ProtocolFamily.GsPc3Hid => new GsPc3HidProtocol(desc, hid),
                _ => null
            };
            if (proto != null)
                matchedGamepads.Add(proto);
        }

        // 2. Bluetooth HID Gamepads (Classic BT / BLE HOGP)
        var rawControllers = SafeGetRawControllers();
        var winRtGamepads = SafeGetWinRtGamepads();

        var btHidGamepads = allHid
            .Where(h => h.IsBluetooth && h.UsagePage == 0x0001 && (h.Usage == 0x0005 || h.Usage == 0x0004))
            .GroupBy(h => (h.VendorId, h.ProductId))
            .Select(g => g.First())
            .ToList();

        foreach (var hid in btHidGamepads)
        {
            if (matchedGamepads.Any(m => m.Descriptor.VendorId == hid.VendorId && m.Descriptor.ProductId == hid.ProductId))
                continue;

            var raw = rawControllers.FirstOrDefault(r => r.HardwareVendorId == hid.VendorId && r.HardwareProductId == hid.ProductId);
            var gp = raw != null ? Gamepad.FromGameController(raw) : null;
            matchedGamepads.Add(new BluetoothGamepadProtocol(hid, raw, gp));
        }

        // 3. WinRT Paired Bluetooth Gamepads (Connected + Paired-but-Offline)
        var pairedBtGamepads = await BluetoothDiscovery.GetPairedBluetoothGamepadsAsync();
        var offlinePairedBt = new List<BluetoothGamepadInfo>();

        foreach (var bt in pairedBtGamepads)
        {
            bool alreadyMatched = matchedGamepads.Any(m =>
                m.Descriptor.Mode == ConnectionMode.Bluetooth &&
                (m.Descriptor.DisplayName.Contains(bt.Name, StringComparison.OrdinalIgnoreCase) ||
                 bt.Name.Contains(m.Descriptor.DisplayName, StringComparison.OrdinalIgnoreCase)));

            if (bt.IsConnected)
            {
                if (!alreadyMatched)
                {
                    var raw = rawControllers.FirstOrDefault(r =>
                        !string.IsNullOrWhiteSpace(r.DisplayName) &&
                        (r.DisplayName.Contains(bt.Name, StringComparison.OrdinalIgnoreCase) ||
                         bt.Name.Contains(r.DisplayName, StringComparison.OrdinalIgnoreCase)));
                    var gp = raw != null ? Gamepad.FromGameController(raw) : winRtGamepads.FirstOrDefault();
                    matchedGamepads.Add(new BluetoothGamepadProtocol(bt, gp, raw));
                }
            }
            else if (!alreadyMatched)
            {
                offlinePairedBt.Add(bt);
            }
        }

        // 4. Generic XInput Slots
        foreach (uint slot in GenericXInputProtocol.EnumerateConnectedSlots())
        {
            // Avoid duplicating if a single Bluetooth gamepad is already active via Windows.Gaming.Input
            if (slot == 0 && matchedGamepads.Any(m => m is BluetoothGamepadProtocol))
                continue;
            matchedGamepads.Add(new GenericXInputProtocol(slot));
        }

        DiscoveredDevices.Clear();
        foreach (var dev in matchedGamepads)
            DiscoveredDevices.Add(dev);

        RebuildAllPeripherals(allHid, offlinePairedBt);

        if (DiscoveredDevices.Count > 0)
        {
            await SelectDeviceAsync(DiscoveredDevices[0]);
        }
        else if (ActiveDevice != null)
        {
            ActiveDevice.StateUpdated -= OnDeviceStateUpdated;
            ActiveDevice.PacketLogged -= OnPacketLogged;
            await ActiveDevice.DisconnectAsync();
            ActiveDevice = null;
            ActiveDeviceChanged?.Invoke();
        }
    }

    private void RebuildAllPeripherals(List<HidDeviceInfo> allHid, List<BluetoothGamepadInfo> offlinePairedBt)
    {
        AllPeripherals.Clear();

        // 1. All controllable gamepads (Wired, 2.4G, Bluetooth, XInput, Virtual)
        foreach (var dev in DiscoveredDevices)
        {
            var d = dev.Descriptor;
            string addrOrIds = dev is BluetoothGamepadProtocol btProto && btProto.BluetoothInfo != null
                ? $"MAC: {btProto.BluetoothInfo.MacAddress}"
                : $"VID 0x{d.VendorId:X4} · PID 0x{d.ProductId:X4}";

            int? battery = dev is BluetoothGamepadProtocol btP ? btP.BluetoothInfo?.BatteryLevel : null;

            AllPeripherals.Add(new PeripheralItem
            {
                Id = dev.DevicePath,
                Name = d.DisplayName,
                Subtitle = d.Mode == ConnectionMode.Bluetooth
                    ? $"蓝牙手柄 · {d.ModelCode}"
                    : $"游戏手柄 · {d.ModelCode}",
                Category = PeripheralCategory.Gamepad,
                ConnectionMode = d.Mode,
                IsConnected = true,
                IsActive = ActiveDevice == dev,
                BatteryPercent = battery,
                AddressOrIds = addrOrIds,
                ProtocolBadge = d.Protocol.ToString(),
                BluetoothDeviceId = (dev as BluetoothGamepadProtocol)?.BluetoothInfo?.DeviceId,
                GamepadProtocol = dev
            });
        }

        // 2. Paired but currently disconnected Bluetooth gamepads
        foreach (var bt in offlinePairedBt)
        {
            AllPeripherals.Add(new PeripheralItem
            {
                Id = bt.DeviceId,
                Name = bt.Name,
                Subtitle = bt.IsBle ? "蓝牙低功耗 (BLE) 手柄" : "经典蓝牙手柄",
                Category = PeripheralCategory.Gamepad,
                ConnectionMode = ConnectionMode.Bluetooth,
                IsConnected = false,
                IsPairedBluetoothOnly = true,
                BatteryPercent = bt.BatteryLevel,
                AddressOrIds = string.IsNullOrEmpty(bt.MacAddress) ? "已配对蓝牙设备" : $"MAC: {bt.MacAddress}",
                ProtocolBadge = bt.IsBle ? "Bluetooth LE" : "Bluetooth Classic",
                BluetoothDeviceId = bt.DeviceId
            });
        }

        // 3. Other HID Peripherals (Keyboards & Mice)
        var seenOther = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hid in allHid)
        {
            if (hid.UsagePage != 0x0001) continue;
            if (hid.Usage != 0x0006 && hid.Usage != 0x0002) continue; // Keyboard (6) or Mouse (2)
            if (hid.VendorId == 0 && hid.ProductId == 0) continue;

            string key = $"{hid.VendorId:X4}:{hid.ProductId:X4}:{hid.Usage:X4}";
            if (!seenOther.Add(key)) continue;

            var cat = hid.Usage == 0x0006 ? PeripheralCategory.Keyboard : PeripheralCategory.Mouse;
            string defaultName = cat == PeripheralCategory.Keyboard ? "标准 HID 键盘" : "标准 HID 鼠标";
            string name = !string.IsNullOrWhiteSpace(hid.ProductName)
                ? hid.ProductName
                : !string.IsNullOrWhiteSpace(hid.ManufacturerName)
                    ? $"{hid.ManufacturerName} {defaultName}"
                    : defaultName;

            AllPeripherals.Add(new PeripheralItem
            {
                Id = $"hid://{key}",
                Name = name,
                Subtitle = cat == PeripheralCategory.Keyboard ? "HID 键盘外设" : "HID 鼠标外设",
                Category = cat,
                ConnectionMode = hid.IsBluetooth ? ConnectionMode.Bluetooth : ConnectionMode.Wired,
                IsConnected = true,
                AddressOrIds = $"VID 0x{hid.VendorId:X4} · PID 0x{hid.ProductId:X4}",
                ProtocolBadge = hid.IsBluetooth ? "BT HID" : "USB HID"
            });
        }

        PeripheralsChanged?.Invoke();
    }

    public async Task<IGamepadProtocol> AddBluetoothGamepadAsync(BluetoothGamepadInfo btInfo)
    {
        var existing = DiscoveredDevices
            .OfType<BluetoothGamepadProtocol>()
            .FirstOrDefault(d => d.BluetoothInfo?.DeviceId == btInfo.DeviceId);

        if (existing != null)
        {
            await SelectDeviceAsync(existing);
            return existing;
        }

        var proto = new BluetoothGamepadProtocol(btInfo);
        DiscoveredDevices.Insert(0, proto);

        var oldOffline = AllPeripherals.FirstOrDefault(p => p.BluetoothDeviceId == btInfo.DeviceId);
        if (oldOffline != null) AllPeripherals.Remove(oldOffline);

        AllPeripherals.Insert(0, new PeripheralItem
        {
            Id = proto.DevicePath,
            Name = proto.Descriptor.DisplayName,
            Subtitle = btInfo.IsBle ? "蓝牙低功耗 (BLE) 手柄" : "经典蓝牙手柄",
            Category = PeripheralCategory.Gamepad,
            ConnectionMode = ConnectionMode.Bluetooth,
            IsConnected = true,
            BatteryPercent = btInfo.BatteryLevel,
            AddressOrIds = string.IsNullOrEmpty(btInfo.MacAddress) ? "Bluetooth" : $"MAC: {btInfo.MacAddress}",
            ProtocolBadge = "BluetoothGamepad",
            BluetoothDeviceId = btInfo.DeviceId,
            GamepadProtocol = proto
        });

        await SelectDeviceAsync(proto);
        return proto;
    }

    public async Task RemovePeripheralAsync(PeripheralItem item)
    {
        AllPeripherals.Remove(item);
        if (item.GamepadProtocol != null)
        {
            DiscoveredDevices.Remove(item.GamepadProtocol);
            if (ActiveDevice == item.GamepadProtocol)
            {
                await item.GamepadProtocol.DisconnectAsync();
                ActiveDevice = null;
                if (DiscoveredDevices.Count > 0)
                    await SelectDeviceAsync(DiscoveredDevices[0]);
                else
                    ActiveDeviceChanged?.Invoke();
            }
        }
        PeripheralsChanged?.Invoke();
    }

    public async Task SelectDeviceAsync(IGamepadProtocol device)
    {
        if (ActiveDevice != null && ActiveDevice != device)
        {
            ActiveDevice.StateUpdated -= OnDeviceStateUpdated;
            ActiveDevice.PacketLogged -= OnPacketLogged;
            await ActiveDevice.DisconnectAsync();
        }

        ActiveDevice = device;
        ActiveDevice.StateUpdated += OnDeviceStateUpdated;
        ActiveDevice.PacketLogged += OnPacketLogged;
        await ActiveDevice.ConnectAsync();

        foreach (var item in AllPeripherals)
        {
            item.IsActive = item.GamepadProtocol == ActiveDevice;
        }

        ActiveDeviceChanged?.Invoke();
        PeripheralsChanged?.Invoke();
    }

    public async Task SelectProfileAsync(int index)
    {
        if (index < 0 || index >= Profiles.Count) return;
        ActiveProfile = Profiles[index];
        if (ActiveDevice != null)
            await ActiveDevice.SwitchProfileAsync(index);
        ActiveProfileChanged?.Invoke();
    }

    private void OnDeviceStateUpdated(GamepadLiveState state)
    {
        LatestState = state;
        var activeItem = AllPeripherals.FirstOrDefault(p => p.GamepadProtocol == ActiveDevice);
        if (activeItem != null)
            activeItem.BatteryPercent = state.BatteryLevel;

        LiveStateUpdated?.Invoke(state);
    }

    private void OnPacketLogged(string line)
    {
        App.MainWindowInstance?.DispatcherQueue.TryEnqueue(() =>
        {
            PacketLogs.Insert(0, line);
            while (PacketLogs.Count > 200)
                PacketLogs.RemoveAt(PacketLogs.Count - 1);
        });
    }

    private static IReadOnlyList<RawGameController> SafeGetRawControllers()
    {
        try { return RawGameController.RawGameControllers; }
        catch { return Array.Empty<RawGameController>(); }
    }

    private static IReadOnlyList<Gamepad> SafeGetWinRtGamepads()
    {
        try { return Gamepad.Gamepads; }
        catch { return Array.Empty<Gamepad>(); }
    }
}
