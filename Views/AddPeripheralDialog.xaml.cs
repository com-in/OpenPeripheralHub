using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using OpenPeripheralHub.Services;
using Windows.System;

namespace OpenPeripheralHub.Views;

public sealed partial class AddPeripheralDialog : ContentDialog
{
    private IDisposable? _scanSession;
    private readonly List<BluetoothGamepadInfo> _nearbyDevices = new();

    public AddPeripheralDialog()
    {
        InitializeComponent();
        Opened += async (_, _) => await LoadPairedBluetoothAsync();
        Closed += (_, _) => StopNearbyScan();
    }

    private async System.Threading.Tasks.Task LoadPairedBluetoothAsync()
    {
        PairedBtList.Children.Clear();
        PairedBtList.Children.Add(new TextBlock
        {
            Text = "正在读取 Windows 已配对蓝牙设备...",
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        });

        bool gamepadsOnly = GamepadOnlyCheck.IsChecked ?? true;
        var paired = await App.DeviceManager.BluetoothDiscovery.GetPairedBluetoothGamepadsAsync(includeAllPaired: !gamepadsOnly);

        PairedBtList.Children.Clear();
        if (paired.Count == 0)
        {
            PairedBtList.Children.Add(new TextBlock
            {
                Text = "未检测到已配对的蓝牙手柄。",
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
            return;
        }

        foreach (var bt in paired)
        {
            PairedBtList.Children.Add(BuildBluetoothRow(bt, isPaired: true));
        }
    }

    private void ScanBtButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scanSession != null)
        {
            StopNearbyScan();
            BtStatusText.Text = "已停止扫描附近蓝牙设备。";
            return;
        }

        _nearbyDevices.Clear();
        NearbyBtList.Children.Clear();
        ScanBtButton.Content = "停止扫描";
        BtScanRing.Visibility = Visibility.Visible;
        BtScanRing.IsActive = true;

        _scanSession = App.DeviceManager.BluetoothDiscovery.StartNearbyScan(
            onFound: dev =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_nearbyDevices.Any(d => d.DeviceId == dev.DeviceId ||
                        (!string.IsNullOrEmpty(d.MacAddress) && d.MacAddress == dev.MacAddress)))
                        return;

                    _nearbyDevices.Add(dev);
                    RenderNearbyList();
                });
            },
            onStatus: msg => DispatcherQueue.TryEnqueue(() => BtStatusText.Text = msg));
    }

    private void StopNearbyScan()
    {
        _scanSession?.Dispose();
        _scanSession = null;
        ScanBtButton.Content = "扫描附近蓝牙";
        BtScanRing.IsActive = false;
        BtScanRing.Visibility = Visibility.Collapsed;
    }

    private void RenderNearbyList()
    {
        bool gamepadsOnly = GamepadOnlyCheck.IsChecked ?? true;
        var list = gamepadsOnly
            ? _nearbyDevices.Where(d => d.LooksLikeGamepad).ToList()
            : _nearbyDevices.ToList();

        NearbyBtList.Children.Clear();
        if (list.Count == 0)
        {
            NearbyBtList.Children.Add(new TextBlock
            {
                Text = _scanSession != null ? "正在搜索附近的蓝牙手柄..." : "未发现附近蓝牙设备。",
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
            return;
        }

        foreach (var bt in list)
        {
            NearbyBtList.Children.Add(BuildBluetoothRow(bt, isPaired: false));
        }
    }

    private Border BuildBluetoothRow(BluetoothGamepadInfo bt, bool isPaired)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1)
        };

        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new FontIcon
        {
            Glyph = bt.LooksLikeGamepad ? "\uE7FC" : "\uE702",
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var infoStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        infoStack.Children.Add(new TextBlock { Text = bt.Name, FontSize = 13.5 });
        string mode = bt.IsBle ? "BLE" : "Classic BT";
        string status = isPaired ? (bt.IsConnected ? "已连接" : "已配对") : "可配对";
        string mac = string.IsNullOrEmpty(bt.MacAddress) ? "" : $" · {bt.MacAddress}";
        string bat = bt.BatteryLevel.HasValue ? $" · 电量 {bt.BatteryLevel.Value}%" : "";
        infoStack.Children.Add(new TextBlock
        {
            Text = $"{mode} · {status}{mac}{bat}",
            FontSize = 11.5,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        });
        Grid.SetColumn(infoStack, 1);
        grid.Children.Add(infoStack);

        var actionBtn = new Button
        {
            Content = isPaired ? "接入主页" : "配对并添加",
            VerticalAlignment = VerticalAlignment.Center
        };
        actionBtn.Click += async (_, _) =>
        {
            actionBtn.IsEnabled = false;
            if (!isPaired)
            {
                actionBtn.Content = "配对中...";
                var (ok, msg) = await App.DeviceManager.BluetoothDiscovery.PairDeviceAsync(bt.DeviceId);
                BtStatusText.Text = msg;
                if (!ok)
                {
                    actionBtn.Content = "重试配对";
                    actionBtn.IsEnabled = true;
                    return;
                }
            }
            else if (!bt.IsConnected)
            {
                actionBtn.Content = "连接中...";
                _ = await App.DeviceManager.BluetoothDiscovery.TryWakeOrConnectAsync(bt.DeviceId, bt.IsBle);
            }

            var (connected, _) = await App.DeviceManager.AddBluetoothGamepadAsync(bt);
            if (connected)
            {
                App.MainWindowInstance?.ShowToast("蓝牙手柄已连接", $"已接入并激活 {bt.Name}。", InfoBarSeverity.Success);
                Hide();
            }
            else
            {
                BtStatusText.Text = $"{bt.Name} 已加入列表，但当前处于休眠/未连接状态，请按手柄 Home/电源键唤醒后点击“刷新扫描”。";
                actionBtn.Content = "重试连接";
                actionBtn.IsEnabled = true;
            }
        };
        Grid.SetColumn(actionBtn, 2);
        grid.Children.Add(actionBtn);

        border.Child = grid;
        return border;
    }

    private async void GamepadOnlyCheck_Click(object sender, RoutedEventArgs e)
    {
        await LoadPairedBluetoothAsync();
        RenderNearbyList();
    }

    private async void OpenSystemBt_Click(object sender, RoutedEventArgs e)
    {
        await Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));
    }

    private async void RescanWiredBtn_Click(object sender, RoutedEventArgs e)
    {
        RescanWiredBtn.IsEnabled = false;
        WiredScanStatusText.Text = "正在扫描所有 USB HID、2.4G、蓝牙与 XInput 设备...";
        try
        {
            await App.DeviceManager.ScanAndConnectAsync();
            WiredScanStatusText.Text = $"扫描完成！共发现 {App.DeviceManager.AllPeripherals.Count} 台外设，当前激活：{App.DeviceManager.ActiveDevice?.Descriptor.DisplayName}。";
        }
        finally
        {
            RescanWiredBtn.IsEnabled = true;
        }
    }
}
