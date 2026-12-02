using Accounting.Application.Abstractions;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Reports;
using Accounting.Application.Features.SystemSettings;
using Accounting.Infrastructure.Excel;
using Accounting.Infrastructure.Persistence;
using Accounting.Infrastructure.Persistence.Interceptors;
using Accounting.Infrastructure.Persistence.Queries;
using Accounting.Infrastructure.Security;
using Accounting.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Accounting.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddScoped<AuditSaveChangesInterceptor>();

        services.AddDbContext<AccountingDbContext>((sp, options) =>
        {
            IConfiguration config = sp.GetRequiredService<IConfiguration>();
            string connectionString = config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Thiếu ConnectionStrings:DefaultConnection trong cấu hình.");

            options.UseNpgsql(
                    connectionString,
                    npgsql => npgsql.MigrationsAssembly(typeof(AccountingDbContext).Assembly.FullName))
                .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>());
        });

        services.AddScoped<IAccountingDbContext>(sp => sp.GetRequiredService<AccountingDbContext>());
        services.AddSingleton<IDbConnectionFactory, NpgsqlConnectionFactory>();
        services.AddScoped<DbSeeder>();
        services.AddScoped<PaintDemoSeeder>();
        services.AddScoped<IProductQuickSearchQuery, ProductQuickSearchRepository>();
        services.AddScoped<IProductExcelService, ProductExcelService>();
        services.AddScoped<ICashbookExcelService, CashbookExcelService>();
        services.AddScoped<IDebtReportService, DebtReportRepository>();
        services.AddScoped<IDebtReportExcelExporter, DebtReportExcelExporter>();
        services.AddScoped<IInventoryReportService, InventoryReportRepository>();
        services.AddScoped<IInventoryReportExcelExporter, InventoryReportExcelExporter>();
        services.AddScoped<IProfitReportService, ProfitReportRepository>();
        services.AddScoped<IProfitReportExcelExporter, ProfitReportExcelExporter>();
        services.AddScoped<IDashboardOverviewService, DashboardOverviewRepository>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IAuditLogArchiveService, AuditLogArchiveService>();
        services.AddScoped<IPeriodSnapshotService, PeriodSnapshotService>();
        services.AddScoped<IDatabaseMaintenanceService, DatabaseMaintenanceService>();
        services.AddScoped<IPgBackupService, PgBackupService>();

        services.AddOptions<JwtOptions>()
            .Configure<IConfiguration>((opts, config) =>
            {
                IConfigurationSection section = config.GetSection(JwtOptions.SectionName);
                opts.Issuer = section[nameof(JwtOptions.Issuer)] ?? opts.Issuer;
                opts.Audience = section[nameof(JwtOptions.Audience)] ?? opts.Audience;
                opts.SecretKey = section[nameof(JwtOptions.SecretKey)] ?? opts.SecretKey;
                if (int.TryParse(section[nameof(JwtOptions.AccessTokenMinutes)], out int minutes))
                {
                    opts.AccessTokenMinutes = minutes;
                }
            });
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
        services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        return services;
    }
}
