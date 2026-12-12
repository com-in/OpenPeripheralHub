using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OpenPeripheralHub.Models;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OpenPeripheralHub.Views;

public sealed partial class DashboardPage : Page
{
    private bool _loading = true;
    private bool _syncing;

    public DashboardPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.ActiveDeviceChanged += OnActiveDeviceChanged;
        App.DeviceManager.ActiveProfileChanged += BindData;
        App.DeviceManager.LiveStateUpdated += UpdateBattery;
        BindData();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.ActiveDeviceChanged -= OnActiveDeviceChanged;
        App.DeviceManager.ActiveProfileChanged -= BindData;
        App.DeviceManager.LiveStateUpdated -= UpdateBattery;
    }

    private void OnActiveDeviceChanged() => BindData();

    private void BindData()
    {
        _loading = true;
        var dev = App.DeviceManager.ActiveDevice;
        var state = App.DeviceManager.LatestState;
        var profile = App.DeviceManager.ActiveProfile;
        bool canWriteHardware = dev is { IsConnected: true, SupportsHardwareConfig: true };
        SyncProfileButton.Visibility = canWriteHardware ? Visibility.Visible : Visibility.Collapsed;
        SyncProfileButton.IsEnabled = canWriteHardware && !_syncing;
        HardwareSettingsCard.Visibility = canWriteHardware ? Visibility.Visible : Visibility.Collapsed;
        ProfileModeText.Text = canWriteHardware
            ? "方案保存在本机，可同步到手柄。"
            : "本地方案可用于应用内调校与诊断。当前通道不支持板载写入。";

        if (dev != null)
        {
            var d = dev.Descriptor;
            DeviceNameText.Text = dev.IsConnected ? d.DisplayName : $"{d.DisplayName} · 已断开";
            DeviceMetaText.Text = $"VID: 0x{d.VendorId:X4} · PID: 0x{d.ProductId:X4} · UsagePage: 0x{d.UsagePage:X4} · 协议: {d.Protocol}";
            FirmwareText.Text = string.IsNullOrWhiteSpace(state.FirmwareVersion)
                ? $"连接方式：{d.Mode}" : $"{state.FirmwareVersion} · {d.Mode}";
            DeviceHeroIcon.Glyph = d.Mode == ConnectionMode.Bluetooth ? "\uE702" : "\uE7FC";

            CapabilityTagsPanel.Children.Clear();
            AddCapabilityTag($"{d.MaxReportRateHz} Hz");
            if (d.Mode == ConnectionMode.Bluetooth) AddCapabilityTag("蓝牙连接");
            if (d.HasRgb) AddCapabilityTag("RGB 灯效");
            if (d.HasScreen) AddCapabilityTag("内置彩屏");
            if (d.HasMotion) AddCapabilityTag("6轴体感");
            if (d.HasTriggerMotors) AddCapabilityTag("扳机马达");
            if (d.HasBackButtons) AddCapabilityTag("自定义背键");
        }
        else
        {
            DeviceNameText.Text = "未连接手柄";
            DeviceMetaText.Text = "请插入有线/无线手柄，或在主页添加并连接蓝牙手柄";
            FirmwareText.Text = "";
            DeviceHeroIcon.Glyph = "\uE7FC";
            CapabilityTagsPanel.Children.Clear();
        }
        UpdateBattery(state);

        RefreshProfileComboLabels();
        ProfileCombo.SelectedIndex = Math.Clamp(profile.ProfileIndex, 0, App.DeviceManager.Profiles.Count - 1);
        ProfileNameBox.Text = profile.Name;
        SleepTimeBox.Value = profile.SleepTimeMinutes;
        SmartStartToggle.IsOn = profile.SmartStartStop;
        SwitchLayoutToggle.IsOn = profile.SwitchLayoutABXY;

        ReportRateCombo.SelectedIndex = -1;
        for (int i = 0; i < ReportRateCombo.Items.Count; i++)
        {
            if (ReportRateCombo.Items[i] is ComboBoxItem item && item.Tag?.ToString() == profile.ReportRateHz.ToString())
            {
                ReportRateCombo.SelectedIndex = i;
                break;
            }
        }
        _loading = false;
    }

    private void UpdateBattery(GamepadLiveState state)
    {
        string battery = PeripheralItem.FormatBattery(state.BatteryLevel, state.BatteryBand);
        var visibility = state.IsConnected && battery != "—" ? Visibility.Visible : Visibility.Collapsed;
        if (ControllerBatteryText.Visibility != visibility) ControllerBatteryText.Visibility = visibility;
        if (visibility == Visibility.Collapsed) return;
        string text = $"电量 {battery}{(state.ChargeState == 1 ? " · 充电中" : "")}";
        if (ControllerBatteryText.Text != text) ControllerBatteryText.Text = text;
    }

    private void AddCapabilityTag(string text)
    {
        CapabilityTagsPanel.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = text, FontSize = 11.5 }
        });
    }

    private void BackToHome_Click(object sender, RoutedEventArgs e)
    {
        App.MainWindowInstance?.NavigateToTag("Home:Gamepad");
    }

    private async void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileCombo.SelectedIndex < 0) return;
        int index = ProfileCombo.SelectedIndex;
        ProfileCombo.IsEnabled = false;
        try { await App.DeviceManager.SelectProfileAsync(index); }
        finally
        {
            ProfileCombo.IsEnabled = true;
            if (IsLoaded && ProfileCombo.SelectedIndex != App.DeviceManager.ActiveProfile.ProfileIndex)
                BindData();
        }
    }

    private void RefreshProfileComboLabels()
    {
        for (int i = 0; i < ProfileCombo.Items.Count && i < App.DeviceManager.Profiles.Count; i++)
        {
            if (ProfileCombo.Items[i] is ComboBoxItem item)
                item.Content = App.DeviceManager.Profiles[i].Name;
        }
    }

    private async void ProfileNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        string name = string.IsNullOrWhiteSpace(ProfileNameBox.Text)
            ? $"配置方案 {App.DeviceManager.ActiveProfile.ProfileIndex + 1}"
            : ProfileNameBox.Text;
        App.DeviceManager.ActiveProfile.Name = name;
        RefreshProfileComboLabels();
        await App.DeviceManager.SaveLocalProfilesAsync();
    }

    private async void ReportRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ReportRateCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int hz))
        {
            App.DeviceManager.ActiveProfile.ReportRateHz = hz;
            await App.DeviceManager.SaveLocalProfilesAsync();
        }
    }

    private async void SleepTimeBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        App.DeviceManager.ActiveProfile.SleepTimeMinutes = (int)args.NewValue;
        await App.DeviceManager.SaveLocalProfilesAsync();
    }

    private async void GlobalToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.DeviceManager.ActiveProfile.SmartStartStop = SmartStartToggle.IsOn;
        App.DeviceManager.ActiveProfile.SwitchLayoutABXY = SwitchLayoutToggle.IsOn;
        await App.DeviceManager.SaveLocalProfilesAsync();
    }

    private async void SyncProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        SyncProfileButton.IsEnabled = false;
        try
        {
            await App.DeviceManager.ApplyActiveProfileAsync(async (dev, profile) =>
            {
                if (dev is not { SupportsHardwareConfig: true })
                {
                    App.MainWindowInstance?.ShowToast("方案已保存在本地", "请连接支持板载配置的手柄后再同步。", InfoBarSeverity.Warning);
                    return;
                }
                if (await dev.SaveProfileAsync(profile))
                    App.MainWindowInstance?.ShowToast("方案已发送", $"已向 {dev.Descriptor.DisplayName} 发送 [{profile.Name}]。", InfoBarSeverity.Success);
                else
                    App.MainWindowInstance?.ShowToast("板载配置发送失败", "方案已保存到本地。请检查设备连接和诊断日志。", InfoBarSeverity.Error);
            });
        }
        finally
        {
            _syncing = false;
            SyncProfileButton.IsEnabled = App.DeviceManager.ActiveDevice is { IsConnected: true, SupportsHardwareConfig: true };
        }
    }

    private async void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var destination = App.DeviceManager.ActiveProfile;
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        if (App.MainWindowInstance != null)
        {
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        }
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;

        var imported = await App.ProfileStorage.ImportProfileAsync(file.Path);
        if (imported == null)
        {
            App.MainWindowInstance?.ShowToast("导入失败", "所选 JSON 文件格式无效。", InfoBarSeverity.Error);
            return;
        }

        if (App.DeviceManager.ActiveProfile != destination)
        {
            App.MainWindowInstance?.ShowToast("导入已取消", "选中的设备或方案已切换。", InfoBarSeverity.Warning);
            return;
        }
        if (!await App.DeviceManager.ReplaceActiveProfileAsync(destination, imported)) return;
        App.MainWindowInstance?.ShowToast("方案已导入", $"已导入 [{imported.Name}] 至当前槽位。", InfoBarSeverity.Success);
    }

    private async void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = await App.ProfileStorage.ExportProfileAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("方案已导出", $"保存路径: {path}", InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            App.MainWindowInstance?.ShowToast("导出失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void ResetProfile_Click(object sender, RoutedEventArgs e)
    {
        var current = App.DeviceManager.ActiveProfile;
        var dialog = new ContentDialog
        {
            Title = "重置当前方案",
            Content = $"将 [{current.Name}] 恢复为默认设置？",
            PrimaryButtonText = "重置",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        int idx = current.ProfileIndex;
        var replacement = new GamepadProfile { Name = idx == 4 ? "Shift 扩展层" : $"配置方案 {idx + 1}" };
        if (await App.DeviceManager.ReplaceActiveProfileAsync(current, replacement, resetHardware: true))
            App.MainWindowInstance?.ShowToast("方案已重置", $"[{replacement.Name}] 已恢复默认设置并保存到本地。", InfoBarSeverity.Informational);
    }
}
