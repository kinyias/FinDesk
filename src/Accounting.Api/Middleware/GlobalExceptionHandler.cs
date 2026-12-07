using Accounting.Application.Common.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Accounting.Api.Middleware;

public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ProblemDetails problemDetails = exception switch
        {
            ValidationException validationEx => CreateValidationProblem(httpContext, validationEx),
            AppException appEx => CreateAppProblem(httpContext, appEx),
            DbUpdateConcurrencyException => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Xung đột cập nhật đồng thời",
                Detail = "Dữ liệu đã được cập nhật bởi người dùng khác trên mạng LAN. Vui lòng tải lại dữ liệu và thử lại.",
                Extensions = { ["errorCode"] = "CONCURRENCY_CONFLICT" }
            },
            _ when TryCreatePostgresProblem(httpContext, exception, out ProblemDetails? pgProblem) => pgProblem!,
            _ => CreateUnhandledProblem(httpContext, exception)
        };

        if (problemDetails.Status >= 500)
        {
            logger.LogError(exception, "Lỗi hệ thống không mong đợi tại {Path}", httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("Lỗi xử lý request {Path}: {Status} - {Detail}", httpContext.Request.Path, problemDetails.Status, problemDetails.Detail);
        }

        problemDetails.Instance = httpContext.Request.Path;
        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = problemDetails.Status ?? StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);
        return true;
    }

    private static ValidationProblemDetails CreateValidationProblem(HttpContext context, ValidationException ex)
    {
        Dictionary<string, string[]> errors = ex.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(
                g => string.IsNullOrWhiteSpace(g.Key) ? "request" : g.Key,
                g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        ValidationProblemDetails details = new(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Dữ liệu đầu vào không hợp lệ",
            Detail = "Vui lòng kiểm tra lại các trường thông tin được gửi lên.",
            Instance = context.Request.Path
        };
        details.Extensions["errorCode"] = "VALIDATION_ERROR";
        return details;
    }

    private static ProblemDetails CreateAppProblem(HttpContext context, AppException ex) =>
        new()
        {
            Status = ex.StatusCode,
            Title = ex.StatusCode switch
            {
                401 => "Chưa xác thực",
                403 => "Không đủ quyền truy cập",
                404 => "Không tìm thấy dữ liệu",
                409 => "Xung đột dữ liệu",
                422 => "Vi phạm quy tắc nghiệp vụ",
                _ => "Yêu cầu không hợp lệ"
            },
            Detail = ex.Message,
            Instance = context.Request.Path,
            Extensions = { ["errorCode"] = ex.ErrorCode }
        };

    private static bool TryCreatePostgresProblem(HttpContext context, Exception exception, out ProblemDetails? problem)
    {
        PostgresException? pgEx = FindPostgresException(exception);
        if (pgEx is null)
        {
            problem = null;
            return false;
        }

        if (pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            problem = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Xung đột dữ liệu trùng lặp",
                Detail = "Dữ liệu bị trùng mã hoặc khóa duy nhất (SKU, Barcode, hoặc mã chứng từ) do thao tác đồng thời. Vui lòng kiểm tra và thử lại.",
                Instance = context.Request.Path,
                Extensions = { ["errorCode"] = "DUPLICATE_DATA" }
            };
            return true;
        }

        if (pgEx.SqlState == PostgresErrorCodes.StringDataRightTruncation)
        {
            problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Dữ liệu vượt quá độ dài cho phép",
                Detail = "Một hoặc nhiều trường văn bản vượt quá độ dài tối đa cho phép.",
                Instance = context.Request.Path,
                Extensions = { ["errorCode"] = "STRING_TOO_LONG" }
            };
            return true;
        }

        problem = null;
        return false;
    }

    private static PostgresException? FindPostgresException(Exception? ex)
    {
        while (ex is not null)
        {
            if (ex is PostgresException pgEx)
            {
                return pgEx;
            }
            ex = ex.InnerException;
        }
        return null;
    }

    private ProblemDetails CreateUnhandledProblem(HttpContext context, Exception ex) =>
        new()
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Lỗi máy chủ nội bộ",
            Detail = environment.IsDevelopment()
                ? ex.Message
                : "Đã xảy ra lỗi hệ thống. Vui lòng thử lại hoặc kiểm tra nhật ký máy chủ.",
            Instance = context.Request.Path,
            Extensions = { ["errorCode"] = "INTERNAL_SERVER_ERROR" }
        };
}
