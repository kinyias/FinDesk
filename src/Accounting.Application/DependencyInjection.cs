using System.Reflection;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Documents;
using Accounting.Application.Features.Inventory;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Sales;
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
        services.AddScoped<IPeriodLockService, PeriodLockService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IUnitService, UnitService>();
        services.AddScoped<IProductReadService, ProductReadService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<IPartnerService, PartnerService>();
        services.AddScoped<ICashVoucherService, CashVoucherService>();
        services.AddScoped<IRecalculateCostEngine, RecalculateCostEngine>();
        services.AddScoped<IPurchaseInvoiceService, PurchaseInvoiceService>();
        services.AddScoped<IPurchaseReturnService, PurchaseReturnService>();
        services.AddScoped<ISalesInvoiceService, SalesInvoiceService>();
        services.AddScoped<ISalesReturnService, SalesReturnService>();
        services.AddScoped<ISalesInvoiceReadService, SalesInvoiceReadService>();
        services.AddScoped<IStocktakeService, StocktakeService>();

        return services;
    }
}
