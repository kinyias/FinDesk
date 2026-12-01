namespace Accounting.Domain.Common;

public abstract class BaseEntity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();

    protected BaseEntity()
    {
    }

    protected BaseEntity(Guid id)
    {
        Id = id == Guid.Empty ? Guid.CreateVersion7() : id;
    }
}

public abstract class AuditableEntity : BaseEntity
{
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedBy { get; set; } = "system";
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public interface IConcurrencyToken
{
    uint RowVersion { get; set; }
}
