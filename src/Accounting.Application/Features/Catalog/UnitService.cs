using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Catalog;

public sealed record UnitDto(
    Guid Id,
    string Name,
    string? Description,
    bool IsActive,
    int ProductCount);

public sealed record CreateUnitRequest(string Name, string? Description);

public sealed record UpdateUnitRequest(string Name, string? Description, bool IsActive);

public sealed class CreateUnitRequestValidator : AbstractValidator<CreateUnitRequest>
{
    public CreateUnitRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên đơn vị tính không được để trống.")
            .MaximumLength(50);
        RuleFor(x => x.Description).MaximumLength(250);
    }
}

public sealed class UpdateUnitRequestValidator : AbstractValidator<UpdateUnitRequest>
{
    public UpdateUnitRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên đơn vị tính không được để trống.")
            .MaximumLength(50);
        RuleFor(x => x.Description).MaximumLength(250);
    }
}

public interface IUnitService
{
    Task<IReadOnlyList<UnitDto>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<UnitDto> CreateAsync(CreateUnitRequest request, CancellationToken cancellationToken = default);
    Task<UnitDto> UpdateAsync(Guid id, UpdateUnitRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class UnitService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<CreateUnitRequest> createValidator,
    IValidator<UpdateUnitRequest> updateValidator) : IUnitService
{
    public async Task<IReadOnlyList<UnitDto>> GetAllAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        IQueryable<Unit> query = dbContext.Units.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(u => u.IsActive);
        }

        return await query
            .OrderBy(u => u.Name)
            .Select(u => new UnitDto(
                u.Id,
                u.Name,
                u.Description,
                u.IsActive,
                u.Products.Count(p => p.IsActive)))
            .ToListAsync(cancellationToken);
    }

    public async Task<UnitDto> CreateAsync(
        CreateUnitRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);

        string name = request.Name.Trim();
        string normalized = VietnameseTextNormalizer.Normalize(name);

        bool exists = await dbContext.Units.AnyAsync(u => u.NormalizedName == normalized, cancellationToken);
        if (exists)
        {
            throw new ConflictException($"Đơn vị tính '{name}' đã tồn tại.", "UNIT_DUPLICATE");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        Unit unit = new()
        {
            Name = name,
            NormalizedName = normalized,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsActive = true,
            CreatedAt = now,
            CreatedBy = currentUserService.Username
        };

        dbContext.Units.Add(unit);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new UnitDto(unit.Id, unit.Name, unit.Description, unit.IsActive, 0);
    }

    public async Task<UnitDto> UpdateAsync(
        Guid id,
        UpdateUnitRequest request,
        CancellationToken cancellationToken = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, cancellationToken);

        Unit unit = await dbContext.Units
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đơn vị tính với ID '{id}'.");

        string name = request.Name.Trim();
        string normalized = VietnameseTextNormalizer.Normalize(name);

        bool exists = await dbContext.Units
            .AnyAsync(u => u.Id != id && u.NormalizedName == normalized, cancellationToken);
        if (exists)
        {
            throw new ConflictException($"Đơn vị tính '{name}' đã tồn tại.", "UNIT_DUPLICATE");
        }

        unit.Name = name;
        unit.NormalizedName = normalized;
        unit.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        unit.IsActive = request.IsActive;
        unit.UpdatedAt = dateTimeProvider.UtcNow;
        unit.UpdatedBy = currentUserService.Username;

        await dbContext.SaveChangesAsync(cancellationToken);

        int count = await dbContext.Products.CountAsync(p => p.UnitId == id && p.IsActive, cancellationToken);
        return new UnitDto(unit.Id, unit.Name, unit.Description, unit.IsActive, count);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Unit unit = await dbContext.Units
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy đơn vị tính với ID '{id}'.");

        bool inUse = await dbContext.Products.AnyAsync(p => p.UnitId == id, cancellationToken);
        if (inUse)
        {
            unit.IsActive = false;
            unit.UpdatedAt = dateTimeProvider.UtcNow;
            unit.UpdatedBy = currentUserService.Username;
        }
        else
        {
            dbContext.Units.Remove(unit);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
