using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Protocols;
using OpenPeripheralHub.Services;

namespace OpenPeripheralHub.Views;

public sealed partial class InputPeripheralConfigPage : Page
{
    private readonly Win32InputSettingsService _win32Settings = new();
    private List<PeripheralItem> _inputPeripherals = new();
    private PeripheralItem? _selected;
    private string? _selectedId;
    private bool _loading;
    private int _loadedWheelLines;
    private XiberiaHidProtocol? _vendor;
    private XiberiaSettings? _vendorSettings;
    private bool _vendorBusy;
    private bool _autoReadPending;
    private CancellationTokenSource? _autoReadCancellation;
    private readonly List<(XiberiaOption Option, Control Editor)> _vendorEditors = new();
    private readonly List<(NumberBox X, NumberBox Y, TextBox Color)> _dpiEditors = new();
    private bool _bindingRead;
    private XiberiaKeyTravel? _keyTravel;
    private bool _keyColorRead;

    private sealed record BindingChoice(string Name, int Code);

    private static readonly BindingChoice[] KeyboardActions =
        [new("禁用", 0),
         .. Enumerable.Range(0, 26).Select(i => new BindingChoice(((char)('A' + i)).ToString(), 4 + i)),
         .. Enumerable.Range(0, 10).Select(i => new BindingChoice(((i + 1) % 10).ToString(), 30 + i)),
         new("Enter", 40), new("Esc", 41), new("Backspace", 42), new("Tab", 43), new("Space", 44),
         .. Enumerable.Range(1, 12).Select(i => new BindingChoice($"F{i}", 57 + i)),
         new("Delete", 76), new("→", 79), new("←", 80), new("↓", 81), new("↑", 82)];

    private static readonly BindingChoice[] MouseActions =
    [
        new("禁用", 0), new("左键", 0x090001), new("右键", 0x090002), new("中键", 0x090003),
        new("后退", 0x090004), new("前进", 0x090005), new("循环 DPI", 0xFF0201),
        new("提高 DPI", 0xFF0202), new("降低 DPI", 0xFF0203), new("向上滚动", 0xFF0204),
        new("向下滚动", 0xFF0205), new("向左滚动", 0xFF0206), new("向右滚动", 0xFF0207),
        new("循环配置", 0xFF0410), new("下一配置", 0xFF0411), new("上一配置", 0xFF0412),
        new("循环回报率", 0xFF0510), new("提高回报率", 0xFF0511), new("降低回报率", 0xFF0512),
        .. KeyboardActions.Where(choice => choice.Code != 0).Select(choice => new BindingChoice($"键盘 {choice.Name}", 0x070000 | choice.Code)),
        .. Enumerable.Range(0, 16).Select(i => new BindingChoice($"已存宏 {i + 1}", 0xFF0600 | i))
    ];

    public InputPeripheralConfigPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            App.DeviceManager.InventoryChanged += RefreshDevices;
            LoadSettings();
            RefreshDevices();
            ScheduleVendorRead();
        };
        Unloaded += (_, _) =>
        {
            App.DeviceManager.InventoryChanged -= RefreshDevices;
            BindVendor(null);
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _selectedId = e.Parameter as string;
    }

    public void SelectPeripheral(string id)
    {
        _selectedId = id;
        RefreshDevices();
    }

    private void RefreshDevices()
    {
        _loading = true;
        _inputPeripherals = App.DeviceManager.AllPeripherals
            .Where(p => p.Category is PeripheralCategory.Mouse or PeripheralCategory.Keyboard)
            .ToList();

        InputDeviceCombo.Items.Clear();
        foreach (var p in _inputPeripherals)
            InputDeviceCombo.Items.Add($"{p.Name} ({p.ConnectionBadge})");

        _selected = _selectedId == null
            ? _inputPeripherals.FirstOrDefault()
            : _inputPeripherals.FirstOrDefault(p => p.Id == _selectedId);
        _selectedId ??= _selected?.Id;

        InputDeviceCombo.SelectedIndex = _selected != null ? _inputPeripherals.IndexOf(_selected) : -1;
        InputDeviceCombo.IsEnabled = !_vendorBusy && _inputPeripherals.Count > 0;

        BindSelectedDevice();
        _loading = false;
    }

    private void LoadSettings()
    {
        MouseSpeedSlider.Value = _win32Settings.GetMouseSpeed();
        _loadedWheelLines = _win32Settings.GetWheelScrollLines();
        WheelLinesSlider.Value = Math.Clamp(_loadedWheelLines, -1, 20);
        PointerPrecisionToggle.IsOn = _win32Settings.GetEnhancePointerPrecision();
        SwapButtonsToggle.IsOn = _win32Settings.GetSwapMouseButtons();
        KeyDelaySlider.Value = _win32Settings.GetKeyboardDelay();
        KeySpeedSlider.Value = _win32Settings.GetKeyboardSpeed();

    }

    private void BindSelectedDevice()
    {
        HidCollectionsList.Items.Clear();
        if (_selected == null)
        {
            MchoseSettings.Bind([]);
            BindVendor(null);
            DeviceMetaText.Text = _selectedId == null ? "未检测到外接键鼠" : "所选外设已断开";
            DeviceMetaText.Visibility = Visibility.Visible;
            ToolTipService.SetToolTip(InputDeviceCombo, "选择键盘或鼠标");
            DeviceIcon.Glyph = "\uE962";
            MouseSettingsCard.Visibility = Visibility.Visible;
            KeyboardSettingsCard.Visibility = Visibility.Visible;
            return;
        }

        DeviceMetaText.Visibility = Visibility.Collapsed;
        ToolTipService.SetToolTip(InputDeviceCombo,
            $"{_selected.Name} · {_selected.ConnectionBadge} · {_selected.AddressOrIds} · {_selected.ProtocolBadge}");
        DeviceIcon.Glyph = _selected.CategoryIconGlyph;

        MouseSettingsCard.Visibility = _selected.Category == PeripheralCategory.Mouse ? Visibility.Visible : Visibility.Collapsed;
        KeyboardSettingsCard.Visibility = _selected.Category == PeripheralCategory.Keyboard ? Visibility.Visible : Visibility.Collapsed;

        // Inspect matching HID collections
        var matchingHids = App.DeviceManager.GetHidCollectionsForPeripheral(_selected);
        MchoseSettings.Bind(matchingHids);
        BindVendor(XiberiaHidProtocol.Find(_selected, matchingHids));
        if (matchingHids.Count == 0)
        {
            HidCollectionsList.Items.Add("未枚举到独立 HID 集合（可能通过系统组合驱动托管）。");
        }
        else
        {
            foreach (var h in matchingHids)
            {
                string mode = h.IsBluetooth ? (h.IsBluetoothLe ? "BLE" : "BT") : "USB";
                HidCollectionsList.Items.Add(
                    $"[{mode}] VID=0x{h.VendorId:X4} PID=0x{h.ProductId:X4} | UsagePage=0x{h.UsagePage:X4} Usage=0x{h.Usage:X4} | IN={h.InputReportByteLength}B OUT={h.OutputReportByteLength}B");
            }
        }
    }

    private void BindVendor(XiberiaHidProtocol? protocol)
    {
        if (protocol?.DevicePath == _vendor?.DevicePath &&
            (protocol == null || _vendorBusy || _autoReadPending || _vendorSettings != null)) return;
        _autoReadCancellation?.Cancel();
        _autoReadPending = protocol != null;
        _vendor = protocol;
        _vendorSettings = null;
        _vendorEditors.Clear();
        VendorAdvancedFields.Children.Clear();
        VendorSettingsCard.Visibility = protocol == null ? Visibility.Collapsed : Visibility.Visible;
        if (protocol == null)
        {
            UpdateVendorControls();
            return;
        }

        VendorRateCombo.ItemsSource = protocol.ReportRates;
        VendorRateCombo.SelectedIndex = -1;
        VendorProfileCombo.SelectedIndex = -1;
        VendorDpiRows.Children.Clear();
        _dpiEditors.Clear();
        VendorMouseSettings.Visibility = protocol.IsMouse ? Visibility.Visible : Visibility.Collapsed;
        VendorKeyboardLighting.Visibility = protocol.IsMouse ? Visibility.Collapsed : Visibility.Visible;
        VendorLayer.Visibility = protocol.IsMouse ? Visibility.Collapsed : Visibility.Visible;
        VendorTravel.Visibility = protocol.IsMouse ? Visibility.Collapsed : Visibility.Visible;
        VendorKeyLight.Visibility = protocol.IsMouse ? Visibility.Collapsed : Visibility.Visible;
        VendorLayer.SelectedIndex = 0;
        VendorKey.ItemsSource = protocol.Keys;
        VendorKey.SelectedIndex = 0;
        VendorKeyAction.ItemsSource = protocol.IsMouse ? MouseActions : KeyboardActions;
        VendorStatusText.Text = "等待读取设备…";
        UpdateVendorControls();
        ScheduleVendorRead();
    }

    private void ScheduleVendorRead()
    {
        if (!_autoReadPending || _vendorBusy) return;
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (!IsLoaded || !_autoReadPending || _vendorBusy || _vendor == null) return;
            using var cancellation = new CancellationTokenSource();
            _autoReadCancellation = cancellation;
            try
            {
                await RunVendorOperationAsync(null, automatic: true, cancellationToken: cancellation.Token);
            }
            finally
            {
                if (_autoReadCancellation == cancellation) _autoReadCancellation = null;
            }
        });
    }

    private void FinishVendorOperation()
    {
        _vendorBusy = false;
        UpdateVendorControls();
        ScheduleVendorRead();
    }

    private void UpdateVendorControls()
    {
        bool editable = !_vendorBusy && _vendorSettings != null && _vendor != null;
        VendorRateCombo.IsEnabled = VendorMouseSettings.IsEnabled =
            VendorKeyboardBrightness.IsEnabled = VendorLightingEffect.IsEnabled =
            VendorLightingSpeed.IsEnabled = ApplyVendorButton.IsEnabled = editable;
        VendorAdvanced.IsEnabled = editable;
        ReadVendorButton.IsEnabled = !_vendorBusy && _vendor != null;
        VendorProfileCombo.IsEnabled = VendorSwitchProfileButton.IsEnabled = editable;
        InputDeviceCombo.IsEnabled = !_vendorBusy && _inputPeripherals.Count > 0;
        VendorBindings.IsEnabled = !_vendorBusy && _vendor != null;
        WriteBindingButton.IsEnabled = !_vendorBusy && _bindingRead;
        WriteTravelButton.IsEnabled = !_vendorBusy && _keyTravel != null;
        WriteKeyLightButton.IsEnabled = !_vendorBusy && _keyColorRead;
    }

    private void VendorBinding_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _bindingRead = false;
        _keyTravel = null;
        _keyColorRead = false;
        VendorKeyAction.SelectedIndex = -1;
        VendorBindingStatus.Text = "";
        VendorTravelStatus.Text = "";
        VendorKeyLightStatus.Text = "";
        UpdateVendorControls();
    }

    private async void ReadBinding_Click(object sender, RoutedEventArgs e) => await RunBindingAsync(null);

    private async void WriteBinding_Click(object sender, RoutedEventArgs e)
    {
        if (_bindingRead && VendorKeyAction.SelectedItem is BindingChoice choice)
            await RunBindingAsync(choice.Code);
    }

    private async void ReadTravel_Click(object sender, RoutedEventArgs e) => await RunTravelAsync(null);

    private async void ReadKeyLight_Click(object sender, RoutedEventArgs e) => await RunKeyLightAsync(null);

    private async void WriteKeyLight_Click(object sender, RoutedEventArgs e)
    {
        if (_keyColorRead)
            await RunKeyLightAsync(new XiberiaKeyColor((byte)VendorKeyHue.Value,
                (byte)VendorKeySaturation.Value, (byte)VendorKeyValue.Value));
    }

    private async Task RunKeyLightAsync(XiberiaKeyColor? desired)
    {
        if (_vendorBusy || _vendor is not { IsMouse: false } protocol || VendorKey.SelectedItem is not XiberiaKey key) return;
        _vendorBusy = true;
        UpdateVendorControls();
        try
        {
            if (desired != null) await protocol.WriteKeyColorAsync(key, desired);
            var color = await protocol.ReadKeyColorAsync(key);
            if (_vendor != protocol || !IsLoaded) return;
            _keyColorRead = true;
            VendorKeyHue.Value = color.Hue;
            VendorKeySaturation.Value = color.Saturation;
            VendorKeyValue.Value = color.Value;
            VendorKeyLightStatus.Text = desired == null ? "已读取该键颜色。" : "已保存。切换到自定义灯效后可查看。";
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            _keyColorRead = false;
            if (_vendor == protocol && IsLoaded) VendorKeyLightStatus.Text = ex.Message;
        }
        finally
        {
            FinishVendorOperation();
        }
    }

    private async void WriteTravel_Click(object sender, RoutedEventArgs e)
    {
        if (_keyTravel == null) return;
        double[] inputs = [VendorTopZone.Value, VendorActuation.Value, VendorTravelPress.Value,
            VendorTravelRelease.Value, VendorBottomZone.Value];
        if (inputs.Any(value => !double.IsFinite(value)))
        {
            VendorTravelStatus.Text = "请填写全部行程数值。";
            return;
        }
        int[] values = inputs.Select(value => (int)Math.Round(value * 1000)).ToArray();
        await RunTravelAsync(new XiberiaKeyTravel(VendorRapidTrigger.IsOn, values[0], values[1], values[2],
            values[3], values[4], _keyTravel.SwitchId));
    }

    private async Task RunTravelAsync(XiberiaKeyTravel? desired)
    {
        if (_vendorBusy || _vendor is not { IsMouse: false } protocol || VendorKey.SelectedItem is not XiberiaKey key) return;
        _vendorBusy = true;
        UpdateVendorControls();
        try
        {
            if (desired != null) await protocol.WriteKeyTravelAsync(key, desired);
            var settings = await protocol.ReadKeyTravelAsync(key);
            if (_vendor != protocol || !IsLoaded) return;
            _keyTravel = settings;
            VendorRapidTrigger.IsOn = settings.RapidTrigger;
            VendorTopZone.Value = settings.TopDeadZone / 1000d;
            VendorActuation.Value = settings.Actuation / 1000d;
            VendorTravelPress.Value = settings.Press / 1000d;
            VendorTravelRelease.Value = settings.Release / 1000d;
            VendorBottomZone.Value = settings.BottomDeadZone / 1000d;
            VendorTravelStatus.Text = desired == null ? "已读取该键的行程。" : "行程已写入并校验。";
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            _keyTravel = null;
            if (_vendor == protocol && IsLoaded) VendorTravelStatus.Text = ex.Message;
        }
        finally
        {
            FinishVendorOperation();
        }
    }

    private async Task RunBindingAsync(int? code)
    {
        if (_vendorBusy || _vendor is not { } protocol || VendorKey.SelectedItem is not XiberiaKey key) return;
        int layer = protocol.IsMouse ? 0 : VendorLayer.SelectedIndex;
        _vendorBusy = true;
        UpdateVendorControls();
        try
        {
            if (code.HasValue) await protocol.WriteBindingAsync(key, layer, code.Value);
            int current = code ?? await protocol.ReadBindingAsync(key, layer);
            if (_vendor != protocol || !IsLoaded) return;
            var choices = protocol.IsMouse ? MouseActions : KeyboardActions;
            VendorKeyAction.SelectedItem = choices.FirstOrDefault(choice => choice.Code == current);
            _bindingRead = true;
            VendorBindingStatus.Text = code.HasValue ? "映射已写入并校验。" : $"当前映射码：0x{current:X}";
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            _bindingRead = false;
            if (_vendor == protocol && IsLoaded) VendorBindingStatus.Text = ex.Message;
        }
        finally
        {
            FinishVendorOperation();
        }
    }

    private async void ReadVendor_Click(object sender, RoutedEventArgs e) => await RunVendorOperationAsync(null);

    private async void SwitchVendorProfile_Click(object sender, RoutedEventArgs e)
    {
        if (VendorProfileCombo.SelectedIndex >= 0)
            await RunVendorOperationAsync(null, VendorProfileCombo.SelectedIndex);
    }

    private async void ApplyVendor_Click(object sender, RoutedEventArgs e)
    {
        if (_vendorSettings == null || VendorRateCombo.SelectedItem is not int rate) return;
        if (_vendor?.IsMouse == false && (!double.IsFinite(VendorLightingEffect.Value) ||
            VendorLightingEffect.Value != Math.Truncate(VendorLightingEffect.Value))) return;
        XiberiaDpiStage[]? stages = null;
        if (_vendor?.IsMouse == true)
        {
            var dpi = new List<XiberiaDpiStage>();
            foreach (var (x, y, color) in _dpiEditors)
            {
                if (!double.IsFinite(x.Value) || !double.IsFinite(y.Value) ||
                    x.Value != Math.Truncate(x.Value) || y.Value != Math.Truncate(y.Value) ||
                    color.Text.Trim().TrimStart('#') is not { Length: 6 } hex ||
                    !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int rgb))
                {
                    VendorStatusText.Text = "请检查 DPI 档位和 RGB 色值（例如 #00B4FF）。";
                    return;
                }
                dpi.Add(new XiberiaDpiStage((int)x.Value, (int)y.Value, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            }
            stages = dpi.ToArray();
        }
        var options = _vendorSettings.Options?.ToArray();
        foreach (var (option, editor) in _vendorEditors)
        {
            int value;
            if (editor is ToggleSwitch toggle)
                value = toggle.IsOn ? 1 : 0;
            else if (editor is ComboBox combo && combo.SelectedItem is int selected)
                value = selected;
            else if (editor is NumberBox number && double.IsFinite(number.Value) &&
                number.Value >= option.Minimum && number.Value <= option.Maximum &&
                number.Value == Math.Truncate(number.Value))
                value = (int)number.Value;
            else
            {
                VendorStatusText.Text = $"请输入有效的{option.Label}。";
                return;
            }
            options![option.Offset] = unchecked((byte)value);
        }
        await RunVendorOperationAsync(_vendorSettings with
        {
            ReportRate = rate,
            Brightness = (int)VendorKeyboardBrightness.Value,
            LightingEffect = _vendor?.IsMouse == false ? (int)VendorLightingEffect.Value : 0,
            LightingSpeed = (int)VendorLightingSpeed.Value,
            Options = options,
            DpiStages = stages,
            ActiveDpiStage = VendorActiveDpi.SelectedIndex
        });
    }

    private async Task RunVendorOperationAsync(XiberiaSettings? changes, int? switchProfile = null,
        bool automatic = false, CancellationToken cancellationToken = default)
    {
        if (_vendorBusy || _vendor is not { } protocol) return;
        _autoReadPending = false;
        _vendorBusy = true;
        UpdateVendorControls();
        VendorStatusText.Text = changes == null ? "正在读取设备…" : "正在写入并校验…";
        try
        {
            if (switchProfile.HasValue)
            {
                _bindingRead = false;
                _keyTravel = null;
                _keyColorRead = false;
                await protocol.SwitchProfileAsync(switchProfile.Value);
            }
            if (changes != null) await protocol.ApplyAsync(changes);
            var settings = await protocol.ReadAsync(cancellationToken);
            if (_vendor != protocol || !IsLoaded) return;
            _vendorSettings = settings;
            VendorProfileCombo.SelectedIndex = settings.Profile;
            BindVendorOptions(protocol, settings.Options);
            VendorRateCombo.SelectedItem = settings.ReportRate;
            if (protocol.IsMouse)
            {
                BindDpiStages(settings, protocol.MaxDpi);
                string battery = PeripheralItem.FormatBattery(settings.BatteryPercent, null);
                VendorStatusText.Text = $"鼠标电量 {battery}{(settings.IsCharging ? " · 充电中" : "")}";
                if (_selected != null) _selected.BatteryPercent = settings.BatteryPercent;
            }
            else
            {
                VendorKeyboardBrightness.Value = settings.Brightness;
                VendorLightingEffect.Value = settings.LightingEffect;
                VendorLightingSpeed.Value = settings.LightingSpeed;
                VendorStatusText.Text = changes == null ? "已读取当前板载设置。" : "回报率如未立即生效，可重新连接键盘。";
            }
            if (changes != null)
                App.MainWindowInstance?.ShowToast("已写入并校验", "设备已确认当前设置。", InfoBarSeverity.Success);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or ArgumentOutOfRangeException)
        {
            if (_vendor != protocol || !IsLoaded) return;
            _vendorSettings = null;
            VendorStatusText.Text = ex.Message;
            if (!automatic)
                App.MainWindowInstance?.ShowToast("设备操作未完成", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            FinishVendorOperation();
        }
    }

    private void BindVendorOptions(XiberiaHidProtocol protocol, byte[]? values)
    {
        VendorAdvancedFields.Children.Clear();
        _vendorEditors.Clear();
        if (values == null) return;

        foreach (var option in protocol.Options)
        {
            if (option.Offset >= values.Length) continue;
            int value = option.Decode(values[option.Offset]);
            if (!option.Allows(value)) continue;
            Control editor = option.Choices != null
                ? new ComboBox { Header = option.Label, ItemsSource = option.Choices, SelectedItem = value }
                : option.Maximum == 1 ? new ToggleSwitch { Header = option.Label, IsOn = value == 1 }
                : new NumberBox
                {
                    Header = option.Label,
                    Minimum = option.Minimum,
                    Maximum = option.Maximum,
                    Value = value,
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
                };
            _vendorEditors.Add((option, editor));
            VendorAdvancedFields.Children.Add(editor);
        }
    }

    private void BindDpiStages(XiberiaSettings settings, int maxDpi)
    {
        VendorDpiRows.Children.Clear();
        _dpiEditors.Clear();
        var stages = settings.DpiStages ?? [];
        foreach (var stage in stages) AddDpiEditor(stage, maxDpi);
        RefreshDpiChoices(settings.ActiveDpiStage);
    }

    private void AddDpiEditor(XiberiaDpiStage stage, int maxDpi)
    {
        var row = new Grid { ColumnSpacing = 8 };
        for (int i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
        var x = new NumberBox { Header = $"档位 {_dpiEditors.Count + 1} X", Minimum = 1, Maximum = maxDpi, Value = stage.X };
        var y = new NumberBox { Header = "DPI Y", Minimum = 1, Maximum = maxDpi, Value = stage.Y };
        var color = new TextBox { Header = "RGB", Text = $"#{stage.Red:X2}{stage.Green:X2}{stage.Blue:X2}", MaxLength = 7 };
        Grid.SetColumn(y, 1);
        Grid.SetColumn(color, 2);
        row.Children.Add(x);
        row.Children.Add(y);
        row.Children.Add(color);
        VendorDpiRows.Children.Add(row);
        _dpiEditors.Add((x, y, color));
    }

    private void RefreshDpiChoices(int active)
    {
        int count = _dpiEditors.Count;
        VendorActiveDpi.ItemsSource = Enumerable.Range(1, count).Select(i => $"档位 {i}").ToArray();
        VendorActiveDpi.SelectedIndex = Math.Min(active, count - 1);
        AddDpiStageButton.IsEnabled = count < 8;
        RemoveDpiStageButton.IsEnabled = count > 1;
    }

    private void AddDpiStage_Click(object sender, RoutedEventArgs e)
    {
        if (_vendor is not { IsMouse: true } protocol || _dpiEditors.Count >= 8) return;
        int selected = VendorActiveDpi.SelectedIndex;
        AddDpiEditor(new XiberiaDpiStage(800, 800, 0, 180, 255), protocol.MaxDpi);
        RefreshDpiChoices(selected);
    }

    private void RemoveDpiStage_Click(object sender, RoutedEventArgs e)
    {
        if (_dpiEditors.Count <= 1) return;
        int selected = VendorActiveDpi.SelectedIndex;
        int last = _dpiEditors.Count - 1;
        _dpiEditors.RemoveAt(last);
        VendorDpiRows.Children.RemoveAt(last);
        RefreshDpiChoices(selected);
    }

    private void InputDeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || InputDeviceCombo.SelectedIndex < 0 || InputDeviceCombo.SelectedIndex >= _inputPeripherals.Count)
            return;
        _selected = _inputPeripherals[InputDeviceCombo.SelectedIndex];
        _selectedId = _selected.Id;
        BindSelectedDevice();
    }

    private void ApplyMouse_Click(object sender, RoutedEventArgs e)
    {
        int speed = (int)MouseSpeedSlider.Value;
        int lines = (int)WheelLinesSlider.Value;
        bool prec = PointerPrecisionToggle.IsOn;
        bool swap = SwapButtonsToggle.IsOn;

        bool ok = speed == _win32Settings.GetMouseSpeed() || _win32Settings.SetMouseSpeed(speed);
        if (lines != Math.Clamp(_loadedWheelLines, -1, 20))
            ok &= _win32Settings.SetWheelScrollLines(lines);
        ok &= prec == _win32Settings.GetEnhancePointerPrecision() || _win32Settings.SetEnhancePointerPrecision(prec);
        ok &= swap == _win32Settings.GetSwapMouseButtons() || _win32Settings.SetSwapMouseButtons(swap);
        LoadSettings();
        ShowApplyResult(ok, "鼠标");
    }

    private void ApplyKeyboard_Click(object sender, RoutedEventArgs e)
    {
        int delay = (int)KeyDelaySlider.Value;
        int speed = (int)KeySpeedSlider.Value;

        bool ok = _win32Settings.SetKeyboardDelay(delay);
        ok &= _win32Settings.SetKeyboardSpeed(speed);
        LoadSettings();
        ShowApplyResult(ok, "键盘");
    }

    private static void ShowApplyResult(bool ok, string deviceType)
    {
        App.MainWindowInstance?.ShowToast(
            ok ? $"{deviceType}系统设置已更新" : $"{deviceType}系统设置未完全应用",
            ok ? "设置适用于当前 Windows 用户。" : "页面已重新读取 Windows 中实际生效的值。",
            ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    private void BackToHome_Click(object sender, RoutedEventArgs e)
    {
        App.MainWindowInstance?.NavigateToTag("Home:Input");
    }
}
