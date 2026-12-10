using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace OpenPeripheralHub.Views;

public sealed partial class TriggersPage : Page
{
    private bool _loading = true;

    public TriggersPage()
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
        var lt = App.DeviceManager.ActiveProfile.LeftTrigger;
        var rt = App.DeviceManager.ActiveProfile.RightTrigger;

        LtMinSlider.Value = lt.MinDeadzone;
        LtMaxSlider.Value = lt.MaxDeadzone;
        LtHairToggle.IsOn = lt.HairTrigger;
        LtVibCombo.SelectedIndex = Math.Clamp(lt.TriggerVibrationMode, 0, 2);

        RtMinSlider.Value = rt.MinDeadzone;
        RtMaxSlider.Value = rt.MaxDeadzone;
        RtHairToggle.IsOn = rt.HairTrigger;
        RtVibCombo.SelectedIndex = Math.Clamp(rt.TriggerVibrationMode, 0, 2);
        _loading = false;
    }

    private void SaveToModel()
    {
        var lt = App.DeviceManager.ActiveProfile.LeftTrigger;
        lt.MinDeadzone = (int)LtMinSlider.Value;
        lt.MaxDeadzone = (int)LtMaxSlider.Value;
        lt.HairTrigger = LtHairToggle.IsOn;
        lt.TriggerVibrationMode = Math.Max(0, LtVibCombo.SelectedIndex);

        var rt = App.DeviceManager.ActiveProfile.RightTrigger;
        rt.MinDeadzone = (int)RtMinSlider.Value;
        rt.MaxDeadzone = (int)RtMaxSlider.Value;
        rt.HairTrigger = RtHairToggle.IsOn;
        rt.TriggerVibrationMode = Math.Max(0, RtVibCombo.SelectedIndex);
    }

    private void Param_Changed(object sender, RangeBaseValueChangedEventArgs e) { if (!_loading) SaveToModel(); }
    private void Toggle_Changed(object sender, RoutedEventArgs e) { if (!_loading) SaveToModel(); }
    private void Combo_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) SaveToModel(); }

    private async void ApplyTriggers_Click(object sender, RoutedEventArgs e)
    {
        SaveToModel();
        await App.DeviceManager.ApplyProfileSectionAsync("扳机设置", (dev, profile) => dev.ApplyTriggersAsync(profile));
    }
}
