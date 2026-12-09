using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace OpenPeripheralHub.Views;

public sealed partial class MotorsPage : Page
{
    private bool _loading = true;

    public MotorsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadData();
    }

    private void LoadData()
    {
        _loading = true;
        var m = App.DeviceManager.ActiveProfile.Motors;
        LeftGripSlider.Value = m.LeftGripLevel;
        RightGripSlider.Value = m.RightGripLevel;
        LeftTriggerMotorSlider.Value = m.LeftTriggerLevel;
        RightTriggerMotorSlider.Value = m.RightTriggerLevel;
        _loading = false;
    }

    private void Motor_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        var m = App.DeviceManager.ActiveProfile.Motors;
        m.LeftGripLevel = (int)LeftGripSlider.Value;
        m.RightGripLevel = (int)RightGripSlider.Value;
        m.LeftTriggerLevel = (int)LeftTriggerMotorSlider.Value;
        m.RightTriggerLevel = (int)RightTriggerMotorSlider.Value;
    }

    private async void ApplyMotors_Click(object sender, RoutedEventArgs e)
    {
        await App.DeviceManager.SaveLocalProfilesAsync();
        var dev = App.DeviceManager.ActiveDevice;
        if (dev != null && dev.SupportsHardwareConfig)
        {
            await dev.ApplyMotorsAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("马达强度已应用", "四通道震动强度配置已写入手柄。", InfoBarSeverity.Success);
        }
        else if (dev != null)
        {
            App.MainWindowInstance?.ShowToast("马达强度已保存", $"已保存至本地方案（{dev.Descriptor.DisplayName} 支持震动测试，当前通道不支持板载档位写入）。", InfoBarSeverity.Informational);
        }
        else
        {
            App.MainWindowInstance?.ShowToast("马达强度已保存", "当前未连接手柄，设置已保存至本地方案。", InfoBarSeverity.Warning);
        }
    }

    private async void TestLeft_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(200, 0, 500);
        else
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先在主页连接手柄后再测试震动。", InfoBarSeverity.Warning);
    }

    private async void TestRight_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(0, 200, 500);
        else
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先在主页连接手柄后再测试震动。", InfoBarSeverity.Warning);
    }

    private async void TestBoth_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(255, 255, 600);
        else
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先在主页连接手柄后再测试震动。", InfoBarSeverity.Warning);
    }
}
