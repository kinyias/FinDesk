using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.System;
using Accounting.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Accounting.Infrastructure.Services;

public sealed class PgBackupService(
    AccountingDbContext dbContext,
    IConfiguration configuration,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IMaintenanceModeCoordinator maintenanceCoordinator,
    IValidator<UpdateBackupSettingsRequest> updateValidator) : IPgBackupService
{
    private static readonly SemaphoreSlim ExecutionLock = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private const string KeyAutoEnabled = "Backup.AutoEnabled";
    private const string KeyScheduleTime = "Backup.ScheduleTime";
    private const string KeyPgBinPath = "Backup.PgBinPath";
    private const string KeyPrimaryDir = "Backup.PrimaryDir";
    private const string KeySecondaryDir = "Backup.SecondaryDir";
    private const string KeyRetentionDays = "Backup.RetentionDays";

    public static string DefaultPrimaryBackupDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "FinDesk",
        "Backups");

    public async Task<BackupStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        BackupSettingsDto settings = await LoadSettingsAsync(cancellationToken);
        List<BackupFileDto> backups = ListBackupFiles(settings.PrimaryDir, settings.SecondaryDir);
        DateTimeOffset? lastBackupAt = backups.Count > 0 ? backups[0].CreatedAt : null;

        return new BackupStatusResponse(
            settings,
            maintenanceCoordinator.IsMaintenanceActive,
            maintenanceCoordinator.MaintenanceMessage,
            lastBackupAt,
            backups);
    }

    public async Task<BackupSettingsDto> UpdateSettingsAsync(
        UpdateBackupSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = currentUserService.Username;

        await UpsertSettingAsync(KeyAutoEnabled, request.AutoEnabled ? "true" : "false", "bool",
            "Bật tự động sao lưu PostgreSQL hằng ngày", now, actor, cancellationToken);
        await UpsertSettingAsync(KeyScheduleTime, request.ScheduleTime.Trim(), "string",
            "Khung giờ sao lưu tự động hằng ngày (HH:mm)", now, actor, cancellationToken);
        await UpsertSettingAsync(KeyPgBinPath, (request.PgBinPath ?? string.Empty).Trim(), "string",
            "Đường dẫn pg_dump.exe hoặc thư mục bin PostgreSQL (để trống = tự dò)", now, actor, cancellationToken);
        await UpsertSettingAsync(KeyPrimaryDir, request.PrimaryDir.Trim(), "string",
            "Thư mục lưu bản sao lưu PostgreSQL chính (.zip)", now, actor, cancellationToken);
        await UpsertSettingAsync(KeySecondaryDir, (request.SecondaryDir ?? string.Empty).Trim(), "string",
            "Thư mục đồng bộ phụ (ổ đĩa thứ 2 / NAS / Google Drive / OneDrive)", now, actor, cancellationToken);
        await UpsertSettingAsync(KeyRetentionDays, request.RetentionDays.ToString(CultureInfo.InvariantCulture), "int",
            "Số ngày lưu giữ bản sao lưu luân phiên (mặc định 30 ngày)", now, actor, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        return await LoadSettingsAsync(cancellationToken);
    }

    public async Task<BackupExecutionResultDto> CreateBackupAsync(
        bool isScheduled = false,
        CancellationToken cancellationToken = default)
    {
        await ExecutionLock.WaitAsync(cancellationToken);
        string? tempDir = null;

        try
        {
            BackupSettingsDto settings = await LoadSettingsAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(settings.ResolvedPgDumpPath))
            {
                throw new BusinessRuleException(
                    "Không tìm thấy công cụ pg_dump.exe trên máy chủ. Vui lòng cài PostgreSQL hoặc cấu hình đường dẫn PgBinPath trong mục Thiết lập.",
                    "PG_DUMP_NOT_FOUND");
            }

            Directory.CreateDirectory(settings.PrimaryDir);

            NpgsqlConnectionStringBuilder connBuilder = GetConnectionStringBuilder();
            string dbName = connBuilder.Database ?? "findesk_dev";
            DateTimeOffset now = dateTimeProvider.UtcNow;
            string actor = currentUserService.IsAuthenticated ? currentUserService.Username : "backup-scheduler";

            tempDir = Path.Combine(Path.GetTempPath(), $"findesk-bak-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string rawDumpPath = Path.Combine(tempDir, "database.dump");

            (int exitCode, string _, string stderr) = await RunPgToolAsync(
                settings.ResolvedPgDumpPath,
                [
                    "-h", connBuilder.Host ?? "localhost",
                    "-p", connBuilder.Port.ToString(CultureInfo.InvariantCulture),
                    "-U", connBuilder.Username ?? "findesk",
                    "-Fc",
                    "-f", rawDumpPath,
                    dbName
                ],
                connBuilder.Password ?? string.Empty,
                cancellationToken);

            if (exitCode != 0 || !File.Exists(rawDumpPath))
            {
                throw new BusinessRuleException(
                    $"Sao lưu PostgreSQL thất bại (mã thoát {exitCode}): {stderr}",
                    "BACKUP_PG_DUMP_FAILED");
            }

            string? latestMigration = await dbContext.Database
                .SqlQueryRaw<string>(@"SELECT ""MigrationId"" AS ""Value"" FROM ""__EFMigrationsHistory"" ORDER BY ""MigrationId"" DESC LIMIT 1")
                .FirstOrDefaultAsync(cancellationToken);

            string triggerType = isScheduled ? "Scheduled" : "Manual";
            string safeDb = SanitizeFileToken(dbName);
            string zipName = $"FinDesk_Backup_{safeDb}_{now.ToVietnamTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.zip";
            string primaryZipPath = Path.Combine(settings.PrimaryDir, zipName);

            BackupMetadata metadata = new(
                zipName,
                dbName,
                latestMigration,
                triggerType,
                actor,
                now);

            string metadataPath = Path.Combine(tempDir, "metadata.json");
            await File.WriteAllTextAsync(metadataPath, JsonSerializer.Serialize(metadata, JsonOptions), Encoding.UTF8, cancellationToken);

            using (ZipArchive zip = ZipFile.Open(primaryZipPath, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(rawDumpPath, "database.dump", CompressionLevel.NoCompression);
                zip.CreateEntryFromFile(metadataPath, "metadata.json", CompressionLevel.SmallestSize);
            }

            bool secondarySynced = false;
            string syncNote = string.Empty;
            if (!string.IsNullOrWhiteSpace(settings.SecondaryDir))
            {
                try
                {
                    Directory.CreateDirectory(settings.SecondaryDir);
                    string secondaryZipPath = Path.Combine(settings.SecondaryDir, zipName);
                    File.Copy(primaryZipPath, secondaryZipPath, overwrite: true);
                    secondarySynced = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    syncNote = $" (Cảnh báo: không thể đồng bộ sang thư mục phụ: {ex.Message})";
                }
            }

            int pruned = PruneOldBackups(settings.PrimaryDir, settings.SecondaryDir, settings.RetentionDays, now);
            FileInfo zipInfo = new(primaryZipPath);

            BackupFileDto dto = new(
                zipName,
                primaryZipPath,
                zipInfo.Length,
                now,
                triggerType,
                latestMigration,
                dbName,
                secondarySynced);

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = currentUserService.UserId,
                UserName = actor,
                Timestamp = now,
                MachineName = currentUserService.MachineName,
                EntityName = "DatabaseBackup",
                EntityId = zipName,
                Action = isScheduled ? "AutoBackup" : "ManualBackup",
                AfterJson = JsonSerializer.Serialize(new
                {
                    zipName,
                    sizeBytes = zipInfo.Length,
                    triggerType,
                    latestMigration,
                    secondarySynced,
                    prunedOldBackups = pruned
                }, JsonOptions)
            });
            await dbContext.SaveChangesAsync(cancellationToken);

            return new BackupExecutionResultDto(
                true,
                dto,
                secondarySynced,
                pruned,
                $"Đã sao lưu thành công '{zipName}' ({zipInfo.Length / 1024} KB).{syncNote}");
        }
        finally
        {
            TryDeleteDirectory(tempDir);
            ExecutionLock.Release();
        }
    }

    public async Task<RestoreExecutionResultDto> RestoreFromBackupAsync(
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            Path.GetFileName(fileName) != fileName ||
            !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("Tên file sao lưu không hợp lệ.", "INVALID_BACKUP_FILENAME");
        }

        await ExecutionLock.WaitAsync(cancellationToken);
        string? tempDir = null;

        try
        {
            BackupSettingsDto settings = await LoadSettingsAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(settings.ResolvedPgRestorePath))
            {
                throw new BusinessRuleException(
                    "Không tìm thấy công cụ pg_restore.exe trên máy chủ. Vui lòng kiểm tra cấu hình PgBinPath.",
                    "PG_RESTORE_NOT_FOUND");
            }

            string zipPath = Path.Combine(settings.PrimaryDir, fileName);
            if (!File.Exists(zipPath) && !string.IsNullOrWhiteSpace(settings.SecondaryDir))
            {
                string secPath = Path.Combine(settings.SecondaryDir, fileName);
                if (File.Exists(secPath))
                {
                    zipPath = secPath;
                }
            }

            if (!File.Exists(zipPath))
            {
                throw new NotFoundException($"Không tìm thấy file sao lưu '{fileName}'.");
            }

            using IDisposable maintenanceLease = maintenanceCoordinator.EnterMaintenance(
                $"Hệ thống đang khôi phục cơ sở dữ liệu từ bản sao lưu '{fileName}'. Vui lòng đợi trong giây lát...");

            tempDir = Path.Combine(Path.GetTempPath(), $"findesk-restore-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            ZipFile.ExtractToDirectory(zipPath, tempDir, overwriteFiles: true);

            string dumpPath = Path.Combine(tempDir, "database.dump");
            if (!File.Exists(dumpPath))
            {
                throw new BusinessRuleException(
                    $"File sao lưu '{fileName}' không chứa dữ liệu database.dump hợp lệ.",
                    "INVALID_BACKUP_ARCHIVE");
            }

            NpgsqlConnectionStringBuilder connBuilder = GetConnectionStringBuilder();
            string dbName = connBuilder.Database ?? "findesk_dev";

            // Ngắt các kết nối active tới database trước khi khôi phục
            await TerminateOtherDatabaseConnectionsAsync(connBuilder, dbName, cancellationToken);
            NpgsqlConnection.ClearAllPools();

            int restoreJobs = Math.Clamp(Environment.ProcessorCount, 2, 4);
            (int exitCode, string _, string stderr) = await RunPgToolAsync(
                settings.ResolvedPgRestorePath,
                [
                    "-h", connBuilder.Host ?? "localhost",
                    "-p", connBuilder.Port.ToString(CultureInfo.InvariantCulture),
                    "-U", connBuilder.Username ?? "findesk",
                    "-d", dbName,
                    "-j", restoreJobs.ToString(CultureInfo.InvariantCulture),
                    "--clean",
                    "--if-exists",
                    "--no-owner",
                    "--no-privileges",
                    dumpPath
                ],
                connBuilder.Password ?? string.Empty,
                cancellationToken);

            if (exitCode != 0 && !IsOnlyIgnorableVersionWarning(stderr))
            {
                throw new BusinessRuleException(
                    $"Khôi phục cơ sở dữ liệu thất bại (mã thoát {exitCode}): {stderr}",
                    "BACKUP_RESTORE_FAILED");
            }

            NpgsqlConnection.ClearAllPools();

            (string? latestMigration, int userCount) = await VerifyRestoredSchemaAsync(
                connBuilder.ConnectionString,
                cancellationToken);

            DateTimeOffset now = dateTimeProvider.UtcNow;
            string actor = currentUserService.IsAuthenticated ? currentUserService.Username : "system";
            Guid? actorId = currentUserService.UserId;
            string machine = currentUserService.MachineName;

            await RecordRestoreAuditAsync(
                connBuilder.ConnectionString,
                actorId,
                actor,
                now,
                machine,
                fileName,
                latestMigration,
                userCount,
                cancellationToken);

            return new RestoreExecutionResultDto(
                true,
                fileName,
                now,
                latestMigration,
                userCount,
                $"Khôi phục thành công dữ liệu từ '{fileName}'. Phiên bản schema: {latestMigration ?? "N/A"} ({userCount} tài khoản).");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            TryDeleteDirectory(tempDir);
            ExecutionLock.Release();
        }
    }

    public async Task<(string FullPath, string FileName)> GetBackupFileForDownloadAsync(
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            Path.GetFileName(fileName) != fileName ||
            !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("Tên file sao lưu không hợp lệ.", "INVALID_BACKUP_FILENAME");
        }

        BackupSettingsDto settings = await LoadSettingsAsync(cancellationToken);
        string fullPath = Path.Combine(settings.PrimaryDir, fileName);
        if (!File.Exists(fullPath) && !string.IsNullOrWhiteSpace(settings.SecondaryDir))
        {
            string secondaryPath = Path.Combine(settings.SecondaryDir, fileName);
            if (File.Exists(secondaryPath))
            {
                fullPath = secondaryPath;
            }
        }

        if (!File.Exists(fullPath))
        {
            throw new NotFoundException($"Không tìm thấy file sao lưu '{fileName}'.");
        }

        return (fullPath, fileName);
    }

    public async Task<BackupScheduleCheckDto> GetScheduleCheckAsync(CancellationToken cancellationToken = default)
    {
        List<SystemSetting> list = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == KeyAutoEnabled || s.Key == KeyScheduleTime || s.Key == KeyPrimaryDir)
            .ToListAsync(cancellationToken);

        Dictionary<string, string> map = list.ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);

        bool autoEnabled = !map.TryGetValue(KeyAutoEnabled, out string? autoRaw) ||
                           !string.Equals(autoRaw, "false", StringComparison.OrdinalIgnoreCase);

        string scheduleTime = map.TryGetValue(KeyScheduleTime, out string? sched) && !string.IsNullOrWhiteSpace(sched)
            ? sched.Trim()
            : "22:00";

        string primaryDir = map.TryGetValue(KeyPrimaryDir, out string? pDir) && !string.IsNullOrWhiteSpace(pDir)
            ? pDir.Trim()
            : DefaultPrimaryBackupDir;

        return new BackupScheduleCheckDto(
            autoEnabled,
            scheduleTime,
            primaryDir,
            maintenanceCoordinator.IsMaintenanceActive);
    }

    public async Task<bool> HasScheduledBackupForVnDateAsync(
        DateOnly vnDate,
        CancellationToken cancellationToken = default)
    {
        string? primaryDirRaw = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == KeyPrimaryDir)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        string primaryDir = !string.IsNullOrWhiteSpace(primaryDirRaw)
            ? primaryDirRaw.Trim()
            : DefaultPrimaryBackupDir;

        if (!Directory.Exists(primaryDir))
        {
            return false;
        }

        TimeSpan vnOffset = TimeSpan.FromHours(7);
        string dateToken = $"_{vnDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}_";

        foreach (string path in Directory.GetFiles(primaryDir, "FinDesk_Backup_*.zip"))
        {
            FileInfo info = new(path);
            DateOnly fileVnDate = DateOnly.FromDateTime(new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero).ToOffset(vnOffset).DateTime);
            if (!info.Name.Contains(dateToken, StringComparison.Ordinal) && fileVnDate != vnDate)
            {
                continue;
            }

            BackupMetadata? meta = TryReadMetadataFromZip(path);
            if (meta is not null &&
                string.Equals(meta.TriggerType, "Scheduled", StringComparison.OrdinalIgnoreCase) &&
                DateOnly.FromDateTime(meta.CreatedAtUtc.ToOffset(vnOffset).DateTime) == vnDate)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<BackupSettingsDto> LoadSettingsAsync(CancellationToken cancellationToken)
    {
        List<SystemSetting> list = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key.StartsWith("Backup."))
            .ToListAsync(cancellationToken);

        Dictionary<string, string> map = list.ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);

        bool autoEnabled = !map.TryGetValue(KeyAutoEnabled, out string? autoRaw) ||
                           !string.Equals(autoRaw, "false", StringComparison.OrdinalIgnoreCase);

        string scheduleTime = map.TryGetValue(KeyScheduleTime, out string? sched) && !string.IsNullOrWhiteSpace(sched)
            ? sched.Trim()
            : "22:00";

        string pgBinPath = map.TryGetValue(KeyPgBinPath, out string? pgBin)
            ? pgBin.Trim()
            : string.Empty;

        string primaryDir = map.TryGetValue(KeyPrimaryDir, out string? pDir) && !string.IsNullOrWhiteSpace(pDir)
            ? pDir.Trim()
            : DefaultPrimaryBackupDir;

        string secondaryDir = map.TryGetValue(KeySecondaryDir, out string? sDir)
            ? sDir.Trim()
            : string.Empty;

        int retentionDays = map.TryGetValue(KeyRetentionDays, out string? retRaw) &&
                            int.TryParse(retRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDays) &&
                            parsedDays is >= 1 and <= 365
            ? parsedDays
            : 30;

        string resolvedDump = ResolvePgExecutable(pgBinPath, "pg_dump.exe");
        string resolvedRestore = ResolvePgExecutable(pgBinPath, "pg_restore.exe");

        return new BackupSettingsDto(
            autoEnabled,
            scheduleTime,
            pgBinPath,
            primaryDir,
            secondaryDir,
            retentionDays,
            resolvedDump,
            resolvedRestore);
    }

    private async Task UpsertSettingAsync(
        string key,
        string value,
        string dataType,
        string description,
        DateTimeOffset now,
        string actor,
        CancellationToken cancellationToken)
    {
        SystemSetting? existing = await dbContext.SystemSettings
            .FirstOrDefaultAsync(s => s.Key == key, cancellationToken);

        if (existing is null)
        {
            dbContext.SystemSettings.Add(new SystemSetting
            {
                Key = key,
                Value = value,
                DataType = dataType,
                Description = description,
                UpdatedAt = now,
                UpdatedBy = actor
            });
        }
        else
        {
            existing.Value = value;
            existing.UpdatedAt = now;
            existing.UpdatedBy = actor;
        }
    }

    private NpgsqlConnectionStringBuilder GetConnectionStringBuilder()
    {
        string raw = configuration.GetConnectionString("DefaultConnection")
            ?? dbContext.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Thiếu ConnectionStrings:DefaultConnection.");
        return new NpgsqlConnectionStringBuilder(raw);
    }

    private static string ResolvePgExecutable(string configuredPath, string exeName)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            if (File.Exists(configuredPath))
            {
                string? dir = Path.GetDirectoryName(configuredPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    string candidate = Path.Combine(dir, exeName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            else if (Directory.Exists(configuredPath))
            {
                string candidate = Path.Combine(configuredPath, exeName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        string[] preferredVersions = ["16", "17", "18", "15"];
        foreach (string ver in preferredVersions)
        {
            string candidate = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "PostgreSQL",
                ver,
                "bin",
                exeName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = segment.Trim().Trim('"');
                if (string.IsNullOrEmpty(trimmed)) continue;
                string candidate = Path.Combine(trimmed, exeName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return string.Empty;
    }

    private static List<BackupFileDto> ListBackupFiles(string primaryDir, string secondaryDir)
    {
        List<BackupFileDto> results = [];
        if (!Directory.Exists(primaryDir))
        {
            return results;
        }

        HashSet<string> secondaryNames = Directory.Exists(secondaryDir)
            ? Directory.GetFiles(secondaryDir, "FinDesk_Backup_*.zip")
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrEmpty(n))
                .Cast<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];

        foreach (string path in Directory.GetFiles(primaryDir, "FinDesk_Backup_*.zip"))
        {
            FileInfo info = new(path);
            BackupMetadata? meta = TryReadMetadataFromZip(path);
            results.Add(new BackupFileDto(
                info.Name,
                info.FullName,
                info.Length,
                meta?.CreatedAtUtc ?? new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                meta?.TriggerType ?? "Manual",
                meta?.MigrationId,
                meta?.DatabaseName,
                secondaryNames.Contains(info.Name)));
        }

        return results.OrderByDescending(b => b.CreatedAt).ToList();
    }

    private static BackupMetadata? TryReadMetadataFromZip(string zipPath)
    {
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry? entry = archive.GetEntry("metadata.json");
            if (entry is null) return null;
            using Stream s = entry.Open();
            return JsonSerializer.Deserialize<BackupMetadata>(s, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static int PruneOldBackups(
        string primaryDir,
        string secondaryDir,
        int retentionDays,
        DateTimeOffset nowUtc)
    {
        DateTime cutoffUtc = nowUtc.UtcDateTime.AddDays(-retentionDays);
        int deleted = 0;

        foreach (string dir in new[] { primaryDir, secondaryDir })
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            foreach (string file in Directory.GetFiles(dir, "FinDesk_Backup_*.zip"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                    {
                        File.Delete(file);
                        deleted++;
                    }
                }
                catch
                {
                    // bỏ qua nếu file đang khóa
                }
            }
        }

        return deleted;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunPgToolAsync(
        string exePath,
        string[] args,
        string password,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo psi = new()
        {
            FileName = exePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        if (!string.IsNullOrEmpty(password))
        {
            psi.Environment["PGPASSWORD"] = password;
        }

        using Process process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Không thể khởi chạy tiến trình '{exePath}'.");

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        return (process.ExitCode, stdout, stderr);
    }

    private static async Task TerminateOtherDatabaseConnectionsAsync(
        NpgsqlConnectionStringBuilder targetBuilder,
        string targetDbName,
        CancellationToken cancellationToken)
    {
        NpgsqlConnectionStringBuilder adminBuilder = new(targetBuilder.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };

        await using NpgsqlConnection adminConn = new(adminBuilder.ConnectionString);
        await adminConn.OpenAsync(cancellationToken);

        await using NpgsqlCommand cmd = new(
            """
            SELECT pg_terminate_backend(pid)
            FROM pg_stat_activity
            WHERE datname = @TargetDb
              AND pid <> pg_backend_pid();
            """,
            adminConn);
        cmd.Parameters.AddWithValue("TargetDb", targetDbName);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static bool IsOnlyIgnorableVersionWarning(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
        {
            return false;
        }

        string[] errorLines = stderr
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.Contains("error:", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return errorLines.Length > 0 &&
               errorLines.All(l => l.Contains("transaction_timeout", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<(string? LatestMigration, int UserCount)> VerifyRestoredSchemaAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        NpgsqlConnectionStringBuilder verifyBuilder = new(connectionString) { Pooling = false };
        await using NpgsqlConnection conn = new(verifyBuilder.ConnectionString);
        await conn.OpenAsync(cancellationToken);

        string[] requiredTables =
        [
            "__EFMigrationsHistory",
            "Users",
            "Roles",
            "Products",
            "Partners",
            "PurchaseInvoices",
            "SalesInvoices",
            "CashVouchers",
            "AuditLogs",
            "PeriodLocks"
        ];

        foreach (string tableName in requiredTables)
        {
            await using NpgsqlCommand checkCmd = new(
                "SELECT to_regclass(@QuotedTable)::text;",
                conn);
            checkCmd.Parameters.AddWithValue("QuotedTable", $"\"{tableName}\"");
            object? reg = await checkCmd.ExecuteScalarAsync(cancellationToken);
            if (reg is null or DBNull)
            {
                throw new BusinessRuleException(
                    $"Xác minh schema sau khi khôi phục thất bại: thiếu bảng '{tableName}'.",
                    "RESTORE_SCHEMA_INVALID");
            }
        }

        await using NpgsqlCommand migCmd = new(
            """SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;""",
            conn);
        string? latestMigration = (await migCmd.ExecuteScalarAsync(cancellationToken))?.ToString();

        await using NpgsqlCommand userCmd = new(
            """SELECT COUNT(*)::int FROM "Users" WHERE "IsActive" = true;""",
            conn);
        int activeUsers = Convert.ToInt32(await userCmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

        if (activeUsers < 1)
        {
            throw new BusinessRuleException(
                "Xác minh dữ liệu sau khôi phục thất bại: không có tài khoản người dùng hoạt động nào.",
                "RESTORE_NO_ACTIVE_USERS");
        }

        return (latestMigration, activeUsers);
    }

    private static async Task RecordRestoreAuditAsync(
        string connectionString,
        Guid? userId,
        string userName,
        DateTimeOffset timestamp,
        string machineName,
        string fileName,
        string? latestMigration,
        int userCount,
        CancellationToken cancellationToken)
    {
        NpgsqlConnectionStringBuilder auditBuilder = new(connectionString) { Pooling = false };
        await using NpgsqlConnection conn = new(auditBuilder.ConnectionString);
        await conn.OpenAsync(cancellationToken);

        string afterJson = JsonSerializer.Serialize(new
        {
            fileName,
            latestMigration,
            verifiedActiveUsers = userCount
        }, JsonOptions);

        await using NpgsqlCommand cmd = new(
            """
            INSERT INTO "AuditLogs" ("Id", "UserId", "UserName", "Timestamp", "MachineName", "EntityName", "EntityId", "Action", "BeforeJson", "AfterJson")
            VALUES (@Id, @UserId, @UserName, @Timestamp, @MachineName, 'DatabaseBackup', @EntityId, 'Restore', NULL, @AfterJson::jsonb);
            """,
            conn);
        cmd.Parameters.AddWithValue("Id", Guid.CreateVersion7());
        cmd.Parameters.AddWithValue("UserId", userId.HasValue ? userId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("UserName", userName);
        cmd.Parameters.AddWithValue("Timestamp", timestamp);
        cmd.Parameters.AddWithValue("MachineName", machineName);
        cmd.Parameters.AddWithValue("EntityId", fileName);
        cmd.Parameters.AddWithValue("AfterJson", afterJson);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string SanitizeFileToken(string raw)
    {
        StringBuilder sb = new(raw.Length);
        foreach (char ch in raw)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
        }
        return sb.ToString();
    }

    private static void TryDeleteDirectory(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // bỏ qua lỗi cleanup temp
        }
    }

    private sealed record BackupMetadata(
        string FileName,
        string DatabaseName,
        string? MigrationId,
        string TriggerType,
        string CreatedBy,
        DateTimeOffset CreatedAtUtc);
}
