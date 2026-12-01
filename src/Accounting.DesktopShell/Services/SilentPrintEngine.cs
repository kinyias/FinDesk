using System.Globalization;
using System.Text.Json;
using System.Windows.Threading;
using Accounting.DesktopShell.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Accounting.DesktopShell.Services;

public sealed record PrintPaperSpec(
    string NormalizedPaperSize,
    double WidthInches,
    double HeightInches,
    bool IsLandscape,
    double MarginTopBottomInches,
    double MarginLeftRightInches,
    bool IsContinuousRoll);

public sealed record SilentPrintResult(
    bool Success,
    string TemplateType,
    string PrinterName,
    string PaperSize,
    string PrintStatus,
    string Message);

/// <summary>
/// Động cơ in im lặng (Silent Print) chạy tuần tự trên WebView2 ẩn để in trực tiếp
/// ra nhiều máy in LAN/USB mà không bật hộp thoại Print Dialog và không đè job in khi ấn F9.
/// </summary>
public sealed class SilentPrintEngine(
    ShellConfigService configService,
    Dispatcher dispatcher,
    Func<WebView2> getPrintWebView,
    Func<Task<CoreWebView2Environment>> getEnvironmentAsync) : IDisposable
{
    private readonly SemaphoreSlim _printQueueLock = new(1, 1);
    private bool _isPrintWebViewInitialized;

    public static PrintPaperSpec ResolvePaperSpec(string? paperSize)
    {
        string normalized = ShellConfigService.NormalizePaperSize(paperSize, fallback: "A4");
        return normalized switch
        {
            // A5 Dọc: 148mm x 210mm -> 5.83" x 8.27"
            "A5" => new PrintPaperSpec("A5", 5.83, 8.27, IsLandscape: false, 0.22, 0.22, IsContinuousRoll: false),
            // A5 Ngang: xoay Landscape trên khổ 148mm x 210mm
            "A5Landscape" => new PrintPaperSpec("A5Landscape", 5.83, 8.27, IsLandscape: true, 0.22, 0.25, IsContinuousRoll: false),
            // K80 Nhiệt 80mm: 80mm = 3.15", chiều cao tính động theo nội dung để không cắt giữa chừng
            "K80" => new PrintPaperSpec("K80", 3.15, 11.69, IsLandscape: false, 0.08, 0.06, IsContinuousRoll: true),
            // A4 Dọc chuẩn: 210mm x 297mm -> 8.27" x 11.69"
            _ => new PrintPaperSpec("A4", 8.27, 11.69, IsLandscape: false, 0.32, 0.32, IsContinuousRoll: false)
        };
    }

    public async Task<SilentPrintResult> EnqueueSilentPrintAsync(
        string templateType,
        string htmlContent,
        string? paperSizeOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(htmlContent))
        {
            return new SilentPrintResult(false, templateType, string.Empty, paperSizeOverride ?? "A4", "InvalidContent", "Nội dung mẫu in trống.");
        }

        string normalizedTemplate = string.Equals(templateType, "delivery", StringComparison.OrdinalIgnoreCase)
            ? "delivery"
            : "invoice";

        ShellConfig cfg = configService.CurrentConfig;
        string targetPrinter = normalizedTemplate == "delivery"
            ? cfg.DeliveryPrinterName
            : cfg.InvoicePrinterName;

        if (string.IsNullOrWhiteSpace(targetPrinter))
        {
            targetPrinter = ShellConfigService.GetInstalledPrinters().DefaultPrinter ?? string.Empty;
        }

        string chosenPaper = !string.IsNullOrWhiteSpace(paperSizeOverride)
            ? paperSizeOverride
            : (normalizedTemplate == "delivery" ? cfg.DeliveryPaperSize : cfg.InvoicePaperSize);

        PrintPaperSpec spec = ResolvePaperSpec(chosenPaper);

        await _printQueueLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await dispatcher.InvokeAsync(async () =>
            {
                WebView2 webView = getPrintWebView();
                if (!_isPrintWebViewInitialized)
                {
                    CoreWebView2Environment env = await getEnvironmentAsync();
                    await webView.EnsureCoreWebView2Async(env);
                    webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                    webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                    _isPrintWebViewInitialized = true;
                }

                await NavigateHtmlAndWaitAsync(webView.CoreWebView2, htmlContent, cancellationToken);

                double effectiveHeightInches = spec.HeightInches;
                if (spec.IsContinuousRoll)
                {
                    effectiveHeightInches = await MeasureContinuousRollHeightInchesAsync(webView.CoreWebView2);
                }

                CoreWebView2PrintSettings printSettings = webView.CoreWebView2.Environment.CreatePrintSettings();
                printSettings.ShouldPrintBackgrounds = true;
                printSettings.ShouldPrintHeaderAndFooter = false;
                printSettings.ShouldPrintSelectionOnly = false;
                printSettings.ScaleFactor = 1.0;
                printSettings.MediaSize = CoreWebView2PrintMediaSize.Custom;
                printSettings.PageWidth = spec.WidthInches;
                printSettings.PageHeight = effectiveHeightInches;
                printSettings.Orientation = spec.IsLandscape
                    ? CoreWebView2PrintOrientation.Landscape
                    : CoreWebView2PrintOrientation.Portrait;
                printSettings.MarginTop = spec.MarginTopBottomInches;
                printSettings.MarginBottom = spec.MarginTopBottomInches;
                printSettings.MarginLeft = spec.MarginLeftRightInches;
                printSettings.MarginRight = spec.MarginLeftRightInches;

                if (!string.IsNullOrWhiteSpace(targetPrinter))
                {
                    printSettings.PrinterName = targetPrinter;
                }

                CoreWebView2PrintStatus status = await webView.CoreWebView2.PrintAsync(printSettings);
                string resolvedPrinterDisplay = string.IsNullOrWhiteSpace(targetPrinter)
                    ? "Máy in mặc định hệ thống"
                    : targetPrinter;

                return status switch
                {
                    CoreWebView2PrintStatus.Succeeded => new SilentPrintResult(
                        true,
                        normalizedTemplate,
                        resolvedPrinterDisplay,
                        spec.NormalizedPaperSize,
                        status.ToString(),
                        $"Đã gửi lệnh in im lặng ({spec.NormalizedPaperSize}) tới '{resolvedPrinterDisplay}'."),
                    CoreWebView2PrintStatus.PrinterUnavailable => new SilentPrintResult(
                        false,
                        normalizedTemplate,
                        resolvedPrinterDisplay,
                        spec.NormalizedPaperSize,
                        status.ToString(),
                        $"Máy in '{resolvedPrinterDisplay}' không sẵn sàng hoặc chưa kết nối."),
                    _ => new SilentPrintResult(
                        false,
                        normalizedTemplate,
                        resolvedPrinterDisplay,
                        spec.NormalizedPaperSize,
                        status.ToString(),
                        $"In thất bại với trạng thái: {status}.")
                };
            }).Task.Unwrap();
        }
        finally
        {
            _printQueueLock.Release();
        }
    }

    private static async Task NavigateHtmlAndWaitAsync(
        CoreWebView2 coreWebView,
        string htmlContent,
        CancellationToken cancellationToken)
    {
        TaskCompletionSource<bool> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            coreWebView.NavigationCompleted -= OnNavigationCompleted;
            tcs.TrySetResult(args.IsSuccess);
        }

        coreWebView.NavigationCompleted += OnNavigationCompleted;
        using CancellationTokenRegistration reg = cancellationToken.Register(() =>
        {
            coreWebView.NavigationCompleted -= OnNavigationCompleted;
            tcs.TrySetCanceled(cancellationToken);
        });

        coreWebView.NavigateToString(htmlContent);
        await tcs.Task;
        await Task.Delay(120, cancellationToken);
    }

    private static async Task<double> MeasureContinuousRollHeightInchesAsync(CoreWebView2 coreWebView)
    {
        try
        {
            string raw = await coreWebView.ExecuteScriptAsync(
                "Math.max(document.documentElement.scrollHeight || 0, document.body?.scrollHeight || 0)");
            if (double.TryParse(raw.Trim('"'), NumberStyles.Any, CultureInfo.InvariantCulture, out double px) && px > 0)
            {
                double inches = (px / 96.0) + 0.45;
                return Math.Clamp(inches, 4.0, 48.0);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Fallback gracefully to default length
        }

        return 11.69;
    }

    public void Dispose() => _printQueueLock.Dispose();
}
