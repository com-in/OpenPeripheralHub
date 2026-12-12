using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using OpenPeripheralHub.Models;
using Windows.System;

namespace OpenPeripheralHub.Views;

public sealed partial class HomePage : Page
{
    private string _currentFilter = "All";
    private string _searchQuery = "";
    private bool _deviceActionInProgress;
    private bool _showTiles;

    public HomePage()
    {
        InitializeComponent();
        ToolsGrid.SizeChanged += (_, args) =>
        {
            bool compact = args.NewSize.Width < 460;
            ToolsColumn.Width = compact ? new GridLength(0) : GridLength.Auto;
            Grid.SetRow(InventoryActions, compact ? 1 : 0);
            Grid.SetColumn(InventoryActions, compact ? 0 : 1);
        };
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string filterTag && !string.IsNullOrWhiteSpace(filterTag))
        {
            ApplyFilter(filterTag);
        }
    }

    public void ApplyFilter(string tag)
    {
        _currentFilter = tag;
        FilterAllBtn.IsChecked = tag == "All";
        FilterGamepadBtn.IsChecked = tag == "Gamepad";
        FilterBluetoothBtn.IsChecked = tag == "Bluetooth";
        FilterOtherBtn.IsChecked = tag == "Input";
        FilterAudioBtn.IsChecked = tag == "Audio";
        RenderPeripherals();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.PeripheralsChanged += OnPeripheralsChanged;
        RenderPeripherals();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.PeripheralsChanged -= OnPeripheralsChanged;
    }

    private bool _renderPending;

    private void OnPeripheralsChanged()
    {
        if (_renderPending) return;
        _renderPending = DispatcherQueue.TryEnqueue(() =>
        {
            _renderPending = false;
            if (IsLoaded) RenderPeripherals();
        });
    }

    private void RenderPeripherals()
    {
        var all = App.DeviceManager.AllPeripherals.ToList();
        int totalCount = all.Count;
        int gamepadCount = all.Count(p => p.Category == PeripheralCategory.Gamepad);
        int btCount = all.Count(p => p.IsBluetooth);
        int inputCount = all.Count(p => p.Category is PeripheralCategory.Keyboard or PeripheralCategory.Mouse);

        FilterAllBtn.Content = $"全部 ({totalCount})";
        FilterGamepadBtn.Content = $"手柄 ({gamepadCount})";
        FilterBluetoothBtn.Content = $"蓝牙 ({btCount})";
        FilterOtherBtn.Content = $"键鼠 ({inputCount})";
        FilterAudioBtn.Content = $"音频 ({all.Count(p => p.Category == PeripheralCategory.Audio)})";

        SummaryText.Text = $"已发现 {totalCount} 台 · {all.Count(p => p.IsConnected)} 台已连接";

        var filtered = _currentFilter switch
        {
            "Gamepad" => all.Where(p => p.Category == PeripheralCategory.Gamepad),
            "Bluetooth" => all.Where(p => p.IsBluetooth),
            "Input" => all.Where(p => p.Category is PeripheralCategory.Keyboard or PeripheralCategory.Mouse),
            "Audio" => all.Where(p => p.Category == PeripheralCategory.Audio),
            _ => all.AsEnumerable()
        };

        if (!string.IsNullOrWhiteSpace(_searchQuery))
        {
            string q = _searchQuery.Trim();
            filtered = filtered.Where(p =>
                p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.ProtocolBadge.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.AddressOrIds.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var result = filtered.ToList();

        DeviceListPanel.Children.Clear();
        DeviceTiles.Children.Clear();
        DeviceListPanel.Visibility = _showTiles ? Visibility.Collapsed : Visibility.Visible;
        DeviceTiles.Visibility = _showTiles ? Visibility.Visible : Visibility.Collapsed;
        Panel inventory = _showTiles ? DeviceTiles : DeviceListPanel;
        foreach (var item in result)
        {
            inventory.Children.Add(BuildPeripheralCard(item, _showTiles));
        }

        EmptyStateCard.Visibility = result.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = totalCount == 0 ? "暂无外设" : "没有匹配的外设";
        EmptyHint.Text = totalCount == 0
            ? "连接 USB 设备后刷新，或使用「添加外设」配对蓝牙手柄。"
            : "试试其他分类，或清除搜索词。";
    }

    private Border BuildPeripheralCard(PeripheralItem item, bool tile)
    {
        bool selected = item.IsActive && item.IsConnected;
        var card = new Border
        {
            Style = (Style)Application.Current.Resources["SurfaceCardStyle"],
            Padding = new Thickness(16, 12, 16, 12)
        };
        var row = new Grid { ColumnSpacing = 12, RowSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var actionColumn = new ColumnDefinition { Width = GridLength.Auto };
        row.ColumnDefinitions.Add(actionColumn);
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var icon = new Border
        {
            Width = 42,
            Height = 42,
            Style = (Style)Application.Current.Resources[selected ? "SelectedDeviceIconStyle" : "DeviceIconStyle"],
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon { Glyph = item.CategoryIconGlyph, FontSize = 19 }
        };
        row.Children.Add(icon);

        var identity = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock
        {
            Text = item.Name,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTipService.SetToolTip(name, item.Name);
        identity.Children.Add(name);

        string status = selected ? "已选中" : item.StatusText;
        string details = $"{item.ConnectionBadge}  ·  {status}";
        if (item.BatteryPercent.HasValue || item.BatteryBand.HasValue)
            details += $"  ·  {item.BatteryText}";
        var metadata = new TextBlock
        {
            Style = (Style)Application.Current.Resources["WorkspaceDescriptionStyle"],
            Text = details,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        };
        ToolTipService.SetToolTip(metadata, $"{details}\n{item.ProtocolBadge}\n{item.AddressOrIds}");
        identity.Children.Add(metadata);
        Grid.SetColumn(identity, 1);
        row.Children.Add(identity);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (item.GamepadProtocol is { } protocol)
        {
            if (!selected)
            {
                var select = CreateDeviceButton(item.IsConnected ? "选中" : "连接", item.Name, "\uE73E", iconOnly: tile);
                select.Click += async (_, _) => await UseGamepadAsync(select, item, configure: false, vibrate: false);
                actions.Children.Add(select);
            }

            var configure = CreateDeviceButton(protocol.SupportsHardwareConfig ? "配置" : "本地方案",
                item.Name, "\uE713", accent: selected, iconOnly: tile);
            configure.Click += async (_, _) => await UseGamepadAsync(configure, item, configure: true, vibrate: false);
            actions.Children.Add(configure);

            var vibrate = CreateDeviceButton("震动测试", item.Name, "\uE91B", iconOnly: true);
            vibrate.Click += async (_, _) => await UseGamepadAsync(vibrate, item, configure: false, vibrate: true);
            actions.Children.Add(vibrate);
        }
        else if (item.IsPairedBluetoothOnly && !string.IsNullOrEmpty(item.BluetoothDeviceId))
        {
            var connect = CreateDeviceButton("连接", item.Name, "\uE702");
            connect.Click += async (_, _) => await ConnectBluetoothAsync(connect, item);
            actions.Children.Add(connect);
        }
        else
        {
            var configure = CreateDeviceButton("配置", item.Name, "\uE713");
            configure.Click += (_, _) =>
            {
                if (item.AudioEndpointId != null) App.MainWindowInstance?.NavigateToAudio(item);
                else App.MainWindowInstance?.NavigateToInputConfig(item);
            };
            actions.Children.Add(configure);
        }

        if (tile)
        {
            var content = new Grid { RowSpacing = 8 };
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.Children.Remove(icon);
            row.Children.Remove(identity);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(icon);
            identity.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(identity, 0);
            Grid.SetRow(identity, 1);
            content.Children.Add(identity);
            Grid.SetRow(actions, 2);
            content.Children.Add(actions);
            card.Child = content;
            return card;
        }

        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);
        card.Child = row;
        card.SizeChanged += (_, args) =>
        {
            bool compact = args.NewSize.Width < 460;
            actionColumn.Width = compact ? new GridLength(0) : GridLength.Auto;
            Grid.SetRow(actions, compact ? 1 : 0);
            Grid.SetColumn(actions, compact ? 1 : 2);
        };
        return card;
    }

    private void LayoutButton_Click(object sender, RoutedEventArgs e)
    {
        _showTiles = ReferenceEquals(sender, TileViewButton);
        ListViewButton.IsChecked = !_showTiles;
        TileViewButton.IsChecked = _showTiles;
        RenderPeripherals();
    }

    private static Button CreateDeviceButton(string label, string name, string glyph, bool accent = false, bool iconOnly = false)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = 13 };
        var button = new Button { CornerRadius = new CornerRadius(7), Content = icon };
        if (!iconOnly)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = label });
            button.Content = content;
        }
        if (accent)
            button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{label} {name}");
        ToolTipService.SetToolTip(button, label);
        return button;
    }

    private async Task ConnectBluetoothAsync(Button button, PeripheralItem item)
    {
        if (_deviceActionInProgress || item.BluetoothDeviceId is not { Length: > 0 } id) return;
        _deviceActionInProgress = true;
        button.IsEnabled = false;
        try
        {
            var manager = App.DeviceManager;
            bool isBle = item.ProtocolBadge.Contains("LE", StringComparison.OrdinalIgnoreCase);
            if (await manager.BluetoothDiscovery.TryWakeOrConnectAsync(id, isBle))
            {
                await manager.ScanAndConnectAsync();
                var device = manager.AllPeripherals.FirstOrDefault(p => p.BluetoothDeviceId == id)?.GamepadProtocol;
                if (device != null && await manager.SelectDeviceAsync(device))
                {
                    App.MainWindowInstance?.ShowToast("蓝牙已连接", $"{item.Name} 已选中。", InfoBarSeverity.Success);
                    return;
                }
            }
            App.MainWindowInstance?.ShowToast("未能选中蓝牙手柄", $"请唤醒 {item.Name}，然后刷新扫描。", InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            App.MainWindowInstance?.ShowToast("蓝牙连接失败", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _deviceActionInProgress = false;
            button.IsEnabled = true;
        }
    }


    private async Task UseGamepadAsync(Button button, PeripheralItem item, bool configure, bool vibrate)
    {
        if (_deviceActionInProgress || item.GamepadProtocol is not { } requested) return;
        _deviceActionInProgress = true;
        button.IsEnabled = false;
        try
        {
            var manager = App.DeviceManager;
            if (!await manager.SelectDeviceAsync(requested) ||
                manager.ActiveDevice is not { IsConnected: true } active ||
                !string.Equals(active.DevicePath, requested.DevicePath, StringComparison.OrdinalIgnoreCase))
            {
                App.MainWindowInstance?.ShowToast("设备连接失败", $"无法选中 {item.Name}，请检查连接状态。", InfoBarSeverity.Error);
                return;
            }

            if (configure && IsLoaded)
                App.MainWindowInstance?.NavigateToTag("Dashboard");
            else if (vibrate)
                await active.TestVibrationAsync(160, 160, 350);
            else if (!configure)
                App.MainWindowInstance?.ShowToast("已切换设备", $"当前激活：{item.Name}", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.MainWindowInstance?.ShowToast("设备操作失败", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            button.IsEnabled = true;
            _deviceActionInProgress = false;
        }
    }

    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton clicked || clicked.Tag is not string tag) return;
        ApplyFilter(tag);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchQuery = SearchBox.Text ?? "";
        RenderPeripherals();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        ScanRing.Visibility = Visibility.Visible;
        ScanRing.IsActive = true;
        try
        {
            await App.DeviceManager.ScanAndConnectAsync();
            App.MainWindowInstance?.ShowToast("扫描完成", $"共发现 {App.DeviceManager.AllPeripherals.Count} 台外设。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.MainWindowInstance?.ShowToast("扫描失败", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            ScanRing.IsActive = false;
            ScanRing.Visibility = Visibility.Collapsed;
            RefreshButton.IsEnabled = true;
        }
    }

    private async void AddPeripheralButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddPeripheralDialog
        {
            XamlRoot = this.XamlRoot
        };
        await dialog.ShowAsync();
        RenderPeripherals();
    }

    private async void OpenBluetoothSettings_Click(object sender, RoutedEventArgs e)
    {
        await Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));
    }
}
