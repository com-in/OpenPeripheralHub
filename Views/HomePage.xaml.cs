using System;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using OpenPeripheralHub.Models;
using Windows.System;

namespace OpenPeripheralHub.Views;

public sealed partial class HomePage : Page
{
    private string _currentFilter = "All";
    private string _searchQuery = "";

    public HomePage()
    {
        InitializeComponent();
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
        RenderPeripherals();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.PeripheralsChanged += OnPeripheralsChanged;
        App.DeviceManager.ActiveDeviceChanged += OnPeripheralsChanged;
        RenderPeripherals();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.PeripheralsChanged -= OnPeripheralsChanged;
        App.DeviceManager.ActiveDeviceChanged -= OnPeripheralsChanged;
    }

    private void OnPeripheralsChanged()
    {
        DispatcherQueue.TryEnqueue(RenderPeripherals);
    }

    private void RenderPeripherals()
    {
        var all = App.DeviceManager.AllPeripherals.ToList();
        int totalCount = all.Count;
        int gamepadCount = all.Count(p => p.Category == PeripheralCategory.Gamepad);
        int btCount = all.Count(p => p.IsBluetooth);
        int inputCount = all.Count(p => p.Category is PeripheralCategory.Keyboard or PeripheralCategory.Mouse);

        StatTotalText.Text = totalCount.ToString();
        StatGamepadText.Text = gamepadCount.ToString();
        StatBluetoothText.Text = btCount.ToString();
        StatInputText.Text = inputCount.ToString();

        FilterAllBtn.Content = $"全部外设 ({totalCount})";
        FilterGamepadBtn.Content = $"手柄 ({gamepadCount})";
        FilterBluetoothBtn.Content = $"蓝牙设备 ({btCount})";
        FilterOtherBtn.Content = $"键盘与鼠标 ({inputCount})";

        string activeName = App.DeviceManager.ActiveDevice?.Descriptor.DisplayName ?? "未选择";
        SummaryText.Text = $"统一管理有线、2.4G 无线与蓝牙外设 · 当前激活：{activeName}";

        var filtered = _currentFilter switch
        {
            "Gamepad" => all.Where(p => p.Category == PeripheralCategory.Gamepad),
            "Bluetooth" => all.Where(p => p.IsBluetooth),
            "Input" => all.Where(p => p.Category is PeripheralCategory.Keyboard or PeripheralCategory.Mouse),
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

        PeripheralGrid.Items.Clear();
        foreach (var item in result)
        {
            PeripheralGrid.Items.Add(BuildPeripheralCard(item));
        }

        EmptyStateCard.Visibility = result.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border BuildPeripheralCard(PeripheralItem item)
    {
        var normalBorder = item.IsActive
            ? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]
            : (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];

        var card = new Border
        {
            Width = 360,
            MinHeight = 196,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(20),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderThickness = new Thickness(item.IsActive ? 2 : 1),
            BorderBrush = normalBorder
        };

        card.PointerEntered += (_, _) =>
        {
            if (!item.IsActive)
                card.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        };
        card.PointerExited += (_, _) =>
        {
            if (!item.IsActive)
                card.BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
        };

        var root = new Grid { RowSpacing = 14 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Row 0: Icon + Title + Status Pill
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconContainer = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(10),
            Background = item.IsBluetooth
                ? new SolidColorBrush(ColorHelper.FromArgb(34, 0, 120, 215))
                : item.IsActive
                    ? new SolidColorBrush(ColorHelper.FromArgb(36, 0, 153, 188))
                    : (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"]
        };
        iconContainer.Child = new FontIcon
        {
            Glyph = item.CategoryIconGlyph,
            FontSize = 21,
            Foreground = item.IsBluetooth
                ? new SolidColorBrush(ColorHelper.FromArgb(255, 0, 120, 215))
                : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"]
        };
        Grid.SetColumn(iconContainer, 0);
        header.Children.Add(iconContainer);

        var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = item.Subtitle,
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(titleStack, 1);
        header.Children.Add(titleStack);

        var dotColor = item.IsConnected
            ? ColorHelper.FromArgb(255, 16, 137, 62)
            : ColorHelper.FromArgb(255, 196, 127, 23);

        var statusContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        statusContent.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = new SolidColorBrush(dotColor),
            VerticalAlignment = VerticalAlignment.Center
        });
        statusContent.Children.Add(new TextBlock
        {
            Text = item.StatusText,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(dotColor)
        });

        var statusBadge = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(9, 4, 9, 4),
            VerticalAlignment = VerticalAlignment.Top,
            Background = item.IsConnected
                ? new SolidColorBrush(ColorHelper.FromArgb(28, 16, 137, 62))
                : new SolidColorBrush(ColorHelper.FromArgb(28, 196, 127, 23)),
            Child = statusContent
        };
        Grid.SetColumn(statusBadge, 2);
        header.Children.Add(statusBadge);

        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // Row 1: Tags + Battery bar + Address
        var metaStack = new StackPanel { Spacing = 8 };
        var tagsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };

        string connGlyph = item.ConnectionMode switch
        {
            ConnectionMode.Bluetooth => "\uE702",
            ConnectionMode.Wireless => "\uE701",
            ConnectionMode.Wired => "\uE88E",
            _ => ""
        };
        tagsRow.Children.Add(BuildMiniTag(item.ConnectionBadge, connGlyph));
        if (!string.IsNullOrWhiteSpace(item.ProtocolBadge))
            tagsRow.Children.Add(BuildMiniTag(item.ProtocolBadge));

        metaStack.Children.Add(tagsRow);

        if (item.BatteryPercent.HasValue)
        {
            int pct = Math.Clamp(item.BatteryPercent.Value, 0, 100);
            var batRow = new Grid { ColumnSpacing = 8 };
            batRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            batRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            batRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            batRow.Children.Add(new FontIcon
            {
                Glyph = "\uE83F",
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });

            var bar = new ProgressBar
            {
                Value = pct,
                Maximum = 100,
                Height = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = pct > 50
                    ? new SolidColorBrush(ColorHelper.FromArgb(255, 16, 137, 62))
                    : pct > 20
                        ? new SolidColorBrush(ColorHelper.FromArgb(255, 202, 138, 4))
                        : new SolidColorBrush(ColorHelper.FromArgb(255, 220, 38, 38))
            };
            Grid.SetColumn(bar, 1);
            batRow.Children.Add(bar);

            var batText = new TextBlock
            {
                Text = $"{pct}%",
                FontSize = 11.5,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            };
            Grid.SetColumn(batText, 2);
            batRow.Children.Add(batText);

            metaStack.Children.Add(batRow);
        }

        metaStack.Children.Add(new TextBlock
        {
            Text = item.AddressOrIds,
            FontSize = 11.5,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        Grid.SetRow(metaStack, 1);
        root.Children.Add(metaStack);

        // Row 2: Action buttons
        var actionsGrid = new Grid { ColumnSpacing = 8 };
        actionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

        if (item.GamepadProtocol != null)
        {
            var configBtn = new Button
            {
                CornerRadius = new CornerRadius(7),
                Content = BuildButtonContent(item.IsActive ? "\uE713" : "\uE7FC", item.IsActive ? "进入配置" : "激活并配置")
            };
            if (!item.IsActive)
                configBtn.Style = (Style)Application.Current.Resources["AccentButtonStyle"];

            configBtn.Click += async (_, _) =>
            {
                await App.DeviceManager.SelectDeviceAsync(item.GamepadProtocol);
                App.MainWindowInstance?.NavigateToTag("Dashboard");
            };
            leftActions.Children.Add(configBtn);

            var rumbleBtn = new Button
            {
                CornerRadius = new CornerRadius(7),
                Content = BuildButtonContent("\uE91B", "震动")
            };
            rumbleBtn.Click += async (_, _) =>
            {
                if (App.DeviceManager.ActiveDevice != item.GamepadProtocol)
                    await App.DeviceManager.SelectDeviceAsync(item.GamepadProtocol);
                await item.GamepadProtocol.TestVibrationAsync(160, 160, 350);
                App.MainWindowInstance?.ShowToast("震动测试", $"已向 {item.Name} 发送震动指令。", InfoBarSeverity.Informational);
            };
            leftActions.Children.Add(rumbleBtn);
        }
        else if (item.IsPairedBluetoothOnly && !string.IsNullOrEmpty(item.BluetoothDeviceId))
        {
            var connectBtn = new Button
            {
                CornerRadius = new CornerRadius(7),
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                Content = BuildButtonContent("\uE702", "连接蓝牙手柄")
            };
            connectBtn.Click += async (_, _) =>
            {
                connectBtn.IsEnabled = false;
                connectBtn.Content = "连接中...";
                bool isBle = item.ProtocolBadge.Contains("LE", StringComparison.OrdinalIgnoreCase);
                bool ok = await App.DeviceManager.BluetoothDiscovery.TryWakeOrConnectAsync(item.BluetoothDeviceId, isBle);
                if (ok)
                {
                    await App.DeviceManager.ScanAndConnectAsync();
                    App.MainWindowInstance?.ShowToast("蓝牙已连接", $"{item.Name} 已连接并就绪。", InfoBarSeverity.Success);
                }
                else
                {
                    App.MainWindowInstance?.ShowToast(
                        "请唤醒蓝牙手柄",
                        $"请按下 {item.Name} 的电源/Home 键唤醒设备，随后点击“刷新扫描”。",
                        InfoBarSeverity.Warning);
                    connectBtn.Content = BuildButtonContent("\uE702", "连接蓝牙手柄");
                    connectBtn.IsEnabled = true;
                }
            };
            leftActions.Children.Add(connectBtn);
        }
        else
        {
            leftActions.Children.Add(new TextBlock
            {
                Text = "已由系统 HID 驱动就绪",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
        }

        Grid.SetColumn(leftActions, 0);
        actionsGrid.Children.Add(leftActions);

        Grid.SetRow(actionsGrid, 2);
        root.Children.Add(actionsGrid);

        card.Child = root;
        return card;
    }

    private static StackPanel BuildButtonContent(string glyph, string label)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        sp.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13 });
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12.5 });
        return sp;
    }

    private static Border BuildMiniTag(string text, string? iconGlyph = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (!string.IsNullOrEmpty(iconGlyph))
        {
            panel.Children.Add(new FontIcon { Glyph = iconGlyph, FontSize = 11 });
        }
        panel.Children.Add(new TextBlock { Text = text, FontSize = 11 });

        return new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 3, 7, 3),
            Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"],
            Child = panel
        };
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
            RenderPeripherals();
            App.MainWindowInstance?.ShowToast("扫描完成", $"共发现 {App.DeviceManager.AllPeripherals.Count} 台外设。", InfoBarSeverity.Success);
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
