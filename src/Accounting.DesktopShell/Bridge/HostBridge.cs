using System.Runtime.InteropServices;
using System.Text.Json;
using Accounting.DesktopShell.Models;
using Accounting.DesktopShell.Services;

namespace Accounting.DesktopShell.Bridge;

/// <summary>
/// Cầu nối COM / WebMessage giữa React SPA trong WebView2 và C# DesktopShell.
/// </summary>
[ClassInterface(ClassInterfaceType.AutoDual)]
[ComVisible(true)]
public sealed class HostBridge(
    ShellConfigService configService,
    SilentPrintEngine silentPrintEngine,
    Action openLanConfigAction,
    Action<string> serverUrlUpdatedAction,
    Func<string?, string?> selectFolderAction,
    Func<bool> showPrintPreviewAction)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [ComVisible(true)]
    public string getAppConfig()
    {
        ShellConfig cfg = configService.CurrentConfig;
        AppBridgeConfigDto dto = new(
            cfg.Mode,
            cfg.ServerUrl,
            cfg.EffectiveUiUrl,
            Environment.MachineName,
            true,
            cfg.DeliveryPrinterName,
            cfg.InvoicePrinterName,
            cfg.DeliveryPaperSize,
            cfg.InvoicePaperSize,
            cfg.SilentPrint);

        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    [ComVisible(true)]
    public string saveServerUrl(string url)
    {
        ShellConfig updated = configService.SaveServerUrl(url);
        serverUrlUpdatedAction(updated.ServerUrl);
        return JsonSerializer.Serialize(new { ok = true, serverUrl = updated.ServerUrl }, JsonOptions);
    }

    [ComVisible(true)]
    public string savePrinterConfig(
        string deliveryPrinterName,
        string deliveryPaperSize,
        string invoicePrinterName,
        string invoicePaperSize,
        bool silentPrint)
    {
        ShellConfig updated = configService.SavePrinterSettings(
            deliveryPrinterName,
            deliveryPaperSize,
            invoicePrinterName,
            invoicePaperSize,
            silentPrint);

        return JsonSerializer.Serialize(new
        {
            ok = true,
            deliveryPrinterName = updated.DeliveryPrinterName,
            deliveryPaperSize = updated.DeliveryPaperSize,
            invoicePrinterName = updated.InvoicePrinterName,
            invoicePaperSize = updated.InvoicePaperSize,
            silentPrint = updated.SilentPrint
        }, JsonOptions);
    }

    [ComVisible(true)]
    public string showPrintPreview()
    {
        bool ok = showPrintPreviewAction();
        return JsonSerializer.Serialize(new { ok }, JsonOptions);
    }

    [ComVisible(true)]
    public Task<string> silentPrint(string templateType, string htmlContent, string paperSize)
    {
        return silentPrintEngine
            .EnqueueSilentPrintAsync(templateType, htmlContent, paperSize)
            .ContinueWith(
                t => JsonSerializer.Serialize(t.GetAwaiter().GetResult(), JsonOptions),
                TaskScheduler.Default);
    }

    [ComVisible(true)]
    public string getInstalledPrinters()
    {
        InstalledPrintersDto printers = ShellConfigService.GetInstalledPrinters();
        return JsonSerializer.Serialize(printers, JsonOptions);
    }

    [ComVisible(true)]
    public string getMachineName() => Environment.MachineName;

    [ComVisible(true)]
    public void openLanConfig() => openLanConfigAction();

    [ComVisible(true)]
    public string selectFolder(string? initialPath = null)
    {
        string? selected = selectFolderAction(initialPath);
        return JsonSerializer.Serialize(new { ok = !string.IsNullOrEmpty(selected), folderPath = selected }, JsonOptions);
    }

    public async Task<string> HandleWebMessageAsync(string rawMessageJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawMessageJson);
        JsonElement root = doc.RootElement;

        string? id = root.TryGetProperty("id", out JsonElement idProp) ? idProp.GetString() : null;
        string method = root.TryGetProperty("method", out JsonElement methodProp)
            ? methodProp.GetString() ?? string.Empty
            : string.Empty;

        try
        {
            object? data = method switch
            {
                "getAppConfig" => JsonSerializer.Deserialize<object>(getAppConfig(), JsonOptions),
                "getInstalledPrinters" => ShellConfigService.GetInstalledPrinters(),
                "getMachineName" => Environment.MachineName,
                "openLanConfig" => InvokeOpenLanConfig(),
                "selectFolder" => InvokeSelectFolder(root),
                "saveServerUrl" => InvokeSaveServerUrl(root),
                "savePrinterConfig" => InvokeSavePrinterConfig(root),
                "silentPrint" => await InvokeSilentPrintAsync(root),
                "showPrintPreview" => InvokeShowPrintPreview(),
                "testServerConnection" => await InvokeTestConnectionAsync(root),
                _ => throw new InvalidOperationException($"Lệnh bridge '{method}' không được hỗ trợ.")
            };

            return JsonSerializer.Serialize(new { id, ok = true, data }, JsonOptions);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException)
        {
            return JsonSerializer.Serialize(new { id, ok = false, error = ex.Message }, JsonOptions);
        }
    }

    private bool InvokeOpenLanConfig()
    {
        openLanConfigAction();
        return true;
    }

    private object InvokeSelectFolder(JsonElement root)
    {
        JsonElement payload = root.TryGetProperty("payload", out JsonElement p) ? p : default;
        string initialPath = ReadString(payload, "initialPath");
        string? folderPath = selectFolderAction(string.IsNullOrWhiteSpace(initialPath) ? null : initialPath);
        return new { folderPath };
    }

    private object InvokeSaveServerUrl(JsonElement root)
    {
        string url = root.TryGetProperty("payload", out JsonElement payload) &&
                     payload.TryGetProperty("serverUrl", out JsonElement urlProp)
            ? urlProp.GetString() ?? string.Empty
            : string.Empty;

        ShellConfig updated = configService.SaveServerUrl(url);
        serverUrlUpdatedAction(updated.ServerUrl);
        return new { ok = true, serverUrl = updated.ServerUrl };
    }

    private object InvokeSavePrinterConfig(JsonElement root)
    {
        JsonElement payload = root.TryGetProperty("payload", out JsonElement p) ? p : default;
        string deliveryPrinter = ReadString(payload, "deliveryPrinterName");
        string deliveryPaper = ReadString(payload, "deliveryPaperSize");
        string invoicePrinter = ReadString(payload, "invoicePrinterName");
        string invoicePaper = ReadString(payload, "invoicePaperSize");
        bool? silentPrint = ReadNullableBool(payload, "silentPrint");

        ShellConfig updated = configService.SavePrinterSettings(
            deliveryPrinter,
            deliveryPaper,
            invoicePrinter,
            invoicePaper,
            silentPrint);

        return new
        {
            ok = true,
            deliveryPrinterName = updated.DeliveryPrinterName,
            deliveryPaperSize = updated.DeliveryPaperSize,
            invoicePrinterName = updated.InvoicePrinterName,
            invoicePaperSize = updated.InvoicePaperSize,
            silentPrint = updated.SilentPrint
        };
    }

    private object InvokeShowPrintPreview()
    {
        bool ok = showPrintPreviewAction();
        return new { ok };
    }

    private async Task<SilentPrintResult> InvokeSilentPrintAsync(JsonElement root)
    {
        JsonElement payload = root.TryGetProperty("payload", out JsonElement p) ? p : default;
        string templateType = ReadString(payload, "templateType");
        string htmlContent = ReadString(payload, "htmlContent");
        string paperSize = ReadString(payload, "paperSize");

        return await silentPrintEngine.EnqueueSilentPrintAsync(templateType, htmlContent, paperSize);
    }

    private static async Task<HealthCheckResult> InvokeTestConnectionAsync(JsonElement root)
    {
        string url = root.TryGetProperty("payload", out JsonElement payload) &&
                     payload.TryGetProperty("serverUrl", out JsonElement urlProp)
            ? urlProp.GetString() ?? string.Empty
            : string.Empty;

        return await ShellConfigService.TestHealthAsync(url);
    }

    private static string ReadString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        return obj.TryGetProperty(propertyName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;
    }

    private static bool? ReadNullableBool(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(propertyName, out JsonElement prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }
}
