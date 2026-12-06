using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Documents;
using Accounting.Application.Features.Inventory;
using Accounting.Application.Security;
using Accounting.Domain.Enums;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class CostSensitiveSerializationTests
{
    [Fact]
    public void CostSensitiveJsonTypeModifier_OmitsSensitiveFieldsCompletely_WhenUnauthorized()
    {
        ProductSummaryDto product = new(
            Guid.NewGuid(),
            "SP-001",
            "8930001",
            "Thép hộp Hòa Phát",
            null,
            null,
            Guid.NewGuid(),
            "Cây",
            210_000m,
            175_500.25m,
            50m,
            10m,
            "40x40x1.4",
            true);

        SalesInvoiceReadDto invoice = new(
            Guid.NewGuid(),
            "HD-202612-0001",
            Guid.NewGuid(),
            "Khách lẻ",
            DateTimeOffset.UtcNow,
            420_000m,
            0m,
            420_000m,
            420_000m,
            "Completed",
            68_999.50m,
            [
                new SalesInvoiceItemReadDto(
                    Guid.NewGuid(),
                    product.Id,
                    product.Sku,
                    product.Name,
                    2m,
                    210_000m,
                    0m,
                    420_000m,
                    175_500.25m,
                    68_999.50m,
                    null)
            ]);

        PurchaseInvoiceItemReadDto purchaseItem = new(
            Guid.NewGuid(),
            product.Id,
            product.Sku,
            product.Name,
            10m,
            170_000m,
            0m,
            55_002.50m,
            175_500.25m,
            1_700_000m,
            null);

        JsonSerializerOptions restrictedOptions = CreateOptions(canViewCost: false);
        string productJson = JsonSerializer.Serialize(product, restrictedOptions);
        string invoiceJson = JsonSerializer.Serialize(invoice, restrictedOptions);
        string purchaseJson = JsonSerializer.Serialize(purchaseItem, restrictedOptions);

        Assert.DoesNotContain("CurrentAvgCost", productJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UnitCostSnapshot", invoiceJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Profit", invoiceJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NetUnitCost", purchaseJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AllocatedCost", purchaseJson, StringComparison.OrdinalIgnoreCase);

        JsonSerializerOptions privilegedOptions = CreateOptions(canViewCost: true);
        string privilegedProductJson = JsonSerializer.Serialize(product, privilegedOptions);
        string privilegedInvoiceJson = JsonSerializer.Serialize(invoice, privilegedOptions);
        string privilegedPurchaseJson = JsonSerializer.Serialize(purchaseItem, privilegedOptions);

        Assert.Contains("\"currentAvgCost\":175500.25", privilegedProductJson, StringComparison.Ordinal);
        Assert.Contains("\"unitCostSnapshot\":175500.25", privilegedInvoiceJson, StringComparison.Ordinal);
        Assert.Contains("\"profit\":68999.5", privilegedInvoiceJson, StringComparison.Ordinal);
        Assert.Contains("\"netUnitCost\":175500.25", privilegedPurchaseJson, StringComparison.Ordinal);

        StocktakeDetailDto stocktake = new(
            Guid.NewGuid(),
            "KK-202612-0001",
            DateTimeOffset.UtcNow,
            InvoiceStatus.Completed,
            2m,
            1m,
            200_000m,
            100_000m,
            100_000m,
            null,
            null,
            null,
            null,
            DateTimeOffset.UtcNow,
            "admin",
            [
                new StocktakeItemDto(
                    Guid.NewGuid(),
                    product.Id,
                    product.Sku,
                    product.Name,
                    "Cây",
                    10m,
                    12m,
                    2m,
                    100_000m,
                    200_000m,
                    null)
            ]);

        string restrictedStocktakeJson = JsonSerializer.Serialize(stocktake, restrictedOptions);
        Assert.DoesNotContain("unitCost", restrictedStocktakeJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("varianceValue", restrictedStocktakeJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("totalIncreaseValue", restrictedStocktakeJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("totalDecreaseValue", restrictedStocktakeJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("netVarianceValue", restrictedStocktakeJson, StringComparison.OrdinalIgnoreCase);

        string privilegedStocktakeJson = JsonSerializer.Serialize(stocktake, privilegedOptions);
        Assert.Contains("\"netVarianceValue\":100000", privilegedStocktakeJson, StringComparison.Ordinal);
        Assert.Contains("\"unitCost\":100000", privilegedStocktakeJson, StringComparison.Ordinal);
    }

    private static JsonSerializerOptions CreateOptions(bool canViewCost)
    {
        DefaultJsonTypeInfoResolver resolver = new();
        resolver.Modifiers.Add(CostSensitiveJsonTypeModifier.CreateModifier(() => canViewCost));
        return new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = resolver
        };
    }
}
