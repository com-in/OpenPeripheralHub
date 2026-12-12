using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Protocols;
using Windows.Gaming.Input;

namespace OpenPeripheralHub.Services;

public sealed class DeviceManagerService
{
    private readonly SemaphoreSlim _deviceLock = new(1, 1);
    private Action<GamepadLiveState>? _activeStateHandler;
    private long _connectionGeneration;
    private int _writesFailedAtConnect;
    private bool _shuttingDown;
    private ControllerIdentity? _preferred;
    internal event Action? ConnectionLost;

    private static ControllerIdentity Identity(IGamepadProtocol device)
    {
        var address = device switch
        {
            BluetoothGamepadProtocol bt => bt.Address,
            GenericXInputProtocol x => x.Address,
            _ => null
        };
        var d = device.Descriptor;
        return new(device.DevicePath, address, d.VendorId, d.ProductId, d.Mode == ConnectionMode.Bluetooth, d.ContainerId);
    }

    private static IGamepadProtocol? Resolve(ControllerIdentity? target, IList<IGamepadProtocol> devices)
    {
        if (target == null) return null;
        int index = target.Value.Find(devices.Select(Identity).ToArray());
        return index < 0 ? null : devices[index];
    }

    internal bool IsSelected(IGamepadProtocol requested) =>
        ActiveDevice is { IsConnected: true } active && Resolve(Identity(requested), DiscoveredDevices) == active;
    private List<HidDeviceInfo> _lastHidSnapshot = new();
    public ObservableCollection<IGamepadProtocol> DiscoveredDevices { get; } = new();
    public ObservableCollection<PeripheralItem> AllPeripherals { get; } = new();
    public ObservableCollection<string> PacketLogs { get; } = new();
    public ObservableCollection<GamepadProfile> Profiles { get; } = new();

    public IGamepadProtocol? ActiveDevice { get; private set; }
    public GamepadProfile ActiveProfile { get; private set; }
    public GamepadLiveState LatestRawState { get; private set; } = new();
    public GamepadLiveState LatestState { get; private set; } = new();
    public DfuUpgradeService DfuService { get; } = new();
    public BluetoothDiscoveryService BluetoothDiscovery { get; } = new();

    public event Action? ActiveDeviceChanged;
    public event Action? ActiveProfileChanged;
    public event Action? PeripheralsChanged;
    public event Action? InventoryChanged;
    public event Action<GamepadLiveState>? LiveStateUpdated;

    public DeviceManagerService()
    {
        foreach (var profile in App.ProfileStorage.LoadAllProfiles() ?? CreateDefaultProfiles())
            Profiles.Add(profile);
        ActiveProfile = Profiles[0];
    }

    private static List<GamepadProfile> CreateDefaultProfiles() =>
        Enumerable.Range(0, 5).Select(index => new GamepadProfile
        {
            ProfileIndex = index,
            Name = index == 4 ? "Shift 扩展层" : $"配置方案 {index + 1}"
        }).ToList();

    public async Task<bool> SaveLocalProfilesAsync()
    {
        try
        {
            await App.ProfileStorage.SaveAllProfilesAsync(Profiles, GetActiveDeviceKey());
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            App.MainWindowInstance?.ShowToast("本地保存失败", ex.Message, Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
            return false;
        }
    }

    // Keep ownership attached to the loaded collection during asynchronous teardown.
    private string? _profileOwner;
    private readonly Dictionary<string, int> _selectedProfiles = new(StringComparer.OrdinalIgnoreCase);

    public string? GetActiveDeviceKey() => _profileOwner;

    private void LoadProfilesForActiveDevice()
    {
        _selectedProfiles[_profileOwner ?? ""] = ActiveProfile.ProfileIndex;
        _profileOwner = ActiveDevice is { } device
            ? Identity(device).ProfileKey(device.Descriptor.Mode.ToString()) : null;
        // Never seed a new controller from another slot's file or the offline editor.
        var saved = App.ProfileStorage.LoadAllProfiles(_profileOwner) ?? CreateDefaultProfiles();
        int index = Math.Clamp(_selectedProfiles.GetValueOrDefault(_profileOwner ?? ""), 0, saved.Count - 1);
        Profiles.Clear();
        foreach (var profile in saved)
            Profiles.Add(profile);
        ActiveProfile = Profiles[index];
        ActiveProfileChanged?.Invoke();
    }

    public List<HidDeviceInfo> GetHidCollectionsForPeripheral(PeripheralItem item)
    {
        if (item.VendorId == 0 && item.ProductId == 0) return new();
        return _lastHidSnapshot
            .Where(h => h.VendorId == item.VendorId && h.ProductId == item.ProductId && h.IsBluetooth == item.IsBluetooth &&
                h.ContainerId == item.ContainerId)
            .ToList();
    }

    internal IAudioBoard[] GetHeadsetBoards() =>
        _lastHidSnapshot.Where(h => XiberiaHeadsetProtocol.IsSupportedEndpoint(h) ||
                MchoseHeadsetProtocol.IsSupportedEndpoint(h) || MchoseMcHeadsetProtocol.IsSupportedEndpoint(h))
            .GroupBy(h => (h.VendorId, h.ProductId, h.ProductName))
            .Where(group => group.Count() == 1)
            .Select(group => group.First())
            .Select<HidDeviceInfo, IAudioBoard>(h => XiberiaHeadsetProtocol.IsSupportedEndpoint(h)
                ? new XiberiaHeadsetProtocol(h)
                : MchoseMcHeadsetProtocol.IsSupportedEndpoint(h) ? new MchoseMcHeadsetProtocol(h) : new MchoseHeadsetProtocol(h))
            .ToArray();

    private long _inventoryRevision;
    internal void InvalidateInventory() => ++_inventoryRevision;

    public async Task ScanAndConnectAsync()
    {
        await _deviceLock.WaitAsync();
        try
        {
            if (_shuttingDown) return;
            long revision = _inventoryRevision;
            var matchedGamepads = new List<IGamepadProtocol>();
            var audioScan = Task.Run(() =>
            {
                try { return WindowsAudioService.Enumerate(); }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    OnPacketLogged($"Windows 音频扫描失败：{ex.Message}");
                    return new List<PeripheralItem>();
                }
            });
            var allHid = await Task.Run(() => Win32HidTransport.EnumerateDevices(null));

            // Identify which VID+PID pairs actually belong to Gamepads vs Keyboards/Mice
            // so vendor-defined HID interfaces on keyboards/mice/RGB hubs are NEVER misclassified as gamepads!
            var hidGamepadVidPids = allHid
                .Where(h => h.UsagePage == 0x0001 && (h.Usage == 0x0005 || h.Usage == 0x0004))
                .Select(h => (h.VendorId, h.ProductId, h.IsBluetooth, h.ContainerId))
                .ToHashSet();

            var keyboardMouseVidPids = allHid
                .Where(h => h.UsagePage == 0x0001 && (h.Usage == 0x0006 || h.Usage == 0x0002))
                .Select(h => (h.VendorId, h.ProductId, h.IsBluetooth, h.ContainerId))
                .ToHashSet();

            // 1. Vendor-defined HID Gamepad Configuration Interfaces (0xFFF0 / 0xFF7A / 0xFFFF)
            // Prefer bidirectional interfaces (both Input & Output reports > 0)
            foreach (var hid in allHid
                .Where(h => h.OutputReportByteLength > 0)
                .OrderByDescending(h => h.InputReportByteLength > 0)
                .ThenByDescending(h => h.InputReportByteLength >= 32 && h.OutputReportByteLength >= 32)
                .ThenBy(h => h.DevicePath, StringComparer.OrdinalIgnoreCase))
            {
                if (hid.VendorId == 0 && hid.ProductId == 0) continue;
                var pair = (hid.VendorId, hid.ProductId, hid.IsBluetooth, hid.ContainerId);

                // Must either expose a HID Gamepad/Joystick collection OR be a non-keyboard/mouse bidirectional 32B+ vendor config interface
                bool isConfirmedGamepad = hidGamepadVidPids.Contains(pair)
                    || (!keyboardMouseVidPids.Contains(pair)
                        && hid.InputReportByteLength >= 32
                        && hid.OutputReportByteLength >= 32);

                if (!isConfirmedGamepad) continue;

                var desc = DeviceCatalog.MatchHid(hid);
                if (desc == null) continue;
                desc = desc with { ContainerId = hid.ContainerId };

                if (matchedGamepads.Any(m =>
                    m.Descriptor.VendorId == desc.VendorId &&
                    m.Descriptor.ProductId == desc.ProductId &&
                    m.Descriptor.Mode == desc.Mode && m.Descriptor.ContainerId == hid.ContainerId))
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

            // 2. Fetch WinRT Paired Bluetooth Gamepads first so we can merge with HID by MAC/Name
            var pairedBtGamepads = await BluetoothDiscovery.GetPairedBluetoothGamepadsAsync();
            var rawControllers = SafeGetRawControllers();
            var xinputSlots = GenericXInputProtocol.EnumerateConnectedSlots();
            var usedBtIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 3. Standard HID Gamepads (both Bluetooth & USB Wired)
            var stdHidGamepads = allHid
                .Where(h => h.UsagePage == 0x0001 && (h.Usage == 0x0005 || h.Usage == 0x0004))
                .GroupBy(h => (h.VendorId, h.ProductId, h.IsBluetooth, h.ContainerId))
                .Select(g => g.OrderByDescending(h => h.DevicePath.Contains("&ig_", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(h => !string.IsNullOrEmpty(h.BluetoothMac)).First())
                .ToList();

            foreach (var hid in stdHidGamepads)
            {
                var expectedMode = hid.IsBluetooth ? ConnectionMode.Bluetooth : ConnectionMode.Wired;
                if (matchedGamepads.Any(m =>
                    m.Descriptor.VendorId == hid.VendorId &&
                    m.Descriptor.ProductId == hid.ProductId &&
                    m.Descriptor.Mode == expectedMode && m.Descriptor.ContainerId == hid.ContainerId))
                {
                    if (!string.IsNullOrEmpty(hid.BluetoothMac))
                        foreach (var paired in pairedBtGamepads.Where(bt =>
                            string.Equals(bt.MacAddress, hid.BluetoothMac, StringComparison.OrdinalIgnoreCase)))
                            usedBtIds.Add(paired.DeviceId);
                    continue;
                }

                var raw = BluetoothGamepadProtocol.MatchRaw(rawControllers, hid, null);
                var gp = raw != null ? Gamepad.FromGameController(raw) : null;

                if (hid.IsBluetooth)
                {
                    var candidates = pairedBtGamepads.Where(bt => !usedBtIds.Contains(bt.DeviceId));
                    var matchingBt = !string.IsNullOrWhiteSpace(hid.BluetoothMac)
                        ? candidates.FirstOrDefault(bt => string.Equals(bt.MacAddress, hid.BluetoothMac, StringComparison.OrdinalIgnoreCase))
                        : candidates.FirstOrDefault(bt => bt.IsConnected &&
                            (string.Equals(bt.Name, hid.ProductName, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bt.Name, raw?.DisplayName, StringComparison.OrdinalIgnoreCase)));

                    if (matchingBt != null)
                    {
                        if (!matchingBt.IsConnected && raw == null) continue;
                        usedBtIds.Add(matchingBt.DeviceId);
                        matchedGamepads.Add(new BluetoothGamepadProtocol(matchingBt with { IsConnected = true }, gp, raw, hid));
                        continue;
                    }
                }

                matchedGamepads.Add(new BluetoothGamepadProtocol(hid, raw, gp));
            }

            // 4. Remaining WinRT Paired Bluetooth Gamepads (Connected + Paired-but-Offline)
            var offlinePairedBt = new List<BluetoothGamepadInfo>();

            foreach (var bt in pairedBtGamepads)
            {
                if (usedBtIds.Contains(bt.DeviceId)) continue;

                bool alreadyMatched = matchedGamepads.Any(m =>
                    m.Descriptor.Mode == ConnectionMode.Bluetooth &&
                    (Identity(m).Address is { Length: > 0 } mac && !string.IsNullOrEmpty(bt.MacAddress)
                        ? string.Equals(mac, bt.MacAddress, StringComparison.OrdinalIgnoreCase)
                        : !string.IsNullOrWhiteSpace(bt.Name) &&
                          (m.Descriptor.DisplayName.Contains(bt.Name, StringComparison.OrdinalIgnoreCase) ||
                           bt.Name.Contains(m.Descriptor.DisplayName, StringComparison.OrdinalIgnoreCase))));

                if (bt.IsConnected)
                {
                    if (!alreadyMatched)
                    {
                        var raw = BluetoothGamepadProtocol.MatchRaw(rawControllers, null, bt);
                        if (raw != null && matchedGamepads.Any(device => device.Descriptor.Mode == ConnectionMode.Bluetooth &&
                            device.Descriptor.VendorId == raw.HardwareVendorId && device.Descriptor.ProductId == raw.HardwareProductId))
                            continue;
                        var gp = raw != null ? Gamepad.FromGameController(raw) : null;
                        matchedGamepads.Add(new BluetoothGamepadProtocol(bt, gp, raw));
                    }
                }
                else if (!alreadyMatched)
                {
                    offlinePairedBt.Add(bt);
                }
            }

            MergeXInputDevices(matchedGamepads, stdHidGamepads, xinputSlots);

            var audioEndpoints = await audioScan;
            // A watcher has already scheduled a follow-up. Do not publish a
            // mixed snapshot from opposite sides of a hotplug event.
            if (_shuttingDown || revision != _inventoryRevision) return;

            // Never carry a session across a slot reassignment or a transport change.
            IGamepadProtocol? preserved = null;
            if (ActiveDevice is { IsConnected: true } current && current.FailedWriteCount == _writesFailedAtConnect &&
                Resolve(Identity(current), matchedGamepads) is { } next &&
                Identity(current) == Identity(next) && current.Descriptor == next.Descriptor &&
                (current is not BluetoothGamepadProtocol previousInput || previousInput.SameInputAs(next)))
            {
                matchedGamepads[matchedGamepads.IndexOf(next)] = current;
                preserved = current;
            }
            var preferred = Resolve(_preferred, matchedGamepads);
            _lastHidSnapshot = allHid;
            DiscoveredDevices.Clear();
            foreach (var dev in matchedGamepads)
                DiscoveredDevices.Add(dev);

            RebuildAllPeripherals(allHid, offlinePairedBt, audioEndpoints);
            InventoryChanged?.Invoke();

            // A temporary fallback must not overwrite the user's choice.
            if (preferred != null && preferred != preserved &&
                await SelectDeviceCoreAsync(preferred, saveDefaultProfiles: false))
                return;

            if (preserved is not { IsConnected: true })
            {
                foreach (var device in matchedGamepads)
                    if (device != preferred && await SelectDeviceCoreAsync(device, saveDefaultProfiles: false))
                        return;

                if (ActiveDevice != null && await SaveLocalProfilesAsync())
                {
                    await DisconnectActiveDeviceAsync();
                    LoadProfilesForActiveDevice();
                    ActiveDeviceChanged?.Invoke();
                }
            }
            PeripheralsChanged?.Invoke();
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    private static void MergeXInputDevices(List<IGamepadProtocol> devices, List<HidDeviceInfo> hidGamepads, List<XInputSlot> slots)
    {
        var remaining = slots.ToList();
        var matched = new HashSet<IGamepadProtocol>();
        foreach (var slot in slots.Where(slot => slot.HasIdentity))
        {
            if (slots.Count(other => other.VendorId == slot.VendorId && other.ProductId == slot.ProductId) != 1 ||
                hidGamepads.Count(hid => hid.VendorId == slot.VendorId && hid.ProductId == slot.ProductId) > 1)
                continue;

            var candidates = devices.Where(device =>
                device.Descriptor.VendorId == slot.VendorId && device.Descriptor.ProductId == slot.ProductId)
                .ToList();
            if (candidates.Count != 1) continue;

            Merge(candidates[0], slot);
        }

        if (remaining.Count == 1)
        {
            var slot = remaining[0];
            var aliases = devices.Where(device => !matched.Contains(device) &&
                (device.DevicePath.Contains("&ig_", StringComparison.OrdinalIgnoreCase) ||
                 hidGamepads.Any(hid => hid.DevicePath.Contains("&ig_", StringComparison.OrdinalIgnoreCase) &&
                     hid.VendorId == device.Descriptor.VendorId && hid.ProductId == device.Descriptor.ProductId &&
                     hid.ContainerId == device.Descriptor.ContainerId &&
                     hid.IsBluetooth == (device.Descriptor.Mode == ConnectionMode.Bluetooth))) &&
                (!slot.HasIdentity || (device.Descriptor.VendorId == slot.VendorId &&
                    device.Descriptor.ProductId == slot.ProductId))).ToList();
            if (aliases.Count == 1)
                Merge(aliases[0], slot);
        }

        // Several identical controllers can share one grouped HID alias. Keep
        // each live slot, without attaching the alias's identity to a random slot.
        devices.RemoveAll(device => device is BluetoothGamepadProtocol &&
            device.DevicePath.Contains("&ig_", StringComparison.OrdinalIgnoreCase) &&
            remaining.Count(slot => slot.HasIdentity && slot.VendorId == device.Descriptor.VendorId &&
                slot.ProductId == device.Descriptor.ProductId) > 1);

        foreach (var slot in remaining)
            devices.Add(new GenericXInputProtocol(slot.Index, slot.HasIdentity
                ? DeviceCatalog.CreateXInputDescriptor(slot.Index) with { VendorId = slot.VendorId, ProductId = slot.ProductId }
                : null));

        void Merge(IGamepadProtocol device, XInputSlot slot)
        {
            remaining.Remove(slot);
            if (device is BluetoothGamepadProtocol input)
            {
                var replacement = new GenericXInputProtocol(slot.Index, device.Descriptor,
                    input.BluetoothInfo, input.WinRtGamepad, input.Address);
                devices[devices.IndexOf(device)] = replacement;
                matched.Add(replacement);
            }
            else matched.Add(device);
        }
    }

    private void RebuildAllPeripherals(List<HidDeviceInfo> allHid, List<BluetoothGamepadInfo> offlinePairedBt,
        List<PeripheralItem> audioEndpoints)
    {
        var inputBattery = AllPeripherals
            .Where(p => p.Category is PeripheralCategory.Keyboard or PeripheralCategory.Mouse)
            .ToDictionary(p => p.Id, p => p.BatteryPercent);
        AllPeripherals.Clear();

        // 1. All controllable gamepads (Wired, 2.4G, Bluetooth, XInput, Virtual)
        foreach (var dev in DiscoveredDevices)
        {
            var d = dev.Descriptor;
            var bluetooth = dev switch
            {
                BluetoothGamepadProtocol bluetoothProtocol => bluetoothProtocol.BluetoothInfo,
                GenericXInputProtocol xinput => xinput.BluetoothInfo,
                _ => null
            };
            string addrOrIds = !string.IsNullOrWhiteSpace(bluetooth?.MacAddress)
                ? $"MAC: {bluetooth.MacAddress}"
                : $"VID 0x{d.VendorId:X4} · PID 0x{d.ProductId:X4}";

            AllPeripherals.Add(new PeripheralItem
            {
                Id = dev.DevicePath,
                Name = d.DisplayName,
                Subtitle = d.Mode == ConnectionMode.Bluetooth
                    ? $"蓝牙手柄 · {d.ModelCode}"
                    : $"游戏手柄 · {d.ModelCode}",
                Category = PeripheralCategory.Gamepad,
                ConnectionMode = d.Mode,
                IsConnected = ActiveDevice == dev ? dev.IsConnected :
                    dev is GenericXInputProtocol or BluetoothGamepadProtocol { HasInput: true },
                IsActive = ActiveDevice == dev && dev.IsConnected,
                BatteryPercent = ActiveDevice == dev && LatestState.BatteryLevel is >= 0 and <= 100
                    ? LatestState.BatteryLevel : bluetooth?.BatteryLevel,
                BatteryBand = ActiveDevice == dev ? LatestState.BatteryBand : null,
                AddressOrIds = addrOrIds,
                ProtocolBadge = d.Protocol.ToString(),
                BluetoothDeviceId = bluetooth?.DeviceId,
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

        // 3. Group keyboard and mouse collections within each Windows device container.
        var gamepadInterfaces = allHid.Where(h => h.UsagePage == 0x0001 && h.Usage is 0x0004 or 0x0005)
            .Select(h => (h.VendorId, h.ProductId, h.IsBluetooth, h.ContainerId)).ToHashSet();
        var externalInputGroups = allHid
            .Where(h => h.UsagePage == 0x0001
                        && (h.Usage == 0x0006 || h.Usage == 0x0002)
                        && (h.VendorId != 0 || h.ProductId != 0)
                        && (h.IsBluetooth || h.DevicePath.Contains("vid_", StringComparison.OrdinalIgnoreCase))
                        && !h.DevicePath.Contains("&ig_", StringComparison.OrdinalIgnoreCase)
                        && !gamepadInterfaces.Contains((h.VendorId, h.ProductId, h.IsBluetooth, h.ContainerId)))
            .GroupBy(h => (h.VendorId, h.ProductId, h.IsBluetooth, h.ContainerId));

        foreach (var group in externalInputGroups)
        {
            // Prefer Mouse collection when a gaming mouse also exposes a macro-key Keyboard interface
            var hid = group.FirstOrDefault(h => h.Usage == 0x0002) ?? group.First();
            var cat = hid.Usage == 0x0002 ? PeripheralCategory.Mouse : PeripheralCategory.Keyboard;
            string defaultName = cat == PeripheralCategory.Keyboard ? "标准 HID 键盘" : "标准 HID 鼠标";
            string name = !string.IsNullOrWhiteSpace(hid.ProductName)
                ? hid.ProductName
                : !string.IsNullOrWhiteSpace(hid.ManufacturerName)
                    ? $"{hid.ManufacturerName} {defaultName}"
                    : defaultName;

            string inputId = $"hid://{hid.VendorId:X4}:{hid.ProductId:X4}:{(hid.IsBluetooth ? "BT" : "USB")}/{hid.ContainerId:N}";
            AllPeripherals.Add(new PeripheralItem
            {
                Id = inputId,
                BatteryPercent = inputBattery.GetValueOrDefault(inputId),
                ContainerId = hid.ContainerId,
                Name = name,
                Subtitle = cat == PeripheralCategory.Keyboard ? "HID 键盘外设" : "HID 鼠标外设",
                Category = cat,
                ConnectionMode = hid.IsBluetooth ? ConnectionMode.Bluetooth : ConnectionMode.Wired,
                IsConnected = true,
                AddressOrIds = !string.IsNullOrEmpty(hid.BluetoothMac)
                    ? $"MAC: {hid.BluetoothMac} · VID 0x{hid.VendorId:X4}"
                    : $"VID 0x{hid.VendorId:X4} · PID 0x{hid.ProductId:X4}",
                ProtocolBadge = hid.IsBluetooth ? (hid.IsBluetoothLe ? "BLE HID" : "BT HID") : "USB HID",
                VendorId = hid.VendorId,
                ProductId = hid.ProductId
            });
        }

        foreach (var endpoint in audioEndpoints) AllPeripherals.Add(endpoint);
    }

    public async Task<(bool Connected, IGamepadProtocol? Protocol)> AddBluetoothGamepadAsync(BluetoothGamepadInfo btInfo)
    {
        await _deviceLock.WaitAsync();
        try
        {
            return _shuttingDown ? (false, null) : await AddBluetoothGamepadCoreAsync(btInfo);
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    private async Task<(bool Connected, IGamepadProtocol? Protocol)> AddBluetoothGamepadCoreAsync(BluetoothGamepadInfo btInfo)
    {
        var existing = AllPeripherals.FirstOrDefault(item => item.BluetoothDeviceId == btInfo.DeviceId)?.GamepadProtocol
            ?? DiscoveredDevices.FirstOrDefault(device => !string.IsNullOrEmpty(btInfo.MacAddress) &&
                string.Equals(Identity(device).Address, btInfo.MacAddress, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            bool ok = await SelectDeviceCoreAsync(existing);
            return (ok, existing);
        }

        // Verify live connection status
        bool isLive = btInfo.IsConnected || await BluetoothDiscovery.TryWakeOrConnectAsync(btInfo.DeviceId, btInfo.IsBle);
        if (!isLive)
        {
            // Keep as paired-offline item so user knows it is paired but asleep
            if (!AllPeripherals.Any(p => p.BluetoothDeviceId == btInfo.DeviceId))
            {
                AllPeripherals.Add(new PeripheralItem
                {
                    Id = btInfo.DeviceId,
                    Name = btInfo.Name,
                    Subtitle = btInfo.IsBle ? "蓝牙低功耗 (BLE) 手柄" : "经典蓝牙手柄",
                    Category = PeripheralCategory.Gamepad,
                    ConnectionMode = ConnectionMode.Bluetooth,
                    IsConnected = false,
                    IsPairedBluetoothOnly = true,
                    BatteryPercent = btInfo.BatteryLevel,
                    AddressOrIds = string.IsNullOrEmpty(btInfo.MacAddress) ? "已配对蓝牙设备" : $"MAC: {btInfo.MacAddress}",
                    ProtocolBadge = btInfo.IsBle ? "Bluetooth LE" : "Bluetooth Classic",
                    BluetoothDeviceId = btInfo.DeviceId
                });
                PeripheralsChanged?.Invoke();
            }
            return (false, null);
        }

        var connectedInfo = btInfo with { IsConnected = true };
        var proto = new BluetoothGamepadProtocol(connectedInfo);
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

        InventoryChanged?.Invoke();
        bool selectedOk = await SelectDeviceCoreAsync(proto);
        return (selectedOk, proto);
    }

    public async Task RemovePeripheralAsync(PeripheralItem item)
    {
        await _deviceLock.WaitAsync();
        try
        {
            if (_shuttingDown || !AllPeripherals.Contains(item)) return;
            if (item.GamepadProtocol is { } device)
            {
                if (ActiveDevice == device)
                {
                    if (!await SaveLocalProfilesAsync()) return;
                    await DisconnectActiveDeviceAsync();
                    LoadProfilesForActiveDevice();
                    ActiveDeviceChanged?.Invoke();
                }
                if (Resolve(_preferred, DiscoveredDevices) == device) _preferred = null;
                DiscoveredDevices.Remove(device);
            }
            AllPeripherals.Remove(item);
            InventoryChanged?.Invoke();
            if (ActiveDevice == null && item.GamepadProtocol != null)
                foreach (var candidate in DiscoveredDevices)
                    if (await SelectDeviceCoreAsync(candidate, saveDefaultProfiles: false))
                        break;
            PeripheralsChanged?.Invoke();
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    public async Task<bool> SelectDeviceAsync(IGamepadProtocol device)
    {
        if (await TrySelectAsync(device)) return true;
        // Windows may publish HID before the input route. Re-enumerate once,
        // outside the selection lock, then resolve the original card again.
        if (_shuttingDown) return false;
        await ScanAndConnectAsync();
        return await TrySelectAsync(device);
    }

    private async Task<bool> TrySelectAsync(IGamepadProtocol device)
    {
        await _deviceLock.WaitAsync();
        try
        {
            var current = Resolve(Identity(device), DiscoveredDevices);
            return !_shuttingDown && current != null && await SelectDeviceCoreAsync(current);
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    private async Task<bool> SelectDeviceCoreAsync(IGamepadProtocol device, bool saveDefaultProfiles = true)
    {
        if (ActiveDevice == device && device.IsConnected && device.FailedWriteCount == _writesFailedAtConnect)
        {
            if (saveDefaultProfiles) _preferred = Identity(device);
            return true;
        }
        if ((ActiveDevice != null || saveDefaultProfiles) && !await SaveLocalProfilesAsync()) return false;
        if (ActiveDevice is { } previous &&
            string.Equals(previous.DevicePath, device.DevicePath, StringComparison.OrdinalIgnoreCase))
            await DisconnectActiveDeviceAsync();

        GamepadLiveState? initialState = null;
        Action<GamepadLiveState> capture = state => initialState = state.Clone();
        device.StateUpdated += capture;
        device.PacketLogged += OnPacketLogged;
        bool connected;
        int failures = device.FailedWriteCount;
        try
        {
            connected = await device.ConnectAsync() && device.IsConnected && failures == device.FailedWriteCount;
            if (failures != device.FailedWriteCount)
                OnPacketLogged($"连接 {device.Descriptor.DisplayName} 失败：初始化报文写入失败。");
        }
        catch (Exception ex)
        {
            OnPacketLogged($"连接 {device.Descriptor.DisplayName} 失败：{ex.Message}");
            connected = false;
        }
        finally
        {
            device.StateUpdated -= capture;
        }

        if (connected)
        {
            await DisconnectActiveDeviceAsync();
            connected = device.IsConnected;
        }
        if (connected)
        {
            _writesFailedAtConnect = failures;
            ActiveDevice = device;
            LoadProfilesForActiveDevice();
            long generation = ++_connectionGeneration;
            _activeStateHandler = state => OnDeviceStateUpdated(device, generation, state);
            device.StateUpdated += _activeStateHandler;
            connected = device.IsConnected;
            if (connected && (saveDefaultProfiles || _preferred == null || Resolve(_preferred, DiscoveredDevices) == device))
                _preferred = Identity(device);
            if (connected)
                PublishState(initialState is { IsConnected: true } ? initialState : new GamepadLiveState { IsConnected = true });
            else
            {
                await DisconnectActiveDeviceAsync();
                LoadProfilesForActiveDevice();
                ConnectionLost?.Invoke();
            }
        }
        else
        {
            device.PacketLogged -= OnPacketLogged;
            await DisconnectDeviceAsync(device);
            if (ActiveDevice == null) LoadProfilesForActiveDevice();
        }

        foreach (var item in AllPeripherals)
        {
            item.IsActive = ActiveDevice is { IsConnected: true } && item.GamepadProtocol == ActiveDevice;
            if (item.GamepadProtocol == device)
            {
                item.IsConnected = connected;
                if (!connected)
                {
                    item.BatteryPercent = null;
                    item.BatteryBand = null;
                }
            }
        }

        ActiveDeviceChanged?.Invoke();
        PeripheralsChanged?.Invoke();
        return connected;
    }

    private async Task DisconnectActiveDeviceAsync()
    {
        if (ActiveDevice is not { } device) return;
        device.StateUpdated -= _activeStateHandler;
        device.PacketLogged -= OnPacketLogged;
        _activeStateHandler = null;
        var previous = AllPeripherals.FirstOrDefault(item => item.GamepadProtocol == device);
        if (previous != null)
        {
            previous.IsActive = false;
            if (device.SupportsHardwareConfig || !device.IsConnected)
            {
                previous.IsConnected = false;
                previous.BatteryPercent = null;
                previous.BatteryBand = null;
            }
        }
        ++_connectionGeneration;
        ActiveDevice = null;
        PublishState(new GamepadLiveState());
        await DisconnectDeviceAsync(device);
    }

    private async Task DisconnectDeviceAsync(IGamepadProtocol device)
    {
        try
        {
            await device.DisconnectAsync();
        }
        catch (Exception ex)
        {
            OnPacketLogged($"断开 {device.Descriptor.DisplayName} 失败：{ex.Message}");
        }
    }

    public async Task SelectProfileAsync(int index)
    {
        var device = ActiveDevice;
        long generation = _connectionGeneration;
        await _deviceLock.WaitAsync();
        try
        {
            if (_shuttingDown || generation != _connectionGeneration || ActiveDevice != device || index < 0 || index >= Profiles.Count) return;
            if (device is { IsConnected: true, SupportsHardwareConfig: true })
            {
                int failures = device.FailedWriteCount;
                await device.SwitchProfileAsync(index);
                if (!device.IsConnected || failures != device.FailedWriteCount)
                    throw new IOException("手柄连接中断或写入失败，请重新选择方案。");
            }
            ActiveProfile = Profiles[index];
            ActiveProfileChanged?.Invoke();
        }
        catch (Exception ex)
        {
            App.MainWindowInstance?.ShowToast("切换方案失败", ex.Message, Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    public async Task ApplyActiveProfileAsync(Func<IGamepadProtocol?, GamepadProfile, Task> apply)
    {
        var device = ActiveDevice;
        var profile = ActiveProfile;
        long generation = _connectionGeneration;
        await _deviceLock.WaitAsync();
        try
        {
            if (_shuttingDown) return;
            if (generation != _connectionGeneration || ActiveDevice != device || ActiveProfile != profile)
            {
                App.MainWindowInstance?.ShowToast("配置操作已取消", "选中的设备或方案已切换。", Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning);
                return;
            }
            if (await SaveLocalProfilesAsync())
            {
                await apply(device is { IsConnected: true } ? device : null, profile);
                if (device != null && device.FailedWriteCount != _writesFailedAtConnect)
                    ConnectionLost?.Invoke();
            }
        }
        catch (Exception ex)
        {
            App.MainWindowInstance?.ShowToast("配置操作失败", ex.Message, Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    public Task ApplyProfileSectionAsync(string section, Func<IGamepadProtocol, GamepadProfile, Task> send,
        Func<DeviceDescriptor, bool>? supportsSection = null) =>
        ApplyActiveProfileAsync(async (device, profile) =>
        {
            if (device is not { SupportsHardwareConfig: true } || supportsSection?.Invoke(device.Descriptor) == false)
            {
                App.MainWindowInstance?.ShowToast($"{section}已保存", $"已保存至本地方案 [{profile.Name}]。",
                    Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational);
                return;
            }

            int failures = device.FailedWriteCount;
            await send(device, profile);
            if (!device.IsConnected || failures != device.FailedWriteCount)
                App.MainWindowInstance?.ShowToast($"{section}发送失败", "配置已保存在本地。请查看诊断日志。",
                    Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
            else
                App.MainWindowInstance?.ShowToast($"{section}已发送", $"已向 {device.Descriptor.DisplayName} 发送配置。",
                    Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success);
        });

    public async Task<bool> ReplaceActiveProfileAsync(GamepadProfile expected, GamepadProfile replacement, bool resetHardware = false)
    {
        await _deviceLock.WaitAsync();
        try
        {
            if (_shuttingDown || ActiveProfile != expected) return false;
            int index = expected.ProfileIndex;
            replacement.ProfileIndex = index;
            Profiles[index] = replacement;
            if (!await SaveLocalProfilesAsync())
            {
                Profiles[index] = expected;
                return false;
            }

            ActiveProfile = replacement;
            ActiveProfileChanged?.Invoke();
            if (resetHardware && ActiveDevice is { IsConnected: true, SupportsHardwareConfig: true } device)
            {
                try
                {
                    int failures = device.FailedWriteCount;
                    await device.ResetProfileAsync(index);
                    if (!device.IsConnected || failures != device.FailedWriteCount)
                        throw new IOException("设备连接中断或写入失败。");
                }
                catch (Exception ex)
                {
                    App.MainWindowInstance?.ShowToast("本地已重置，板载重置失败", ex.Message, Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
                    return false;
                }
            }
            return true;
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    private void OnDeviceStateUpdated(IGamepadProtocol device, long generation, GamepadLiveState state)
    {
        var snapshot = state.Clone();
        App.MainWindowInstance?.DispatcherQueue.TryEnqueue(() =>
        {
            if (!_shuttingDown && ActiveDevice == device && generation == _connectionGeneration &&
                snapshot.IsConnected == device.IsConnected)
                PublishState(snapshot);
        });
    }

    private void PublishState(GamepadLiveState state)
    {
        LatestRawState = state;
        LatestState = GamepadSignalProcessor.Process(state, ActiveProfile);
        var activeItem = ActiveDevice == null ? null : AllPeripherals.FirstOrDefault(p => p.GamepadProtocol == ActiveDevice);
        if (activeItem == null && ActiveDevice != null && !state.IsConnected && !_shuttingDown)
            ConnectionLost?.Invoke();
        if (activeItem != null)
        {
            int? percent = state.BatteryLevel is >= 0 and <= 100 ? state.BatteryLevel : null;
            if (percent == null && state.IsConnected && activeItem.BluetoothDeviceId != null)
                percent = activeItem.BatteryPercent;
            bool batteryChanged = activeItem.BatteryPercent != percent || activeItem.BatteryBand != state.BatteryBand;
            activeItem.BatteryPercent = percent;
            activeItem.BatteryBand = state.BatteryBand;
            bool connectionChanged = activeItem.IsConnected != state.IsConnected;
            if (connectionChanged)
            {
                activeItem.IsConnected = state.IsConnected;
                activeItem.IsActive = state.IsConnected;
                if (!state.IsConnected) ConnectionLost?.Invoke();
                ActiveDeviceChanged?.Invoke();
            }
            if (batteryChanged || connectionChanged) PeripheralsChanged?.Invoke();
        }

        LiveStateUpdated?.Invoke(LatestState);
    }

    public async Task ShutdownAsync()
    {
        _shuttingDown = true;
        await _deviceLock.WaitAsync();
        try
        {
            await SaveLocalProfilesAsync();
            await DisconnectActiveDeviceAsync();
        }
        finally
        {
            _deviceLock.Release();
        }
    }

    private void OnPacketLogged(string line)
    {
        var dq = App.MainWindowInstance?.DispatcherQueue;
        if (dq == null) return;
        dq.TryEnqueue(() =>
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

}
