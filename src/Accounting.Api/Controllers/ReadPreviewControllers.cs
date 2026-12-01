using Accounting.Application.Features.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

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
