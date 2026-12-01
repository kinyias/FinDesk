using System.Data.Common;
using Accounting.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Accounting.Infrastructure.Persistence;

public sealed class NpgsqlConnectionFactory(IConfiguration configuration) : IDbConnectionFactory
{
    private readonly string _connectionString = configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Thiếu ConnectionStrings:DefaultConnection trong cấu hình.");

    public async ValueTask<DbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        NpgsqlConnection conn = new(_connectionString);
        await conn.OpenAsync(cancellationToken);
        return conn;
    }
}
