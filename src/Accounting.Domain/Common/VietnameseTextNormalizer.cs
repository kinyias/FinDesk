using System.Globalization;
using System.Text;

namespace Accounting.Domain.Common;

/// <summary>
/// Chuẩn hóa chuỗi tiếng Việt có dấu thành chữ thường không dấu để phục vụ tìm kiếm nhanh.
/// </summary>
public static class VietnameseTextNormalizer
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        string decomposed = input.Trim().Normalize(NormalizationForm.FormD);
        StringBuilder sb = new(decomposed.Length);
        bool prevWasSpace = false;

        foreach (char c in decomposed)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char mapped = c switch
            {
                'đ' or 'Đ' => 'd',
                _ => char.ToLowerInvariant(c)
            };

            if (char.IsWhiteSpace(mapped))
            {
                if (!prevWasSpace)
                {
                    sb.Append(' ');
                    prevWasSpace = true;
                }
            }
            else
            {
                sb.Append(mapped);
                prevWasSpace = false;
            }
        }

        return sb.ToString().Trim();
    }
}
