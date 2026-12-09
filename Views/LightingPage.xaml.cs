using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.UI;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class LightingPage : Page
{
    private bool _loading = true;

    public LightingPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadData();
    }

    private void LoadData()
    {
        _loading = true;
        var l = App.DeviceManager.ActiveProfile.Lighting;
        LightEnableToggle.IsOn = l.Enabled;
        LightModeCombo.SelectedIndex = (int)l.Mode;
        BrightnessSlider.Value = l.Brightness;
        SpeedSlider.Value = l.Speed;
        RgbColorPicker.Color = Color.FromArgb(255, l.ColorR, l.ColorG, l.ColorB);

        var scr = App.DeviceManager.ActiveProfile.Screen;
        ScreenBriSlider.Value = scr.Brightness;
        ScreenTimeoutBox.Value = scr.ScreenTimeoutSeconds;
        _loading = false;
    }

    private void RgbColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_loading) return;
        var l = App.DeviceManager.ActiveProfile.Lighting;
        l.ColorR = args.NewColor.R;
        l.ColorG = args.NewColor.G;
        l.ColorB = args.NewColor.B;
    }

    private void LightOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.DeviceManager.ActiveProfile.Lighting.Enabled = LightEnableToggle.IsOn;
    }

    private void LightModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LightModeCombo.SelectedIndex < 0) return;
        App.DeviceManager.ActiveProfile.Lighting.Mode = (LightEffectMode)LightModeCombo.SelectedIndex;
    }

    private void LightSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        App.DeviceManager.ActiveProfile.Lighting.Brightness = (int)BrightnessSlider.Value;
        App.DeviceManager.ActiveProfile.Lighting.Speed = (int)SpeedSlider.Value;
    }

    private void Screen_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        App.DeviceManager.ActiveProfile.Screen.Brightness = (int)ScreenBriSlider.Value;
    }

    private void ScreenTimeout_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        App.DeviceManager.ActiveProfile.Screen.ScreenTimeoutSeconds = (int)args.NewValue;
    }

    private async void ApplyLighting_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeviceManager.ActiveDevice != null)
        {
            await App.DeviceManager.ActiveDevice.ApplyLightingAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("灯效已更新", "RGB 模式、色彩与亮度已同步至手柄。", InfoBarSeverity.Success);
        }
    }
}
