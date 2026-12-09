using Microsoft.UI.Xaml;
using OpenPeripheralHub.Services;

namespace OpenPeripheralHub;

public partial class App : Application
{
    public static DeviceManagerService DeviceManager { get; } = new();
    public static ProfileStorageService ProfileStorage { get; } = new();
    public static MainWindow? MainWindowInstance { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindowInstance = new MainWindow();
        MainWindowInstance.Activate();
    }
}
