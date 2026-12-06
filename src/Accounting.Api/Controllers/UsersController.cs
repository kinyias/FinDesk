using Accounting.Api.Hubs;
using Accounting.Application.Features.Users;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/users")]
[Authorize(Policy = PolicyNames.RequireAdmin)]
public sealed class UsersController(
    IUserService userService,
    IHubContext<LanSyncHub> hubContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetAll(CancellationToken cancellationToken)
    {
        IReadOnlyList<UserDto> users = await userService.GetAllAsync(cancellationToken);
        return Ok(users);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        UserDto user = await userService.GetByIdAsync(id, cancellationToken);
        return Ok(user);
    }

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create(
        [FromBody] CreateUserRequest request,
        CancellationToken cancellationToken)
    {
        UserDto created = await userService.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<UserDto>> Update(
        Guid id,
        [FromBody] UpdateUserRequest request,
        CancellationToken cancellationToken)
    {
        UserDto updated = await userService.UpdateAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(
        Guid id,
        [FromBody] ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        await userService.ResetPasswordAsync(id, request, cancellationToken);
        await hubContext.Clients.Group("Admins").SendAsync("PasswordResetRequestsUpdated", cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/reset-code")]
    public async Task<ActionResult<IssueResetCodeResponse>> IssueResetCode(
        Guid id,
        CancellationToken cancellationToken)
    {
        IssueResetCodeResponse result = await userService.IssuePasswordResetCodeAsync(id, null, cancellationToken);
        await hubContext.Clients.Group("Admins").SendAsync("PasswordResetRequestsUpdated", cancellationToken);
        return Ok(result);
    }

    [HttpGet("password-reset-requests")]
    public async Task<ActionResult<IReadOnlyList<PasswordResetRequestDto>>> GetPasswordResetRequests(
        [FromQuery] bool includeClosed = false,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PasswordResetRequestDto> items =
            await userService.GetPasswordResetRequestsAsync(includeClosed, cancellationToken);
        return Ok(items);
    }

    [HttpPost("password-reset-requests/{requestId:guid}/issue-code")]
    public async Task<ActionResult<IssueResetCodeResponse>> IssueResetCodeForRequest(
        Guid requestId,
        [FromQuery] Guid userId,
        CancellationToken cancellationToken)
    {
        IssueResetCodeResponse result = await userService.IssuePasswordResetCodeAsync(userId, requestId, cancellationToken);
        await hubContext.Clients.Group("Admins").SendAsync("PasswordResetRequestsUpdated", cancellationToken);
        return Ok(result);
    }

    [HttpPost("password-reset-requests/{requestId:guid}/reject")]
    public async Task<IActionResult> RejectPasswordResetRequest(
        Guid requestId,
        [FromBody] RejectPasswordResetRequest? request,
        CancellationToken cancellationToken)
    {
        await userService.RejectPasswordResetRequestAsync(requestId, request ?? new RejectPasswordResetRequest(), cancellationToken);
        await hubContext.Clients.Group("Admins").SendAsync("PasswordResetRequestsUpdated", cancellationToken);
        return NoContent();
    }

    [HttpGet("/api/roles")]
    public async Task<ActionResult<IReadOnlyList<RoleDto>>> GetRoles(CancellationToken cancellationToken)
    {
        IReadOnlyList<RoleDto> roles = await userService.GetRolesAsync(cancellationToken);
        return Ok(roles);
    }
}
