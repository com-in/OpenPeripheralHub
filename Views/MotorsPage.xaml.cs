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
        if (App.DeviceManager.ActiveDevice != null)
        {
            await App.DeviceManager.ActiveDevice.ApplyMotorsAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("马达强度已应用", "四通道震动强度配置已写入手柄。", InfoBarSeverity.Success);
        }
    }

    private async void TestLeft_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(200, 0, 500);
    }

    private async void TestRight_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(0, 200, 500);
    }

    private async void TestBoth_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
            await App.DeviceManager.ActiveDevice.TestVibrationAsync(255, 255, 600);
    }
}
