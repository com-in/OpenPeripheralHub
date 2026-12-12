using System.Globalization;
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
    private static readonly string[] BlkLightingModes = ["常亮", "循环", "呼吸", "音乐"];
    private static readonly string[] SpiLightingModes = [.. BlkLightingModes, "设备灯光同步模式"];
    private string? _selectedId;
    private string? _selectedBoardPath;
    private bool _binding;
    private bool _boardBusy;
    private bool _boardRead;
    private bool _mcEqRead;
    private bool _mcSleepRead;
    private bool _mcMicRead;
    private bool _mcPointRead;
    private bool _mcLightingRead;
    private readonly NumberBox[] _mcGains = new NumberBox[MchoseMcHeadsetProtocol.BandCount];

    public AudioPage()
    {
        InitializeComponent();
        McBandIndex.ItemsSource = Enumerable.Range(1, MchoseMcHeadsetProtocol.BandCount).ToArray();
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
        McBandIndex.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            App.DeviceManager.InventoryChanged += RefreshEndpoints;
            RefreshEndpoints();
        };
        Unloaded += (_, _) =>
        {
            App.DeviceManager.InventoryChanged -= RefreshEndpoints;
            StopMonitor("监听已停止。");
        };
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
        if (BoardCombo.ItemsSource is IAudioBoard[] old)
        {
            devices = devices.Select(device => old.FirstOrDefault(previous =>
                previous.DevicePath == device.DevicePath && previous.GetType() == device.GetType() &&
                previous.Name == device.Name) ?? device).ToArray();
            if (old.SequenceEqual(devices)) return;
        }
        var previousBoard = BoardCombo.SelectedItem;
        _binding = true;
        BoardCombo.ItemsSource = devices;
        var selected = _selectedBoardPath == null ? devices.FirstOrDefault() :
            devices.FirstOrDefault(device => device.DevicePath == _selectedBoardPath);
        BoardCombo.SelectedItem = selected;
        _selectedBoardPath ??= selected?.DevicePath;
        _binding = false;
        if (!ReferenceEquals(previousBoard, selected) || selected == null) ResetBoard();
    }

    private void Board_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding || XiberiaApplyVolume == null) return;
        _selectedBoardPath = (BoardCombo.SelectedItem as IAudioBoard)?.DevicePath;
        ResetBoard();
    }

    private void ResetBoard()
    {
        _boardRead = false;
        _mcSleepRead = false;
        _mcMicRead = false;
        _mcLightingRead = false;
        McLightColor.Text = "";
        McLightMode.SelectedIndex = -1;
        McLightSpeed.Value = McLightBrightness.Value = double.NaN;
        McLightEnabled.IsOn = false;
        XiberiaVolumePercent.Value = double.NaN;
        McNoiseReduction.IsOn = false;
        McSleepMinutes.Value = double.NaN;
        BoardEq.ItemsSource = (BoardCombo.SelectedItem as IAudioBoard)?.Presets;
        BoardEq.SelectedIndex = -1;
        BoardStatus.Text = BoardCombo.SelectedItem == null ? "请选择耳机。" : "读取耳机后可修改板载预设。";
        bool isBlkLighting = BoardCombo.SelectedItem is MchoseHeadsetProtocol { SupportsLighting: true };
        McLightMode.ItemsSource = isBlkLighting ? BlkLightingModes : SpiLightingModes;
        McLightSpeed.Minimum = isBlkLighting ? 10 : 20;
        if (isBlkLighting) SetMcLighting(new MchoseHeadsetLighting(false, 0, 50, 10, 0xFFFFFF));
        ResetMcEqualizer();
    }

    private void UpdateBoardControls()
    {
        BoardCombo.IsEnabled = !_boardBusy;
        BoardReadButton.IsEnabled = !_boardBusy && BoardCombo.SelectedItem != null;
        BoardEq.IsEnabled = !_boardBusy && _boardRead;
        BoardApplyButton.IsEnabled = BoardEq.IsEnabled && BoardEq.SelectedIndex >= 0;
        bool isMc = BoardCombo.SelectedItem is MchoseMcHeadsetProtocol;
        McEqualizer.Visibility = McSleep.Visibility = isMc ? Visibility.Visible : Visibility.Collapsed;
        McParametricEq.Visibility = McEqualizer.Visibility;
        McBandIndex.IsEnabled = isMc && BoardApplyButton.IsEnabled;
        McReadPoint.IsEnabled = McBandIndex.IsEnabled && McBandIndex.SelectedIndex >= 0;
        McFrequency.IsEnabled = McPointGain.IsEnabled = McQ.IsEnabled = McFilter.IsEnabled =
            McPointEnabled.IsEnabled = McTotalGain.IsEnabled = McSavePoint.IsEnabled = McReadPoint.IsEnabled && _mcPointRead;
        McReadEq.IsEnabled = isMc && BoardApplyButton.IsEnabled;
        McSaveEq.IsEnabled = McPresetName.IsEnabled = McReadEq.IsEnabled && _mcEqRead;
        McRestoreEq.IsEnabled = McSaveEq.IsEnabled;
        foreach (var gain in _mcGains) gain.IsEnabled = McSaveEq.IsEnabled;
        McReadSleep.IsEnabled = isMc && !_boardBusy;
        McSaveSleep.IsEnabled = McSleepMinutes.IsEnabled = McReadSleep.IsEnabled && _mcSleepRead;
        bool hasMic = BoardCombo.SelectedItem is MchoseMcHeadsetProtocol { SupportsMicNoiseReduction: true };
        McMic.Visibility = hasMic ? Visibility.Visible : Visibility.Collapsed;
        McReadMic.IsEnabled = hasMic && !_boardBusy;
        McSaveMic.IsEnabled = McNoiseReduction.IsEnabled = McReadMic.IsEnabled && _mcMicRead;
        bool hasSpiLighting = BoardCombo.SelectedItem is MchoseMcHeadsetProtocol { SupportsLighting: true };
        bool hasBlkLighting = BoardCombo.SelectedItem is MchoseHeadsetProtocol { SupportsLighting: true };
        bool hasLighting = hasSpiLighting || hasBlkLighting;
        McLighting.Visibility = hasLighting ? Visibility.Visible : Visibility.Collapsed;
        McReadLighting.Visibility = hasSpiLighting ? Visibility.Visible : Visibility.Collapsed;
        McLightBrightness.Visibility = McReadLighting.Visibility;
        McReadLighting.IsEnabled = hasSpiLighting && !_boardBusy;
        McLightBrightness.IsEnabled = hasSpiLighting && !_boardBusy && _mcLightingRead;
        McLightEnabled.IsEnabled = McLightMode.IsEnabled = McLightSpeed.IsEnabled =
            McLightColor.IsEnabled = McSaveLighting.IsEnabled = hasLighting && !_boardBusy && _mcLightingRead;
        bool isXiberia = BoardCombo.SelectedItem is XiberiaHeadsetProtocol;
        XiberiaVolume.Visibility = isXiberia ? Visibility.Visible : Visibility.Collapsed;
        XiberiaApplyVolume.IsEnabled = XiberiaVolumePercent.IsEnabled = isXiberia && !_boardBusy && _boardRead;
    }

    private void BoardEq_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (XiberiaApplyVolume != null) ResetMcEqualizer();
    }

    private void ResetMcEqualizer()
    {
        ClearMcPoint();
        _mcEqRead = false;
        McPresetName.Text = "";
        foreach (var gain in _mcGains) gain.Value = double.NaN;
        UpdateBoardControls();
    }

    private void McBandIndex_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (XiberiaApplyVolume == null) return;
        ClearMcPoint();
        UpdateBoardControls();
    }

    private void ClearMcPoint()
    {
        _mcPointRead = false;
        McFrequency.Value = McPointGain.Value = McQ.Value = McTotalGain.Value = double.NaN;
        McFilter.SelectedIndex = -1;
        McPointEnabled.IsOn = false;
    }

    private async void McReadPoint_Click(object sender, RoutedEventArgs e)
    {
        int mode = BoardEq.SelectedIndex;
        int band = McBandIndex.SelectedIndex;
        await RunMcAsync(board => board.ReadEqPointAsync(mode, band), SetMcPoint, "已读取参数均衡器。");
    }

    private async void McSavePoint_Click(object sender, RoutedEventArgs e)
    {
        if (!IsWholeNumber(McFrequency.Value) || !IsWholeNumber(McTotalGain.Value) ||
            !double.IsFinite(McPointGain.Value) || !double.IsFinite(McQ.Value) || McFilter.SelectedIndex < 0)
        {
            BoardStatus.Text = "请完整填写频段参数。频率和总增益须为整数。";
            return;
        }
        int mode = BoardEq.SelectedIndex;
        int band = McBandIndex.SelectedIndex;
        var point = new MchoseEqPoint((ushort)McFrequency.Value, (short)Math.Round(McPointGain.Value * 10),
            (byte)Math.Round(McQ.Value * 10), (byte)McFilter.SelectedIndex, McPointEnabled.IsOn);
        var settings = new MchoseEqPointSettings(point, (short)McTotalGain.Value);
        await RunMcAsync(board => board.SaveEqPointAsync(mode, band, settings), saved =>
        {
            SetMcPoint(saved);
            if (_mcEqRead) _mcGains[band].Value = saved.Point.Gain / 10.0;
        }, "已写入并回读校验频段和总增益。");
    }

    private static bool IsWholeNumber(double value) => double.IsFinite(value) && value == Math.Truncate(value);

    private void SetMcPoint(MchoseEqPointSettings settings)
    {
        McFrequency.Value = settings.Point.Frequency;
        McPointGain.Value = settings.Point.Gain / 10.0;
        McQ.Value = settings.Point.Q / 10.0;
        McFilter.SelectedIndex = settings.Point.Filter;
        McPointEnabled.IsOn = settings.Point.Enabled;
        McTotalGain.Value = settings.TotalGain;
        _mcPointRead = true;
    }

    private async void McReadEq_Click(object sender, RoutedEventArgs e)
    {
        int mode = BoardEq.SelectedIndex;
        await RunMcAsync(board => board.ReadEqualizerAsync(mode), SetMcPreset, "已读取所选预设。");
    }

    private async void McConfirmRestoreEq_Click(object sender, RoutedEventArgs e)
    {
        McRestoreEq.Flyout.Hide();
        if (!McRestoreEq.IsEnabled) return;
        int mode = BoardEq.SelectedIndex;
        ResetMcEqualizer();
        await RunMcAsync(board => board.RestoreEqualizerAsync(mode), SetMcPreset, "已发送恢复命令并重新读取所选预设。");
    }

    private void SetMcPreset(MchoseEqPreset preset)
    {
        McPresetName.Text = preset.Name;
        for (int i = 0; i < _mcGains.Length; i++) _mcGains[i].Value = preset.Gains[i] / 10.0;
        _mcEqRead = true;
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
            if (_mcPointRead) McPointGain.Value = saved.Gains[McBandIndex.SelectedIndex] / 10.0;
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

    private async void McReadLighting_Click(object sender, RoutedEventArgs e) =>
        await RunMcAsync(board => board.ReadLightingAsync(), SetMcLighting, "已读取耳机灯效。");

    private async void McSaveLighting_Click(object sender, RoutedEventArgs e)
    {
        if (McLightMode.SelectedIndex < 0 || !IsWholeNumber(McLightSpeed.Value) || !IsWholeNumber(McLightBrightness.Value) ||
            McLightColor.Text.Length != 6 || !int.TryParse(McLightColor.Text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
        {
            BoardStatus.Text = "请选择灯效，填写整数速度与亮度，以及六位十六进制颜色。";
            return;
        }
        byte mode = McLightMode.SelectedIndex == 4 ? (byte)224 : (byte)McLightMode.SelectedIndex;
        var lighting = new MchoseHeadsetLighting(McLightEnabled.IsOn, mode, (byte)McLightSpeed.Value, (byte)McLightBrightness.Value, rgb);
        if (BoardCombo.SelectedItem is MchoseHeadsetProtocol)
        {
            await RunVendorAsync<MchoseHeadsetProtocol, MchoseHeadsetLighting>(board => board.SetLightingAsync(lighting),
                SetMcLighting, "已发送灯效设置。该设备的灯效协议无回读。");
            return;
        }
        await RunMcAsync(board => board.SetLightingAsync(lighting), SetMcLighting, "已写入并回读校验耳机灯效。");
    }

    private void SetMcLighting(MchoseHeadsetLighting lighting)
    {
        McLightEnabled.IsOn = lighting.Enabled;
        McLightMode.SelectedIndex = lighting.Mode == 224 ? 4 : lighting.Mode <= 3 ? lighting.Mode : -1;
        McLightSpeed.Value = Math.Clamp((int)lighting.Speed, McLightSpeed.Minimum, 100);
        McLightBrightness.Value = Math.Clamp((int)lighting.Brightness, 1, 10);
        McLightColor.Text = lighting.Rgb.ToString("X6", CultureInfo.InvariantCulture);
        _mcLightingRead = true;
    }

    private Task RunMcAsync<T>(Func<MchoseMcHeadsetProtocol, Task<T>> operation, Action<T> display, string status)
        => RunVendorAsync(operation, display, status);

    private async Task RunVendorAsync<TBoard, TResult>(Func<TBoard, Task<TResult>> operation, Action<TResult> display, string status)
        where TBoard : class, IAudioBoard
    {
        if (_boardBusy || BoardCombo.SelectedItem is not TBoard board) return;
        _boardBusy = true;
        UpdateBoardControls();
        BoardStatus.Text = "正在与耳机通信…";
        try
        {
            TResult result = await operation(board);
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

    private async void XiberiaApplyVolume_Click(object sender, RoutedEventArgs e)
    {
        if (!IsWholeNumber(XiberiaVolumePercent.Value))
        {
            BoardStatus.Text = "请输入 0 至 100 之间的整数。";
            return;
        }
        await RunBoardAsync(null, (int)XiberiaVolumePercent.Value);
    }

    private async Task RunBoardAsync(int? eq, int? volume = null)
    {
        if (_boardBusy || BoardCombo.SelectedItem is not IAudioBoard device) return;
        _boardBusy = true;
        UpdateBoardControls();
        BoardStatus.Text = "正在与耳机通信…";
        try
        {
            if (eq.HasValue) await device.SetPresetAsync(eq.Value);
            if (volume is int percent && device is XiberiaHeadsetProtocol xiberia)
                await xiberia.SetVolumeAsync(percent);
            var state = await device.ReadSettingsAsync();
            if (!IsLoaded || !ReferenceEquals(BoardCombo.SelectedItem, device)) return;
            BoardEq.SelectedIndex = state.Preset;
            _boardRead = true;
            BoardStatus.Text = state.Status;
            if (volume.HasValue) App.MainWindowInstance?.ShowToast("耳机已响应音量设置", device.Name, InfoBarSeverity.Success);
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
        MicListenSettings.Visibility = Visibility.Collapsed;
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
        if (endpoint.IsAudioCapture && EndpointControls.Visibility == Visibility.Visible)
        {
            try
            {
                if (WindowsAudioService.ReadMicrophoneListen(id) is not bool listening) return;
                EndpointListen.IsOn = listening;
                MicListenSettings.Visibility = Visibility.Visible;
            }
            catch (COMException) { }
        }
    }

    private void ApplyListen_Click(object sender, RoutedEventArgs e)
    {
        if (EndpointCombo.SelectedItem is not PeripheralItem { AudioEndpointId: { } id, IsAudioCapture: true } endpoint) return;
        try
        {
            if (!WindowsAudioService.SetMicrophoneListen(id, EndpointListen.IsOn))
                throw new COMException("Windows 监听属性回读不一致。");
            App.MainWindowInstance?.ShowToast("已应用麦克风监听", endpoint.Name, InfoBarSeverity.Success);
        }
        catch (COMException)
        {
            ReadEndpoint(endpoint);
            App.MainWindowInstance?.ShowToast("麦克风监听设置未完成", endpoint.Name, InfoBarSeverity.Error);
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
