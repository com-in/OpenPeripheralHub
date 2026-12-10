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
    private bool _pendingRead;
    private bool _keyWasRead;

    public MchoseSettingsPanel()
    {
        InitializeComponent();
        Loaded += (_, _) => ScheduleRead();
        Unloaded += (_, _) => Bind([]);
    }

    internal void Bind(IReadOnlyList<HidDeviceInfo> collections)
    {
        var mouse = MchoseMouseProtocol.Find(collections);
        var keyboard = MchoseViaKeyboard.Find(collections);
        string? path = mouse?.DevicePath ?? keyboard?.DevicePath;
        if (_path == path) return;
        _path = path;
        _mouse = mouse;
        _keyboard = keyboard;
        _mouseSettings = null;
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
                Brightness.Value = settings.Brightness;
                LayerCombo.ItemsSource = Enumerable.Range(0, settings.Layers).ToArray();
                KeyCombo.ItemsSource = MchoseViaKeyboard.Keys;
                LayerCombo.SelectedIndex = KeyCombo.SelectedIndex = 0;
                KeyboardFields.Visibility = Visibility.Visible;
                StatusText.Text = "GX87 VIA";
            });
        }
    }

    private void BindMouse(MchoseMouseSettings settings)
    {
        _mouseSettings = settings;
        DpiX.Value = settings.DpiX;
        DpiY.Value = settings.DpiY ?? double.NaN;
        DpiY.Visibility = settings.DpiY.HasValue ? Visibility.Visible : Visibility.Collapsed;
        MouseFields.Visibility = Visibility.Visible;
        StatusText.Text = $"方案 {settings.Profile + 1} · DPI 档位 {settings.Stage + 1}";
    }

    private async Task RunAsync(Func<Task> operation)
    {
        if (_busy || _path == null) return;
        string path = _path;
        _busy = true;
        ReloadButton.IsEnabled = MouseFields.IsEnabled = KeyboardFields.IsEnabled = false;
        StatusText.Text = "正在与设备通信…";
        try { await operation(); }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            if (_path == path) StatusText.Text = ex.Message;
        }
        finally
        {
            _busy = false;
            ReloadButton.IsEnabled = MouseFields.IsEnabled = KeyboardFields.IsEnabled = true;
            ScheduleRead();
        }
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void ApplyDpi_Click(object sender, RoutedEventArgs e)
    {
        if (_mouse is not { } mouse || _mouseSettings is not { } settings) return;
        if (!double.IsFinite(DpiX.Value) || (settings.DpiY.HasValue && !double.IsFinite(DpiY.Value))) return;
        int x = (int)DpiX.Value;
        int? y = settings.DpiY.HasValue ? (int)DpiY.Value : null;
        await RunAsync(async () =>
        {
            await mouse.SetDpiAsync(settings, x, y);
            var updated = await mouse.ReadAsync();
            if (_mouse == mouse) BindMouse(updated);
        });
    }

    private async void ApplyBrightness_Click(object sender, RoutedEventArgs e)
    {
        if (_keyboard is not { } keyboard) return;
        byte value = (byte)Brightness.Value;
        await RunAsync(async () =>
        {
            await keyboard.SetBrightnessAsync(value);
            if (_keyboard == keyboard) StatusText.Text = "亮度已保存并校验。";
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
