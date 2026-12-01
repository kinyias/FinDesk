using Accounting.Domain.Common;

namespace Accounting.Domain.Entities.Catalog;

public sealed class Category : AuditableEntity
{
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    public Category? Parent { get; set; }
    public string? Description { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Category> Children { get; set; } = [];
    public ICollection<Product> Products { get; set; } = [];
}

public sealed class Unit : AuditableEntity
{
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Product> Products { get; set; } = [];
}

public sealed class Product : AuditableEntity, IConcurrencyToken
{
    public string Sku { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public Guid UnitId { get; set; }
    public Unit? Unit { get; set; }

    public decimal DefaultSalePrice { get; set; }
    public decimal CurrentAvgCost { get; set; }
    public decimal CurrentStock { get; set; }
    public decimal MinStock { get; set; }

    public string? Specification { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public uint RowVersion { get; set; }
}
