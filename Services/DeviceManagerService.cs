using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Protocols;

namespace OpenPeripheralHub.Services;

public sealed class DeviceManagerService
{
    public ObservableCollection<IGamepadProtocol> DiscoveredDevices { get; } = new();
    public ObservableCollection<string> PacketLogs { get; } = new();
    public ObservableCollection<GamepadProfile> Profiles { get; } = new();

    public IGamepadProtocol? ActiveDevice { get; private set; }
    public GamepadProfile ActiveProfile { get; private set; }
    public GamepadLiveState LatestState { get; private set; } = new();
    public DfuUpgradeService DfuService { get; } = new();

    public event Action? ActiveDeviceChanged;
    public event Action? ActiveProfileChanged;
    public event Action<GamepadLiveState>? LiveStateUpdated;

    public DeviceManagerService()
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
        ActiveProfile = Profiles[0];
    }

    public async Task ScanAndConnectAsync()
    {
        var matched = new List<IGamepadProtocol>();

        var hidDevices = Win32HidTransport.EnumerateDevices(DeviceCatalog.GameSirVid);
        foreach (var hid in hidDevices)
        {
            var desc = DeviceCatalog.Match(hid.VendorId, hid.ProductId, hid.UsagePage);
            if (desc == null) continue;

            if (matched.Any(m => m.Descriptor.ProductId == desc.ProductId && m.Descriptor.UsagePage == desc.UsagePage))
                continue;

            IGamepadProtocol proto = desc.Protocol switch
            {
                ProtocolFamily.StandardHid0F => new StandardHidProtocol(desc, hid),
                ProtocolFamily.C3HidFF7A => new C3HidProtocol(desc, hid),
                ProtocolFamily.GsPc3Hid => new GsPc3HidProtocol(desc, hid),
                _ => new VirtualDemoProtocol(desc)
            };
            matched.Add(proto);
        }

        foreach (uint slot in GenericXInputProtocol.EnumerateConnectedSlots())
        {
            matched.Add(new GenericXInputProtocol(slot));
        }

        if (matched.Count == 0)
        {
            matched.Add(new VirtualDemoProtocol(DeviceCatalog.CreateDemoDescriptor("C2")));
        }

        DiscoveredDevices.Clear();
        foreach (var dev in matched)
            DiscoveredDevices.Add(dev);

        await SelectDeviceAsync(DiscoveredDevices[0]);
    }

    public async Task SwitchDemoModelAsync(string modelCode)
    {
        var demo = new VirtualDemoProtocol(DeviceCatalog.CreateDemoDescriptor(modelCode));
        DiscoveredDevices.Add(demo);
        await SelectDeviceAsync(demo);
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
        ActiveDeviceChanged?.Invoke();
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
}
