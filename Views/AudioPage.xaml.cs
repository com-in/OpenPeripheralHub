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

    public AudioPage()
    {
        InitializeComponent();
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
        _boardRead = false;
        BoardEq.ItemsSource = (BoardCombo.SelectedItem as IAudioBoard)?.Presets;
        BoardEq.SelectedIndex = -1;
        BoardStatus.Text = "读取耳机后可修改板载预设。";
        UpdateBoardControls();
    }

    private void UpdateBoardControls()
    {
        BoardCombo.IsEnabled = BoardReadButton.IsEnabled = !_boardBusy;
        BoardEq.IsEnabled = BoardApplyButton.IsEnabled = !_boardBusy && _boardRead;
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
