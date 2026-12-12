using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OpenPeripheralHub.Protocols;

namespace OpenPeripheralHub.Views;

public sealed partial class MchoseSettingsPanel : UserControl
{
    private MchoseMouseProtocol? _mouse;
    private MchoseViaKeyboard? _keyboard;
    private MchoseMouseSettings? _mouseSettings;
    private string? _path;
    private bool _busy;
    private bool _retryOnScan;
    private bool _pendingRead;
    private bool _keyWasRead;

    public MchoseSettingsPanel()
    {
        InitializeComponent();
        MousePolling.ItemsSource = MchoseMouseProtocol.PollingRates;
        LiftOffDistance.ItemsSource = MchoseMouseProtocol.LiftOffDistances;
        LightEffect.ItemsSource = new[]
        {
            "关闭", "常亮", "呼吸", "循环", "左右循环", "上下循环", "彩虹箭形", "由外向内", "双向扩散",
            "风车", "螺旋", "双灯塔", "彩虹灯塔", "雨滴", "按键热图", "按键点亮", "按键渐隐", "按键扩散", "多点波纹"
        };
        Loaded += (_, _) => ScheduleRead();
        Unloaded += (_, _) => Bind([]);
    }

    internal void Bind(IReadOnlyList<HidDeviceInfo> collections)
    {
        var mouse = MchoseMouseProtocol.Find(collections);
        var keyboard = MchoseViaKeyboard.Find(collections);
        string? path = mouse?.DevicePath ?? keyboard?.DevicePath;
        if (_path == path && (!_retryOnScan || _busy || _pendingRead)) return;
        _retryOnScan = false;
        _path = path;
        _mouse = mouse;
        _keyboard = keyboard;
        _mouseSettings = null;
        ClearLiftOff();
        _keyWasRead = false;
        _pendingRead = path != null;
        Visibility = _pendingRead ? Visibility.Visible : Visibility.Collapsed;
        MouseFields.Visibility = KeyboardFields.Visibility = Visibility.Collapsed;
        ScheduleRead();
    }

    private void ScheduleRead()
    {
        if (_busy || !_pendingRead) return;
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (IsLoaded && _pendingRead && !_busy) await ReloadAsync();
        });
    }

    private async Task ReloadAsync()
    {
        _pendingRead = false;
        if (_mouse is { } mouse)
        {
            await RunAsync(async () =>
            {
                var settings = await mouse.ReadAsync();
                if (_mouse == mouse) BindMouse(settings);
            });
        }
        else if (_keyboard is { } keyboard)
        {
            await RunAsync(async () =>
            {
                var settings = await keyboard.ReadSettingsAsync();
                if (_keyboard != keyboard) return;
                Brightness.Value = settings.Lighting.Brightness;
                LightEffect.SelectedIndex = settings.Lighting.Effect;
                LightSpeed.Value = settings.Lighting.Speed;
                LightHue.Value = settings.Lighting.Hue;
                LightSaturation.Value = settings.Lighting.Saturation;
                LayerCombo.ItemsSource = Enumerable.Range(0, settings.Layers).ToArray();
                KeyCombo.ItemsSource = MchoseViaKeyboard.Keys;
                LayerCombo.SelectedIndex = KeyCombo.SelectedIndex = 0;
                KeyboardFields.Visibility = Visibility.Visible;
                StatusText.Text = "GX87 VIA";
            });
        }
    }

    private void BindMouse(MchoseMouseSettings settings, int? editedStage = null)
    {
        if (_mouseSettings?.Profile != settings.Profile) ClearLiftOff();
        _mouseSettings = settings;
        MouseProfile.SelectedIndex = settings.Profile;
        MousePolling.SelectedIndex = settings.PollingIndex < MchoseMouseProtocol.PollingRates.Count ? settings.PollingIndex : -1;
        DpiStage.ItemsSource = Enumerable.Range(1, settings.StageCount).ToArray();
        DpiStage.SelectedIndex = editedStage is int stage && stage < settings.StageCount ? stage : settings.Stage;
        RefreshDpiFields();
        DpiY.Visibility = settings.Vertical != null ? Visibility.Visible : Visibility.Collapsed;
        MouseFields.Visibility = Visibility.Visible;
        StatusText.Text = $"方案 {settings.Profile + 1} · DPI 档位 {settings.Stage + 1}";
    }

    private void ClearLiftOff()
    {
        LiftOffDistance.SelectedIndex = -1;
        LiftOffDistance.IsEnabled = SaveLiftOff.IsEnabled = false;
    }

    private async void ReadLiftOff_Click(object sender, RoutedEventArgs e)
    {
        if (_mouse is not { } mouse || _mouseSettings is not { } current) return;
        ClearLiftOff();
        await RunAsync(async () =>
        {
            int index = await mouse.ReadLiftOffDistanceAsync(current.Profile);
            if (_mouse != mouse) return;
            LiftOffDistance.SelectedIndex = index;
            LiftOffDistance.IsEnabled = SaveLiftOff.IsEnabled = true;
            StatusText.Text = "已读取静默高度。";
        });
    }

    private async void ApplyLiftOff_Click(object sender, RoutedEventArgs e)
    {
        if (_mouse is not { } mouse || _mouseSettings is not { } current || LiftOffDistance.SelectedIndex < 0) return;
        int index = LiftOffDistance.SelectedIndex;
        await RunAsync(async () =>
        {
            int verified = await mouse.SetLiftOffDistanceAsync(current.Profile, index);
            if (_mouse != mouse) return;
            LiftOffDistance.SelectedIndex = verified;
            StatusText.Text = "静默高度已写入并校验。";
        });
    }

    private void DpiStage_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshDpiFields();

    private void RefreshDpiFields()
    {
        int stage = DpiStage.SelectedIndex;
        if (_mouseSettings is not { } settings || stage < 0 || stage >= settings.StageCount) return;
        DpiX.Value = settings.Horizontal[stage];
        DpiY.Value = settings.Vertical?[stage] is ushort y ? y : double.NaN;
    }

    private async Task RunAsync(Func<Task> operation)
    {
        if (_busy || _path == null) return;
        string path = _path;
        _busy = true;
        ReloadButton.IsEnabled = MouseFields.IsEnabled = KeyboardFields.IsEnabled = false;
        StatusText.Text = "正在与设备通信…";
        try
        {
            await operation();
            if (_path == path) _retryOnScan = false;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            if (_path == path)
            {
                _retryOnScan = true;
                StatusText.Text = ex.Message;
            }
        }
        finally
        {
            _busy = false;
            ReloadButton.IsEnabled = MouseFields.IsEnabled = KeyboardFields.IsEnabled = true;
            ScheduleRead();
        }
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void SelectMouseProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_mouse is not { } mouse || MouseProfile.SelectedIndex < 0) return;
        int profile = MouseProfile.SelectedIndex;
        await RunAsync(async () =>
        {
            var settings = await mouse.SelectProfileAsync(profile);
            if (_mouse == mouse) BindMouse(settings);
        });
    }

    private async void ApplyMousePolling_Click(object sender, RoutedEventArgs e)
    {
        if (_mouse is not { } mouse || _mouseSettings is not { } current || MousePolling.SelectedIndex < 0) return;
        int rate = MousePolling.SelectedIndex;
        await RunAsync(async () =>
        {
            var settings = await mouse.SetPollingRateAsync(current, rate);
            if (_mouse == mouse) BindMouse(settings);
        });
    }

    private async void ApplyDpi_Click(object sender, RoutedEventArgs e)
    {
        if (_mouse is not { } mouse || _mouseSettings is not { } settings) return;
        int stage = DpiStage.SelectedIndex;
        if (stage < 0 || !double.IsFinite(DpiX.Value) || (settings.Vertical != null && !double.IsFinite(DpiY.Value))) return;
        int x = (int)DpiX.Value;
        int? y = settings.Vertical != null ? (int)DpiY.Value : null;
        await RunAsync(async () =>
        {
            var updated = await mouse.SetDpiAsync(settings, stage, x, y);
            if (_mouse == mouse) BindMouse(updated, stage);
        });
    }

    private async void ActivateDpiStage_Click(object sender, RoutedEventArgs e)
    {
        if (_mouse is not { } mouse || _mouseSettings is not { } settings || DpiStage.SelectedIndex < 0) return;
        int stage = DpiStage.SelectedIndex;
        await RunAsync(async () =>
        {
            var updated = await mouse.SelectDpiStageAsync(settings, stage);
            if (_mouse == mouse) BindMouse(updated);
        });
    }

    private async void ApplyLighting_Click(object sender, RoutedEventArgs e)
    {
        if (_keyboard is not { } keyboard || LightEffect.SelectedIndex < 0) return;
        var lighting = new ViaLighting((byte)Brightness.Value, (byte)LightEffect.SelectedIndex,
            (byte)LightSpeed.Value, (byte)LightHue.Value, (byte)LightSaturation.Value);
        await RunAsync(async () =>
        {
            await keyboard.SetLightingAsync(lighting);
            if (_keyboard == keyboard) StatusText.Text = "背光已保存并校验。";
        });
    }

    private void KeySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _keyWasRead = false;
        SaveKeyButton.IsEnabled = false;
        KeyCode.Text = "";
    }

    private async void ReadKey_Click(object sender, RoutedEventArgs e)
    {
        if (_keyboard is not { } keyboard || KeyCombo.SelectedItem is not ViaKey key || LayerCombo.SelectedItem is not int layer) return;
        await RunAsync(async () =>
        {
            ushort code = await keyboard.ReadKeyAsync(key, layer);
            if (_keyboard != keyboard) return;
            KeyCode.Text = code.ToString("X4");
            _keyWasRead = SaveKeyButton.IsEnabled = true;
            StatusText.Text = "按键已读取。";
        });
    }

    private async void ApplyKey_Click(object sender, RoutedEventArgs e)
    {
        if (!_keyWasRead || _keyboard is not { } keyboard || KeyCombo.SelectedItem is not ViaKey key ||
            LayerCombo.SelectedItem is not int layer) return;
        if (!ushort.TryParse(KeyCode.Text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
        {
            StatusText.Text = "请输入四位以内的十六进制 VIA 键码。";
            return;
        }
        await RunAsync(async () =>
        {
            await keyboard.SetKeyAsync(key, layer, code);
            if (_keyboard == keyboard) StatusText.Text = "按键已写入并校验。";
        });
    }
}
