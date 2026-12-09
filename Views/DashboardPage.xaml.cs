using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class DashboardPage : Page
{
    private bool _loading = true;

    public DashboardPage()
    {
        InitializeComponent();
        Loaded += (_, _) => BindData();
        App.DeviceManager.ActiveDeviceChanged += () => DispatcherQueue.TryEnqueue(BindData);
    }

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
            DeviceMetaText.Text = $"机型代号: {d.ModelCode} · VID: 0x{d.VendorId:X4} · PID: 0x{d.ProductId:X4} · UsagePage: 0x{d.UsagePage:X4} · 协议: {d.Protocol}";
            FirmwareText.Text = $"固件版本: {state.FirmwareVersion} · MAC: {state.MacAddress} · 连接方式: {d.Mode}";
        }

        ProfileCombo.SelectedIndex = Math.Clamp(profile.ProfileIndex, 0, 4);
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

    private async void DemoModelPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (DemoModelPicker.SelectedItem is ComboBoxItem item && item.Tag is string code)
        {
            await App.DeviceManager.SwitchDemoModelAsync(code);
            BindData();
        }
    }

    private async void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileCombo.SelectedIndex < 0) return;
        await App.DeviceManager.SelectProfileAsync(ProfileCombo.SelectedIndex);
        BindData();
    }

    private void ProfileNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        App.DeviceManager.ActiveProfile.Name = ProfileNameBox.Text;
    }

    private async void ReportRateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ReportRateCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int hz))
        {
            App.DeviceManager.ActiveProfile.ReportRateHz = hz;
            if (App.DeviceManager.ActiveDevice != null)
                await App.DeviceManager.ActiveDevice.ApplyReportRateAsync(hz);
        }
    }

    private void SleepTimeBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        App.DeviceManager.ActiveProfile.SleepTimeMinutes = (int)args.NewValue;
    }

    private void GlobalToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.DeviceManager.ActiveProfile.SmartStartStop = SmartStartToggle.IsOn;
        App.DeviceManager.ActiveProfile.SwitchLayoutABXY = SwitchLayoutToggle.IsOn;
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
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.ResetProfileAsync(idx);
        BindData();
        App.MainWindowInstance?.ShowToast("已重置", $"配置方案 {idx + 1} 已恢复出厂默认。", InfoBarSeverity.Informational);
    }
}
