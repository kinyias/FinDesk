using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Accounting.Infrastructure.Persistence.Configurations;

public sealed class InventoryTransactionConfiguration : IEntityTypeConfiguration<InventoryTransaction>
{
    public void Configure(EntityTypeBuilder<InventoryTransaction> builder)
    {
        builder.ToTable("InventoryTransactions");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.RefType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.RefCode).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();

        builder.Property(x => x.QtyChange).HasPrecision(18, 4);
        builder.Property(x => x.UnitCost).HasPrecision(18, 4);
        builder.Property(x => x.TotalCostChange).HasPrecision(18, 2);
        builder.Property(x => x.BalanceQtyAfter).HasPrecision(18, 4);
        builder.Property(x => x.AvgCostAfter).HasPrecision(18, 4);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.ProductId, x.TransactionDate, x.Id });
        builder.HasIndex(x => new { x.IsVoided, x.TransactionDate, x.ProductId });
        builder.HasIndex(x => new { x.RefType, x.RefId });
        builder.HasIndex(x => new { x.ProductId, x.TransactionDate, x.CreatedAt, x.Id }, "IX_InventoryTransactions_Active_Product_Date_Desc")
            .IsDescending(false, true, true, true)
            .IncludeProperties(x => new { x.QtyChange, x.TotalCostChange, x.BalanceQtyAfter, x.AvgCostAfter })
            .HasFilter("\"IsVoided\" = false");
    }
}

public sealed class DebtTransactionConfiguration : IEntityTypeConfiguration<DebtTransaction>
{
    public void Configure(EntityTypeBuilder<DebtTransaction> builder)
    {
        builder.ToTable("DebtTransactions");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.DebtType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.RefType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.RefCode).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();

        builder.Property(x => x.AmountChange).HasPrecision(18, 2);
        builder.Property(x => x.BalanceAfter).HasPrecision(18, 2);

        builder.HasOne(x => x.Partner)
            .WithMany()
            .HasForeignKey(x => x.PartnerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.PartnerId, x.TransactionDate, x.Id });
        builder.HasIndex(x => new { x.DebtType, x.PartnerId, x.TransactionDate, x.Id });
        builder.HasIndex(x => new { x.RefType, x.RefId });
    }
}

public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Roles");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name).HasMaxLength(50).IsRequired();
        builder.Property(x => x.RoleCode).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(250);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(x => x.Name).IsUnique();
        builder.HasIndex(x => x.RoleCode).IsUnique();
    }
}

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Username).HasMaxLength(64).IsRequired();
        builder.Property(x => x.NormalizedUsername).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
        builder.Property(x => x.FullName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Email).HasMaxLength(150);
        builder.Property(x => x.Phone).HasMaxLength(32);
        builder.Property(x => x.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(100);

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Role)
            .WithMany(x => x.Users)
            .HasForeignKey(x => x.RoleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Username).IsUnique();
        builder.HasIndex(x => x.NormalizedUsername).IsUnique();
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
        builder.Property(x => x.CreatedByIp).HasMaxLength(64);
        builder.Property(x => x.ReplacedByTokenHash).HasMaxLength(128);

        builder.HasOne(x => x.User)
            .WithMany(x => x.RefreshTokens)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.TokenHash).IsUnique();
        builder.HasIndex(x => new { x.UserId, x.ExpiresAt });
        builder.HasIndex(x => x.ExpiresAt);
    }
}

public sealed class PasswordResetRequestConfiguration : IEntityTypeConfiguration<PasswordResetRequest>
{
    public void Configure(EntityTypeBuilder<PasswordResetRequest> builder)
    {
        builder.ToTable("PasswordResetRequests");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.RequestNote).HasMaxLength(300);
        builder.Property(x => x.RequestedByIp).HasMaxLength(64);
        builder.Property(x => x.RequestedByMachine).HasMaxLength(128);
        builder.Property(x => x.TokenHash).HasMaxLength(128);
        builder.Property(x => x.IssuedByUserName).HasMaxLength(100);
        builder.Property(x => x.CompletedByIp).HasMaxLength(64);
        builder.Property(x => x.RejectionReason).HasMaxLength(300);

        builder.HasOne(x => x.User)
            .WithMany(x => x.PasswordResetRequests)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.UserId, x.Status });
        builder.HasIndex(x => new { x.Status, x.RequestedAt });
        builder.HasIndex(x => x.ExpiresAt);
    }
}

public sealed class SystemSettingConfiguration : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> builder)
    {
        builder.ToTable("SystemSettings");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Key).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Value).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.DataType).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.UpdatedBy).HasMaxLength(100).IsRequired();

        builder.HasIndex(x => x.Key).IsUnique();
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.UserName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.MachineName).HasMaxLength(128).IsRequired();
        builder.Property(x => x.EntityName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(50).IsRequired();
        builder.Property(x => x.BeforeJson).HasColumnType("jsonb");
        builder.Property(x => x.AfterJson).HasColumnType("jsonb");

        builder.HasIndex(x => x.Timestamp);
        builder.HasIndex(x => new { x.EntityName, x.EntityId });
        builder.HasIndex(x => new { x.EntityName, x.Timestamp }, "IX_AuditLogs_EntityName_Timestamp");
        builder.HasIndex(x => new { x.Timestamp, x.MachineName }, "IX_AuditLogs_Timestamp_MachineName");
    }
}

public sealed class PeriodLockConfiguration : IEntityTypeConfiguration<PeriodLock>
{
    public void Configure(EntityTypeBuilder<PeriodLock> builder)
    {
        builder.ToTable("PeriodLocks");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Property(x => x.LockedByUserName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UnlockReason).HasMaxLength(500);

        builder.HasIndex(x => new { x.IsActive, x.LockDate });
    }
}

public sealed class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
{
    public void Configure(EntityTypeBuilder<DocumentSequence> builder)
    {
        builder.ToTable("DocumentSequences");
        builder.HasKey(x => x.PrefixKey);

        builder.Property(x => x.PrefixKey).HasMaxLength(64).IsRequired();
        builder.Property(x => x.LastNumber).IsRequired();
        builder.Property(x => x.UpdatedAt).IsRequired();
    }
}

public sealed class PeriodSnapshotConfiguration : IEntityTypeConfiguration<PeriodSnapshot>
{
    public void Configure(EntityTypeBuilder<PeriodSnapshot> builder)
    {
        builder.ToTable("PeriodSnapshots");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.GeneratedBy).HasMaxLength(100).IsRequired();

        builder.HasOne(x => x.PeriodLock)
            .WithMany()
            .HasForeignKey(x => x.PeriodLockId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => x.LockDate).IsUnique();
        builder.HasIndex(x => x.CutoffUtc);
    }
}

public sealed class PeriodInventorySnapshotConfiguration : IEntityTypeConfiguration<PeriodInventorySnapshot>
{
    public void Configure(EntityTypeBuilder<PeriodInventorySnapshot> builder)
    {
        builder.ToTable("PeriodInventorySnapshots");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ClosingQty).HasPrecision(18, 4);
        builder.Property(x => x.ClosingValue).HasPrecision(18, 2);
        builder.Property(x => x.ClosingAvgCost).HasPrecision(18, 2);

        builder.HasOne(x => x.PeriodSnapshot)
            .WithMany(x => x.InventoryItems)
            .HasForeignKey(x => x.PeriodSnapshotId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.PeriodSnapshotId, x.ProductId }).IsUnique();
    }
}

public sealed class PeriodDebtSnapshotConfiguration : IEntityTypeConfiguration<PeriodDebtSnapshot>
{
    public void Configure(EntityTypeBuilder<PeriodDebtSnapshot> builder)
    {
        builder.ToTable("PeriodDebtSnapshots");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.DebtType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ClosingDebt).HasPrecision(18, 2);

        builder.HasOne(x => x.PeriodSnapshot)
            .WithMany(x => x.DebtItems)
            .HasForeignKey(x => x.PeriodSnapshotId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Partner)
            .WithMany()
            .HasForeignKey(x => x.PartnerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.PeriodSnapshotId, x.DebtType, x.PartnerId }).IsUnique();
    }
}

public sealed class PeriodCashSnapshotConfiguration : IEntityTypeConfiguration<PeriodCashSnapshot>
{
    public void Configure(EntityTypeBuilder<PeriodCashSnapshot> builder)
    {
        builder.ToTable("PeriodCashSnapshots");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ClosingBalance).HasPrecision(18, 2);

        builder.HasOne(x => x.PeriodSnapshot)
            .WithMany(x => x.CashItems)
            .HasForeignKey(x => x.PeriodSnapshotId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.PeriodSnapshotId, x.PaymentMethod }).IsUnique();
    }
}
