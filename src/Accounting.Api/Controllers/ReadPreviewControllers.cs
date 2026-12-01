using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/products")]
[Authorize]
public sealed class ProductsController(IProductReadService productReadService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProductSummaryDto>>> GetList(CancellationToken cancellationToken)
    {
        IReadOnlyList<ProductSummaryDto> items = await productReadService.GetListAsync(cancellationToken);
        return Ok(items);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ProductSummaryDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        ProductSummaryDto item = await productReadService.GetByIdAsync(id, cancellationToken);
        return Ok(item);
    }
}

[ApiController]
[Route("api/sales-invoices")]
[Authorize]
public sealed class SalesInvoicesController(ISalesInvoiceReadService salesInvoiceReadService) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SalesInvoiceReadDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        SalesInvoiceReadDto invoice = await salesInvoiceReadService.GetByIdAsync(id, cancellationToken);
        return Ok(invoice);
    }
}
