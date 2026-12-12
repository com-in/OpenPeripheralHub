using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Views;
using Windows.Graphics;

namespace OpenPeripheralHub;

public sealed partial class MainWindow : Window
{
    private readonly DispatcherQueueTimer _toastTimer;

    public MainWindow()
    {
        InitializeComponent();
        _toastTimer = DispatcherQueue.CreateTimer();
        _toastTimer.Interval = TimeSpan.FromSeconds(3);
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => StatusToast.IsOpen = false;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);

        RootGrid.Loaded += SetInitialWindowBounds;

        Closed += OnWindowClosed;

        NavView.SelectedItem = NavView.MenuItems[0];
        NavigatePageOnly("Home");

        _ = InitializeDevicesAsync();
    }

    private void SetInitialWindowBounds(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= SetInitialWindowBounds;
        double scale = RootGrid.XamlRoot.RasterizationScale;
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        if (workArea.Width <= 0 || workArea.Height <= 0) return;

        int width = Math.Min(Math.Max(1360, (int)Math.Round(1160 * scale)), workArea.Width);
        int height = Math.Min(Math.Max(880, (int)Math.Round(710 * scale)), workArea.Height);
        AppWindow.MoveAndResize(new RectInt32(workArea.X + (workArea.Width - width) / 2,
            workArea.Y + (workArea.Height - height) / 2, width, height));
    }
    private async System.Threading.Tasks.Task InitializeDevicesAsync()
    {
        try { await App.DeviceManager.ScanAndConnectAsync(); }
        catch (Exception ex)
        {
            if (!_isClosed) ShowToast("启动扫描失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private bool _isClosed;
    private bool _selectingNavigationItem;

    private async void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _toastTimer.Stop();
        await App.DeviceManager.ShutdownAsync();
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_selectingNavigationItem) return;
        if (args.SelectedItemContainer?.Tag is not string tag) return;
        NavigatePageOnly(tag);
    }

    public void NavigateToTag(string tag)
    {
        SelectNavigationItem(tag);
        NavigatePageOnly(tag);
    }

    private void SelectNavigationItem(string tag)
    {
        _selectingNavigationItem = true;
        try
        {
            if (!TrySelectNavItem(NavView.MenuItems, tag) &&
                !TrySelectNavItem(NavView.FooterMenuItems, tag) &&
                tag.StartsWith("Home:", StringComparison.Ordinal))
                TrySelectNavItem(NavView.MenuItems, "Home");
        }
        finally
        {
            _selectingNavigationItem = false;
        }
    }

    private bool TrySelectNavItem(System.Collections.Generic.IList<object> items, string tag)
    {
        foreach (var item in items)
        {
            if (item is NavigationViewItem navItem)
            {
                if (navItem.Tag as string == tag)
                {
                    NavView.SelectedItem = navItem;
                    return true;
                }
                if (navItem.MenuItems.Count > 0 && TrySelectNavItem(navItem.MenuItems, tag))
                {
                    navItem.IsExpanded = true;
                    return true;
                }
            }
        }
        return false;
    }

    public void NavigateToInputConfig(PeripheralItem item)
    {
        SelectNavigationItem("InputConfig");
        if (ContentFrame.Content is InputPeripheralConfigPage page)
            page.SelectPeripheral(item.Id);
        else
            ContentFrame.Navigate(typeof(InputPeripheralConfigPage), item.Id, new EntranceNavigationTransitionInfo());
    }

    public void NavigateToAudio(PeripheralItem item)
    {
        SelectNavigationItem("Audio");
        if (ContentFrame.Content is AudioPage page)
            page.SelectEndpoint(item.Id);
        else
            ContentFrame.Navigate(typeof(AudioPage), item.Id, new EntranceNavigationTransitionInfo());
    }

    private void NavigatePageOnly(string tag)
    {
        if (tag == "Home" || tag.StartsWith("Home:", StringComparison.Ordinal))
        {
            string filter = tag.StartsWith("Home:", StringComparison.Ordinal) ? tag["Home:".Length..] : "All";
            if (ContentFrame.Content is HomePage existingHome)
            {
                existingHome.ApplyFilter(filter);
                return;
            }
            ContentFrame.Navigate(typeof(HomePage), filter, new EntranceNavigationTransitionInfo());
            return;
        }

        Type pageType = tag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Mapping" => typeof(MappingPage),
            "Sticks" => typeof(SticksPage),
            "Triggers" => typeof(TriggersPage),
            "Motors" => typeof(MotorsPage),
            "Lighting" => typeof(LightingPage),
            "Motion" => typeof(MotionPage),
            "Macro" => typeof(MacroPage),
            "InputConfig" => typeof(InputPeripheralConfigPage),
            "Audio" => typeof(AudioPage),
            "DiagnosticsDfu" => typeof(DiagnosticsDfuPage),
            "About" => typeof(AboutPage),
            _ => typeof(HomePage)
        };
        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType, null, new EntranceNavigationTransitionInfo());
        }
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        var current = RootGrid.ActualTheme;
        if (current == ElementTheme.Dark)
        {
            RootGrid.RequestedTheme = ElementTheme.Light;
            ThemeToggleIcon.Glyph = "\uE708";
        }
        else
        {
            RootGrid.RequestedTheme = ElementTheme.Dark;
            ThemeToggleIcon.Glyph = "\uE706";
        }
    }

    public void ShowToast(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        if (_isClosed) return;
        DispatcherQueue?.TryEnqueue(() =>
        {
            if (_isClosed) return;
            StatusToast.Title = title;
            StatusToast.Message = message;
            StatusToast.Severity = severity;
            StatusToast.IsOpen = true;
            _toastTimer.Stop();
            _toastTimer.Start();
        });
    }
}
