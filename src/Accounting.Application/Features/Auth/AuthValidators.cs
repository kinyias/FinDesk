using FluentValidation;

namespace Accounting.Application.Features.Auth;

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty().WithMessage("Tên đăng nhập không được để trống.")
            .MaximumLength(64).WithMessage("Tên đăng nhập tối đa 64 ký tự.");

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Mật khẩu không được để trống.")
            .MaximumLength(128);
    }
}

public sealed class RefreshTokenRequestValidator : AbstractValidator<RefreshTokenRequest>
{
    public RefreshTokenRequestValidator()
    {
        RuleFor(x => x.RefreshToken)
            .NotEmpty().WithMessage("Refresh token không được để trống.");
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty().WithMessage("Vui lòng nhập mật khẩu hiện tại.")
            .MaximumLength(128);

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("Mật khẩu mới không được để trống.")
            .MinimumLength(6).WithMessage("Mật khẩu mới tối thiểu 6 ký tự.")
            .MaximumLength(128).WithMessage("Mật khẩu mới tối đa 128 ký tự.")
            .NotEqual(x => x.CurrentPassword).WithMessage("Mật khẩu mới phải khác mật khẩu hiện tại.");
    }
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty().WithMessage("Tên đăng nhập không được để trống.")
            .MaximumLength(64).WithMessage("Tên đăng nhập tối đa 64 ký tự.");

        RuleFor(x => x.Note)
            .MaximumLength(300).WithMessage("Ghi chú tối đa 300 ký tự.");
    }
}

public sealed class ResetPasswordWithCodeRequestValidator : AbstractValidator<ResetPasswordWithCodeRequest>
{
    public ResetPasswordWithCodeRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty().WithMessage("Tên đăng nhập không được để trống.")
            .MaximumLength(64).WithMessage("Tên đăng nhập tối đa 64 ký tự.");

        RuleFor(x => x.ResetCode)
            .NotEmpty().WithMessage("Mã đặt lại mật khẩu không được để trống.")
            .MaximumLength(32).WithMessage("Mã đặt lại mật khẩu không hợp lệ.");

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("Mật khẩu mới không được để trống.")
            .MinimumLength(6).WithMessage("Mật khẩu mới tối thiểu 6 ký tự.")
            .MaximumLength(128).WithMessage("Mật khẩu mới tối đa 128 ký tự.");
    }
}
