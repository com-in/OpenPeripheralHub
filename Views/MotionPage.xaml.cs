using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class MotionPage : Page
{
    private bool _loading = true;

    public MotionPage()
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
        var m = App.DeviceManager.ActiveProfile.Motion;
        TargetCombo.SelectedIndex = (int)m.Target;
        SensSlider.Value = m.Sensitivity;
        DeadzoneSlider.Value = m.Deadzone;
        InvertXToggle.IsOn = m.InvertHorizontal;
        InvertYToggle.IsOn = m.InvertVertical;

        ActivationCombo.SelectedIndex = -1;
        for (int i = 0; i < ActivationCombo.Items.Count; i++)
        {
            if (ActivationCombo.Items[i] is ComboBoxItem item && item.Content?.ToString() == m.ActivationKey)
            {
                ActivationCombo.SelectedIndex = i;
                break;
            }
        }
        _loading = false;
    }

    private void SaveToModel()
    {
        var m = App.DeviceManager.ActiveProfile.Motion;
        if (TargetCombo.SelectedIndex >= 0) m.Target = (MotionTargetMode)TargetCombo.SelectedIndex;
        if (ActivationCombo.SelectedItem is ComboBoxItem item && item.Content is string key) m.ActivationKey = key;
        m.Sensitivity = (int)SensSlider.Value;
        m.Deadzone = (int)DeadzoneSlider.Value;
        m.InvertHorizontal = InvertXToggle.IsOn;
        m.InvertVertical = InvertYToggle.IsOn;
    }

    private void Combo_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) SaveToModel(); }
    private void Slider_Changed(object sender, RangeBaseValueChangedEventArgs e) { if (!_loading) SaveToModel(); }
    private void Toggle_Changed(object sender, RoutedEventArgs e) { if (!_loading) SaveToModel(); }

    private async void ApplyMotion_Click(object sender, RoutedEventArgs e)
    {
        SaveToModel();
        await App.DeviceManager.ApplyProfileSectionAsync("体感设置", (dev, profile) => dev.ApplyMotionAsync(profile), d => d.HasMotion);
    }
}
