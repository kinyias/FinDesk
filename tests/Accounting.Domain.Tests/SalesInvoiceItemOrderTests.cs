using System.Globalization;
using Accounting.Domain.Entities.Documents;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class SalesInvoiceItemOrderTests
{
    [Fact]
    public void CreateVersion7WithIncrementingMilliseconds_PreservesInsertionOrderById()
    {
        DateTimeOffset baseTime = DateTimeOffset.UtcNow;
        List<SalesInvoiceItem> items = [];

        for (int i = 0; i < 50; i++)
        {
            items.Add(new SalesInvoiceItem(Guid.CreateVersion7(baseTime.AddMilliseconds(i)))
            {
                Notes = i.ToString(CultureInfo.InvariantCulture)
            });
        }

        List<string?> expectedOrder = Enumerable.Range(0, 50)
            .Select(i => (string?)i.ToString(CultureInfo.InvariantCulture))
            .ToList();

        List<string?> orderByGuid = items
            .OrderBy(x => x.Id)
            .Select(x => x.Notes)
            .ToList();

        List<string?> orderByString = items
            .OrderBy(x => x.Id.ToString("D"), StringComparer.Ordinal)
            .Select(x => x.Notes)
            .ToList();

        Assert.Equal(expectedOrder, orderByGuid);
        Assert.Equal(expectedOrder, orderByString);
    }
}
