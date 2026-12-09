using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class MappingPage : Page
{
    private bool _loading;
    private KeyMappingItem? _selected;

    public MappingPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadProfile();
    }

    private void LoadProfile()
    {
        _loading = true;
        var p = App.DeviceManager.ActiveProfile;
        DpadLockToggle.IsOn = p.DpadDiagonalLock;
        SwapDpadToggle.IsOn = p.SwapDpadToLeftStick;
        KeyListView.ItemsSource = p.KeyMappings;
        if (p.KeyMappings.Count > 0)
            KeyListView.SelectedIndex = 0;
        _loading = false;
    }

    private void KeyListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = KeyListView.SelectedItem as KeyMappingItem;
        if (_selected == null) return;
        _loading = true;
        SelectedKeyHeader.Text = $"编辑按键: {_selected.SourceKey}";
        TargetKeyBox.Text = _selected.TargetKey;
        TurboSlider.Value = _selected.TurboHz;
        TogglePressSwitch.IsOn = _selected.ToggleOnPress;
        for (int i = 0; i < TargetTypeCombo.Items.Count; i++)
        {
            if (TargetTypeCombo.Items[i] is ComboBoxItem item && item.Content?.ToString() == _selected.TargetType)
            {
                TargetTypeCombo.SelectedIndex = i;
                break;
            }
        }
        _loading = false;
    }

    private void TargetTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _selected == null) return;
        if (TargetTypeCombo.SelectedItem is ComboBoxItem item && item.Content is string t)
        {
            _selected.TargetType = t;
            if (t == "Disabled") TargetKeyBox.Text = "None";
        }
    }

    private void TargetKeyBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.TargetKey = TargetKeyBox.Text;
    }

    private void TurboSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.TurboHz = (int)e.NewValue;
    }

    private void TogglePressSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.ToggleOnPress = TogglePressSwitch.IsOn;
    }

    private void DpadOption_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var p = App.DeviceManager.ActiveProfile;
        p.DpadDiagonalLock = DpadLockToggle.IsOn;
        p.SwapDpadToLeftStick = SwapDpadToggle.IsOn;
    }

    private async void ApplyMapping_Click(object sender, RoutedEventArgs e)
    {
        await App.DeviceManager.SaveLocalProfilesAsync();
        var dev = App.DeviceManager.ActiveDevice;
        if (dev != null && dev.SupportsHardwareConfig)
        {
            await dev.ApplyKeyMappingsAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("按键映射已下发", "所有键位与十字键设置已同步至设备。", InfoBarSeverity.Success);
        }
        else if (dev != null)
        {
            App.MainWindowInstance?.ShowToast("按键映射已保存", $"已保存至本地方案（{dev.Descriptor.DisplayName} 当前通道不支持板载映射写入）。", InfoBarSeverity.Informational);
        }
        else
        {
            App.MainWindowInstance?.ShowToast("按键映射已保存", "当前未连接手柄，设置已保存至本地方案。", InfoBarSeverity.Warning);
        }
    }
}
