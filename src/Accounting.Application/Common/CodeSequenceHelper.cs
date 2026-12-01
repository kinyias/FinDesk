using System.Globalization;

namespace Accounting.Application.Common;

public static class CodeSequenceHelper
{
    public static string FormatSequenceCode(string prefix, int number, int padding = 4) =>
        string.Concat(prefix, number.ToString($"D{padding}", CultureInfo.InvariantCulture));

    public static int ExtractMaxNumericSuffix(IEnumerable<string> existingCodes, string prefix)
    {
        int max = 0;
        foreach (string code in existingCodes)
        {
            if (code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = code[prefix.Length..];
                if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int num) && num > max)
                {
                    max = num;
                }
            }
        }

        return max;
    }
}
