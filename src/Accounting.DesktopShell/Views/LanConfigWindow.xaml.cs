using System.Windows;
using System.Windows.Media;
using Accounting.DesktopShell.Models;
using Accounting.DesktopShell.Services;

namespace Accounting.DesktopShell.Views;

public partial class LanConfigWindow : Window
{
    private readonly ShellConfig _workingConfig;

    public LanConfigWindow(ShellConfig currentConfig)
    {
        InitializeComponent();
        ArgumentNullException.ThrowIfNull(currentConfig);

        _workingConfig = new ShellConfig
        {
            Mode = currentConfig.Mode,
            ServerUrl = currentConfig.ServerUrl,
            UiUrl = currentConfig.UiUrl,
            DeliveryPrinterName = currentConfig.DeliveryPrinterName,
            InvoicePrinterName = currentConfig.InvoicePrinterName,
            DeliveryPaperSize = currentConfig.DeliveryPaperSize,
            InvoicePaperSize = currentConfig.InvoicePaperSize,
            SilentPrint = currentConfig.SilentPrint,
            IsConfigured = currentConfig.IsConfigured
        };

        if (string.Equals(_workingConfig.Mode, "Client", StringComparison.OrdinalIgnoreCase))
        {
            ClientModeRadio.IsChecked = true;
        }
        else
        {
            ServerModeRadio.IsChecked = true;
        }

        ServerUrlTextBox.Text = _workingConfig.ServerUrl;
        UiUrlTextBox.Text = _workingConfig.UiUrl;
    }

    public ShellConfig? SavedConfig { get; private set; }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (ServerUrlTextBox is null)
        {
            return;
        }

        if (ServerModeRadio.IsChecked == true &&
            string.IsNullOrWhiteSpace(ServerUrlTextBox.Text))
        {
            ServerUrlTextBox.Text = "http://localhost:5000";
        }
        else if (ClientModeRadio.IsChecked == true &&
                 string.Equals(ServerUrlTextBox.Text.Trim(), "http://localhost:5000", StringComparison.OrdinalIgnoreCase))
        {
            ServerUrlTextBox.Text = "http://192.168.1.100:5000";
        }
    }

    private async void OnTestConnectionClick(object sender, RoutedEventArgs e)
    {
        TestConnectionButton.IsEnabled = false;
        ShowStatus("Đang kiểm tra kết nối tới máy chủ...", isSuccess: null);

        HealthCheckResult result = await ShellConfigService.TestHealthAsync(ServerUrlTextBox.Text);
        ShowStatus(result.Message, isSuccess: result.IsHealthy);
        TestConnectionButton.IsEnabled = true;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            _workingConfig.Mode = ClientModeRadio.IsChecked == true ? "Client" : "Server";
            _workingConfig.ServerUrl = ShellConfigService.NormalizeUrl(ServerUrlTextBox.Text);
            _workingConfig.UiUrl = string.IsNullOrWhiteSpace(UiUrlTextBox.Text)
                ? string.Empty
                : ShellConfigService.NormalizeUrl(UiUrlTextBox.Text);
            _workingConfig.IsConfigured = true;

            SavedConfig = _workingConfig;
            DialogResult = true;
            Close();
        }
        catch (ArgumentException ex)
        {
            ShowStatus(ex.Message, isSuccess: false);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ShowStatus(string message, bool? isSuccess)
    {
        StatusBanner.Visibility = Visibility.Visible;
        StatusTextBlock.Text = message;

        if (isSuccess is null)
        {
            StatusBanner.Background = new SolidColorBrush(Color.FromRgb(239, 246, 255));
            StatusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253));
            StatusTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(30, 64, 175));
        }
        else if (isSuccess.Value)
        {
            StatusBanner.Background = new SolidColorBrush(Color.FromRgb(240, 253, 244));
            StatusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(134, 239, 172));
            StatusTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(22, 101, 52));
        }
        else
        {
            StatusBanner.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
            StatusBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 165, 165));
            StatusTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(153, 27, 27));
        }
    }
}
