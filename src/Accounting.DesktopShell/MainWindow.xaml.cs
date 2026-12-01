using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Shell;
using Accounting.DesktopShell.Bridge;
using Accounting.DesktopShell.Models;
using Accounting.DesktopShell.Services;
using Accounting.DesktopShell.Views;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Accounting.DesktopShell;

public partial class MainWindow : Window, IDisposable
{
    private readonly ShellConfigService _configService;
    private readonly SilentPrintEngine _silentPrintEngine;
    private readonly HostBridge _hostBridge;
    private CoreWebView2Environment? _sharedEnvironment;
    private bool _isWebViewReady;

    public MainWindow(ShellConfigService configService)
    {
        InitializeComponent();
        _configService = configService;
        _silentPrintEngine = new SilentPrintEngine(
            _configService,
            Dispatcher,
            () => PrintWebView,
            EnsureEnvironmentAsync);
        _hostBridge = new HostBridge(
            _configService,
            _silentPrintEngine,
            OpenLanConfigDialog,
            OnBridgeServerUrlUpdated,
            SelectBackupFolder,
            ShowBrowserPrintPreview);

        Loaded += OnWindowLoaded;
        StateChanged += OnWindowStateChanged;
        Closed += (_, _) => Dispose();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootGrid.Margin = new Thickness(7);
            MaximizeButton.Content = "\uE923";
            MaximizeButton.ToolTip = "Thu gọn";
        }
        else
        {
            RootGrid.Margin = new Thickness(0);
            MaximizeButton.Content = "\uE922";
            MaximizeButton.ToolTip = "Phóng to";
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    public void Dispose()
    {
        _silentPrintEngine.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<CoreWebView2Environment> EnsureEnvironmentAsync()
    {
        if (_sharedEnvironment is not null)
        {
            return _sharedEnvironment;
        }

        _sharedEnvironment = await WebView2RuntimeHelper.CreateEnvironmentAsync(
            _configService.WebViewUserDataFolder);
        return _sharedEnvironment;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ShellConfig cfg = _configService.CurrentConfig;

        if (string.Equals(cfg.Mode, "Client", StringComparison.OrdinalIgnoreCase))
        {
            bool needsConfig = !cfg.IsConfigured;
            if (!needsConfig)
            {
                HealthCheckResult health = await ShellConfigService.TestHealthAsync(cfg.ServerUrl);
                needsConfig = !health.IsHealthy;
            }

            if (needsConfig)
            {
                OpenLanConfigDialog(exitIfCancelledWhenUnconfigured: !cfg.IsConfigured);
            }
        }

        await InitializeWebViewAsync();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            CoreWebView2Environment env = await EnsureEnvironmentAsync();

            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            WebView.CoreWebView2.AddHostObjectToScript("findeskBridge", _hostBridge);
            WebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            WebView.CoreWebView2.NavigationCompleted += OnNavigationCompleted;

            _isWebViewReady = true;
            NavigateToTarget();
        }
        catch (Exception ex)
        {
            ShowOfflineOverlay(
                $"Lỗi khởi tạo WebView2 Runtime: {ex.Message}\n" +
                "Vui lòng đảm bảo máy đã cài Microsoft Edge WebView2 Runtime Evergreen rồi bấm 'Thử kết nối lại'.");
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string rawJson = e.WebMessageAsJson;
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return;
        }

        string responseJson = await _hostBridge.HandleWebMessageAsync(rawJson);
        WebView.CoreWebView2?.PostWebMessageAsJson(responseJson);
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess)
        {
            OfflineOverlay.Visibility = Visibility.Collapsed;
            WebView.Visibility = Visibility.Visible;
            return;
        }

        ShowOfflineOverlay(
            $"Không thể tải giao diện tại {_configService.CurrentConfig.EffectiveUiUrl} (Mã lỗi: {e.WebErrorStatus}).");
    }

    private void NavigateToTarget()
    {
        if (!_isWebViewReady || WebView.CoreWebView2 is null)
        {
            return;
        }

        OfflineOverlay.Visibility = Visibility.Collapsed;
        WebView.Visibility = Visibility.Visible;

        string targetUrl = _configService.CurrentConfig.EffectiveUiUrl;
        Title = $"FinDesk — {(_configService.CurrentConfig.Mode == "Client" ? "Máy trạm LAN" : "Máy chủ")} ({_configService.CurrentConfig.ServerUrl})";
        WebView.CoreWebView2.Navigate(targetUrl);
    }

    private void OpenLanConfigDialog() => OpenLanConfigDialog(exitIfCancelledWhenUnconfigured: false);

    private void OpenLanConfigDialog(bool exitIfCancelledWhenUnconfigured)
    {
        Dispatcher.Invoke(() =>
        {
            LanConfigWindow dialog = new(_configService.CurrentConfig)
            {
                Owner = IsLoaded ? this : null
            };

            bool? accepted = dialog.ShowDialog();
            if (accepted == true && dialog.SavedConfig is not null)
            {
                _configService.SaveConfig(dialog.SavedConfig);
                if (_isWebViewReady)
                {
                    NavigateToTarget();
                }
            }
            else if (exitIfCancelledWhenUnconfigured)
            {
                Application.Current.Shutdown();
            }
        });
    }

    private void OnBridgeServerUrlUpdated(string newServerUrl)
    {
        Dispatcher.Invoke(() =>
        {
            Title = $"FinDesk — {(_configService.CurrentConfig.Mode == "Client" ? "Máy trạm LAN" : "Máy chủ")} ({newServerUrl})";
            if (_isWebViewReady && string.IsNullOrWhiteSpace(_configService.CurrentConfig.UiUrl))
            {
                NavigateToTarget();
            }
        });
    }

    private void ShowOfflineOverlay(string message)
    {
        OfflineMessageText.Text = message;
        WebView.Visibility = Visibility.Collapsed;
        OfflineOverlay.Visibility = Visibility.Visible;
    }

    private async void OnRetryConnectionClick(object sender, RoutedEventArgs e)
    {
        if (!_isWebViewReady || WebView.CoreWebView2 is null)
        {
            await InitializeWebViewAsync();
            return;
        }

        NavigateToTarget();
    }

    private void OnOpenLanConfigClick(object sender, RoutedEventArgs e) => OpenLanConfigDialog();

    private string? SelectBackupFolder(string? initialPath)
    {
        return Dispatcher.Invoke(() =>
        {
            OpenFolderDialog dialog = new()
            {
                Title = "Chọn thư mục lưu trữ / đồng bộ sao lưu FinDesk",
                Multiselect = false
            };

            if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath))
            {
                dialog.InitialDirectory = initialPath;
            }

            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        });
    }

    private bool ShowBrowserPrintPreview()
    {
        return Dispatcher.Invoke(() =>
        {
            if (!_isWebViewReady || WebView.CoreWebView2 is null)
            {
                return false;
            }

            try
            {
                WebView.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                return false;
            }
        });
    }
}
