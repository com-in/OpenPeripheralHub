using Microsoft.UI.Xaml.Controls;

namespace OpenPeripheralHub.Views;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        VersionText.Text = $"版本 {typeof(App).Assembly.GetName().Version?.ToString(3)}";
    }
}
