using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using OpenPeripheralHub.Services;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace OpenPeripheralHub.Views;

public sealed partial class AudioPage
{
    private MicrophoneMonitor? _monitor;
    private bool _monitorBusy;
    private int _monitorGeneration;

    private async void MonitorRefresh_Click(object sender, RoutedEventArgs e)
    {
        int generation = _monitorGeneration;
        _monitorBusy = true;
        UpdateMonitorControls();
        try
        {
            var inputId = (MonitorInput.SelectedItem as DeviceInformation)?.Id;
            var outputId = (MonitorOutput.SelectedItem as DeviceInformation)?.Id;
            var inputs = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioCaptureSelector());
            var outputs = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
            if (generation != _monitorGeneration || !IsLoaded) return;
            MonitorInput.ItemsSource = inputs;
            MonitorOutput.ItemsSource = outputs;
            MonitorInput.SelectedItem = inputs.FirstOrDefault(device => device.Id == inputId);
            MonitorOutput.SelectedItem = outputs.FirstOrDefault(device => device.Id == outputId);
            MonitorStatus.Text = inputs.Count == 0 || outputs.Count == 0
                ? "未找到可用的麦克风或输出设备。" : "选择要监听的麦克风和耳机。";
        }
        catch (Exception ex)
        {
            if (IsLoaded && generation == _monitorGeneration) MonitorStatus.Text = $"无法列出音频设备：{ex.Message}";
        }
        finally
        {
            _monitorBusy = false;
            UpdateMonitorControls();
        }
    }

    private async void MonitorStart_Click(object sender, RoutedEventArgs e)
    {
        if (_monitorBusy || _monitor != null) return;
        if (MonitorInput.SelectedItem is not DeviceInformation input || MonitorOutput.SelectedItem is not DeviceInformation output)
        {
            MonitorStatus.Text = "请选择麦克风和监听输出。";
            return;
        }

        int generation = _monitorGeneration;
        _monitorBusy = true;
        UpdateMonitorControls();
        try
        {
            var monitor = await MicrophoneMonitor.CreateAsync(input, output);
            if (!IsLoaded || generation != _monitorGeneration)
            {
                monitor.Dispose();
                return;
            }
            _monitor = monitor;
            monitor.Start(MonitorGain.Value / 100, error => DispatcherQueue.TryEnqueue(() =>
            {
                if (_monitor != monitor) return;
                StopMonitor($"监听已停止：{error}");
            }));
            MonitorStatus.Text = $"正在监听 {input.Name} → {output.Name}";
        }
        catch (Exception ex)
        {
            if (IsLoaded && generation == _monitorGeneration) StopMonitor($"无法开始监听：{ex.Message}");
        }
        finally
        {
            _monitorBusy = false;
            UpdateMonitorControls();
        }
    }

    private void MonitorStop_Click(object sender, RoutedEventArgs e) => StopMonitor("监听已停止。");

    private void StopMonitor(string status)
    {
        _monitorGeneration++;
        var monitor = _monitor;
        _monitor = null;
        try { monitor?.Dispose(); }
        catch (Exception ex) { status = $"监听已结束：{ex.Message}"; }
        MonitorStatus.Text = status;
        UpdateMonitorControls();
    }

    private void MonitorGain_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) =>
        _monitor?.SetGain(e.NewValue / 100);

    private void UpdateMonitorControls()
    {
        bool idle = !_monitorBusy && _monitor == null;
        MonitorInput.IsEnabled = MonitorOutput.IsEnabled = MonitorRefresh.IsEnabled = idle;
        MonitorStart.IsEnabled = idle && MonitorInput.Items.Count > 0 && MonitorOutput.Items.Count > 0;
        MonitorStop.IsEnabled = _monitor != null;
    }
}
