using Accounting.Domain.Entities.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Accounting.Infrastructure.Persistence.Configurations;

public sealed class PurchaseInvoiceConfiguration : IEntityTypeConfiguration<PurchaseInvoice>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoice> builder)
    {
        builder.ToTable("PurchaseInvoices");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.Property(x => x.CancelledBy).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);

        builder.Property(x => x.SubTotal).HasPrecision(18, 2);
        builder.Property(x => x.Discount).HasPrecision(18, 2);
        builder.Property(x => x.ExtraCost).HasPrecision(18, 2);
        builder.Property(x => x.TotalAmount).HasPrecision(18, 2);
        builder.Property(x => x.PaidAmount).HasPrecision(18, 2);

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Supplier)
            .WithMany()
            .HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => new { x.SupplierId, x.InvoiceDate });
        builder.HasIndex(x => x.InvoiceDate);
        builder.HasIndex(x => new { x.SupplierId, x.InvoiceDate, x.CreatedAt }, "IX_PurchaseInvoices_OpenDebt_Supplier_Date")
            .HasFilter("\"Status\" = 'Completed' AND \"TotalAmount\" > \"PaidAmount\"");
    }
}

public sealed class PurchaseInvoiceItemConfiguration : IEntityTypeConfiguration<PurchaseInvoiceItem>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoiceItem> builder)
    {
        builder.ToTable("PurchaseInvoiceItems");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Quantity).HasPrecision(18, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(18, 4);
        builder.Property(x => x.DiscountAmount).HasPrecision(18, 2);
        builder.Property(x => x.AllocatedCost).HasPrecision(18, 2);
        builder.Property(x => x.NetUnitCost).HasPrecision(18, 4);
        builder.Property(x => x.TotalLineAmount).HasPrecision(18, 2);
        builder.Property(x => x.Notes).HasMaxLength(500);

        builder.HasOne(x => x.PurchaseInvoice)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.PurchaseInvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalesInvoiceConfiguration : IEntityTypeConfiguration<SalesInvoice>
{
    public void Configure(EntityTypeBuilder<SalesInvoice> builder)
    {
        builder.ToTable("SalesInvoices");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).HasMaxLength(32).IsRequired();
        builder.Property(x => x.RecipientName).HasMaxLength(200);
        builder.Property(x => x.DeliveryPhone).HasMaxLength(32);
        builder.Property(x => x.DeliveryAddress).HasMaxLength(500);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.Property(x => x.CancelledBy).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);

        builder.Property(x => x.SubTotal).HasPrecision(18, 2);
        builder.Property(x => x.Discount).HasPrecision(18, 2);
        builder.Property(x => x.TotalAmount).HasPrecision(18, 2);
        builder.Property(x => x.PaidAmount).HasPrecision(18, 2);

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Customer)
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => new { x.CustomerId, x.InvoiceDate });
        builder.HasIndex(x => x.InvoiceDate);
        builder.HasIndex(x => new { x.Status, x.InvoiceDate });
        builder.HasIndex(x => new { x.CustomerId, x.InvoiceDate, x.CreatedAt }, "IX_SalesInvoices_OpenDebt_Customer_Date")
            .HasFilter("\"Status\" = 'Completed' AND \"TotalAmount\" > \"PaidAmount\"");
    }
}

public sealed class SalesInvoiceItemConfiguration : IEntityTypeConfiguration<SalesInvoiceItem>
{
    public void Configure(EntityTypeBuilder<SalesInvoiceItem> builder)
    {
        builder.ToTable("SalesInvoiceItems");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Quantity).HasPrecision(18, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(18, 4);
        builder.Property(x => x.DiscountAmount).HasPrecision(18, 2);
        builder.Property(x => x.UnitCostSnapshot).HasPrecision(18, 4);
        builder.Property(x => x.TotalLineAmount).HasPrecision(18, 2);
        builder.Property(x => x.Notes).HasMaxLength(500);

        builder.HasOne(x => x.SalesInvoice)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.SalesInvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.SalesInvoiceId)
            .IncludeProperties(x => new { x.ProductId, x.Quantity, x.UnitCostSnapshot, x.TotalLineAmount });
    }
}

public sealed class CashVoucherConfiguration : IEntityTypeConfiguration<CashVoucher>
{
    public void Configure(EntityTypeBuilder<CashVoucher> builder)
    {
        builder.ToTable("CashVouchers");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).HasMaxLength(32).IsRequired();
        builder.Property(x => x.VoucherType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Category).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.ReferenceInvoiceCode).HasMaxLength(32);
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.Property(x => x.CancelledBy).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Partner)
            .WithMany()
            .HasForeignKey(x => x.PartnerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => new { x.VoucherDate, x.VoucherType });
        builder.HasIndex(x => new { x.Status, x.Category, x.VoucherDate });
        builder.HasIndex(x => x.PartnerId);
        builder.HasIndex(x => x.ReferenceInvoiceId, "IX_CashVouchers_ReferenceInvoiceId")
            .HasFilter("\"ReferenceInvoiceId\" IS NOT NULL");
        builder.HasIndex(x => new { x.VoucherType, x.VoucherDate }, "IX_CashVouchers_Completed_Type_Date")
            .IncludeProperties(x => new { x.Amount, x.PaymentMethod })
            .HasFilter("\"Status\" = 'Completed'");
    }
}

public sealed class CashVoucherAllocationConfiguration : IEntityTypeConfiguration<CashVoucherAllocation>
{
    public void Configure(EntityTypeBuilder<CashVoucherAllocation> builder)
    {
        builder.ToTable("CashVoucherAllocations");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.InvoiceCode).HasMaxLength(32).IsRequired();
        builder.Property(x => x.InvoiceType).HasMaxLength(32).IsRequired();
        builder.Property(x => x.AllocatedAmount).HasPrecision(18, 2);

        builder.HasOne(x => x.CashVoucher)
            .WithMany(v => v.Allocations)
            .HasForeignKey(x => x.CashVoucherId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.CashVoucherId);
        builder.HasIndex(x => new { x.InvoiceId, x.InvoiceType });
    }
}

public sealed class PurchaseReturnConfiguration : IEntityTypeConfiguration<PurchaseReturn>
{
    public void Configure(EntityTypeBuilder<PurchaseReturn> builder)
    {
        builder.ToTable("PurchaseReturns");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.Property(x => x.CancelledBy).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);

        builder.Property(x => x.TotalAmount).HasPrecision(18, 2);
        builder.Property(x => x.RefundedAmount).HasPrecision(18, 2);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Supplier)
            .WithMany()
            .HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.PurchaseInvoice)
            .WithMany()
            .HasForeignKey(x => x.PurchaseInvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => new { x.SupplierId, x.ReturnDate });
        builder.HasIndex(x => x.PurchaseInvoiceId);
    }
}

public sealed class PurchaseReturnItemConfiguration : IEntityTypeConfiguration<PurchaseReturnItem>
{
    public void Configure(EntityTypeBuilder<PurchaseReturnItem> builder)
    {
        builder.ToTable("PurchaseReturnItems");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Quantity).HasPrecision(18, 4);
        builder.Property(x => x.ReturnUnitCost).HasPrecision(18, 4);
        builder.Property(x => x.TotalLineAmount).HasPrecision(18, 2);
        builder.Property(x => x.Notes).HasMaxLength(500);

        builder.HasOne(x => x.PurchaseReturn)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.PurchaseReturnId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalesReturnConfiguration : IEntityTypeConfiguration<SalesReturn>
{
    public void Configure(EntityTypeBuilder<SalesReturn> builder)
    {
        builder.ToTable("SalesReturns");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.Property(x => x.CancelledBy).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);

        builder.Property(x => x.TotalAmount).HasPrecision(18, 2);
        builder.Property(x => x.RefundedAmount).HasPrecision(18, 2);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Customer)
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.SalesInvoice)
            .WithMany()
            .HasForeignKey(x => x.SalesInvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => new { x.CustomerId, x.ReturnDate });
        builder.HasIndex(x => x.SalesInvoiceId);
        builder.HasIndex(x => new { x.Status, x.ReturnDate });
    }
}

public sealed class SalesReturnItemConfiguration : IEntityTypeConfiguration<SalesReturnItem>
{
    public void Configure(EntityTypeBuilder<SalesReturnItem> builder)
    {
        builder.ToTable("SalesReturnItems");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Quantity).HasPrecision(18, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(18, 4);
        builder.Property(x => x.UnitCostSnapshot).HasPrecision(18, 4);
        builder.Property(x => x.TotalLineAmount).HasPrecision(18, 2);
        builder.Property(x => x.Notes).HasMaxLength(500);

        builder.HasOne(x => x.SalesReturn)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.SalesReturnId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.SalesReturnId)
            .IncludeProperties(x => new { x.ProductId, x.Quantity, x.UnitCostSnapshot, x.TotalLineAmount });
    }
}

public sealed class StocktakeVoucherConfiguration : IEntityTypeConfiguration<StocktakeVoucher>
{
    public void Configure(EntityTypeBuilder<StocktakeVoucher> builder)
    {
        builder.ToTable("StocktakeVouchers");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.Property(x => x.CancelledBy).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => new { x.Status, x.StocktakeDate });
        builder.HasIndex(x => x.StocktakeDate);
    }
}

public sealed class StocktakeVoucherItemConfiguration : IEntityTypeConfiguration<StocktakeVoucherItem>
{
    public void Configure(EntityTypeBuilder<StocktakeVoucherItem> builder)
    {
        builder.ToTable("StocktakeVoucherItems");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.SystemQty).HasPrecision(18, 4);
        builder.Property(x => x.ActualQty).HasPrecision(18, 4);
        builder.Property(x => x.VarianceQty).HasPrecision(18, 4);
        builder.Property(x => x.UnitCost).HasPrecision(18, 4);
        builder.Property(x => x.VarianceValue).HasPrecision(18, 2);
        builder.Property(x => x.Notes).HasMaxLength(500);

        builder.HasOne(x => x.StocktakeVoucher)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.StocktakeVoucherId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.StocktakeVoucherId, x.ProductId }).IsUnique();
    }
}
