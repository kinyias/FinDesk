using System.Reflection;
using Accounting.Application.Abstractions;
using Accounting.Domain.Common;
using Xunit;

namespace Accounting.Domain.Tests;

public sealed class ArchitectureAndPrecisionTests
{
    [Fact]
    public void DomainAndApplicationAssemblies_MustNeverUseFloatOrDouble()
    {
        Assembly[] assemblies =
        [
            typeof(BaseEntity).Assembly,
            typeof(IAccountingDbContext).Assembly
        ];

        List<string> violations = [];

        foreach (Assembly assembly in assemblies)
        {
            foreach (Type type in assembly.GetTypes())
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

                foreach (PropertyInfo prop in type.GetProperties(flags))
                {
                    if (IsFloatingPoint(prop.PropertyType))
                    {
                        violations.Add($"{type.FullName}.{prop.Name} ({prop.PropertyType.Name})");
                    }
                }

                foreach (FieldInfo field in type.GetFields(flags))
                {
                    if (IsFloatingPoint(field.FieldType))
                    {
                        violations.Add($"{type.FullName}.{field.Name} ({field.FieldType.Name})");
                    }
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void CleanArchitecture_DomainHasNoLayerDependencies()
    {
        AssemblyName[] referenced = typeof(BaseEntity).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(referenced, r =>
            r.Name is "Accounting.Application" or "Accounting.Infrastructure" or "Accounting.Api" or "Microsoft.EntityFrameworkCore");
    }

    [Fact]
    public void CleanArchitecture_ApplicationDoesNotDependOnInfrastructureOrApi()
    {
        AssemblyName[] referenced = typeof(IAccountingDbContext).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(referenced, r =>
            r.Name is "Accounting.Infrastructure" or "Accounting.Api" or "Npgsql" or "Dapper");
    }

    private static bool IsFloatingPoint(Type type)
    {
        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        return unwrapped == typeof(float) || unwrapped == typeof(double);
    }
}
