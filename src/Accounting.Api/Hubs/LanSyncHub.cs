using System.Collections.Concurrent;
using System.Security.Claims;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Accounting.Api.Hubs;

public sealed record ConnectedClientInfo(
    string ConnectionId,
    Guid? UserId,
    string UserName,
    string FullName,
    string Role,
    string MachineName,
    string IpAddress,
    DateTimeOffset ConnectedAtUtc);

public interface ILanConnectionTracker
{
    void Register(ConnectedClientInfo client);
    void Unregister(string connectionId);
    IReadOnlyList<ConnectedClientInfo> GetOnlineClients();
}

public sealed class InMemoryLanConnectionTracker : ILanConnectionTracker
{
    private readonly ConcurrentDictionary<string, ConnectedClientInfo> _clients = new(StringComparer.Ordinal);

    public void Register(ConnectedClientInfo client) =>
        _clients[client.ConnectionId] = client;

    public void Unregister(string connectionId) =>
        _clients.TryRemove(connectionId, out _);

    public IReadOnlyList<ConnectedClientInfo> GetOnlineClients() =>
        _clients.Values
            .OrderBy(c => c.MachineName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.UserName, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

[Authorize]
public sealed class LanSyncHub(ILanConnectionTracker tracker) : Hub
{
    public override async Task OnConnectedAsync()
    {
        HttpContext? httpContext = Context.GetHttpContext();
        ClaimsPrincipal? user = Context.User;

        Guid? userId = Guid.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out Guid parsedId)
            ? parsedId
            : null;
        string userName = user?.FindFirstValue(ClaimTypes.Name) ?? "unknown";
        string fullName = user?.FindFirstValue(ClaimNames.FullName) ?? userName;
        string role = user?.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

        string? queryMachine = httpContext?.Request.Query["machineName"].FirstOrDefault();
        string? headerMachine = httpContext?.Request.Headers["X-Machine-Name"].FirstOrDefault();
        string ipAddress = httpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        string machineName = !string.IsNullOrWhiteSpace(queryMachine)
            ? queryMachine.Trim()
            : !string.IsNullOrWhiteSpace(headerMachine)
                ? headerMachine.Trim()
                : ipAddress;

        ConnectedClientInfo client = new(
            Context.ConnectionId,
            userId,
            userName,
            fullName,
            role,
            machineName,
            ipAddress,
            DateTimeOffset.UtcNow);

        tracker.Register(client);
        if (string.Equals(role, RoleNames.Admin, StringComparison.OrdinalIgnoreCase))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, "Admins", Context.ConnectionAborted);
        }

        await Clients.All.SendAsync("ClientsUpdated", tracker.GetOnlineClients(), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        tracker.Unregister(Context.ConnectionId);
        await Clients.All.SendAsync("ClientsUpdated", tracker.GetOnlineClients());
        await base.OnDisconnectedAsync(exception);
    }

    public IReadOnlyList<ConnectedClientInfo> GetOnlineClients() =>
        tracker.GetOnlineClients();

    public Task<DateTimeOffset> Ping() =>
        Task.FromResult(DateTimeOffset.UtcNow);
}
