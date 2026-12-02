using System.Buffers;
using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Entities.System;
using Accounting.Infrastructure.Persistence;
using Accounting.Infrastructure.Persistence.Queries;
using Dapper;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Accounting.Infrastructure.Services;

public sealed class AuditLogArchiveService(
    AccountingDbContext dbContext,
    IDbConnectionFactory connectionFactory,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<UpdateAuditArchiveSettingsRequest> settingsValidator,
    ILogger<AuditLogArchiveService> logger) : IAuditLogArchiveService
{
    public const int MinRetentionDays = 90;
    public const int MaxRetentionDays = 3650;
    public const int DefaultRetentionDays = 730;
    private const int ExportBatchSize = 2_000;
    private const int DeleteBatchSize = 5_000;

    private const string KeyAutoEnabled = "AuditArchive.AutoEnabled";
    private const string KeyRetentionDays = "AuditArchive.RetentionDays";
    private const string KeyArchiveDir = "AuditArchive.ArchiveDir";
    private const string KeyBackupSecondaryDir = "Backup.SecondaryDir";

    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly SemaphoreSlim ExecutionLock = new(1, 1);
    private static readonly byte[] NewLineBytes = [(byte)'\n'];
    private static readonly JsonSerializerOptions CompactJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions PrettyJsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string DefaultArchiveDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "FinDesk",
        "AuditArchives");

    private sealed class ArchiveRow
    {
        public Guid Id { get; init; }
        public Guid? UserId { get; init; }
        public string UserName { get; init; } = string.Empty;
        public DateTimeOffset Timestamp { get; init; }
        public string MachineName { get; init; } = string.Empty;
        public string EntityName { get; init; } = string.Empty;
        public string EntityId { get; init; } = string.Empty;
        public string Action { get; init; } = string.Empty;
        public string? BeforeJson { get; init; }
        public string? AfterJson { get; init; }
    }

    private sealed record ArchiveManifest(
        int Version,
        DateTimeOffset ArchivedAtUtc,
        DateTimeOffset CutoffUtc,
        int RetentionDays,
        int RecordCount,
        DateTimeOffset? MinTimestampUtc,
        DateTimeOffset? MaxTimestampUtc,
        string Sha256,
        string ArchivedBy,
        bool IsScheduled);

    private sealed class StorageMetricsRow
    {
        public long TotalRows { get; init; }
        public long EligibleRows { get; init; }
        public DateTimeOffset? OldestTimestamp { get; init; }
        public long AuditBytes { get; init; }
        public long DbBytes { get; init; }
    }

    public async Task<AuditLogArchiveStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        (AuditArchiveSettingsDto settings, string? secondaryDir) = await LoadSettingsAsync(cancellationToken);
        DateTimeOffset cutoffUtc = dateTimeProvider.UtcNow.AddDays(-settings.RetentionDays);

        await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        StorageMetricsRow metrics = await conn.QueryFirstAsync<StorageMetricsRow>(
            new CommandDefinition(
                """
                SELECT COUNT(*)::bigint AS "TotalRows",
                       COUNT(*) FILTER (WHERE "Timestamp" < @CutoffUtc)::bigint AS "EligibleRows",
                       MIN("Timestamp") AS "OldestTimestamp",
                       pg_total_relation_size('"AuditLogs"')::bigint AS "AuditBytes",
                       pg_database_size(current_database())::bigint AS "DbBytes"
                FROM "AuditLogs";
                """,
                new { CutoffUtc = cutoffUtc },
                cancellationToken: cancellationToken));

        long? diskFreeBytes = TryGetDiskFreeBytes(settings.ArchiveDir);
        List<AuditArchiveFileDto> archives = ListArchiveFiles(settings.ArchiveDir, secondaryDir);

        return new AuditLogArchiveStatusResponse(
            settings,
            metrics.TotalRows,
            metrics.EligibleRows,
            metrics.OldestTimestamp,
            metrics.AuditBytes,
            metrics.DbBytes,
            diskFreeBytes,
            archives);
    }

    public async Task<AuditArchiveSettingsDto> UpdateSettingsAsync(
        UpdateAuditArchiveSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        await settingsValidator.ValidateAndThrowAsync(request, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        string actor = string.IsNullOrWhiteSpace(currentUserService.Username) ? "admin" : currentUserService.Username;

        await UpsertSettingAsync(
            KeyAutoEnabled,
            request.AutoEnabled ? "true" : "false",
            "bool",
            "Tự động nén lưu trữ AuditLogs cũ định kỳ",
            now,
            actor,
            cancellationToken);

        await UpsertSettingAsync(
            KeyRetentionDays,
            request.RetentionDays.ToString(CultureInfo.InvariantCulture),
            "int",
            "Số ngày giữ AuditLogs trong DB trước khi lưu trữ (tối thiểu 90 ngày)",
            now,
            actor,
            cancellationToken);

        await UpsertSettingAsync(
            KeyArchiveDir,
            request.ArchiveDir.Trim(),
            "string",
            "Thư mục lưu file nén lưu trữ AuditLogs (.zip)",
            now,
            actor,
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        (AuditArchiveSettingsDto updated, _) = await LoadSettingsAsync(cancellationToken);
        return updated;
    }

    public async Task<AuditArchiveExecutionResultDto> RunArchiveAsync(
        bool isScheduled = false,
        int? overrideRetentionDays = null,
        CancellationToken cancellationToken = default)
    {
        await ExecutionLock.WaitAsync(cancellationToken);
        string? tempZipPath = null;

        try
        {
            (AuditArchiveSettingsDto settings, string? secondaryDir) = await LoadSettingsAsync(cancellationToken);
            int retentionDays = overrideRetentionDays ?? settings.RetentionDays;
            if (retentionDays < MinRetentionDays || retentionDays > MaxRetentionDays)
            {
                throw new BusinessRuleException(
                    $"Số ngày lưu giữ nhật ký phải từ {MinRetentionDays} đến {MaxRetentionDays} ngày.",
                    "AUDIT_ARCHIVE_INVALID_RETENTION");
            }

            DateTimeOffset nowUtc = dateTimeProvider.UtcNow;
            DateTimeOffset cutoffUtc = nowUtc.AddDays(-retentionDays);

            if (isScheduled && !settings.AutoEnabled)
            {
                return new AuditArchiveExecutionResultDto(
                    false, 0, null, 0, null, cutoffUtc, false,
                    "Lưu trữ nhật ký tự động đang tắt.");
            }

            await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);

            long eligibleCount = await conn.ExecuteScalarAsync<long>(
                new CommandDefinition(
                    """SELECT COUNT(*)::bigint FROM "AuditLogs" WHERE "Timestamp" < @CutoffUtc;""",
                    new { CutoffUtc = cutoffUtc },
                    cancellationToken: cancellationToken));

            if (eligibleCount == 0)
            {
                return new AuditArchiveExecutionResultDto(
                    false, 0, null, 0, null, cutoffUtc, false,
                    $"Không có bản ghi nhật ký nào cũ hơn {retentionDays} ngày để lưu trữ.");
            }

            Directory.CreateDirectory(settings.ArchiveDir);
            tempZipPath = Path.Combine(settings.ArchiveDir, $".tmp_audit_{Guid.NewGuid():N}.zip");
            string actor = isScheduled
                ? "system-maintenance"
                : (string.IsNullOrWhiteSpace(currentUserService.Username) ? "system" : currentUserService.Username);

            int writtenCount = 0;
            DateTimeOffset? minTs = null;
            DateTimeOffset? maxTs = null;
            Guid? lastId = null;
            string expectedSha256;

            using (IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                using (FileStream fs = new(tempZipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true))
                using (ZipArchive zip = new(fs, ZipArchiveMode.Create, leaveOpen: false))
                {
                    ZipArchiveEntry dataEntry = zip.CreateEntry("audit-logs.jsonl", CompressionLevel.Optimal);
                    await using (Stream entryStream = dataEntry.Open())
                    {
                        while (true)
                        {
                            List<ArchiveRow> batch = (await conn.QueryAsync<ArchiveRow>(
                                new CommandDefinition(
                                    maxTs is null
                                        ? """
                                          SELECT "Id", "UserId", "UserName", "Timestamp", "MachineName",
                                                 "EntityName", "EntityId", "Action", "BeforeJson", "AfterJson"
                                          FROM "AuditLogs"
                                          WHERE "Timestamp" < @CutoffUtc
                                          ORDER BY "Timestamp" ASC, "Id" ASC
                                          LIMIT @BatchSize;
                                          """
                                        : """
                                          SELECT "Id", "UserId", "UserName", "Timestamp", "MachineName",
                                                 "EntityName", "EntityId", "Action", "BeforeJson", "AfterJson"
                                          FROM "AuditLogs"
                                          WHERE "Timestamp" < @CutoffUtc
                                            AND ("Timestamp" > @LastTs OR ("Timestamp" = @LastTs AND "Id" > @LastId))
                                          ORDER BY "Timestamp" ASC, "Id" ASC
                                          LIMIT @BatchSize;
                                          """,
                                    new
                                    {
                                        CutoffUtc = cutoffUtc,
                                        LastTs = maxTs,
                                        LastId = lastId,
                                        BatchSize = ExportBatchSize
                                    },
                                    cancellationToken: cancellationToken)))
                                .ToList();

                            if (batch.Count == 0)
                            {
                                break;
                            }

                            foreach (ArchiveRow row in batch)
                            {
                                byte[] lineBytes = JsonSerializer.SerializeToUtf8Bytes(row, CompactJsonOptions);
                                hasher.AppendData(lineBytes);
                                hasher.AppendData(NewLineBytes);

                                await entryStream.WriteAsync(lineBytes, cancellationToken);
                                await entryStream.WriteAsync(NewLineBytes, cancellationToken);

                                minTs ??= row.Timestamp;
                                maxTs = row.Timestamp;
                                lastId = row.Id;
                                writtenCount++;
                            }
                        }
                    }

                    expectedSha256 = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();

                    ArchiveManifest manifest = new(
                        Version: 1,
                        ArchivedAtUtc: nowUtc,
                        CutoffUtc: cutoffUtc,
                        RetentionDays: retentionDays,
                        RecordCount: writtenCount,
                        MinTimestampUtc: minTs,
                        MaxTimestampUtc: maxTs,
                        Sha256: expectedSha256,
                        ArchivedBy: actor,
                        IsScheduled: isScheduled);

                    ZipArchiveEntry manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                    await using Stream manifestStream = manifestEntry.Open();
                    await JsonSerializer.SerializeAsync(manifestStream, manifest, PrettyJsonOptions, cancellationToken);
                }
            }

            if (writtenCount == 0 || !maxTs.HasValue || !lastId.HasValue)
            {
                TryDeleteFile(tempZipPath);
                return new AuditArchiveExecutionResultDto(
                    false, 0, null, 0, null, cutoffUtc, false,
                    "Không có bản ghi nào được xuất vào gói lưu trữ.");
            }

            await VerifyArchiveIntegrityAsync(tempZipPath, writtenCount, expectedSha256, cancellationToken);

            DateTimeOffset minVn = minTs!.Value.ToOffset(VietnamOffset);
            DateTimeOffset maxVn = maxTs.Value.ToOffset(VietnamOffset);
            DateTimeOffset nowVn = nowUtc.ToOffset(VietnamOffset);

            string baseFileName = $"FinDesk_AuditArchive_{minVn:yyyyMMdd}_{maxVn:yyyyMMdd}_{nowVn:yyyyMMdd_HHmmss}";
            string finalFileName = $"{baseFileName}.zip";
            string finalPath = Path.Combine(settings.ArchiveDir, finalFileName);
            if (File.Exists(finalPath))
            {
                finalFileName = $"{baseFileName}_{Guid.NewGuid().ToString("N")[..4]}.zip";
                finalPath = Path.Combine(settings.ArchiveDir, finalFileName);
            }

            File.Move(tempZipPath, finalPath, overwrite: false);
            tempZipPath = null;

            long fileSizeBytes = new FileInfo(finalPath).Length;

            bool copiedToSecondary = false;
            if (!string.IsNullOrWhiteSpace(secondaryDir))
            {
                try
                {
                    string secondaryAuditDir = Path.Combine(secondaryDir.Trim(), "AuditArchives");
                    Directory.CreateDirectory(secondaryAuditDir);
                    File.Copy(finalPath, Path.Combine(secondaryAuditDir, finalFileName), overwrite: true);
                    copiedToSecondary = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Không thể sao chép file lưu trữ AuditLog sang thư mục phụ '{SecondaryDir}'.", secondaryDir);
                }
            }

            int totalDeleted = 0;
            while (true)
            {
                int deletedBatch = await conn.ExecuteAsync(
                    new CommandDefinition(
                        """
                        DELETE FROM "AuditLogs"
                        WHERE "Id" IN (
                            SELECT "Id"
                            FROM "AuditLogs"
                            WHERE "Timestamp" < @CutoffUtc
                              AND ("Timestamp" < @MaxTs OR ("Timestamp" = @MaxTs AND "Id" <= @MaxId))
                            ORDER BY "Timestamp" ASC, "Id" ASC
                            LIMIT @BatchSize
                        );
                        """,
                        new
                        {
                            CutoffUtc = cutoffUtc,
                            MaxTs = maxTs.Value,
                            MaxId = lastId.Value,
                            BatchSize = DeleteBatchSize
                        },
                        cancellationToken: cancellationToken));

                totalDeleted += deletedBatch;
                if (deletedBatch < DeleteBatchSize)
                {
                    break;
                }
            }

            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = isScheduled ? null : currentUserService.UserId,
                UserName = actor,
                Timestamp = nowUtc,
                MachineName = currentUserService.MachineName,
                EntityName = "AuditLogArchive",
                EntityId = finalFileName,
                Action = "Archive",
                BeforeJson = null,
                AfterJson = JsonSerializer.Serialize(new
                {
                    FileName = finalFileName,
                    ArchivedCount = writtenCount,
                    DeletedCount = totalDeleted,
                    RetentionDays = retentionDays,
                    CutoffUtc = cutoffUtc,
                    Sha256 = expectedSha256,
                    CopiedToSecondary = copiedToSecondary,
                    IsScheduled = isScheduled
                }, CompactJsonOptions)
            });
            await dbContext.SaveChangesAsync(cancellationToken);

            try
            {
                await dbContext.Database.ExecuteSqlRawAsync("""ANALYZE "AuditLogs";""", cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Không thể chạy ANALYZE \"AuditLogs\" sau khi archive.");
            }

            return new AuditArchiveExecutionResultDto(
                true,
                writtenCount,
                finalFileName,
                fileSizeBytes,
                expectedSha256,
                cutoffUtc,
                copiedToSecondary,
                $"Đã nén & xác thực toàn vẹn {writtenCount:N0} bản ghi vào '{finalFileName}', giải phóng {totalDeleted:N0} dòng cũ khỏi CSDL.");
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempZipPath))
            {
                TryDeleteFile(tempZipPath);
            }

            ExecutionLock.Release();
        }
    }

    public async Task<(string FullPath, string FileName)> GetArchiveFileForDownloadAsync(
        string fileName,
        CancellationToken cancellationToken = default)
    {
        (AuditArchiveSettingsDto settings, _) = await LoadSettingsAsync(cancellationToken);
        string sanitized = SanitizeZipFileName(fileName);
        string rootDir = Path.GetFullPath(settings.ArchiveDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string fullPath = Path.GetFullPath(Path.Combine(settings.ArchiveDir, sanitized));

        if (!fullPath.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("Tên file lưu trữ không hợp lệ.", "INVALID_ARCHIVE_FILENAME");
        }

        if (!File.Exists(fullPath))
        {
            throw new NotFoundException($"Không tìm thấy file lưu trữ nhật ký '{sanitized}'.");
        }

        return (fullPath, sanitized);
    }

    public async Task<AuditArchivePreviewResponse> PreviewArchiveAsync(
        string fileName,
        string? search = null,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        (string fullPath, string resolvedName) = await GetArchiveFileForDownloadAsync(fileName, cancellationToken);
        int resolvedLimit = Math.Clamp(limit, 1, 200);
        string? term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        List<AuditLogDto> items = [];
        bool truncated = false;

        using ZipArchive zip = ZipFile.OpenRead(fullPath);
        ZipArchiveEntry? entry = zip.GetEntry("audit-logs.jsonl")
            ?? throw new BusinessRuleException("File lưu trữ thiếu dữ liệu 'audit-logs.jsonl'.", "INVALID_ARCHIVE_CONTENT");

        await using Stream stream = entry.Open();
        using StreamReader reader = new(stream);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            ArchiveRow? row = JsonSerializer.Deserialize<ArchiveRow>(line, CompactJsonOptions);
            if (row is null)
            {
                continue;
            }

            if (term is not null && !MatchesSearch(row, term))
            {
                continue;
            }

            if (items.Count >= resolvedLimit)
            {
                truncated = true;
                break;
            }

            items.Add(new AuditLogDto(
                row.Id,
                row.UserId,
                row.UserName,
                row.Timestamp,
                row.MachineName,
                row.EntityName,
                AuditLogService.MapEntityLabel(row.EntityName),
                row.EntityId,
                row.Action,
                AuditLogService.MapActionLabel(row.Action),
                row.BeforeJson,
                row.AfterJson));
        }

        return new AuditArchivePreviewResponse(resolvedName, items.Count, truncated, items);
    }

    private static bool MatchesSearch(ArchiveRow row, string term)
    {
        return row.UserName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.MachineName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.EntityName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.EntityId.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.Action.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (row.AfterJson?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)
            || (row.BeforeJson?.Contains(term, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static async Task VerifyArchiveIntegrityAsync(
        string zipPath,
        int expectedCount,
        string expectedSha256,
        CancellationToken cancellationToken)
    {
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        ZipArchiveEntry? manifestEntry = zip.GetEntry("manifest.json");
        ZipArchiveEntry? dataEntry = zip.GetEntry("audit-logs.jsonl");

        if (manifestEntry is null || dataEntry is null)
        {
            throw new BusinessRuleException(
                "Xác thực toàn vẹn file nén lưu trữ nhật ký thất bại (thiếu manifest hoặc dữ liệu).",
                "AUDIT_ARCHIVE_VERIFY_FAILED");
        }

        ArchiveManifest? manifest;
        await using (Stream ms = manifestEntry.Open())
        {
            manifest = await JsonSerializer.DeserializeAsync<ArchiveManifest>(ms, PrettyJsonOptions, cancellationToken);
        }

        if (manifest is null || manifest.RecordCount != expectedCount ||
            !string.Equals(manifest.Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException(
                "Xác thực manifest của file nén lưu trữ thất bại. Dữ liệu trong CSDL được giữ nguyên.",
                "AUDIT_ARCHIVE_VERIFY_FAILED");
        }

        int verifiedLines = 0;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using Stream ds = dataEntry.Open();
            int bytesRead;
            while ((bytesRead = await ds.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
            {
                hasher.AppendData(buffer.AsSpan(0, bytesRead));
                for (int i = 0; i < bytesRead; i++)
                {
                    if (buffer[i] == (byte)'\n')
                    {
                        verifiedLines++;
                    }
                }
            }

            string actualSha256 = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            if (verifiedLines != expectedCount || !string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessRuleException(
                    "Xác thực checksum SHA-256 hoặc số dòng trong file nén lưu trữ thất bại. Dữ liệu trong CSDL được giữ nguyên.",
                    "AUDIT_ARCHIVE_VERIFY_FAILED");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static List<AuditArchiveFileDto> ListArchiveFiles(string primaryDir, string? secondaryDir)
    {
        if (string.IsNullOrWhiteSpace(primaryDir) || !Directory.Exists(primaryDir))
        {
            return [];
        }

        string? secondaryAuditDir = string.IsNullOrWhiteSpace(secondaryDir)
            ? null
            : Path.Combine(secondaryDir.Trim(), "AuditArchives");

        List<AuditArchiveFileDto> list = [];
        foreach (string path in Directory.EnumerateFiles(primaryDir, "*.zip", SearchOption.TopDirectoryOnly))
        {
            FileInfo info = new(path);
            ArchiveManifest? manifest = TryReadManifest(path);
            bool hasSecondary = !string.IsNullOrWhiteSpace(secondaryAuditDir)
                && File.Exists(Path.Combine(secondaryAuditDir, info.Name));

            list.Add(new AuditArchiveFileDto(
                info.Name,
                info.Length,
                manifest?.ArchivedAtUtc ?? new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero),
                manifest?.RecordCount ?? 0,
                manifest?.MinTimestampUtc,
                manifest?.MaxTimestampUtc,
                manifest?.Sha256 ?? string.Empty,
                hasSecondary));
        }

        return list.OrderByDescending(f => f.CreatedAt).ToList();
    }

    private static ArchiveManifest? TryReadManifest(string zipPath)
    {
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry? entry = zip.GetEntry("manifest.json");
            if (entry is null)
            {
                return null;
            }

            using Stream s = entry.Open();
            return JsonSerializer.Deserialize<ArchiveManifest>(s, PrettyJsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private async Task<(AuditArchiveSettingsDto Settings, string? SecondaryDir)> LoadSettingsAsync(CancellationToken cancellationToken)
    {
        string[] keys = [KeyAutoEnabled, KeyRetentionDays, KeyArchiveDir, KeyBackupSecondaryDir];
        Dictionary<string, string> map = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase, cancellationToken);

        bool autoEnabled = map.TryGetValue(KeyAutoEnabled, out string? autoRaw)
            && bool.TryParse(autoRaw, out bool parsedAuto)
            && parsedAuto;

        int retentionDays = map.TryGetValue(KeyRetentionDays, out string? retRaw)
            && int.TryParse(retRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedRet)
            ? Math.Clamp(parsedRet, MinRetentionDays, MaxRetentionDays)
            : DefaultRetentionDays;

        string archiveDir = map.TryGetValue(KeyArchiveDir, out string? dirRaw) && !string.IsNullOrWhiteSpace(dirRaw)
            ? dirRaw.Trim()
            : DefaultArchiveDir;

        map.TryGetValue(KeyBackupSecondaryDir, out string? secondaryDir);

        return (new AuditArchiveSettingsDto(autoEnabled, retentionDays, archiveDir), secondaryDir);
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
            return;
        }

        existing.Value = value;
        existing.UpdatedAt = now;
        existing.UpdatedBy = actor;
    }

    private static string SanitizeZipFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new BusinessRuleException("Tên file không hợp lệ.", "INVALID_ARCHIVE_FILENAME");
        }

        string trimmed = fileName.Trim();
        if (trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.Contains("..") ||
            !trimmed.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new BusinessRuleException("Tên file lưu trữ không hợp lệ.", "INVALID_ARCHIVE_FILENAME");
        }

        return trimmed;
    }

    private static long? TryGetDiskFreeBytes(string dir)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            DriveInfo drive = new(root);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch
        {
            return null;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure for temp file
        }
    }
}
