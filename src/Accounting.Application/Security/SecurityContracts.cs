namespace Accounting.Application.Security;

/// <summary>
/// Đánh dấu các trường nhạy cảm liên quan đến giá vốn, giá nhập thực và lợi nhuận.
/// Khi serialize JSON cho Role không có quyền xem giá vốn (như SalesStaff),
/// các thuộc tính có attribute này sẽ bị loại bỏ hoàn toàn khỏi JSON output.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class CostSensitiveAttribute : Attribute
{
}

public static class RoleNames
{
    public const string Admin = "Admin";
    public const string Accountant = "Accountant";
    public const string SalesStaff = "SalesStaff";
}

public static class ClaimNames
{
    public const string CanViewCost = "can_view_cost";
    public const string FullName = "full_name";
}

public static class PolicyNames
{
    public const string RequireAdmin = "RequireAdmin";
    public const string RequireAdminOrAccountant = "RequireAdminOrAccountant";
    public const string RequireAuthenticated = "RequireAuthenticated";
}
