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

    public DashboardPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.ActiveDeviceChanged += OnActiveDeviceChanged;
        BindData();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.ActiveDeviceChanged -= OnActiveDeviceChanged;
    }

    private void OnActiveDeviceChanged() => DispatcherQueue.TryEnqueue(BindData);

    private void BindData()
    {
        _loading = true;
        var dev = App.DeviceManager.ActiveDevice;
        var state = App.DeviceManager.LatestState;
        var profile = App.DeviceManager.ActiveProfile;

        if (dev != null)
        {
            var d = dev.Descriptor;
            DeviceNameText.Text = d.DisplayName;
            DeviceMetaText.Text = $"VID: 0x{d.VendorId:X4} · PID: 0x{d.ProductId:X4} · UsagePage: 0x{d.UsagePage:X4} · 协议: {d.Protocol}";
            FirmwareText.Text = $"固件版本: {state.FirmwareVersion} · 地址: {state.MacAddress} · 连接方式: {d.Mode}";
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
            FirmwareText.Text = "固件版本: -- · 地址: --";
            DeviceHeroIcon.Glyph = "\uE7FC";
            CapabilityTagsPanel.Children.Clear();
        }

        RefreshProfileComboLabels();
        ProfileCombo.SelectedIndex = Math.Clamp(profile.ProfileIndex, 0, App.DeviceManager.Profiles.Count - 1);
        ProfileNameBox.Text = profile.Name;
        SleepTimeBox.Value = profile.SleepTimeMinutes;
        SmartStartToggle.IsOn = profile.SmartStartStop;
        SwitchLayoutToggle.IsOn = profile.SwitchLayoutABXY;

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
        App.MainWindowInstance?.NavigateToTag("Home");
    }

    private async void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileCombo.SelectedIndex < 0) return;
        await App.DeviceManager.SelectProfileAsync(ProfileCombo.SelectedIndex);
        BindData();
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
            var dev = App.DeviceManager.ActiveDevice;
            if (dev != null && dev.SupportsHardwareConfig)
            {
                await dev.ApplyReportRateAsync(hz);
                App.MainWindowInstance?.ShowToast("回报率已更新", $"已将回报率设置为 {hz} Hz。", InfoBarSeverity.Success);
            }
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

    private async void ApplyGlobalParams_Click(object sender, RoutedEventArgs e)
    {
        await App.DeviceManager.SaveLocalProfilesAsync();
        var dev = App.DeviceManager.ActiveDevice;
        if (dev != null && dev.SupportsHardwareConfig)
        {
            await dev.SaveProfileAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("全局参数已应用", $"回报率、休眠时间与按键布局已同步至 {dev.Descriptor.DisplayName}。", InfoBarSeverity.Success);
        }
        else if (dev != null)
        {
            App.MainWindowInstance?.ShowToast("全局参数已保存", $"已保存至本地方案（{dev.Descriptor.DisplayName} 当前通道不支持写入私有板载配置）。", InfoBarSeverity.Informational);
        }
        else
        {
            App.MainWindowInstance?.ShowToast("全局参数已保存", "当前未连接手柄，设置已保存至本地方案。", InfoBarSeverity.Warning);
        }
    }

    private async void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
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

        int idx = App.DeviceManager.ActiveProfile.ProfileIndex;
        imported.ProfileIndex = idx;
        App.DeviceManager.Profiles[idx] = imported;
        await App.DeviceManager.SelectProfileAsync(idx);
        await App.DeviceManager.SaveLocalProfilesAsync();
        BindData();
        App.MainWindowInstance?.ShowToast("方案已导入", $"已导入 [{imported.Name}] 至当前槽位。", InfoBarSeverity.Success);
    }

    private async void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        string path = await App.ProfileStorage.ExportProfileAsync(App.DeviceManager.ActiveProfile);
        App.MainWindowInstance?.ShowToast("方案已导出", $"保存路径: {path}", InfoBarSeverity.Success);
    }

    private async void ResetProfile_Click(object sender, RoutedEventArgs e)
    {
        int idx = App.DeviceManager.ActiveProfile.ProfileIndex;
        App.DeviceManager.Profiles[idx] = new GamepadProfile { ProfileIndex = idx, Name = $"配置方案 {idx + 1}" };
        await App.DeviceManager.SelectProfileAsync(idx);
        await App.DeviceManager.SaveLocalProfilesAsync();
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.ResetProfileAsync(idx);
        BindData();
        App.MainWindowInstance?.ShowToast("已重置", $"配置方案 {idx + 1} 已恢复出厂默认。", InfoBarSeverity.Informational);
    }
}
