using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Protocols;
using OpenPeripheralHub.Services;

namespace OpenPeripheralHub.Views;

public sealed partial class AudioPage : Page
{
    private string? _selectedId;
    private bool _binding;
    private bool _boardBusy;
    private bool _boardRead;
    private bool _mcEqRead;
    private bool _mcSleepRead;
    private bool _mcMicRead;
    private readonly NumberBox[] _mcGains = new NumberBox[MchoseMcHeadsetProtocol.BandCount];

    public AudioPage()
    {
        InitializeComponent();
        for (int i = 0; i < _mcGains.Length; i++)
        {
            if (i % 2 == 0) McBands.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var gain = new NumberBox
            {
                Header = $"频段 {i + 1}（dB）",
                Minimum = -12,
                Maximum = 12,
                SmallChange = 0.1,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                IsEnabled = false
            };
            Grid.SetRow(gain, i / 2);
            Grid.SetColumn(gain, i % 2);
            McBands.Children.Add(gain);
            _mcGains[i] = gain;
        }
        Loaded += (_, _) =>
        {
            App.DeviceManager.PeripheralsChanged += RefreshEndpoints;
            RefreshEndpoints();
        };
        Unloaded += (_, _) => App.DeviceManager.PeripheralsChanged -= RefreshEndpoints;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _selectedId = e.Parameter as string;
    }

    internal void SelectEndpoint(string id)
    {
        _selectedId = id;
        RefreshEndpoints();
    }

    private void RefreshEndpoints()
    {
        var endpoints = App.DeviceManager.AllPeripherals.Where(item => item.AudioEndpointId != null).ToArray();
        string? oldId = (EndpointCombo.SelectedItem as PeripheralItem)?.Id;
        var endpoint = _selectedId == null ? endpoints.FirstOrDefault() : endpoints.FirstOrDefault(item => item.Id == _selectedId);
        _selectedId ??= endpoint?.Id;
        _binding = true;
        EndpointCombo.ItemsSource = endpoints;
        EndpointCombo.SelectedItem = endpoint;
        EndpointCombo.IsEnabled = endpoints.Length > 0;
        _binding = false;
        if (endpoint == null || oldId != endpoint.Id || EndpointControls.Visibility == Visibility.Collapsed)
            ReadEndpoint(endpoint);
        RefreshHeadsets();
    }

    private void RefreshHeadsets()
    {
        var devices = App.DeviceManager.GetHeadsetBoards();
        BoardCard.Visibility = devices.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (BoardCombo.ItemsSource is IAudioBoard[] old &&
            old.Select(device => device.DevicePath).SequenceEqual(devices.Select(device => device.DevicePath))) return;
        string? path = (BoardCombo.SelectedItem as IAudioBoard)?.DevicePath;
        BoardCombo.ItemsSource = devices;
        BoardCombo.SelectedItem = devices.FirstOrDefault(device => device.DevicePath == path) ?? devices.FirstOrDefault();
    }

    private void Board_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (McSaveMic == null) return;
        _boardRead = false;
        _mcSleepRead = false;
        _mcMicRead = false;
        McNoiseReduction.IsOn = false;
        McSleepMinutes.Value = double.NaN;
        BoardEq.ItemsSource = (BoardCombo.SelectedItem as IAudioBoard)?.Presets;
        BoardEq.SelectedIndex = -1;
        BoardStatus.Text = "读取耳机后可修改板载预设。";
        ResetMcEqualizer();
    }

    private void UpdateBoardControls()
    {
        BoardCombo.IsEnabled = BoardReadButton.IsEnabled = !_boardBusy;
        BoardEq.IsEnabled = !_boardBusy && _boardRead;
        BoardApplyButton.IsEnabled = BoardEq.IsEnabled && BoardEq.SelectedIndex >= 0;
        bool isMc = BoardCombo.SelectedItem is MchoseMcHeadsetProtocol;
        McEqualizer.Visibility = McSleep.Visibility = isMc ? Visibility.Visible : Visibility.Collapsed;
        McReadEq.IsEnabled = isMc && BoardApplyButton.IsEnabled;
        McSaveEq.IsEnabled = McPresetName.IsEnabled = McReadEq.IsEnabled && _mcEqRead;
        foreach (var gain in _mcGains) gain.IsEnabled = McSaveEq.IsEnabled;
        McReadSleep.IsEnabled = isMc && !_boardBusy;
        McSaveSleep.IsEnabled = McSleepMinutes.IsEnabled = McReadSleep.IsEnabled && _mcSleepRead;
        bool hasMic = BoardCombo.SelectedItem is MchoseMcHeadsetProtocol { SupportsMicNoiseReduction: true };
        McMic.Visibility = hasMic ? Visibility.Visible : Visibility.Collapsed;
        McReadMic.IsEnabled = hasMic && !_boardBusy;
        McSaveMic.IsEnabled = McNoiseReduction.IsEnabled = McReadMic.IsEnabled && _mcMicRead;
    }

    private void BoardEq_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (McSaveMic != null) ResetMcEqualizer();
    }

    private void ResetMcEqualizer()
    {
        _mcEqRead = false;
        McPresetName.Text = "";
        foreach (var gain in _mcGains) gain.Value = double.NaN;
        UpdateBoardControls();
    }

    private async void McReadEq_Click(object sender, RoutedEventArgs e)
    {
        int mode = BoardEq.SelectedIndex;
        await RunMcAsync(board => board.ReadEqualizerAsync(mode), preset =>
        {
            McPresetName.Text = preset.Name;
            for (int i = 0; i < _mcGains.Length; i++) _mcGains[i].Value = preset.Gains[i] / 10.0;
            _mcEqRead = true;
        }, "已读取所选预设。");
    }

    private async void McSaveEq_Click(object sender, RoutedEventArgs e)
    {
        if (_mcGains.Any(gain => !double.IsFinite(gain.Value)))
        {
            BoardStatus.Text = "请填写全部十个频段的增益。";
            return;
        }
        int mode = BoardEq.SelectedIndex;
        var preset = new MchoseEqPreset(McPresetName.Text,
            _mcGains.Select(gain => (short)Math.Round(gain.Value * 10, MidpointRounding.AwayFromZero)).ToArray());
        await RunMcAsync(async board =>
        {
            await board.SaveEqualizerAsync(mode, preset);
            return preset;
        }, saved =>
        {
            for (int i = 0; i < _mcGains.Length; i++) _mcGains[i].Value = saved.Gains[i] / 10.0;
        }, "已写入并回读校验 EQ 预设。");
    }

    private async void McReadSleep_Click(object sender, RoutedEventArgs e) =>
        await RunMcAsync(board => board.ReadSleepAsync(), SetMcSleep, "已读取自动关机时间。");

    private async void McSaveSleep_Click(object sender, RoutedEventArgs e)
    {
        double minutes = McSleepMinutes.Value;
        if (!double.IsFinite(minutes) || minutes != Math.Truncate(minutes))
        {
            BoardStatus.Text = "请输入整数分钟。";
            return;
        }
        await RunMcAsync(async board =>
        {
            await board.SetSleepAsync((int)minutes);
            return (int)minutes;
        }, SetMcSleep, "已写入并回读校验自动关机时间。");
    }

    private void SetMcSleep(int minutes)
    {
        McSleepMinutes.Value = minutes;
        _mcSleepRead = true;
    }

    private async void McReadMic_Click(object sender, RoutedEventArgs e) =>
        await RunMcAsync(board => board.ReadMicNoiseReductionAsync(), SetMcMic, "已读取麦克风降噪状态。");

    private async void McSaveMic_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = McNoiseReduction.IsOn;
        await RunMcAsync(board => board.SetMicNoiseReductionAsync(enabled), SetMcMic, "已写入并回读校验麦克风降噪。");
    }

    private void SetMcMic(bool enabled)
    {
        McNoiseReduction.IsOn = enabled;
        _mcMicRead = true;
    }

    private async Task RunMcAsync<T>(Func<MchoseMcHeadsetProtocol, Task<T>> operation, Action<T> display, string status)
    {
        if (_boardBusy || BoardCombo.SelectedItem is not MchoseMcHeadsetProtocol board) return;
        _boardBusy = true;
        UpdateBoardControls();
        BoardStatus.Text = "正在与耳机通信…";
        try
        {
            T result = await operation(board);
            if (!IsLoaded || !ReferenceEquals(BoardCombo.SelectedItem, board)) return;
            display(result);
            BoardStatus.Text = status;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            if (IsLoaded && ReferenceEquals(BoardCombo.SelectedItem, board)) BoardStatus.Text = ex.Message;
        }
        finally
        {
            _boardBusy = false;
            UpdateBoardControls();
        }
    }

    private async void BoardRead_Click(object sender, RoutedEventArgs e) => await RunBoardAsync(null);

    private async void BoardApply_Click(object sender, RoutedEventArgs e)
    {
        if (_boardRead && BoardEq.SelectedIndex >= 0) await RunBoardAsync(BoardEq.SelectedIndex);
    }

    private async Task RunBoardAsync(int? eq)
    {
        if (_boardBusy || BoardCombo.SelectedItem is not IAudioBoard device) return;
        _boardBusy = true;
        UpdateBoardControls();
        BoardStatus.Text = "正在与耳机通信…";
        try
        {
            if (eq.HasValue) await device.SetPresetAsync(eq.Value);
            var state = await device.ReadSettingsAsync();
            if (!IsLoaded || !ReferenceEquals(BoardCombo.SelectedItem, device)) return;
            BoardEq.SelectedIndex = state.Preset;
            _boardRead = true;
            BoardStatus.Text = state.Status;
            if (eq.HasValue) App.MainWindowInstance?.ShowToast("预设已写入并校验", device.Name, InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            _boardRead = false;
            if (IsLoaded && ReferenceEquals(BoardCombo.SelectedItem, device)) BoardStatus.Text = ex.Message;
        }
        finally
        {
            _boardBusy = false;
            UpdateBoardControls();
        }
    }

    private void Endpoint_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        var endpoint = EndpointCombo.SelectedItem as PeripheralItem;
        _selectedId = endpoint?.Id;
        ReadEndpoint(endpoint);
    }

    private void ReadEndpoint(PeripheralItem? endpoint)
    {
        EndpointControls.Visibility = Visibility.Collapsed;
        if (endpoint?.AudioEndpointId is not { } id)
        {
            EndpointStatus.Text = _selectedId == null ? "未检测到启用的音频设备。" : "所选音频设备已断开。";
            return;
        }

        try
        {
            var (volume, muted) = WindowsAudioService.Read(id);
            EndpointStatus.Text = endpoint.Subtitle;
            EndpointVolume.Value = volume;
            EndpointMute.IsOn = muted;
            EndpointControls.Visibility = Visibility.Visible;
        }
        catch (COMException)
        {
            EndpointStatus.Text = "无法读取设备，请检查连接并刷新外设。";
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (EndpointCombo.SelectedItem is not PeripheralItem { AudioEndpointId: { } id } endpoint) return;
        try
        {
            WindowsAudioService.Apply(id, (int)EndpointVolume.Value, EndpointMute.IsOn);
            ReadEndpoint(endpoint);
            App.MainWindowInstance?.ShowToast("音频设置已应用", endpoint.Name, InfoBarSeverity.Success);
        }
        catch (COMException)
        {
            ReadEndpoint(endpoint);
            App.MainWindowInstance?.ShowToast("音频设置未完成", "请检查设备连接。", InfoBarSeverity.Error);
        }
    }
}
