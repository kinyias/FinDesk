namespace Accounting.Application.Common.Exceptions;

public abstract class AppException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }

    protected AppException(string message, int statusCode, string errorCode)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }
}

public sealed class NotFoundException : AppException
{
    public NotFoundException(string message, string errorCode = "NOT_FOUND")
        : base(message, 404, errorCode)
    {
    }
}

public sealed class ConflictException : AppException
{
    public ConflictException(string message, string errorCode = "CONFLICT")
        : base(message, 409, errorCode)
    {
    }
}

public sealed class BusinessRuleException : AppException
{
    public BusinessRuleException(string message, string errorCode = "BUSINESS_RULE_VIOLATION")
        : base(message, 422, errorCode)
    {
    }
}

public sealed class UnauthorizedException : AppException
{
    public UnauthorizedException(string message = "Chưa xác thực hoặc phiên đăng nhập không hợp lệ.", string errorCode = "UNAUTHORIZED")
        : base(message, 401, errorCode)
    {
    }
}

public sealed class ForbiddenException : AppException
{
    public ForbiddenException(string message = "Bạn không có quyền thực hiện thao tác này.", string errorCode = "FORBIDDEN")
        : base(message, 403, errorCode)
    {
    }
}
