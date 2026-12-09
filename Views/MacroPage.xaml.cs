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
        Loaded += (_, _) => LoadData();
    }

    private void LoadData()
    {
        _loading = true;
        var macros = App.DeviceManager.ActiveProfile.Macros;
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
        if (_loading || MacroSlotCombo.SelectedIndex < 0) return;
        BindMacro(App.DeviceManager.ActiveProfile.Macros[MacroSlotCombo.SelectedIndex]);
    }

    private void LoopModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _currentMacro == null || LoopModeCombo.SelectedIndex < 0) return;
        _currentMacro.LoopMode = (MacroLoopMode)LoopModeCombo.SelectedIndex;
    }

    private void AddStep_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMacro == null || _currentMacro.Steps.Count >= 32) return;
        string key = string.IsNullOrWhiteSpace(NewKeyBox.Text) ? "A" : NewKeyBox.Text.Trim();
        int press = double.IsNaN(NewPressBox.Value) ? 50 : (int)NewPressBox.Value;
        int delay = double.IsNaN(NewDelayBox.Value) ? 30 : (int)NewDelayBox.Value;
        _currentMacro.Steps.Add(new MacroStepItem(key, press, delay));
    }

    private void RemoveStep_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMacro == null || StepsListView.SelectedItem is not MacroStepItem step) return;
        _currentMacro.Steps.Remove(step);
    }

    private async void RecordBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMacro == null || App.DeviceManager.ActiveDevice == null) return;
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
        if (_currentMacro == null || App.DeviceManager.ActiveDevice == null) return;
        await App.DeviceManager.ActiveDevice.ApplyMacroAsync(_currentMacro);
        App.MainWindowInstance?.ShowToast("宏已写入", $"{_currentMacro.TriggerKey} 共 {_currentMacro.Steps.Count} 个步骤已同步。", InfoBarSeverity.Success);
    }
}
