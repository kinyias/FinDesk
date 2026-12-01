using Accounting.Domain.Common;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class VietnameseTextNormalizerTests
{
    [Theory]
    [InlineData("Nước giải khát Coca-Cola 330ml", "nuoc giai khat coca-cola 330ml")]
    [InlineData("Đường kính trắng Biên Hòa   50kg", "duong kinh trang bien hoa 50kg")]
    [InlineData("Ống nhựa Bình Minh Ø27", "ong nhua binh minh ø27")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void Normalize_StripsVietnameseDiacriticsAndCollapsesWhitespace(string? input, string expected)
    {
        Assert.Equal(expected, VietnameseTextNormalizer.Normalize(input));
    }
}
