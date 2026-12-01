using System.Text.Json.Serialization;

namespace Accounting.DesktopShell.Models;

public sealed class ShellConfig
{
    public string Mode { get; set; } = "Server";
    public string ServerUrl { get; set; } = "http://localhost:5000";
    public string UiUrl { get; set; } = string.Empty;
    public string DeliveryPrinterName { get; set; } = string.Empty;
    public string InvoicePrinterName { get; set; } = string.Empty;
    public string DeliveryPaperSize { get; set; } = "A5";
    public string InvoicePaperSize { get; set; } = "A4";
    public bool SilentPrint { get; set; } = true;
    public bool IsConfigured { get; set; }

    [JsonIgnore]
    public string EffectiveUiUrl =>
        !string.IsNullOrWhiteSpace(UiUrl) ? UiUrl.TrimEnd('/') : ServerUrl.TrimEnd('/');
}

public sealed record AppBridgeConfigDto(
    string Mode,
    string ServerUrl,
    string UiUrl,
    string MachineName,
    bool IsDesktopShell,
    string DeliveryPrinterName,
    string InvoicePrinterName,
    string DeliveryPaperSize,
    string InvoicePaperSize,
    bool SilentPrint);

public sealed record InstalledPrintersDto(
    string? DefaultPrinter,
    IReadOnlyList<string> Printers);

public sealed record HealthCheckResult(
    bool IsHealthy,
    string Message,
    string? ServerMachineName);
