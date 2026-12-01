using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Domain.Entities.System;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Users;

public interface IUserService
{
    Task<IReadOnlyList<UserDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<UserDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken = default);
    Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken = default);
    Task ResetPasswordAsync(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken cancellationToken = default);
}

public sealed class UserService(
    IAccountingDbContext dbContext,
    IPasswordHasher passwordHasher,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<CreateUserRequest> createValidator,
    IValidator<UpdateUserRequest> updateValidator,
    IValidator<ResetPasswordRequest> resetPasswordValidator) : IUserService
{
    public async Task<IReadOnlyList<UserDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await dbContext.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .OrderBy(u => u.Username)
            .Select(u => new UserDto(
                u.Id,
                u.Username,
                u.FullName,
                u.Email,
                u.Phone,
                u.RoleId,
                u.Role!.Name,
                u.Role.CanViewCostAndProfit,
                u.IsActive,
                u.LastLoginAt,
                u.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<UserDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        UserDto? dto = await dbContext.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .Where(u => u.Id == id)
            .Select(u => new UserDto(
                u.Id,
                u.Username,
                u.FullName,
                u.Email,
                u.Phone,
                u.RoleId,
                u.Role!.Name,
                u.Role.CanViewCostAndProfit,
                u.IsActive,
                u.LastLoginAt,
                u.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);

        return dto ?? throw new NotFoundException($"Không tìm thấy người dùng với ID '{id}'.");
    }

    public async Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken = default)
    {
        await createValidator.ValidateAndThrowAsync(request, cancellationToken);

        string username = request.Username.Trim();
        string normalizedUsername = username.ToLowerInvariant();

        bool usernameExists = await dbContext.Users
            .AnyAsync(u => u.NormalizedUsername == normalizedUsername, cancellationToken);
        if (usernameExists)
        {
            throw new ConflictException($"Tên đăng nhập '{username}' đã tồn tại.", "USERNAME_ALREADY_EXISTS");
        }

        Role? role = await dbContext.Roles
            .FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken);
        if (role is null)
        {
            throw new NotFoundException($"Không tìm thấy vai trò với ID '{request.RoleId}'.");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        User user = new()
        {
            Username = username,
            NormalizedUsername = normalizedUsername,
            PasswordHash = passwordHasher.HashPassword(request.Password),
            FullName = request.FullName.Trim(),
            Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            RoleId = role.Id,
            IsActive = request.IsActive,
            CreatedAt = now,
            CreatedBy = currentUserService.Username
        };

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new UserDto(
            user.Id,
            user.Username,
            user.FullName,
            user.Email,
            user.Phone,
            role.Id,
            role.Name,
            role.CanViewCostAndProfit,
            user.IsActive,
            user.LastLoginAt,
            user.CreatedAt);
    }

    public async Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, cancellationToken);

        User user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người dùng với ID '{id}'.");

        Role role = await dbContext.Roles
            .FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy vai trò với ID '{request.RoleId}'.");

        if (currentUserService.UserId == id && !request.IsActive)
        {
            throw new BusinessRuleException("Không thể tự khóa tài khoản đang đăng nhập.", "CANNOT_DISABLE_SELF");
        }

        user.FullName = request.FullName.Trim();
        user.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        user.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        user.RoleId = role.Id;
        user.IsActive = request.IsActive;
        user.UpdatedAt = dateTimeProvider.UtcNow;
        user.UpdatedBy = currentUserService.Username;

        await dbContext.SaveChangesAsync(cancellationToken);

        return new UserDto(
            user.Id,
            user.Username,
            user.FullName,
            user.Email,
            user.Phone,
            role.Id,
            role.Name,
            role.CanViewCostAndProfit,
            user.IsActive,
            user.LastLoginAt,
            user.CreatedAt);
    }

    public async Task ResetPasswordAsync(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        await resetPasswordValidator.ValidateAndThrowAsync(request, cancellationToken);

        User user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người dùng với ID '{id}'.");

        DateTimeOffset now = dateTimeProvider.UtcNow;
        user.PasswordHash = passwordHasher.HashPassword(request.NewPassword);
        user.UpdatedAt = now;
        user.UpdatedBy = currentUserService.Username;

        // Thu hồi các refresh token cũ khi reset mật khẩu
        List<RefreshToken> activeTokens = await dbContext.RefreshTokens
            .Where(rt => rt.UserId == id && rt.RevokedAt == null && rt.ExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (RefreshToken token in activeTokens)
        {
            token.RevokedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        return await dbContext.Roles
            .AsNoTracking()
            .OrderBy(r => r.RoleCode)
            .Select(r => new RoleDto(
                r.Id,
                r.Name,
                r.RoleCode.ToString(),
                r.Description,
                r.CanViewCostAndProfit))
            .ToListAsync(cancellationToken);
    }
}
