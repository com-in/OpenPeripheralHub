using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class LightingPage : Page
{
    private bool _loading = true;

    public LightingPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.ActiveDeviceChanged += OnContextChanged;
        App.DeviceManager.ActiveProfileChanged += OnContextChanged;
        LoadData();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.ActiveDeviceChanged -= OnContextChanged;
        App.DeviceManager.ActiveProfileChanged -= OnContextChanged;
    }

    private void OnContextChanged() => DispatcherQueue.TryEnqueue(LoadData);

    private void LoadData()
    {
        _loading = true;
        var l = App.DeviceManager.ActiveProfile.Lighting;
        bool effectiveEnabled = l.Enabled && l.Mode != LightEffectMode.Disabled;
        LightEnableToggle.IsOn = effectiveEnabled;
        LightModeCombo.SelectedIndex = (int)l.Mode;
        BrightnessSlider.Value = l.Brightness;
        SpeedSlider.Value = l.Speed;
        var color = Color.FromArgb(255, l.ColorR, l.ColorG, l.ColorB);
        RgbColorPicker.Color = color;
        UpdateColorPreview(color);
        UpdateLightControlsState(effectiveEnabled);

        var scr = App.DeviceManager.ActiveProfile.Screen;
        ScreenBriSlider.Value = scr.Brightness;
        ScreenTimeoutBox.Value = scr.ScreenTimeoutSeconds;

        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null)
        {
            RgbCapabilityInfoBar.Title = "未连接手柄";
            RgbCapabilityInfoBar.Message = "当前编辑的灯效参数将保存在本地方案中，连接支持 RGB 的 HID 手柄后可一键写入。";
            RgbCapabilityInfoBar.IsOpen = true;
            ScreenCard.Visibility = Visibility.Visible;
        }
        else if (!dev.SupportsHardwareConfig || !dev.Descriptor.HasRgb)
        {
            RgbCapabilityInfoBar.Title = "当前设备通道不支持硬件 RGB 控制";
            RgbCapabilityInfoBar.Message = $"{dev.Descriptor.DisplayName} ({dev.Descriptor.Protocol}) 未暴露厂商 HID 灯光配置接口，更改将保存在本地方案中。";
            RgbCapabilityInfoBar.IsOpen = true;
            ScreenCard.Visibility = dev.Descriptor.HasScreen ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            RgbCapabilityInfoBar.IsOpen = false;
            ScreenCard.Visibility = dev.Descriptor.HasScreen ? Visibility.Visible : Visibility.Collapsed;
        }

        _loading = false;
    }

    private void UpdateColorPreview(Color c)
    {
        ColorPreviewSwatch.Background = new SolidColorBrush(c);
        ColorHexText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private void UpdateLightControlsState(bool enabled)
    {
        RgbColorPicker.IsEnabled = enabled;
        BrightnessSlider.IsEnabled = enabled;
        SpeedSlider.IsEnabled = enabled;
    }

    private void RgbColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        UpdateColorPreview(args.NewColor);
        if (_loading) return;
        var l = App.DeviceManager.ActiveProfile.Lighting;
        l.ColorR = args.NewColor.R;
        l.ColorG = args.NewColor.G;
        l.ColorB = args.NewColor.B;
    }

    private void LightOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _loading = true;
        var l = App.DeviceManager.ActiveProfile.Lighting;
        l.Enabled = LightEnableToggle.IsOn;
        if (l.Enabled && l.Mode == LightEffectMode.Disabled)
        {
            l.Mode = LightEffectMode.SingleColor;
            LightModeCombo.SelectedIndex = (int)l.Mode;
        }
        UpdateLightControlsState(l.Enabled);
        _loading = false;
    }

    private void LightModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LightModeCombo.SelectedIndex < 0) return;
        _loading = true;
        var l = App.DeviceManager.ActiveProfile.Lighting;
        l.Mode = (LightEffectMode)LightModeCombo.SelectedIndex;
        l.Enabled = l.Mode != LightEffectMode.Disabled;
        LightEnableToggle.IsOn = l.Enabled;
        UpdateLightControlsState(l.Enabled);
        _loading = false;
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
        await App.DeviceManager.SaveLocalProfilesAsync();
        var dev = App.DeviceManager.ActiveDevice;
        if (dev != null && dev.SupportsHardwareConfig && dev.Descriptor.HasRgb)
        {
            await dev.ApplyLightingAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("灯效已更新", $"RGB 模式与色彩 ({ColorHexText.Text}) 已同步至 {dev.Descriptor.DisplayName}。", InfoBarSeverity.Success);
        }
        else if (dev != null)
        {
            App.MainWindowInstance?.ShowToast("灯效设置已保存", $"已保存至本地方案（{dev.Descriptor.DisplayName} 当前通道不支持硬件 RGB 写入）。", InfoBarSeverity.Informational);
        }
        else
        {
            App.MainWindowInstance?.ShowToast("灯效设置已保存", "当前未连接手柄，设置已保存至本地方案。", InfoBarSeverity.Warning);
        }
    }
}
