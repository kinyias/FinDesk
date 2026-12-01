using System.Windows;
using Accounting.DesktopShell.Services;

namespace Accounting.DesktopShell;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        WebView2RuntimeHelper.SanitizeEnvironmentVariables();

        ShellConfigService configService = new(e.Args);
        MainWindow window = new(configService);
        MainWindow = window;
        window.Show();
    }
}
