using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Entities.System;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.SystemSettings;

public sealed class UpsertSystemSettingRequestValidator : AbstractValidator<UpsertSystemSettingRequest>
{
    public UpsertSystemSettingRequestValidator()
    {
        RuleFor(x => x.Value)
            .NotNull().WithMessage("Giá trị cấu hình không được để null.")
            .MaximumLength(2000);

        RuleFor(x => x.DataType)
            .MaximumLength(32);

        RuleFor(x => x.Description)
            .MaximumLength(500);
    }
}

public interface ISystemSettingService
{
    Task<IReadOnlyList<SystemSettingDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<SystemSettingDto> GetByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task<SystemSettingDto> UpsertAsync(string key, UpsertSystemSettingRequest request, CancellationToken cancellationToken = default);
}

public sealed class SystemSettingService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<UpsertSystemSettingRequest> validator) : ISystemSettingService
{
    public async Task<IReadOnlyList<SystemSettingDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await dbContext.SystemSettings
            .AsNoTracking()
            .OrderBy(s => s.Key)
            .Select(s => new SystemSettingDto(
                s.Id,
                s.Key,
                s.Value,
                s.DataType,
                s.Description,
                s.UpdatedAt,
                s.UpdatedBy))
            .ToListAsync(cancellationToken);
    }

    public async Task<SystemSettingDto> GetByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        SystemSettingDto? setting = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => new SystemSettingDto(
                s.Id,
                s.Key,
                s.Value,
                s.DataType,
                s.Description,
                s.UpdatedAt,
                s.UpdatedBy))
            .FirstOrDefaultAsync(cancellationToken);

        return setting ?? throw new NotFoundException($"Không tìm thấy thiết lập '{key}'.");
    }

    public async Task<SystemSettingDto> UpsertAsync(
        string key,
        UpsertSystemSettingRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new BusinessRuleException("Khóa thiết lập không được để trống.");
        }

        await validator.ValidateAndThrowAsync(request, cancellationToken);

        string trimmedKey = key.Trim();
        SystemSetting? existing = await dbContext.SystemSettings
            .FirstOrDefaultAsync(s => s.Key == trimmedKey, cancellationToken);

        DateTimeOffset now = dateTimeProvider.UtcNow;
        if (existing is null)
        {
            existing = new SystemSetting
            {
                Key = trimmedKey,
                Value = request.Value.Trim(),
                DataType = string.IsNullOrWhiteSpace(request.DataType) ? "string" : request.DataType.Trim(),
                Description = request.Description?.Trim(),
                UpdatedAt = now,
                UpdatedBy = currentUserService.Username
            };
            dbContext.SystemSettings.Add(existing);
        }
        else
        {
            existing.Value = request.Value.Trim();
            if (!string.IsNullOrWhiteSpace(request.DataType))
            {
                existing.DataType = request.DataType.Trim();
            }

            if (request.Description is not null)
            {
                existing.Description = request.Description.Trim();
            }

            existing.UpdatedAt = now;
            existing.UpdatedBy = currentUserService.Username;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return new SystemSettingDto(
            existing.Id,
            existing.Key,
            existing.Value,
            existing.DataType,
            existing.Description,
            existing.UpdatedAt,
            existing.UpdatedBy);
    }
}
