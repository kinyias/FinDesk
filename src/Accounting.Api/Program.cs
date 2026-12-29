using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Accounting.Api.Hubs;
using Accounting.Api.Middleware;
using Accounting.Api.Serialization;
using Accounting.Api.Services;
using Accounting.Application;
using Accounting.Application.Abstractions;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Accounting.Infrastructure;
using Accounting.Infrastructure.Persistence;
using Accounting.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
    .CreateBootstrapLogger();

try
{
    bool isWindowsService = WindowsServiceHelpers.IsWindowsService();
    bool useBaseDirectory = isWindowsService ||
        (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json")) &&
         File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));

    if (useBaseDirectory)
    {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    }

    WebApplicationBuilder builder = useBaseDirectory
        ? WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        })
        : WebApplication.CreateBuilder(args);

    builder.Configuration.AddJsonFile(
        Path.Combine(builder.Environment.ContentRootPath, "appsettings.Local.json"),
        optional: true,
        reloadOnChange: false);

    builder.Host.UseWindowsService(options =>
    {
        options.ServiceName = "LanAccountingServer";
    });

    bool migrateOnly = args.Any(a => string.Equals(a, "--migrate-only", StringComparison.OrdinalIgnoreCase));
    bool seedPaintDemo = args.Any(a => string.Equals(a, "--seed-paint-demo", StringComparison.OrdinalIgnoreCase));
    bool resetPaintDemo = args.Any(a => string.Equals(a, "--reset-paint-demo", StringComparison.OrdinalIgnoreCase));
    bool cliCommandOnly = migrateOnly || seedPaintDemo || resetPaintDemo;

    builder.Host.UseSerilog((context, services, configuration) => configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
        .WriteTo.File(
            path: Path.Combine(AppContext.BaseDirectory, "logs", "findesk-.log"),
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 30));

    builder.Services.AddHttpContextAccessor();
    if (seedPaintDemo || resetPaintDemo)
    {
        builder.Services.AddSingleton<SeedCurrentUserContext>();
        builder.Services.AddScoped<ICurrentUserService>(sp => sp.GetRequiredService<SeedCurrentUserContext>());
    }
    else
    {
        builder.Services.AddScoped<SeedCurrentUserContext>();
        builder.Services.AddScoped<ICurrentUserService, HttpCurrentUserService>();
    }

    builder.Services.AddApplication();
    builder.Services.AddInfrastructure();

    builder.Services.AddControllers();
    builder.Services.AddSignalR();
    builder.Services.AddSingleton<ILanConnectionTracker, InMemoryLanConnectionTracker>();
    builder.Services.AddSingleton<IMaintenanceModeCoordinator, MaintenanceModeCoordinator>();
    builder.Services.Configure<UpdateOptions>(builder.Configuration.GetSection(UpdateOptions.SectionName));
    builder.Services.AddHttpClient("AppUpdates", client =>
    {
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FinDesk-Updater/1.0");
    });
    builder.Services.AddHttpClient("AppUpdatesDownload", client =>
    {
        client.Timeout = TimeSpan.FromMinutes(30);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FinDesk-Updater/1.0");
    });
    builder.Services.AddScoped<IAppUpdateService, AppUpdateService>();
    if (!cliCommandOnly)
    {
        builder.Services.AddHostedService<PgBackupBackgroundService>();
        builder.Services.AddHostedService<DatabaseMaintenanceBackgroundService>();
    }
    builder.Services.AddSingleton<IConfigureOptions<JsonOptions>, CostSensitiveJsonOptionsSetup>();

    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
    builder.Services.AddProblemDetails();

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer();

    builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
        .Configure<IOptions<JwtOptions>>((options, jwtOptionsAccessor) =>
        {
            JwtOptions jwtOptions = jwtOptionsAccessor.Value;
            if (string.IsNullOrWhiteSpace(jwtOptions.SecretKey) || jwtOptions.SecretKey.Length < 32)
            {
                throw new InvalidOperationException("Cấu hình Jwt:SecretKey không hợp lệ (tối thiểu 32 ký tự).");
            }

            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwtOptions.Issuer,
                ValidateAudience = true,
                ValidAudience = jwtOptions.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SecretKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };

            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    string? accessToken = context.Request.Query["access_token"];
                    PathString path = context.HttpContext.Request.Path;
                    if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                    {
                        context.Token = accessToken;
                    }

                    return Task.CompletedTask;
                }
            };
        });

    builder.Services.AddAuthorizationBuilder()
        .AddPolicy(PolicyNames.RequireAuthenticated, policy => policy.RequireAuthenticatedUser())
        .AddPolicy(PolicyNames.RequireAdmin, policy => policy.RequireRole(RoleNames.Admin))
        .AddPolicy(PolicyNames.RequireAdminOrAccountant, policy => policy.RequireRole(RoleNames.Admin, RoleNames.Accountant));

    bool allowAnyLanOrigin = builder.Configuration.GetValue("Cors:AllowAnyLanOrigin", true);
    HashSet<string> allowedOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    builder.Services.AddCors(options =>
    {
        options.AddPolicy("LanCors", policy =>
        {
            policy.SetIsOriginAllowed(origin => IsAllowedLanOrigin(origin, allowAnyLanOrigin, allowedOrigins))
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        });
    });

    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "FinDesk Accounting LAN API",
            Version = "v1",
            Description = "ASP.NET Core .NET 10 Web API cho phần mềm kế toán & bán hàng nội địa FinDesk"
        });

        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Nhập JWT Access Token: Bearer {token}"
        });

        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = []
        });
    });

    WebApplication app = builder.Build();

    app.UseSerilogRequestLogging();
    app.UseExceptionHandler();

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "FinDesk API v1");
        });
    }

    app.UseCors("LanCors");
    app.UseMiddleware<MaintenanceModeMiddleware>();
    app.UseAuthentication();
    app.UseAuthorization();

    string wwwrootPath = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
    if (Directory.Exists(wwwrootPath))
    {
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                if (string.Equals(ctx.File.Name, "index.html", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                    ctx.Context.Response.Headers.Pragma = "no-cache";
                    ctx.Context.Response.Headers.Expires = "0";
                }
            }
        });
    }

    app.MapControllers();
    app.MapHub<LanSyncHub>("/hubs/lan-sync");

    string spaIndexPath = Path.Combine(wwwrootPath, "index.html");
    if (File.Exists(spaIndexPath))
    {
        app.MapFallback(async context =>
        {
            if (context.Request.Path.StartsWithSegments("/api") ||
                context.Request.Path.StartsWithSegments("/hubs") ||
                context.Request.Path.StartsWithSegments("/swagger"))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers.Expires = "0";
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(spaIndexPath);
        });
    }

    if (cliCommandOnly || app.Configuration.GetValue("Database:AutoMigrateAndSeed", false))
    {
        using IServiceScope scope = app.Services.CreateScope();
        AccountingDbContext dbContext = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        await dbContext.Database.MigrateAsync();

        DbSeeder seeder = scope.ServiceProvider.GetRequiredService<DbSeeder>();
        await seeder.SeedAsync();

        if (seedPaintDemo || resetPaintDemo)
        {
            PaintDemoSeeder paintSeeder = scope.ServiceProvider.GetRequiredService<PaintDemoSeeder>();
            PaintDemoSeedSummary summary = await paintSeeder.SeedAsync(forceReset: resetPaintDemo);
            Log.Information(
                "{Message} Users={Users}, Units={Units}, Categories={Categories}, Products={Products}, Partners={Partners}, Purchases={Purchases}, Sales={Sales}, PurchaseReturns={PurchaseReturns}, SalesReturns={SalesReturns}, CashVouchers={CashVouchers}",
                summary.Message,
                summary.UsersCount,
                summary.UnitsCount,
                summary.CategoriesCount,
                summary.ProductsCount,
                summary.PartnersCount,
                summary.PurchaseInvoicesCount,
                summary.SalesInvoicesCount,
                summary.PurchaseReturnsCount,
                summary.SalesReturnsCount,
                summary.CashVouchersCount);
            return;
        }

        if (migrateOnly)
        {
            Log.Information("FinDesk database migration and initial seed completed (--migrate-only).");
            return;
        }
    }

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "FinDesk API dừng đột ngột khi khởi động.");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

static bool IsAllowedLanOrigin(string origin, bool allowAnyLanOrigin, IReadOnlySet<string> configuredOrigins)
{
    if (string.IsNullOrWhiteSpace(origin))
    {
        return false;
    }

    if (configuredOrigins.Contains(origin))
    {
        return true;
    }

    if (!allowAnyLanOrigin || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri))
    {
        return false;
    }

    if (uri.Scheme is not ("http" or "https"))
    {
        return false;
    }

    string host = uri.Host;
    if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
    {
        return true;
    }

    if (IPAddress.TryParse(host, out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetwork)
    {
        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        byte[] bytes = ip.GetAddressBytes();
        return bytes[0] switch
        {
            10 => true,
            172 => bytes[1] >= 16 && bytes[1] <= 31,
            192 => bytes[1] == 168,
            _ => false
        };
    }

    return false;
}

public partial class Program;
