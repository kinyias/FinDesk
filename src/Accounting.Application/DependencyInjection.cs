using System.Reflection;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Documents;
using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Features.Users;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Accounting.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ISystemSettingService, SystemSettingService>();
        services.AddScoped<IProductReadService, ProductReadService>();
        services.AddScoped<ISalesInvoiceReadService, SalesInvoiceReadService>();

        return services;
    }
}
