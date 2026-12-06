using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Auth;
using Accounting.Domain.Entities.System;
using Accounting.Domain.Enums;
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
    Task<IssueResetCodeResponse> IssuePasswordResetCodeAsync(Guid userId, Guid? requestId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PasswordResetRequestDto>> GetPasswordResetRequestsAsync(bool includeClosed = false, CancellationToken cancellationToken = default);
    Task RejectPasswordResetRequestAsync(Guid requestId, RejectPasswordResetRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken cancellationToken = default);
}

public sealed class UserService(
    IAccountingDbContext dbContext,
    IPasswordHasher passwordHasher,
    IJwtTokenService jwtTokenService,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IValidator<CreateUserRequest> createValidator,
    IValidator<UpdateUserRequest> updateValidator,
    IValidator<ResetPasswordRequest> resetPasswordValidator,
    IValidator<RejectPasswordResetRequest> rejectResetValidator) : IUserService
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
                u.CreatedAt,
                u.MustChangePassword))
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
                u.CreatedAt,
                u.MustChangePassword))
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
            user.CreatedAt,
            user.MustChangePassword);
    }

    public async Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, cancellationToken);

        User user = await dbContext.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người dùng với ID '{id}'.");

        Role role = await dbContext.Roles
            .FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy vai trò với ID '{request.RoleId}'.");

        if (user.IsActive &&
            user.Role?.RoleCode == UserRole.Admin &&
            (!request.IsActive || role.RoleCode != UserRole.Admin))
        {
            int otherActiveAdmins = await dbContext.Users
                .CountAsync(
                    u => u.Id != id &&
                         u.IsActive &&
                         u.Role != null &&
                         u.Role.RoleCode == UserRole.Admin,
                    cancellationToken);

            if (otherActiveAdmins == 0)
            {
                throw new BusinessRuleException(
                    "Hệ thống phải duy trì ít nhất một Quản trị viên (Admin) đang hoạt động.",
                    "CANNOT_REMOVE_LAST_ADMIN");
            }
        }

        if (currentUserService.UserId == id && !request.IsActive)
        {
            throw new BusinessRuleException("Không thể tự khóa tài khoản đang đăng nhập.", "CANNOT_DISABLE_SELF");
        }

        if (currentUserService.UserId == id &&
            user.Role?.RoleCode == UserRole.Admin &&
            role.RoleCode != UserRole.Admin)
        {
            throw new BusinessRuleException("Không thể tự hạ quyền tài khoản Quản trị viên đang đăng nhập.", "CANNOT_DEMOTE_SELF");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        bool shouldRevokeTokens = (user.IsActive && !request.IsActive) || user.RoleId != role.Id;

        user.FullName = request.FullName.Trim();
        user.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        user.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        user.RoleId = role.Id;
        user.IsActive = request.IsActive;
        user.UpdatedAt = now;
        user.UpdatedBy = currentUserService.Username;

        if (shouldRevokeTokens)
        {
            await PasswordResetSupport.RevokeActiveRefreshTokensAsync(dbContext, id, now, cancellationToken);
        }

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
            user.CreatedAt,
            user.MustChangePassword);
    }

    public async Task ResetPasswordAsync(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        await resetPasswordValidator.ValidateAndThrowAsync(request, cancellationToken);

        User user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người dùng với ID '{id}'.");

        DateTimeOffset now = dateTimeProvider.UtcNow;
        user.PasswordHash = passwordHasher.HashPassword(request.NewPassword);
        user.MustChangePassword = request.RequireChangeOnNextLogin;
        user.UpdatedAt = now;
        user.UpdatedBy = currentUserService.Username;

        // Thu hồi các refresh token cũ khi reset mật khẩu
        await PasswordResetSupport.RevokeActiveRefreshTokensAsync(dbContext, id, now, cancellationToken);

        List<PasswordResetRequest> openResetRequests = await dbContext.PasswordResetRequests
            .Where(r => r.UserId == id &&
                        (r.Status == PasswordResetStatus.Pending || r.Status == PasswordResetStatus.CodeIssued))
            .ToListAsync(cancellationToken);

        foreach (PasswordResetRequest req in openResetRequests)
        {
            req.Status = PasswordResetStatus.Completed;
            req.CompletedAt = now;
            req.TokenHash = null;
        }

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserService.UserId,
            UserName = currentUserService.Username,
            Timestamp = now,
            MachineName = currentUserService.MachineName,
            EntityName = nameof(User),
            EntityId = user.Id.ToString(),
            Action = "AdminResetPassword",
            AfterJson = $$"""{"targetUsername":"{{user.Username}}","mustChangePassword":{{(request.RequireChangeOnNextLogin ? "true" : "false")}}}"""
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IssueResetCodeResponse> IssuePasswordResetCodeAsync(
        Guid userId,
        Guid? requestId = null,
        CancellationToken cancellationToken = default)
    {
        User user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người dùng với ID '{userId}'.");

        if (!user.IsActive)
        {
            throw new BusinessRuleException(
                "Không thể cấp mã đặt lại mật khẩu cho tài khoản đang bị khóa.",
                "ACCOUNT_DISABLED");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        DateTimeOffset expiresAt = now.AddMinutes(PasswordResetSupport.ResetCodeLifetimeMinutes);
        string formattedCode = PasswordResetSupport.GenerateFormattedCode();
        string normalizedCode = PasswordResetSupport.NormalizeCode(formattedCode);
        string tokenHash = jwtTokenService.HashToken(normalizedCode);

        PasswordResetRequest targetRequest;
        if (requestId.HasValue)
        {
            targetRequest = await dbContext.PasswordResetRequests
                .FirstOrDefaultAsync(r => r.Id == requestId.Value && r.UserId == userId, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy yêu cầu đặt lại mật khẩu '{requestId.Value}'.");

            if (targetRequest.Status is not (PasswordResetStatus.Pending or PasswordResetStatus.CodeIssued))
            {
                throw new BusinessRuleException("Yêu cầu đặt lại mật khẩu này đã được xử lý trước đó.");
            }

            targetRequest.Status = PasswordResetStatus.CodeIssued;
            targetRequest.TokenHash = tokenHash;
            targetRequest.IssuedByUserId = currentUserService.UserId;
            targetRequest.IssuedByUserName = currentUserService.Username;
            targetRequest.IssuedAt = now;
            targetRequest.ExpiresAt = expiresAt;
            targetRequest.FailedAttempts = 0;

            await PasswordResetSupport.RevokeOpenResetRequestsAsync(dbContext, userId, targetRequest.Id, cancellationToken);
        }
        else
        {
            await PasswordResetSupport.RevokeOpenResetRequestsAsync(dbContext, userId, null, cancellationToken);

            targetRequest = new PasswordResetRequest
            {
                UserId = userId,
                Status = PasswordResetStatus.CodeIssued,
                RequestNote = "Quản trị viên chủ động cấp mã đặt lại mật khẩu",
                RequestedByIp = currentUserService.ClientIp,
                RequestedByMachine = currentUserService.MachineName,
                RequestedAt = now,
                TokenHash = tokenHash,
                IssuedByUserId = currentUserService.UserId,
                IssuedByUserName = currentUserService.Username,
                IssuedAt = now,
                ExpiresAt = expiresAt
            };

            dbContext.PasswordResetRequests.Add(targetRequest);
        }

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserService.UserId,
            UserName = currentUserService.Username,
            Timestamp = now,
            MachineName = currentUserService.MachineName,
            EntityName = nameof(User),
            EntityId = user.Id.ToString(),
            Action = "IssuePasswordResetCode",
            AfterJson = $$"""{"targetUsername":"{{user.Username}}","requestId":"{{targetRequest.Id}}"}"""
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return new IssueResetCodeResponse(
            targetRequest.Id,
            user.Id,
            user.Username,
            user.FullName,
            formattedCode,
            expiresAt);
    }

    public async Task<IReadOnlyList<PasswordResetRequestDto>> GetPasswordResetRequestsAsync(
        bool includeClosed = false,
        CancellationToken cancellationToken = default)
    {
        IQueryable<PasswordResetRequest> query = dbContext.PasswordResetRequests
            .AsNoTracking()
            .Include(r => r.User)
            .ThenInclude(u => u!.Role);

        if (!includeClosed)
        {
            query = query.Where(r =>
                r.Status == PasswordResetStatus.Pending ||
                r.Status == PasswordResetStatus.CodeIssued);
        }

        return await query
            .OrderBy(r => r.Status == PasswordResetStatus.Pending ? 0 : r.Status == PasswordResetStatus.CodeIssued ? 1 : 2)
            .ThenByDescending(r => r.RequestedAt)
            .Take(100)
            .Select(r => new PasswordResetRequestDto(
                r.Id,
                r.UserId,
                r.User!.Username,
                r.User.FullName,
                r.User.Role!.Name,
                r.Status.ToString(),
                r.RequestNote,
                r.RequestedByIp,
                r.RequestedByMachine,
                r.RequestedAt,
                r.IssuedByUserName,
                r.IssuedAt,
                r.ExpiresAt,
                r.CompletedAt,
                r.RejectionReason))
            .ToListAsync(cancellationToken);
    }

    public async Task RejectPasswordResetRequestAsync(
        Guid requestId,
        RejectPasswordResetRequest request,
        CancellationToken cancellationToken = default)
    {
        await rejectResetValidator.ValidateAndThrowAsync(request, cancellationToken);

        PasswordResetRequest resetRequest = await dbContext.PasswordResetRequests
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy yêu cầu đặt lại mật khẩu '{requestId}'.");

        if (resetRequest.Status is not (PasswordResetStatus.Pending or PasswordResetStatus.CodeIssued))
        {
            throw new BusinessRuleException("Yêu cầu đặt lại mật khẩu này đã được xử lý trước đó.");
        }

        DateTimeOffset now = dateTimeProvider.UtcNow;
        resetRequest.Status = PasswordResetStatus.Rejected;
        resetRequest.TokenHash = null;
        resetRequest.CompletedAt = now;
        resetRequest.RejectionReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = currentUserService.UserId,
            UserName = currentUserService.Username,
            Timestamp = now,
            MachineName = currentUserService.MachineName,
            EntityName = nameof(User),
            EntityId = resetRequest.UserId.ToString(),
            Action = "RejectPasswordResetRequest",
            AfterJson = $$"""{"targetUsername":"{{resetRequest.User?.Username}}","requestId":"{{resetRequest.Id}}"}"""
        });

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
