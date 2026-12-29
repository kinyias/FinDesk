using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Accounting.Api.Hubs;
using Accounting.Application.Features.SystemSettings;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Accounting.Api.Services;

public sealed class UpdateOptions
{
    public const string SectionName = "Updates";

    public string ManifestUrl { get; set; } =
        "https://github.com/kinyias/FinDesk/releases/latest/download/latest.json";

    public string DownloadDirectory { get; set; } = @"C:\ProgramData\FinDesk\updates";
}

public sealed record UpdateArtifactInfo(
    string FileName,
    string Url,
    string Sha256,
    long SizeBytes);

public sealed record ClientUpdateArtifactInfo(
    string Version,
    string MinRequiredVersion,
    string FileName,
    string Url,
    string Sha256,
    long SizeBytes);

public sealed record UpdateManifestDto(
    string Version,
    DateTimeOffset? ReleasedAt,
    string ReleaseNotes,
    UpdateArtifactInfo Server,
    ClientUpdateArtifactInfo? Client);

public sealed record AppVersionInfoDto(
    string ServerVersion,
    string ManifestUrl,
    bool IsServerInstallerCached,
    bool IsClientInstallerCached,
    string? CachedVersion,
    string? CachedClientVersion,
    string? CachedMinClientVersion,
    string? CachedServerSha256,
    string? CachedClientSha256);

public sealed record UpdateCheckResultDto(
    string CurrentVersion,
    string LatestVersion,
    bool HasUpdate,
    DateTimeOffset? ReleasedAt,
    string ReleaseNotes,
    UpdateArtifactInfo Server,
    ClientUpdateArtifactInfo? Client,
    bool IsServerCached,
    bool IsClientCached,
    DateTimeOffset CheckedAtUtc);

public sealed record UpdateDownloadResultDto(
    string Version,
    string ServerFileName,
    string ServerSha256,
    long ServerSizeBytes,
    bool ClientDownloaded,
    string? ClientFileName,
    string? ClientSha256,
    long? ClientSizeBytes,
    string Message);

public sealed record UpdateApplyResultDto(
    bool Scheduled,
    string? BackupFileName,
    string InstallerPath,
    string Message);

public interface IAppUpdateService
{
    AppVersionInfoDto GetCurrentVersionInfo();
    Task<UpdateCheckResultDto> CheckForUpdatesAsync(CancellationToken cancellationToken);
    Task<UpdateDownloadResultDto> DownloadUpdateAsync(bool includeClient, CancellationToken cancellationToken);
    Task<UpdateApplyResultDto> ApplyServerUpdateAsync(bool skipBackup, CancellationToken cancellationToken);
    (string FullPath, string FileName) GetCachedClientInstaller();
}

public sealed class AppUpdateService(
    IHttpClientFactory httpClientFactory,
    IOptions<UpdateOptions> optionsAccessor,
    IPgBackupService backupService,
    IHubContext<LanSyncHub> hubContext,
    ILogger<AppUpdateService> logger) : IAppUpdateService
{
    private const string ServerInstallerFileName = "ServerSetup.exe";
    private const string ClientInstallerFileName = "ClientSetup.exe";
    private const string CachedManifestFileName = "cached-manifest.json";

    private static readonly SemaphoreSlim OperationLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly UpdateOptions _options = optionsAccessor.Value;

    public AppVersionInfoDto GetCurrentVersionInfo()
    {
        string currentVersion = GetCurrentServerVersion();
        string downloadDir = ResolveDownloadDirectory();
        string serverPath = Path.Combine(downloadDir, ServerInstallerFileName);
        string clientPath = Path.Combine(downloadDir, ClientInstallerFileName);
        UpdateManifestDto? cached = ReadCachedManifest(downloadDir);

        return new AppVersionInfoDto(
            currentVersion,
            _options.ManifestUrl,
            IsServerInstallerCached: File.Exists(serverPath) && cached is not null,
            IsClientInstallerCached: File.Exists(clientPath) && cached?.Client is not null,
            CachedVersion: cached?.Version,
            CachedClientVersion: cached?.Client?.Version,
            CachedMinClientVersion: cached?.Client?.MinRequiredVersion,
            CachedServerSha256: cached?.Server.Sha256,
            CachedClientSha256: cached?.Client?.Sha256);
    }

    public async Task<UpdateCheckResultDto> CheckForUpdatesAsync(CancellationToken cancellationToken)
    {
        string currentVersion = GetCurrentServerVersion();
        UpdateManifestDto manifest = await FetchManifestAsync(cancellationToken);

        string downloadDir = ResolveDownloadDirectory();
        UpdateManifestDto? cached = ReadCachedManifest(downloadDir);
        bool sameCachedVersion = cached is not null &&
                                 string.Equals(cached.Version, manifest.Version, StringComparison.OrdinalIgnoreCase);

        bool isServerCached = sameCachedVersion &&
                              File.Exists(Path.Combine(downloadDir, ServerInstallerFileName));
        bool isClientCached = sameCachedVersion &&
                              manifest.Client is not null &&
                              File.Exists(Path.Combine(downloadDir, ClientInstallerFileName));

        bool hasUpdate = CompareVersions(manifest.Version, currentVersion) > 0;

        return new UpdateCheckResultDto(
            currentVersion,
            manifest.Version,
            hasUpdate,
            manifest.ReleasedAt,
            manifest.ReleaseNotes,
            manifest.Server,
            manifest.Client,
            isServerCached,
            isClientCached,
            DateTimeOffset.UtcNow);
    }

    public async Task<UpdateDownloadResultDto> DownloadUpdateAsync(
        bool includeClient,
        CancellationToken cancellationToken)
    {
        await OperationLock.WaitAsync(cancellationToken);
        try
        {
            UpdateManifestDto manifest = await FetchManifestAsync(cancellationToken);
            string downloadDir = ResolveDownloadDirectory();
            Directory.CreateDirectory(downloadDir);

            string serverDest = Path.Combine(downloadDir, ServerInstallerFileName);
            long serverBytes = await DownloadAndVerifyAsync(
                manifest.Server.Url,
                serverDest,
                manifest.Server.Sha256,
                cancellationToken);

            bool clientDownloaded = false;
            string? clientHash = null;
            long? clientBytes = null;
            if (includeClient && manifest.Client is not null && !string.IsNullOrWhiteSpace(manifest.Client.Url))
            {
                string clientDest = Path.Combine(downloadDir, ClientInstallerFileName);
                clientBytes = await DownloadAndVerifyAsync(
                    manifest.Client.Url,
                    clientDest,
                    manifest.Client.Sha256,
                    cancellationToken);
                clientHash = manifest.Client.Sha256;
                clientDownloaded = true;
            }

            string manifestPath = Path.Combine(downloadDir, CachedManifestFileName);
            string manifestJson = JsonSerializer.Serialize(manifest, JsonOptions);
            await File.WriteAllTextAsync(manifestPath, manifestJson, cancellationToken);

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation(
                    "Đã tải và xác thực bản cập nhật FinDesk v{Version} (Server={ServerBytes} bytes, ClientDownloaded={ClientDownloaded}).",
                    manifest.Version,
                    serverBytes,
                    clientDownloaded);
            }

            return new UpdateDownloadResultDto(
                manifest.Version,
                ServerInstallerFileName,
                manifest.Server.Sha256,
                serverBytes,
                clientDownloaded,
                clientDownloaded ? ClientInstallerFileName : null,
                clientHash,
                clientBytes,
                $"Đã tải và kiểm tra toàn vẹn SHA-256 cho FinDesk v{manifest.Version}.");
        }
        finally
        {
            OperationLock.Release();
        }
    }

    public async Task<UpdateApplyResultDto> ApplyServerUpdateAsync(
        bool skipBackup,
        CancellationToken cancellationToken)
    {
        await OperationLock.WaitAsync(cancellationToken);
        try
        {
            string downloadDir = ResolveDownloadDirectory();
            string serverInstallerPath = Path.Combine(downloadDir, ServerInstallerFileName);
            UpdateManifestDto? cached = ReadCachedManifest(downloadDir);

            if (!File.Exists(serverInstallerPath) || cached is null)
            {
                throw new InvalidOperationException(
                    "Chưa có gói cập nhật ServerSetup.exe trong bộ nhớ đệm. Vui lòng bấm \"Tải bản cập nhật\" trước.");
            }

            string actualHash = await ComputeSha256Async(serverInstallerPath, cancellationToken);
            if (!string.Equals(actualHash, cached.Server.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Mã kiểm tra SHA-256 của ServerSetup.exe không khớp. Vui lòng tải lại bản cập nhật.");
            }

            string? backupFileName = null;
            if (!skipBackup)
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Tự động sao lưu cơ sở dữ liệu trước khi cập nhật lên v{Version}...", cached.Version);
                }

                BackupExecutionResultDto backupResult = await backupService.CreateBackupAsync(
                    isScheduled: false,
                    cancellationToken);
                backupFileName = backupResult.Backup.FileName;
            }

            await hubContext.Clients.All.SendAsync(
                "SystemMaintenance",
                new
                {
                    type = "UpdateStarting",
                    version = cached.Version,
                    message = $"Máy chủ đang cập nhật lên FinDesk v{cached.Version}. Kết nối sẽ gián đoạn trong ít phút."
                },
                cancellationToken);

            LaunchDetachedSilentInstaller(serverInstallerPath);

            return new UpdateApplyResultDto(
                Scheduled: true,
                BackupFileName: backupFileName,
                InstallerPath: serverInstallerPath,
                Message: $"Đã lên lịch cập nhật FinDesk Server lên v{cached.Version}. Máy chủ sẽ tự dừng và khởi động lại sau vài giây.");
        }
        finally
        {
            OperationLock.Release();
        }
    }

    public (string FullPath, string FileName) GetCachedClientInstaller()
    {
        string downloadDir = ResolveDownloadDirectory();
        string fullPath = Path.GetFullPath(Path.Combine(downloadDir, ClientInstallerFileName));

        if (!fullPath.StartsWith(Path.GetFullPath(downloadDir), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Đường dẫn tệp cài đặt không hợp lệ.");
        }

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                "Máy chủ chưa có sẵn tệp ClientSetup.exe. Quản trị viên cần tải bản cập nhật trước.");
        }

        return (fullPath, ClientInstallerFileName);
    }

    private async Task<UpdateManifestDto> FetchManifestAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ManifestUrl) ||
            !Uri.TryCreate(_options.ManifestUrl, UriKind.Absolute, out Uri? manifestUri) ||
            manifestUri.Scheme is not ("https" or "http"))
        {
            throw new InvalidOperationException("Cấu hình Updates:ManifestUrl không hợp lệ.");
        }

        HttpClient client = httpClientFactory.CreateClient("AppUpdates");
        using HttpResponseMessage response = await client.GetAsync(manifestUri, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Không thể kiểm tra bản cập nhật từ GitHub (HTTP {(int)response.StatusCode}). Hãy đảm bảo release có đính kèm tệp latest.json.");
        }

        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        UpdateManifestDto? manifest = JsonSerializer.Deserialize<UpdateManifestDto>(json, JsonOptions);
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Version) || manifest.Server is null ||
            string.IsNullOrWhiteSpace(manifest.Server.Url) || string.IsNullOrWhiteSpace(manifest.Server.Sha256))
        {
            throw new InvalidOperationException("Tệp latest.json trên máy chủ phát hành không đúng định dạng.");
        }

        return manifest;
    }

    private async Task<long> DownloadAndVerifyAsync(
        string url,
        string destinationPath,
        string expectedSha256,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? downloadUri) ||
            downloadUri.Scheme is not ("https" or "http"))
        {
            throw new InvalidOperationException($"Đường dẫn tải '{url}' không hợp lệ.");
        }

        string tempPath = $"{destinationPath}.part";
        HttpClient client = httpClientFactory.CreateClient("AppUpdatesDownload");

        try
        {
            using HttpResponseMessage response = await client.GetAsync(
                downloadUri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            await using (Stream sourceStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (FileStream targetStream = new(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                await sourceStream.CopyToAsync(targetStream, cancellationToken);
            }

            string actualHash = await ComputeSha256Async(tempPath, cancellationToken);
            if (!string.Equals(actualHash, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Tệp tải về không khớp SHA-256 (kỳ vọng {expectedSha256[..Math.Min(12, expectedSha256.Length)]}..., thực tế {actualHash[..Math.Min(12, actualHash.Length)]}...).");
            }

            File.Move(tempPath, destinationPath, overwrite: true);
            return new FileInfo(destinationPath).Length;
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Bỏ qua lỗi dọn tệp tạm
                }
            }

            throw;
        }
    }

    private void LaunchDetachedSilentInstaller(string installerPath)
    {
        string logDir = @"C:\ProgramData\FinDesk\logs";
        Directory.CreateDirectory(logDir);
        string installerLog = Path.Combine(logDir, "auto-update.log");
        string escapedExe = installerPath.Replace("'", "''");
        string escapedLog = installerLog.Replace("'", "''");

        string psCommand =
            $"Start-Sleep -Seconds 2; Start-Process -FilePath '{escapedExe}' " +
            $"-ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/LOG=\"{escapedLog}\"' " +
            "-Wait";

        ProcessStartInfo psi = new()
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{psCommand}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        Process.Start(psi);
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Đã khởi chạy tiến trình cập nhật ngầm cho '{InstallerPath}'.", installerPath);
        }
    }

    private string ResolveDownloadDirectory() =>
        string.IsNullOrWhiteSpace(_options.DownloadDirectory)
            ? @"C:\ProgramData\FinDesk\updates"
            : _options.DownloadDirectory;

    private static UpdateManifestDto? ReadCachedManifest(string downloadDir)
    {
        string path = Path.Combine(downloadDir, CachedManifestFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<UpdateManifestDto>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string GetCurrentServerVersion()
    {
        Assembly assembly = Assembly.GetEntryAssembly() ?? typeof(AppUpdateService).Assembly;
        string? infoVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int plusIndex = infoVersion.IndexOf('+');
            return plusIndex >= 0 ? infoVersion[..plusIndex] : infoVersion;
        }

        Version? version = assembly.GetName().Version;
        return version is null
            ? "1.0.0"
            : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using FileStream stream = new(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    private static int CompareVersions(string left, string right)
    {
        Version l = ParseNormalizedVersion(left);
        Version r = ParseNormalizedVersion(right);
        return l.CompareTo(r);
    }

    private static Version ParseNormalizedVersion(string raw)
    {
        string cleaned = raw.Trim().TrimStart('v', 'V');
        int dashIndex = cleaned.IndexOf('-');
        if (dashIndex >= 0)
        {
            cleaned = cleaned[..dashIndex];
        }

        int plusIndex = cleaned.IndexOf('+');
        if (plusIndex >= 0)
        {
            cleaned = cleaned[..plusIndex];
        }

        if (Version.TryParse(cleaned, out Version? parsed))
        {
            return new Version(
                parsed.Major,
                Math.Max(0, parsed.Minor),
                Math.Max(0, parsed.Build),
                Math.Max(0, parsed.Revision));
        }

        return new Version(0, 0, 0, 0);
    }
}
