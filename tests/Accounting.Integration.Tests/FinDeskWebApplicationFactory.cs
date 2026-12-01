using Accounting.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Accounting.Integration.Tests;

public sealed class FinDeskWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestConnectionString =
        "Host=localhost;Port=5432;Database=findesk_test;Username=findesk;Password=findesk_dev_password";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", TestConnectionString);
        builder.UseSetting("Database:AutoMigrateAndSeed", "false");
        builder.UseSetting("Jwt:Issuer", "FinDesk.TestServer");
        builder.UseSetting("Jwt:Audience", "FinDesk.TestClients");
        builder.UseSetting("Jwt:SecretKey", "FinDesk_Test_SuperSecret_JwtKey_Minimum_32_Bytes_2026!");
        builder.UseSetting("Jwt:AccessTokenMinutes", "60");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = TestConnectionString,
                ["Database:AutoMigrateAndSeed"] = "false",
                ["Jwt:Issuer"] = "FinDesk.TestServer",
                ["Jwt:Audience"] = "FinDesk.TestClients",
                ["Jwt:SecretKey"] = "FinDesk_Test_SuperSecret_JwtKey_Minimum_32_Bytes_2026!",
                ["Jwt:AccessTokenMinutes"] = "60"
            });
        });
    }

    public async Task InitializeAsync()
    {
        using IServiceScope scope = Services.CreateScope();
        AccountingDbContext dbContext = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        string? databaseName = dbContext.Database.GetDbConnection().Database;
        if (!string.Equals(databaseName, "findesk_test", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to reset non-test database '{databaseName}'.");
        }

        await dbContext.Database.EnsureDeletedAsync();
        await dbContext.Database.MigrateAsync();

        DbSeeder seeder = scope.ServiceProvider.GetRequiredService<DbSeeder>();
        await seeder.SeedAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresIntegrationCollection : ICollectionFixture<FinDeskWebApplicationFactory>
{
    public const string Name = "PostgresIntegration";
}
