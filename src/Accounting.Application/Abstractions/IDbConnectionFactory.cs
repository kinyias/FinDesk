using System.Data.Common;

namespace Accounting.Application.Abstractions;

public interface IDbConnectionFactory
{
    ValueTask<DbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default);
}
