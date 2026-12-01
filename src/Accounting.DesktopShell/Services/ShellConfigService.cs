using System.IO;
using System.Net.Http;
using System.Printing;
using System.Text.Json;
using Accounting.DesktopShell.Models;

namespace Accounting.DesktopShell.Services;

public sealed class ShellConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly HttpClient HealthHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private readonly string _userConfigPath;
    private readonly string _profileName;

    public ShellConfigService(string[] args)
    {
        _profileName = ParseArg(args, "--profile") ?? "default";

        string appDataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FinDesk");
        Directory.CreateDirectory(appDataRoot);

        string fileName = string.Equals(_profileName, "default", StringComparison.OrdinalIgnoreCase)
            ? "client-config.json"
            : $"client-config-{_profileName}.json";

        _userConfigPath = Path.Combine(appDataRoot, fileName);
        CurrentConfig = LoadInitialConfig(args);
    }

    public ShellConfig CurrentConfig { get; private set; }

    public string WebViewUserDataFolder
    {
        get
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FinDesk",
                "WebView2",
                _profileName);
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    public void SaveConfig(ShellConfig updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        updated.Mode = string.Equals(updated.Mode, "Client", StringComparison.OrdinalIgnoreCase)
            ? "Client"
            : "Server";
        updated.ServerUrl = NormalizeUrl(updated.ServerUrl);
        updated.UiUrl = string.IsNullOrWhiteSpace(updated.UiUrl)
            ? string.Empty
            : NormalizeUrl(updated.UiUrl);
        updated.IsConfigured = true;

        CurrentConfig = updated;
        string json = JsonSerializer.Serialize(updated, JsonOptions);
        File.WriteAllText(_userConfigPath, json);
    }

    public ShellConfig SaveServerUrl(string serverUrl)
    {
        ShellConfig clone = new()
        {
            Mode = CurrentConfig.Mode,
            ServerUrl = NormalizeUrl(serverUrl),
            UiUrl = CurrentConfig.UiUrl,
            DeliveryPrinterName = CurrentConfig.DeliveryPrinterName,
            InvoicePrinterName = CurrentConfig.InvoicePrinterName,
            DeliveryPaperSize = CurrentConfig.DeliveryPaperSize,
            InvoicePaperSize = CurrentConfig.InvoicePaperSize,
            SilentPrint = CurrentConfig.SilentPrint,
            IsConfigured = true
        };

        SaveConfig(clone);
        return clone;
    }

    public ShellConfig SavePrinterSettings(
        string? deliveryPrinterName,
        string? deliveryPaperSize,
        string? invoicePrinterName,
        string? invoicePaperSize,
        bool? silentPrint = null)
    {
        ShellConfig clone = new()
        {
            Mode = CurrentConfig.Mode,
            ServerUrl = CurrentConfig.ServerUrl,
            UiUrl = CurrentConfig.UiUrl,
            DeliveryPrinterName = deliveryPrinterName?.Trim() ?? string.Empty,
            InvoicePrinterName = invoicePrinterName?.Trim() ?? string.Empty,
            DeliveryPaperSize = NormalizePaperSize(deliveryPaperSize, fallback: "A5"),
            InvoicePaperSize = NormalizePaperSize(invoicePaperSize, fallback: "A4"),
            SilentPrint = silentPrint ?? CurrentConfig.SilentPrint,
            IsConfigured = CurrentConfig.IsConfigured
        };

        SaveConfig(clone);
        return clone;
    }

    public static string NormalizePaperSize(string? raw, string fallback = "A4")
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return raw.Trim().ToUpperInvariant() switch
        {
            "A4" => "A4",
            "A5" or "A5PORTRAIT" => "A5",
            "A5LANDSCAPE" or "A5_LANDSCAPE" or "A5-LANDSCAPE" => "A5Landscape",
            "K80" or "80MM" => "K80",
            _ => fallback
        };
    }

    public static string NormalizeUrl(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            throw new ArgumentException("Địa chỉ máy chủ không được để trống.", nameof(rawUrl));
        }

        string trimmed = rawUrl.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = $"http://{trimmed}";
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException($"Địa chỉ URL '{rawUrl}' không hợp lệ.", nameof(rawUrl));
        }

        return trimmed.TrimEnd('/');
    }

    public static async Task<HealthCheckResult> TestHealthAsync(string serverUrl, CancellationToken cancellationToken = default)
    {
        string normalized;
        try
        {
            normalized = NormalizeUrl(serverUrl);
        }
        catch (ArgumentException ex)
        {
            return new HealthCheckResult(false, ex.Message, null);
        }

        try
        {
            using HttpResponseMessage response = await HealthHttpClient.GetAsync(
                new Uri($"{normalized}/api/health"),
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return new HealthCheckResult(
                    false,
                    $"Máy chủ phản hồi mã lỗi HTTP {(int)response.StatusCode}.",
                    null);
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            using JsonDocument doc = JsonDocument.Parse(body);
            string? machine = doc.RootElement.TryGetProperty("machineName", out JsonElement machineProp)
                ? machineProp.GetString()
                : null;

            return new HealthCheckResult(
                true,
                string.IsNullOrWhiteSpace(machine)
                    ? "Kết nối máy chủ FinDesk thành công."
                    : $"Kết nối thành công — Máy chủ: {machine}",
                machine);
        }
        catch (TaskCanceledException)
        {
            return new HealthCheckResult(false, "Quá thời gian chờ (5 giây). Kiểm tra IP hoặc tường lửa cổng 5000.", null);
        }
        catch (HttpRequestException ex)
        {
            return new HealthCheckResult(false, $"Không thể kết nối tới {normalized}: {ex.Message}", null);
        }
        catch (JsonException)
        {
            return new HealthCheckResult(false, "Máy chủ phản hồi sai định dạng FinDesk API.", null);
        }
    }

    public static InstalledPrintersDto GetInstalledPrinters()
    {
        try
        {
            using LocalPrintServer server = new();
            string? defaultPrinter = null;
            try
            {
                defaultPrinter = server.DefaultPrintQueue?.Name;
            }
            catch (PrintQueueException)
            {
                defaultPrinter = null;
            }

            List<string> names = [];
            foreach (PrintQueue queue in server.GetPrintQueues())
            {
                using (queue)
                {
                    if (!string.IsNullOrWhiteSpace(queue.Name))
                    {
                        names.Add(queue.Name);
                    }
                }
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return new InstalledPrintersDto(defaultPrinter, names);
        }
        catch (Exception ex) when (ex is PrintSystemException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new InstalledPrintersDto(null, []);
        }
    }

    private ShellConfig LoadInitialConfig(string[] args)
    {
        ShellConfig config = new();

        string bundledSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (File.Exists(bundledSettingsPath))
        {
            ShellConfig? bundled = JsonSerializer.Deserialize<ShellConfig>(
                File.ReadAllText(bundledSettingsPath),
                JsonOptions);
            if (bundled is not null)
            {
                config = bundled;
            }
        }

        if (File.Exists(_userConfigPath))
        {
            ShellConfig? userSaved = JsonSerializer.Deserialize<ShellConfig>(
                File.ReadAllText(_userConfigPath),
                JsonOptions);
            if (userSaved is not null)
            {
                config = userSaved;
            }
        }

        string? cliMode = ParseArg(args, "--mode");
        if (!string.IsNullOrWhiteSpace(cliMode))
        {
            config.Mode = string.Equals(cliMode, "Client", StringComparison.OrdinalIgnoreCase)
                ? "Client"
                : "Server";
        }

        string? cliServer = ParseArg(args, "--server");
        if (!string.IsNullOrWhiteSpace(cliServer))
        {
            config.ServerUrl = NormalizeUrl(cliServer);
            config.IsConfigured = true;
        }

        string? cliUi = ParseArg(args, "--ui");
        if (!string.IsNullOrWhiteSpace(cliUi))
        {
            config.UiUrl = NormalizeUrl(cliUi);
        }

        return config;
    }

    private static string? ParseArg(string[] args, string key)
    {
        string prefix = $"{key}=";
        foreach (string arg in args)
        {
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return arg[prefix.Length..].Trim();
            }
        }

        return null;
    }
}
