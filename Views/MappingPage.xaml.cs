using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class MappingPage : Page
{
    private bool _loading = true;
    private KeyMappingItem? _selected;

    public MappingPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            App.DeviceManager.ActiveProfileChanged += LoadProfile;
            LoadProfile();
        };
        Unloaded += (_, _) => App.DeviceManager.ActiveProfileChanged -= LoadProfile;
    }

    private void LoadProfile()
    {
        _loading = true;
        var p = App.DeviceManager.ActiveProfile;
        DpadLockToggle.IsOn = p.DpadDiagonalLock;
        SwapDpadToggle.IsOn = p.SwapDpadToLeftStick;
        KeyListView.ItemsSource = p.KeyMappings;
        KeyListView.SelectedIndex = p.KeyMappings.Count > 0 ? 0 : -1;
        BindSelectedMapping();
        _loading = false;
    }

    private void KeyListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) BindSelectedMapping();
    }

    private void BindSelectedMapping()
    {
        _selected = KeyListView.SelectedItem as KeyMappingItem;
        bool wasLoading = _loading;
        _loading = true;
        SelectedKeyHeader.Text = "请选择按键";
        TargetKeyBox.IsEnabled = TurboSlider.IsEnabled = TogglePressSwitch.IsEnabled =
            TargetTypeCombo.IsEnabled = _selected != null;
        TargetTypeCombo.SelectedIndex = -1;
        if (_selected == null)
        {
            TargetKeyBox.Text = "";
            TurboSlider.Value = 0;
            TogglePressSwitch.IsOn = false;
            _loading = wasLoading;
            return;
        }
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
        _loading = wasLoading;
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
        await App.DeviceManager.ApplyProfileSectionAsync("按键映射", (dev, profile) => dev.ApplyKeyMappingsAsync(profile));
    }
}
