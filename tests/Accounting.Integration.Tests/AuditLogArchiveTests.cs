using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Entities.System;
using Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class AuditLogArchiveTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task AuditLogArchive_EndToEnd_VerifiesSha256_Previews_Downloads_And_RunsViaMaintenance()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse auth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        AuditLogArchiveStatusResponse initialStatus = (await client.GetFromJsonAsync<AuditLogArchiveStatusResponse>(
            "/api/audit-logs/archive/status", WebJsonOptions))!;

        Assert.False(initialStatus.Settings.AutoEnabled);
        Assert.Equal(730, initialStatus.Settings.RetentionDays);
        Assert.True(initialStatus.TotalAuditRows >= 0);
        Assert.True(initialStatus.AuditTableSizeBytes >= 0);
        Assert.True(initialStatus.DatabaseSizeBytes > 0);

        // Reject retention < 90 days
        HttpResponseMessage badSettingsRes = await client.PutAsJsonAsync(
            "/api/audit-logs/archive/settings",
            new UpdateAuditArchiveSettingsRequest(false, 30, initialStatus.Settings.ArchiveDir),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badSettingsRes.StatusCode);

        HttpResponseMessage badRunRes = await client.PostAsJsonAsync(
            "/api/audit-logs/archive/run",
            new RunAuditArchiveRequest(45),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badRunRes.StatusCode);

        string tempDir = Path.Combine(Path.GetTempPath(), $"findesk-audit-archive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        try
        {
            await client.PutAsJsonAsync(
                "/api/audit-logs/archive/settings",
                new UpdateAuditArchiveSettingsRequest(false, 730, tempDir),
                WebJsonOptions);

            List<Guid> recentIds = [];
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                for (int i = 0; i < 15; i++)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserName = "admin",
                        MachineName = "PC-ARCHIVE-TEST",
                        Timestamp = now.AddDays(-800 - i),
                        EntityName = "Product",
                        EntityId = $"OLD-{tag}-{i}",
                        Action = "Update",
                        BeforeJson = """{"SalePrice":100000}""",
                        AfterJson = """{"SalePrice":115000}"""
                    });
                }

                for (int i = 0; i < 2; i++)
                {
                    AuditLog recent = new()
                    {
                        UserName = "admin",
                        MachineName = "PC-ARCHIVE-TEST",
                        Timestamp = now.AddMinutes(-i),
                        EntityName = "Product",
                        EntityId = $"NEW-{tag}-{i}",
                        Action = "Create",
                        AfterJson = """{"SalePrice":120000}"""
                    };
                    recentIds.Add(recent.Id);
                    db.AuditLogs.Add(recent);
                }

                await db.SaveChangesAsync();
            }

            AuditLogArchiveStatusResponse beforeRun = (await client.GetFromJsonAsync<AuditLogArchiveStatusResponse>(
                "/api/audit-logs/archive/status", WebJsonOptions))!;
            Assert.True(beforeRun.EligibleRowsToArchive >= 15);

            // Execute manual archive
            HttpResponseMessage runRes = await client.PostAsJsonAsync(
                "/api/audit-logs/archive/run",
                new RunAuditArchiveRequest(),
                WebJsonOptions);
            runRes.EnsureSuccessStatusCode();
            AuditArchiveExecutionResultDto execResult = (await runRes.Content.ReadFromJsonAsync<AuditArchiveExecutionResultDto>(WebJsonOptions))!;

            Assert.True(execResult.Archived);
            Assert.True(execResult.ArchivedCount >= 15);
            Assert.NotNull(execResult.FileName);
            Assert.NotNull(execResult.Sha256);
            Assert.True(execResult.SizeBytes > 0);

            string archivePath = Path.Combine(tempDir, execResult.FileName!);
            Assert.True(File.Exists(archivePath));

            // Independent SHA-256 verification of the generated zip contents
            using (ZipArchive zip = ZipFile.OpenRead(archivePath))
            {
                ZipArchiveEntry? dataEntry = zip.GetEntry("audit-logs.jsonl");
                Assert.NotNull(dataEntry);
                await using Stream ds = dataEntry!.Open();
                byte[] hash = await SHA256.HashDataAsync(ds);
                Assert.Equal(execResult.Sha256, Convert.ToHexString(hash).ToLowerInvariant());
            }

            // Old rows must be deleted; recent rows & self-audit must remain in DB
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                Assert.Equal(0, await db.AuditLogs.CountAsync(x => x.EntityId.StartsWith($"OLD-{tag}-")));
                Assert.Equal(2, await db.AuditLogs.CountAsync(x => recentIds.Contains(x.Id)));
                Assert.True(await db.AuditLogs.AnyAsync(x => x.EntityName == "AuditLogArchive" && x.EntityId == execResult.FileName));
            }

            // Preview endpoint returns archived records
            AuditArchivePreviewResponse preview = (await client.GetFromJsonAsync<AuditArchivePreviewResponse>(
                $"/api/audit-logs/archive/{Uri.EscapeDataString(execResult.FileName!)}/preview?search={Uri.EscapeDataString($"OLD-{tag}")}&limit=50",
                WebJsonOptions))!;
            Assert.Equal(15, preview.TotalMatchedInPreview);
            Assert.False(preview.Truncated);
            Assert.Equal(15, preview.Items.Count);

            // Download endpoint returns valid zip & rejects path traversal
            HttpResponseMessage dlRes = await client.GetAsync(
                $"/api/audit-logs/archive/{Uri.EscapeDataString(execResult.FileName!)}/download");
            Assert.Equal(HttpStatusCode.OK, dlRes.StatusCode);
            Assert.Equal("application/zip", dlRes.Content.Headers.ContentType?.MediaType);

            HttpResponseMessage traversalRes = await client.GetAsync(
                "/api/audit-logs/archive/..%2Fsecret.zip/download");
            Assert.False(traversalRes.IsSuccessStatusCode);

            // Maintenance integration: skips when AutoEnabled == false, runs when AutoEnabled == true
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                for (int i = 0; i < 5; i++)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserName = "admin",
                        MachineName = "PC-MAINT-TEST",
                        Timestamp = now.AddDays(-850 - i),
                        EntityName = "Partner",
                        EntityId = $"MNT-{tag}-{i}",
                        Action = "Update"
                    });
                }
                await db.SaveChangesAsync();

                IDatabaseMaintenanceService maint = scope.ServiceProvider.GetRequiredService<IDatabaseMaintenanceService>();
                DatabaseMaintenanceResult skipped = await maint.RunMaintenanceAsync();
                Assert.Equal(0, skipped.ArchivedAuditLogs);
                Assert.Equal(5, await db.AuditLogs.CountAsync(x => x.EntityId.StartsWith($"MNT-{tag}-")));
            }

            await client.PutAsJsonAsync(
                "/api/audit-logs/archive/settings",
                new UpdateAuditArchiveSettingsRequest(true, 730, tempDir),
                WebJsonOptions);

            using (IServiceScope scope = factory.Services.CreateScope())
            {
                IDatabaseMaintenanceService maint = scope.ServiceProvider.GetRequiredService<IDatabaseMaintenanceService>();
                DatabaseMaintenanceResult ran = await maint.RunMaintenanceAsync();
                Assert.True(ran.ArchivedAuditLogs >= 5);

                AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                Assert.Equal(0, await db.AuditLogs.CountAsync(x => x.EntityId.StartsWith($"MNT-{tag}-")));
            }
        }
        finally
        {
            await client.PutAsJsonAsync(
                "/api/audit-logs/archive/settings",
                new UpdateAuditArchiveSettingsRequest(
                    initialStatus.Settings.AutoEnabled,
                    initialStatus.Settings.RetentionDays,
                    initialStatus.Settings.ArchiveDir),
                WebJsonOptions);

            using (IServiceScope scope = factory.Services.CreateScope())
            {
                AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                await db.AuditLogs
                    .Where(x => x.EntityId.Contains(tag) || x.EntityName == "AuditLogArchive")
                    .ExecuteDeleteAsync();
            }

            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), WebJsonOptions);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AuthResponse>(WebJsonOptions))!;
    }
}
