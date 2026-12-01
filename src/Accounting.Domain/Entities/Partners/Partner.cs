using Accounting.Domain.Common;
using Accounting.Domain.Enums;

namespace Accounting.Domain.Entities.Partners;

public sealed class Partner : AuditableEntity, IConcurrencyToken
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public PartnerType PartnerType { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? TaxCode { get; set; }
    public string? Email { get; set; }
    public string? Notes { get; set; }

    public decimal CurrentReceivable { get; set; }
    public decimal CurrentPayable { get; set; }

    public bool IsActive { get; set; } = true;
    public uint RowVersion { get; set; }
}
