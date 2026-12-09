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
        if (_currentMacro == null) return;
        await App.DeviceManager.SaveLocalProfilesAsync();
        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null)
        {
            App.MainWindowInstance?.ShowToast("宏步骤已保存", "当前未连接手柄，宏配置已保存至本地方案。", InfoBarSeverity.Warning);
            return;
        }
        if (!dev.SupportsHardwareConfig)
        {
            App.MainWindowInstance?.ShowToast("宏步骤已保存", $"已保存至本地方案（{dev.Descriptor.DisplayName} 当前通道不支持板载宏写入）。", InfoBarSeverity.Informational);
            return;
        }
        await dev.ApplyMacroAsync(_currentMacro);
        App.MainWindowInstance?.ShowToast("宏已写入", $"{_currentMacro.TriggerKey} 共 {_currentMacro.Steps.Count} 个步骤已同步。", InfoBarSeverity.Success);
    }
}
