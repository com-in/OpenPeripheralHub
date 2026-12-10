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
        Loaded += (_, _) =>
        {
            App.DeviceManager.ActiveProfileChanged += LoadData;
            LoadData();
        };
        Unloaded += (_, _) => App.DeviceManager.ActiveProfileChanged -= LoadData;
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
        await App.DeviceManager.ApplyProfileSectionAsync("马达设置", (dev, profile) => dev.ApplyMotorsAsync(profile));
    }

    private async void TestLeft_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
        {
            var (l, _) = Services.GamepadSignalProcessor.ScaleVibration(255, 0, App.DeviceManager.ActiveProfile.Motors);
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(l, 0, 500);
        }
        else
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先在主页连接手柄后再测试震动。", InfoBarSeverity.Warning);
    }

    private async void TestRight_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
        {
            var (_, r) = Services.GamepadSignalProcessor.ScaleVibration(0, 255, App.DeviceManager.ActiveProfile.Motors);
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(0, r, 500);
        }
        else
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先在主页连接手柄后再测试震动。", InfoBarSeverity.Warning);
    }

    private async void TestBoth_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
        {
            var (l, r) = Services.GamepadSignalProcessor.ScaleVibration(255, 255, App.DeviceManager.ActiveProfile.Motors);
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(l, r, 600);
        }
        else
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先在主页连接手柄后再测试震动。", InfoBarSeverity.Warning);
    }
}
