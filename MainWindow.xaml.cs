using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Views;

namespace OpenPeripheralHub;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        App.DeviceManager.ActiveDeviceChanged += UpdateHeader;
        App.DeviceManager.LiveStateUpdated += OnLiveStateUpdated;

        NavView.SelectedItem = NavView.MenuItems[0];
        ContentFrame.Navigate(typeof(DashboardPage));

        _ = InitializeDevicesAsync();
    }

    private async System.Threading.Tasks.Task InitializeDevicesAsync()
    {
        await App.DeviceManager.ScanAndConnectAsync();
        UpdateHeader();
    }

    private void UpdateHeader()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var dev = App.DeviceManager.ActiveDevice;
            if (dev == null)
            {
                DeviceBadgeText.Text = "未连接设备";
                return;
            }
            DeviceBadgeText.Text = $"{dev.Descriptor.DisplayName} · {dev.Descriptor.Protocol}";
        });
    }

    private void OnLiveStateUpdated(GamepadLiveState state)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            string charge = state.ChargeState == 1 ? " ⚡" : "";
            BatteryBadgeText.Text = $"电量: {state.BatteryLevel}%{charge}";
        });
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string tag) return;
        Type pageType = tag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Mapping" => typeof(MappingPage),
            "Sticks" => typeof(SticksPage),
            "Triggers" => typeof(TriggersPage),
            "Motors" => typeof(MotorsPage),
            "Lighting" => typeof(LightingPage),
            "Motion" => typeof(MotionPage),
            "Macro" => typeof(MacroPage),
            "DiagnosticsDfu" => typeof(DiagnosticsDfuPage),
            _ => typeof(DashboardPage)
        };
        ContentFrame.Navigate(pageType);
    }

    private async void SaveToHardwareButton_Click(object sender, RoutedEventArgs e)
    {
        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null) return;
        await dev.SaveProfileAsync(App.DeviceManager.ActiveProfile);
        ShowToast("配置已写入", $"已将 [{App.DeviceManager.ActiveProfile.Name}] 同步至 {dev.Descriptor.DisplayName}。", InfoBarSeverity.Success);
    }

    private async void RescanButton_Click(object sender, RoutedEventArgs e)
    {
        await App.DeviceManager.ScanAndConnectAsync();
        ShowToast("设备扫描完成", $"当前设备：{App.DeviceManager.ActiveDevice?.Descriptor.DisplayName}", InfoBarSeverity.Informational);
    }

    public void ShowToast(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            StatusToast.Title = title;
            StatusToast.Message = message;
            StatusToast.Severity = severity;
            StatusToast.IsOpen = true;
        });
    }
}
