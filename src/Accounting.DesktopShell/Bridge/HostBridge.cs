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
    Action openLanConfigAction,
    Action<string> serverUrlUpdatedAction)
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
            cfg.InvoicePaperSize);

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
    public string getInstalledPrinters()
    {
        InstalledPrintersDto printers = ShellConfigService.GetInstalledPrinters();
        return JsonSerializer.Serialize(printers, JsonOptions);
    }

    [ComVisible(true)]
    public string getMachineName() => Environment.MachineName;

    [ComVisible(true)]
    public void openLanConfig() => openLanConfigAction();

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
                "saveServerUrl" => InvokeSaveServerUrl(root),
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

    private static async Task<HealthCheckResult> InvokeTestConnectionAsync(JsonElement root)
    {
        string url = root.TryGetProperty("payload", out JsonElement payload) &&
                     payload.TryGetProperty("serverUrl", out JsonElement urlProp)
            ? urlProp.GetString() ?? string.Empty
            : string.Empty;

        return await ShellConfigService.TestHealthAsync(url);
    }
}
