using System;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Views;
using Windows.Graphics;

namespace OpenPeripheralHub;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        try
        {
            AppWindow.Resize(new SizeInt32(1260, 820));
        }
        catch { }

        App.DeviceManager.ActiveDeviceChanged += UpdateHeader;
        App.DeviceManager.LiveStateUpdated += OnLiveStateUpdated;

        NavView.SelectedItem = NavView.MenuItems[0];
        ContentFrame.Navigate(typeof(HomePage));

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
                BatteryBadgeText.Text = "--%";
                StatusDot.Fill = new SolidColorBrush(ColorHelper.FromArgb(255, 196, 127, 23));
                return;
            }

            string modeLabel = dev.Descriptor.Mode switch
            {
                ConnectionMode.Bluetooth => "蓝牙",
                ConnectionMode.Wireless => "无线",
                ConnectionMode.Wired => "USB",
                ConnectionMode.XInput => "XInput",
                _ => "HID"
            };
            DeviceBadgeText.Text = $"{dev.Descriptor.DisplayName} · {modeLabel}";

            StatusDot.Fill = dev.Descriptor.Mode switch
            {
                ConnectionMode.Bluetooth => new SolidColorBrush(ColorHelper.FromArgb(255, 0, 120, 215)),
                _ => new SolidColorBrush(ColorHelper.FromArgb(255, 16, 137, 62))
            };
        });
    }

    private void OnLiveStateUpdated(GamepadLiveState state)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            string charge = state.ChargeState == 1 ? " ⚡" : "";
            BatteryBadgeText.Text = $"{state.BatteryLevel}%{charge}";
        });
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string tag) return;
        NavigatePageOnly(tag);
    }

    public void NavigateToTag(string tag)
    {
        if (TrySelectNavItem(NavView.MenuItems, tag))
            return;
        NavigatePageOnly(tag);
    }

    private bool TrySelectNavItem(System.Collections.Generic.IList<object> items, string tag)
    {
        foreach (var item in items)
        {
            if (item is NavigationViewItem navItem)
            {
                if (navItem.Tag as string == tag)
                {
                    NavView.SelectedItem = navItem;
                    return true;
                }
                if (navItem.MenuItems.Count > 0 && TrySelectNavItem(navItem.MenuItems, tag))
                {
                    navItem.IsExpanded = true;
                    return true;
                }
            }
        }
        return false;
    }

    private void NavigatePageOnly(string tag)
    {
        if (tag == "Home" || tag.StartsWith("Home:", StringComparison.Ordinal))
        {
            string filter = tag.StartsWith("Home:", StringComparison.Ordinal) ? tag["Home:".Length..] : "All";
            if (ContentFrame.Content is HomePage existingHome)
            {
                existingHome.ApplyFilter(filter);
                return;
            }
            ContentFrame.Navigate(typeof(HomePage), filter, new EntranceNavigationTransitionInfo());
            return;
        }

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
            _ => typeof(HomePage)
        };
        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType, null, new EntranceNavigationTransitionInfo());
        }
    }

    private async void SaveToHardwareButton_Click(object sender, RoutedEventArgs e)
    {
        await App.DeviceManager.SaveLocalProfilesAsync();
        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null)
        {
            ShowToast("配置已保存到本地", $"当前未连接手柄，[{App.DeviceManager.ActiveProfile.Name}] 已本地保存，连接设备后可同步写入。", InfoBarSeverity.Warning);
            return;
        }
        await dev.SaveProfileAsync(App.DeviceManager.ActiveProfile);
        if (dev.SupportsHardwareConfig)
            ShowToast("配置已写入", $"已将 [{App.DeviceManager.ActiveProfile.Name}] 同步至 {dev.Descriptor.DisplayName}。", InfoBarSeverity.Success);
        else
            ShowToast("配置已保存至本地", $"{dev.Descriptor.DisplayName} 当前通过标准 {dev.Descriptor.Mode} 通道连接，不支持写入私有板载配置，已保存在本地方案中。", InfoBarSeverity.Informational);
    }

    private async void RescanButton_Click(object sender, RoutedEventArgs e)
    {
        await App.DeviceManager.ScanAndConnectAsync();
        ShowToast("设备扫描完成", $"共发现 {App.DeviceManager.AllPeripherals.Count} 台外设，当前设备：{App.DeviceManager.ActiveDevice?.Descriptor.DisplayName}", InfoBarSeverity.Informational);
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        var current = RootGrid.ActualTheme;
        if (current == ElementTheme.Dark)
        {
            RootGrid.RequestedTheme = ElementTheme.Light;
            ThemeToggleIcon.Glyph = "\uE708";
        }
        else
        {
            RootGrid.RequestedTheme = ElementTheme.Dark;
            ThemeToggleIcon.Glyph = "\uE706";
        }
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
