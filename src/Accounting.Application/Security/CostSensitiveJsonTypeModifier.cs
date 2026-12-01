using System.Reflection;
using System.Text.Json.Serialization.Metadata;

namespace Accounting.Application.Security;

/// <summary>
/// Modifier cho System.Text.Json TypeInfoResolver: loại bỏ hoàn toàn các thuộc tính [CostSensitive]
/// khỏi payload JSON khi người dùng hiện tại không có quyền xem giá vốn/lợi nhuận.
/// </summary>
public static class CostSensitiveJsonTypeModifier
{
    public static Action<JsonTypeInfo> CreateModifier(Func<bool> canViewCostProvider)
    {
        ArgumentNullException.ThrowIfNull(canViewCostProvider);

        return typeInfo =>
        {
            if (typeInfo.Kind != JsonTypeInfoKind.Object)
            {
                return;
            }

            foreach (JsonPropertyInfo property in typeInfo.Properties)
            {
                if (property.AttributeProvider is MemberInfo member &&
                    member.IsDefined(typeof(CostSensitiveAttribute), inherit: true))
                {
                    property.ShouldSerialize = (_, _) => canViewCostProvider();
                }
            }
        };
    }
}
