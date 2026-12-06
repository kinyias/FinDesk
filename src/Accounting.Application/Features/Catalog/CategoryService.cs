using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Catalog;

public sealed record CategoryDto(
    Guid Id,
    string Name,
    Guid? ParentId,
    string? ParentName,
    string? Description,
    int SortOrder,
    bool IsActive,
    int ProductCount);

public sealed record CategoryTreeNodeDto(
    Guid Id,
    string Name,
    Guid? ParentId,
    string? Description,
    int SortOrder,
    bool IsActive,
    int ProductCount,
    IReadOnlyList<CategoryTreeNodeDto> Children);

public sealed record CreateCategoryRequest(
    string Name,
    Guid? ParentId,
    string? Description,
    int SortOrder = 0);

public sealed record UpdateCategoryRequest(
    string Name,
    Guid? ParentId,
    string? Description,
    int SortOrder,
    bool IsActive);

public sealed class CreateCategoryRequestValidator : AbstractValidator<CreateCategoryRequest>
{
    public CreateCategoryRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên nhóm hàng không được để trống.")
            .MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(500);
    }
}

public sealed class UpdateCategoryRequestValidator : AbstractValidator<UpdateCategoryRequest>
{
    public UpdateCategoryRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên nhóm hàng không được để trống.")
            .MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(500);
    }
}

public interface ICategoryService
{
    Task<IReadOnlyList<CategoryDto>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CategoryTreeNodeDto>> GetTreeAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<CategoryDto> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken = default);
    Task<CategoryDto> UpdateAsync(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class CategoryService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<CreateCategoryRequest> createValidator,
    IValidator<UpdateCategoryRequest> updateValidator) : ICategoryService
{
    private const int MaxCategoryDepth = 3;

    public async Task<IReadOnlyList<CategoryDto>> GetAllAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        IQueryable<Category> query = dbContext.Categories.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(c => c.IsActive);
        }

        return await query
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name)
            .Select(c => new CategoryDto(
                c.Id,
                c.Name,
                c.ParentId,
                c.Parent != null ? c.Parent.Name : null,
                c.Description,
                c.SortOrder,
                c.IsActive,
                c.Products.Count(p => p.IsActive)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CategoryTreeNodeDto>> GetTreeAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<CategoryDto> flat = await GetAllAsync(includeInactive, cancellationToken);
        ILookup<Guid?, CategoryDto> byParent = flat.ToLookup(c => c.ParentId);

        List<CategoryTreeNodeDto> BuildLevel(Guid? parentId) =>
            byParent[parentId]
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .Select(c => new CategoryTreeNodeDto(
                    c.Id,
                    c.Name,
                    c.ParentId,
                    c.Description,
                    c.SortOrder,
                    c.IsActive,
                    c.ProductCount,
                    BuildLevel(c.Id)))
                .ToList();

        return BuildLevel(null);
    }

    public async Task<CategoryDto> CreateAsync(
        CreateCategoryRequest request,
        CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);

        string name = request.Name.Trim();
        string normalized = VietnameseTextNormalizer.Normalize(name);

        bool siblingExists = await dbContext.Categories
            .AnyAsync(c => c.ParentId == request.ParentId && c.NormalizedName == normalized && c.IsActive, cancellationToken);
        if (siblingExists)
        {
            throw new ConflictException($"Nhóm hàng '{name}' đã tồn tại trong cùng cấp.", "CATEGORY_DUPLICATE");
        }

        string? parentName = null;
        if (request.ParentId.HasValue)
        {
            List<Category> allCategories = await dbContext.Categories.AsNoTracking().ToListAsync(cancellationToken);
            Category? parent = allCategories.FirstOrDefault(c => c.Id == request.ParentId.Value)
                ?? throw new NotFoundException($"Không tìm thấy nhóm hàng cha '{request.ParentId.Value}'.");

            parentName = parent.Name;
            int parentDepth = CalculateDepth(parent.Id, allCategories);
            if (parentDepth >= MaxCategoryDepth)
            {
                throw new BusinessRuleException($"Nhóm hàng chỉ hỗ trợ tối đa {MaxCategoryDepth} cấp.", "CATEGORY_MAX_DEPTH");
            }
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        Category entity = new()
        {
            Name = name,
            NormalizedName = normalized,
            ParentId = request.ParentId,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            SortOrder = request.SortOrder,
            IsActive = true,
            CreatedAt = now,
            CreatedBy = currentUserService.Username
        };

        dbContext.Categories.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new CategoryDto(
            entity.Id,
            entity.Name,
            entity.ParentId,
            parentName,
            entity.Description,
            entity.SortOrder,
            entity.IsActive,
            0);
    }

    public async Task<CategoryDto> UpdateAsync(
        Guid id,
        UpdateCategoryRequest request,
        CancellationToken cancellationToken = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, cancellationToken);

        List<Category> allCategories = await dbContext.Categories.ToListAsync(cancellationToken);
        Category entity = allCategories.FirstOrDefault(c => c.Id == id)
            ?? throw new NotFoundException($"Không tìm thấy nhóm hàng với ID '{id}'.");

        if (request.ParentId == id)
        {
            throw new BusinessRuleException("Nhóm hàng không thể tự làm nhóm cha của chính nó.", "CATEGORY_CYCLE");
        }

        string? parentName = null;
        if (request.ParentId.HasValue)
        {
            Category parent = allCategories.FirstOrDefault(c => c.Id == request.ParentId.Value)
                ?? throw new NotFoundException($"Không tìm thấy nhóm hàng cha '{request.ParentId.Value}'.");

            if (request.IsActive && !parent.IsActive)
            {
                throw new BusinessRuleException(
                    $"Không thể khôi phục nhóm hàng khi nhóm cha '{parent.Name}' đang bị ẩn. Vui lòng khôi phục nhóm cha trước.",
                    "CATEGORY_PARENT_INACTIVE");
            }

            if (IsDescendant(request.ParentId.Value, id, allCategories))
            {
                throw new BusinessRuleException("Không thể chuyển nhóm hàng vào bên dưới nhóm con của chính nó.", "CATEGORY_CYCLE");
            }

            int subtreeHeight = CalculateSubtreeHeight(id, allCategories);
            int newDepth = CalculateDepth(parent.Id, allCategories) + subtreeHeight;
            if (newDepth > MaxCategoryDepth)
            {
                throw new BusinessRuleException($"Cây nhóm hàng vượt quá giới hạn {MaxCategoryDepth} cấp.", "CATEGORY_MAX_DEPTH");
            }

            parentName = parent.Name;
        }

        string name = request.Name.Trim();
        string normalized = VietnameseTextNormalizer.Normalize(name);

        bool siblingDuplicate = allCategories.Any(c =>
            c.Id != id &&
            c.IsActive &&
            c.ParentId == request.ParentId &&
            string.Equals(c.NormalizedName, normalized, StringComparison.Ordinal));
        if (siblingDuplicate)
        {
            throw new ConflictException($"Nhóm hàng '{name}' đã tồn tại trong cùng cấp.", "CATEGORY_DUPLICATE");
        }

        entity.Name = name;
        entity.NormalizedName = normalized;
        entity.ParentId = request.ParentId;
        entity.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        entity.SortOrder = request.SortOrder;
        entity.IsActive = request.IsActive;
        entity.UpdatedAt = dateTimeProvider.UtcNow;
        entity.UpdatedBy = currentUserService.Username;

        await dbContext.SaveChangesAsync(cancellationToken);

        int productCount = await dbContext.Products.CountAsync(p => p.CategoryId == id && p.IsActive, cancellationToken);
        return new CategoryDto(
            entity.Id,
            entity.Name,
            entity.ParentId,
            parentName,
            entity.Description,
            entity.SortOrder,
            entity.IsActive,
            productCount);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Category entity = await dbContext.Categories
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy nhóm hàng với ID '{id}'.");

        bool hasChildren = await dbContext.Categories.AnyAsync(c => c.ParentId == id && c.IsActive, cancellationToken);
        if (hasChildren)
        {
            throw new BusinessRuleException("Không thể xóa nhóm hàng đang có nhóm con hoạt động.", "CATEGORY_HAS_CHILDREN");
        }

        bool hasProducts = await dbContext.Products.AnyAsync(p => p.CategoryId == id, cancellationToken);
        if (hasProducts)
        {
            entity.IsActive = false;
            entity.UpdatedAt = dateTimeProvider.UtcNow;
            entity.UpdatedBy = currentUserService.Username;
        }
        else
        {
            dbContext.Categories.Remove(entity);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static int CalculateDepth(Guid categoryId, IReadOnlyList<Category> all)
    {
        Dictionary<Guid, Guid?> parentMap = all.ToDictionary(c => c.Id, c => c.ParentId);
        int depth = 1;
        Guid? current = parentMap.GetValueOrDefault(categoryId);
        int guard = 0;

        while (current.HasValue && guard++ < 10)
        {
            depth++;
            current = parentMap.GetValueOrDefault(current.Value);
        }

        return depth;
    }

    private static bool IsDescendant(Guid candidateId, Guid ancestorId, IReadOnlyList<Category> all)
    {
        Dictionary<Guid, Guid?> parentMap = all.ToDictionary(c => c.Id, c => c.ParentId);
        Guid? current = candidateId;
        int guard = 0;

        while (current.HasValue && guard++ < 10)
        {
            if (current.Value == ancestorId)
            {
                return true;
            }
            current = parentMap.GetValueOrDefault(current.Value);
        }

        return false;
    }

    private static int CalculateSubtreeHeight(Guid rootId, IReadOnlyList<Category> all)
    {
        List<Category> children = all.Where(c => c.ParentId == rootId).ToList();
        if (children.Count == 0)
        {
            return 1;
        }

        return 1 + children.Max(c => CalculateSubtreeHeight(c.Id, all));
    }
}
