using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class MacroPage : Page
{
    private bool _loading = true;
    private bool _recording;
    private MacroDefinition? _currentMacro;

    public MacroPage()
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
        var macros = App.DeviceManager.ActiveProfile.Macros;
        _currentMacro = null;
        StepsListView.ItemsSource = null;
        LoopModeCombo.SelectedIndex = -1;
        _recording = false;
        RecordBtn.Content = "开始硬件录制";
        MacroSlotCombo.Items.Clear();
        foreach (var m in macros)
            MacroSlotCombo.Items.Add(m.TriggerKey);

        if (macros.Count > 0)
        {
            MacroSlotCombo.SelectedIndex = 0;
            BindMacro(macros[0]);
        }
        _loading = false;
    }

    private void BindMacro(MacroDefinition macro)
    {
        _currentMacro = macro;
        LoopModeCombo.SelectedIndex = (int)macro.LoopMode;
        StepsListView.ItemsSource = macro.Steps;
    }

    private void MacroSlotCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var macros = App.DeviceManager.ActiveProfile.Macros;
        if (_loading || MacroSlotCombo.SelectedIndex < 0 || MacroSlotCombo.SelectedIndex >= macros.Count) return;
        _loading = true;
        BindMacro(macros[MacroSlotCombo.SelectedIndex]);
        _loading = false;
    }

    private void LoopModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _currentMacro == null || LoopModeCombo.SelectedIndex < 0) return;
        _currentMacro.LoopMode = (MacroLoopMode)LoopModeCombo.SelectedIndex;
    }

    private async void AddStep_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMacro == null || _currentMacro.Steps.Count >= 32) return;
        string key = string.IsNullOrWhiteSpace(NewKeyBox.Text) ? "A" : NewKeyBox.Text.Trim();
        int press = double.IsNaN(NewPressBox.Value) ? 50 : (int)NewPressBox.Value;
        int delay = double.IsNaN(NewDelayBox.Value) ? 30 : (int)NewDelayBox.Value;
        _currentMacro.Steps.Add(new MacroStepItem(key, press, delay));
        await App.DeviceManager.SaveLocalProfilesAsync();
    }

    private async void RemoveStep_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMacro == null || StepsListView.SelectedItem is not MacroStepItem step) return;
        _currentMacro.Steps.Remove(step);
        await App.DeviceManager.SaveLocalProfilesAsync();
    }

    private async void RecordBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMacro == null) return;
        if (App.DeviceManager.ActiveDevice == null)
        {
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先连接手柄后再开启硬件宏录制。", InfoBarSeverity.Warning);
            return;
        }
        _recording = !_recording;
        RecordBtn.Content = _recording ? "停止硬件录制" : "开始硬件录制";
        await App.DeviceManager.ActiveDevice.SetMacroRecordingAsync(_currentMacro.TriggerKey, _recording);
        App.MainWindowInstance?.ShowToast(
            _recording ? "宏录制已开启" : "宏录制已停止",
            $"目标背键: {_currentMacro.TriggerKey}",
            InfoBarSeverity.Informational);
    }

    private async void ApplyMacro_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMacro is not { } macro) return;
        await App.DeviceManager.ApplyProfileSectionAsync("宏配置", (dev, profile) => dev.ApplyMacroAsync(macro));
    }
}
