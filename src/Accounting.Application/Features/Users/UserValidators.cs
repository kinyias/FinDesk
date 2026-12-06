using FluentValidation;

namespace Accounting.Application.Features.Users;

public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty().WithMessage("Tên đăng nhập không được để trống.")
            .MinimumLength(3).WithMessage("Tên đăng nhập tối thiểu 3 ký tự.")
            .MaximumLength(64).WithMessage("Tên đăng nhập tối đa 64 ký tự.")
            .Matches("^[a-zA-Z0-9._-]+$").WithMessage("Tên đăng nhập chỉ được chứa chữ, số, dấu chấm, gạch dưới hoặc gạch ngang.");

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Mật khẩu không được để trống.")
            .MinimumLength(6).WithMessage("Mật khẩu tối thiểu 6 ký tự.")
            .MaximumLength(128);

        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Họ tên không được để trống.")
            .MaximumLength(150);

        RuleFor(x => x.Email)
            .EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email))
            .MaximumLength(150);

        RuleFor(x => x.Phone)
            .MaximumLength(32);

        RuleFor(x => x.RoleId)
            .NotEmpty().WithMessage("Vai trò không được để trống.");
    }
}

public sealed class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Họ tên không được để trống.")
            .MaximumLength(150);

        RuleFor(x => x.Email)
            .EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email))
            .MaximumLength(150);

        RuleFor(x => x.Phone)
            .MaximumLength(32);

        RuleFor(x => x.RoleId)
            .NotEmpty().WithMessage("Vai trò không được để trống.");
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("Mật khẩu mới không được để trống.")
            .MinimumLength(6).WithMessage("Mật khẩu mới tối thiểu 6 ký tự.")
            .MaximumLength(128).WithMessage("Mật khẩu mới tối đa 128 ký tự.");
    }
}

public sealed class RejectPasswordResetRequestValidator : AbstractValidator<RejectPasswordResetRequest>
{
    public RejectPasswordResetRequestValidator()
    {
        RuleFor(x => x.Reason)
            .MaximumLength(300).WithMessage("Lý do từ chối tối đa 300 ký tự.");
    }
}
