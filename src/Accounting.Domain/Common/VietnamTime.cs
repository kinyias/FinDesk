namespace Accounting.Domain.Common;

/// <summary>
/// Chuẩn hóa thời gian về múi giờ Việt Nam (GMT+7 / Asia/Ho_Chi_Minh), không phụ thuộc múi giờ hệ điều hành.
/// </summary>
public static class VietnamTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    public static DateTimeOffset Now => DateTimeOffset.UtcNow.ToOffset(Offset);

    public static DateTimeOffset ToVietnamTime(this DateTimeOffset value) => value.ToOffset(Offset);

    public static DateTimeOffset? ToVietnamTime(this DateTimeOffset? value) => value?.ToOffset(Offset);
}
